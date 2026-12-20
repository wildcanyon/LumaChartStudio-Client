using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace LumaChart.Avalonia.Media;

/// <summary>
/// Minimal Windows Media Foundation Source Reader wrapper used by the video
/// alignment dialog to decode individual frames (RGB32) at a requested time.
/// No third-party dependency is needed; on non-Windows or when Media
/// Foundation cannot open the file TryOpen returns null with an error message
/// and the dialog falls back to manual offset editing.
/// </summary>
internal sealed class MediaFoundationVideoSource : IDisposable
{
    private const uint FirstVideoStream = unchecked((uint)-4);
    private const uint AllStreams = unchecked((uint)-2);
    private const uint ReaderfEndOfStream = 0x2;
    private const uint ReaderfStreamTick = 0x100;
    private const uint ReaderfError = 0x8;
    private const uint ReaderfCurrentMediaTypeChanged = 0x20;
    private const uint MediaSourceStream = unchecked((uint)-1);
    private const uint MF_VERSION = 0x00020070;
    private const int VT_I8 = 20;
    private const int VT_UI8 = 21;

    private static readonly Guid MfMtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MfMtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MfMediaTypeVideo = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MfVideoFormatRgb32 = new("00000016-0000-0010-8000-00AA00389B71");
    private static readonly Guid MfMtFrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MfMtDefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MfPdDuration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    private static readonly Guid MfSourceReaderEnableVideoProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");

    private byte[] rawScratch = [];
    private double lastDecodeRequestMs = double.NaN;
    private IMFSourceReader? reader;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Stride { get; private set; }
    public double DurationMs { get; private set; }
    public string? LastError { get; private set; }
    public bool IsOpen => reader != null;

    private MediaFoundationVideoSource() { }

    public static MediaFoundationVideoSource? TryOpen(string path, out string? error)
    {
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = "视频预览使用 Windows Media Foundation，仅 Windows 支持。";
            return null;
        }
        var source = new MediaFoundationVideoSource();
        try
        {
            var hr = MFStartup(MF_VERSION, 0);
            if (hr < 0)
            {
                error = $"Media Foundation 启动失败 (0x{hr:X8})。";
                return null;
            }
            IMFAttributes? attributes = null;
            IMFMediaType? mediaType = null;
            try
            {
                hr = MFCreateAttributes(out attributes, 1);
                if (hr >= 0 && attributes != null)
                    _ = attributes.SetUINT32(MfSourceReaderEnableVideoProcessing, 1);
                hr = MFCreateSourceReaderFromURL(path, attributes, out var created);
                if (hr < 0 || created == null)
                {
                    error = $"无法用 Media Foundation 打开视频 (0x{hr:X8})。";
                    MFShutdown();
                    return null;
                }
                source.reader = created;
                hr = created.SetStreamSelection(AllStreams, 0);
                if (hr < 0) { error = $"视频流选择失败 (0x{hr:X8})。"; source.Dispose(); return null; }
                hr = created.SetStreamSelection(FirstVideoStream, 1);
                if (hr < 0)
                {
                    error = $"视频中没有可用的视频轨 (0x{hr:X8})。";
                    source.Dispose();
                    return null;
                }
                hr = MFCreateMediaType(out mediaType);
                if (hr < 0 || mediaType == null) { error = $"MFCreateMediaType 失败 (0x{hr:X8})。"; source.Dispose(); return null; }
                _ = mediaType.SetGUID(MfMtMajorType, MfMediaTypeVideo);
                _ = mediaType.SetGUID(MfMtSubtype, MfVideoFormatRgb32);
                hr = created.SetCurrentMediaType(FirstVideoStream, IntPtr.Zero, mediaType);
                if (hr < 0)
                {
                    error = $"无法切换到 RGB32 输出 (0x{hr:X8})。";
                    source.Dispose();
                    return null;
                }
                hr = created.GetCurrentMediaType(FirstVideoStream, out var actual);
                if (hr < 0 || actual == null)
                {
                    error = $"读取视频格式失败 (0x{hr:X8})。";
                    source.Dispose();
                    return null;
                }
                try
                {
                    if (actual.GetUINT64(MfMtFrameSize, out var packed) >= 0)
                    {
                        source.Width = (int)(packed >> 32);
                        source.Height = (int)(packed & 0xFFFFFFFF);
                    }
                    if (actual.GetUINT32(MfMtDefaultStride, out var stride) >= 0)
                        source.Stride = unchecked((int)stride);
                    if (source.Width <= 0 || source.Height <= 0)
                    {
                        error = "视频分辨率无效。";
                        source.Dispose();
                        return null;
                    }
                    if (source.Stride == 0) source.Stride = source.Width * 4;
                }
                finally
                {
                    if (actual != null) Marshal.ReleaseComObject(actual);
                }
                source.DurationMs = source.ReadDurationMs();
                return source;
            }
            finally
            {
                if (mediaType != null) Marshal.ReleaseComObject(mediaType);
                if (attributes != null) Marshal.ReleaseComObject(attributes);
            }
        }
        catch (Exception exception) when (exception is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException)
        {
            error = "Media Foundation 初始化失败：" + exception.Message;
            source.Dispose();
            return null;
        }
    }

    private double ReadDurationMs()
    {
        if (reader == null) return 0;
        var pv = Marshal.AllocHGlobal(24);
        try
        {
            for (var i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
            var hr = reader.GetPresentationAttribute(MediaSourceStream, MfPdDuration, pv);
            if (hr < 0) return 0;
            var vt = (ushort)Marshal.ReadInt16(pv);
            if (vt is VT_I8 or VT_UI8)
            {
                var value = Marshal.ReadInt64(pv, 8);
                return Math.Max(0, value / 10000.0);
            }
            if (vt == 19) // VT_UI4
            {
                var value = (uint)Marshal.ReadInt32(pv);
                return value / 10.0;
            }
            if (vt == 3) // VT_I4
                return Math.Max(0, Marshal.ReadInt32(pv) / 10.0);
            return 0;
        }
        finally
        {
            Marshal.FreeHGlobal(pv);
        }
    }

    /// <summary>
    /// Decodes the frame whose timestamp is at or just before <paramref name="timeMs"/>
    /// into tightly packed BGRA pixels (alpha forced opaque). Used by the
    /// background worker in the alignment dialog so decoding never blocks the UI thread.
    /// </summary>
    public bool TryDecodeBgra(double timeMs, out byte[] bgra, out int width, out int height)
    {
        bgra = [];
        width = Width;
        height = Height;
        if (reader == null) return false;
        IMFSample? previous = null;
        try
        {
            // Sequential reads (no seek) while time moves forward by a small
            // amount: during playback the reader is already positioned right
            // after the previous frame, so decoding stays realtime instead of
            // paying a keyframe seek for every preview request.
            var needSeek = double.IsNaN(lastDecodeRequestMs) ||
                           timeMs < lastDecodeRequestMs - 0.5 ||
                           timeMs - lastDecodeRequestMs > 800;
            if (needSeek)
            {
                var pv = Marshal.AllocHGlobal(24);
                try
                {
                    for (var i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
                    Marshal.WriteInt16(pv, 0, VT_I8);
                    Marshal.WriteInt64(pv, 8, TimeSpan.FromMilliseconds(Math.Max(0, timeMs)).Ticks);
                    var seek = reader.SetCurrentPosition(Guid.Empty, pv);
                    if (seek < 0) { LastError = $"seek 0x{seek:X8}"; lastDecodeRequestMs = double.NaN; return false; }
                }
                finally
                {
                    Marshal.FreeHGlobal(pv);
                }
            }
            lastDecodeRequestMs = timeMs;

            IMFSample? chosen = null;
            var read = 0;
            while (read++ < 300)
            {
                var hr = reader.ReadSample(FirstVideoStream, 0, out _, out var flags, out var timestamp, out var sample);
                if (hr < 0)
                {
                    LastError = $"ReadSample 0x{hr:X8}";
                    break;
                }
                if ((flags & ReaderfError) != 0)
                {
                    LastError = "视频解码错误";
                    if (sample != null) Marshal.ReleaseComObject(sample);
                    break;
                }
                if ((flags & ReaderfEndOfStream) != 0)
                {
                    if (sample != null) Marshal.ReleaseComObject(sample);
                    break;
                }
                if (sample == null) continue;
                if ((flags & ReaderfStreamTick) != 0) continue;
                var tsMs = timestamp / 10000.0;
                if (tsMs > timeMs + 0.5)
                {
                    if (previous != null)
                    {
                        chosen = previous;
                        previous = null;
                        Marshal.ReleaseComObject(sample);
                    }
                    else
                    {
                        chosen = sample;
                    }
                    break;
                }
                if (previous != null) Marshal.ReleaseComObject(previous);
                previous = sample;
            }
            if (chosen == null)
            {
                chosen = previous;
                previous = null;
            }
            if (chosen == null)
            {
                if (LastError == null) LastError = "在目标时间没有解出视频帧";
                lastDecodeRequestMs = double.NaN;
                return false;
            }

            IntPtr unknown = IntPtr.Zero;
            IntPtr bufferPtr = IntPtr.Zero;
            try
            {
                // IMFMediaBuffer returned by IMFSample.ConvertToContiguousBuffer
                // does not answer QueryInterface for IID_IMFMediaBuffer through
                // the RCW marshaller in this runtime, so call the COM vtable
                // directly: IMFSample slot 41 = ConvertToContiguousBuffer,
                // IMFMediaBuffer slot 3 = Lock, slot 4 = Unlock.
                unknown = Marshal.GetIUnknownForObject(chosen);
                var sampleVtable = Marshal.ReadIntPtr(unknown);
                var convert = Marshal.GetDelegateForFunctionPointer<SampleBufferDelegate>(
                    Marshal.ReadIntPtr(sampleVtable, 41 * IntPtr.Size));
                var convertHr = convert(unknown, out bufferPtr);
                if (convertHr < 0 || bufferPtr == IntPtr.Zero)
                {
                    LastError = $"获取视频帧缓冲失败 0x{convertHr:X8}";
                    lastDecodeRequestMs = double.NaN;
                    return false;
                }
                var bufferVtable = Marshal.ReadIntPtr(bufferPtr);
                var lockBuffer = Marshal.GetDelegateForFunctionPointer<BufferLockDelegate>(
                    Marshal.ReadIntPtr(bufferVtable, 3 * IntPtr.Size));
                var unlockBuffer = Marshal.GetDelegateForFunctionPointer<BufferUnlockDelegate>(
                    Marshal.ReadIntPtr(bufferVtable, 4 * IntPtr.Size));
                var lockHr = lockBuffer(bufferPtr, out var data, out _, out var currentLength);
                if (lockHr < 0 || data == IntPtr.Zero)
                {
                    LastError = $"锁定视频帧缓冲失败 0x{lockHr:X8}";
                    lastDecodeRequestMs = double.NaN;
                    return false;
                }
                try
                {
                    var stride = Stride;
                    var absStride = Math.Abs(stride);
                    if (absStride <= 0) absStride = Width * 4;
                    var rowBytes = Math.Min(Width * 4, absStride);
                    var totalBytes = checked(absStride * Height);
                    if (rawScratch.Length < totalBytes) rawScratch = new byte[totalBytes];
                    if (stride >= 0)
                    {
                        // One bulk copy instead of one P/Invoke per scanline.
                        var copyLength = (int)Math.Min((long)totalBytes, currentLength);
                        if (copyLength > 0) Marshal.Copy(data, rawScratch, 0, copyLength);
                    }
                    else
                    {
                        for (var y = 0; y < Height; y++)
                        {
                            if ((long)y * absStride + rowBytes > currentLength) break;
                            Marshal.Copy(IntPtr.Add(data, checked(y * absStride)), rawScratch, y * absStride, rowBytes);
                        }
                    }
                    var pixels = new byte[checked(Width * Height * 4)];
                    for (var y = 0; y < Height; y++)
                    {
                        if ((long)y * absStride + rowBytes > currentLength) break;
                        Buffer.BlockCopy(rawScratch, y * absStride, pixels, y * Width * 4, rowBytes);
                    }
                    for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 0xFF;
                    bgra = pixels;
                    width = Width;
                    height = Height;
                    LastError = null;
                    return true;
                }
                finally
                {
                    _ = unlockBuffer(bufferPtr);
                }
            }
            finally
            {
                if (bufferPtr != IntPtr.Zero) Marshal.Release(bufferPtr);
                if (unknown != IntPtr.Zero) Marshal.Release(unknown);
                Marshal.ReleaseComObject(chosen);
            }
        }
        catch (Exception exception) when (exception is COMException or AccessViolationException or ArgumentException)
        {
            LastError = exception.Message;
            lastDecodeRequestMs = double.NaN;
            if (previous != null) { try { Marshal.ReleaseComObject(previous); } catch { } }
            return false;
        }
    }

    /// <summary>Convenience wrapper: decode and copy into an Avalonia bitmap (UI thread).</summary>
    public bool TryReadFrame(double timeMs, ref WriteableBitmap? bitmap)
    {
        if (!TryDecodeBgra(timeMs, out var pixels, out var width, out var height)) return false;
        if (bitmap == null || bitmap.PixelSize.Width != width || bitmap.PixelSize.Height != height)
            bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
        {
            var rowBytes = width * 4;
            for (var y = 0; y < height; y++)
                Marshal.Copy(pixels, y * rowBytes, IntPtr.Add(fb.Address, y * fb.RowBytes), rowBytes);
        }
        return true;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SampleBufferDelegate(IntPtr self, out IntPtr buffer);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BufferLockDelegate(IntPtr self, out IntPtr data, out uint maxLength, out uint currentLength);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int BufferUnlockDelegate(IntPtr self);

    public void Dispose()
    {
        if (reader != null)
        {
            try { Marshal.ReleaseComObject(reader); } catch { }
            reader = null;
            try { MFShutdown(); } catch { }
        }
    }

    // ------------------------------------------------------------------ interop
    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateAttributes(out IMFAttributes? attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType? mediaType);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(
        [MarshalAs(UnmanagedType.LPWStr)] string url,
        [MarshalAs(UnmanagedType.Interface)] IMFAttributes? attributes,
        [MarshalAs(UnmanagedType.Interface)] out IMFSourceReader? reader);

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFAttributes
    {
        [PreserveSig] int GetItem(in Guid key, IntPtr value);
        [PreserveSig] int GetItemType(in Guid key, out int type);
        [PreserveSig] int CompareItem(in Guid key, IntPtr value, out int result);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IMFAttributes? theirs, int matchType, out int result);
        [PreserveSig] int GetUINT32(in Guid key, out uint value);
        [PreserveSig] int GetUINT64(in Guid key, out ulong value);
        [PreserveSig] int GetDouble(in Guid key, out double value);
        [PreserveSig] int GetGUID(in Guid key, out Guid value);
        [PreserveSig] int GetStringLength(in Guid key, out uint length);
        [PreserveSig] int GetString(in Guid key, [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder value, uint bufferSize, out uint length);
        [PreserveSig] int GetAllocatedString(in Guid key, out IntPtr value, out uint length);
        [PreserveSig] int GetBlobSize(in Guid key, out uint size);
        [PreserveSig] int GetBlob(in Guid key, IntPtr buffer, uint bufferSize, out uint blobSize);
        [PreserveSig] int GetAllocatedBlob(in Guid key, out IntPtr buffer, out uint size);
        [PreserveSig] int GetUnknown(in Guid key, in Guid iid, out IntPtr value);
        [PreserveSig] int SetItem(in Guid key, IntPtr value);
        [PreserveSig] int DeleteItem(in Guid key);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(in Guid key, uint value);
        [PreserveSig] int SetUINT64(in Guid key, ulong value);
        [PreserveSig] int SetDouble(in Guid key, double value);
        [PreserveSig] int SetGUID(in Guid key, in Guid value);
        [PreserveSig] int SetString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int SetBlob(in Guid key, IntPtr buffer, uint size);
        [PreserveSig] int SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);
        [PreserveSig] int CopyAllItems([MarshalAs(UnmanagedType.Interface)] IMFAttributes? destination, int deleteExisting);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaType
    {

        [PreserveSig] int GetItem(in Guid key, IntPtr value);
        [PreserveSig] int GetItemType(in Guid key, out int type);
        [PreserveSig] int CompareItem(in Guid key, IntPtr value, out int result);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IMFAttributes? theirs, int matchType, out int result);
        [PreserveSig] int GetUINT32(in Guid key, out uint value);
        [PreserveSig] int GetUINT64(in Guid key, out ulong value);
        [PreserveSig] int GetDouble(in Guid key, out double value);
        [PreserveSig] int GetGUID(in Guid key, out Guid value);
        [PreserveSig] int GetStringLength(in Guid key, out uint length);
        [PreserveSig] int GetString(in Guid key, [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder value, uint bufferSize, out uint length);
        [PreserveSig] int GetAllocatedString(in Guid key, out IntPtr value, out uint length);
        [PreserveSig] int GetBlobSize(in Guid key, out uint size);
        [PreserveSig] int GetBlob(in Guid key, IntPtr buffer, uint bufferSize, out uint blobSize);
        [PreserveSig] int GetAllocatedBlob(in Guid key, out IntPtr buffer, out uint size);
        [PreserveSig] int GetUnknown(in Guid key, in Guid iid, out IntPtr value);
        [PreserveSig] int SetItem(in Guid key, IntPtr value);
        [PreserveSig] int DeleteItem(in Guid key);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(in Guid key, uint value);
        [PreserveSig] int SetUINT64(in Guid key, ulong value);
        [PreserveSig] int SetDouble(in Guid key, double value);
        [PreserveSig] int SetGUID(in Guid key, in Guid value);
        [PreserveSig] int SetString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int SetBlob(in Guid key, IntPtr buffer, uint size);
        [PreserveSig] int SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);
        [PreserveSig] int CopyAllItems([MarshalAs(UnmanagedType.Interface)] IMFAttributes? destination, int deleteExisting);
        [PreserveSig] int GetMajorType(out Guid majorType);
        [PreserveSig] int IsCompressedFormat(out int compressed);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IMFMediaType? other, uint flags, out int result);
        [PreserveSig] int GetRepresentation(in Guid representation, out IntPtr value);
        [PreserveSig] int FreeRepresentation(in Guid representation, IntPtr value);
    }

    [ComImport, Guid("045fa593-8799-44de-b8a7-0a823d3f9f1c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out uint maxLength, out uint currentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint length);
        [PreserveSig] int SetCurrentLength(uint length);
        [PreserveSig] int GetMaxLength(out uint length);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSample
    {

        [PreserveSig] int GetItem(in Guid key, IntPtr value);
        [PreserveSig] int GetItemType(in Guid key, out int type);
        [PreserveSig] int CompareItem(in Guid key, IntPtr value, out int result);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IMFAttributes? theirs, int matchType, out int result);
        [PreserveSig] int GetUINT32(in Guid key, out uint value);
        [PreserveSig] int GetUINT64(in Guid key, out ulong value);
        [PreserveSig] int GetDouble(in Guid key, out double value);
        [PreserveSig] int GetGUID(in Guid key, out Guid value);
        [PreserveSig] int GetStringLength(in Guid key, out uint length);
        [PreserveSig] int GetString(in Guid key, [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder value, uint bufferSize, out uint length);
        [PreserveSig] int GetAllocatedString(in Guid key, out IntPtr value, out uint length);
        [PreserveSig] int GetBlobSize(in Guid key, out uint size);
        [PreserveSig] int GetBlob(in Guid key, IntPtr buffer, uint bufferSize, out uint blobSize);
        [PreserveSig] int GetAllocatedBlob(in Guid key, out IntPtr buffer, out uint size);
        [PreserveSig] int GetUnknown(in Guid key, in Guid iid, out IntPtr value);
        [PreserveSig] int SetItem(in Guid key, IntPtr value);
        [PreserveSig] int DeleteItem(in Guid key);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(in Guid key, uint value);
        [PreserveSig] int SetUINT64(in Guid key, ulong value);
        [PreserveSig] int SetDouble(in Guid key, double value);
        [PreserveSig] int SetGUID(in Guid key, in Guid value);
        [PreserveSig] int SetString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int SetBlob(in Guid key, IntPtr buffer, uint size);
        [PreserveSig] int SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemByIndex(uint index, out Guid key, IntPtr value);
        [PreserveSig] int CopyAllItems([MarshalAs(UnmanagedType.Interface)] IMFAttributes? destination, int deleteExisting);
        [PreserveSig] int GetSampleFlags(out uint flags);
        [PreserveSig] int SetSampleFlags(uint flags);
        [PreserveSig] int GetSampleTime(out long time);
        [PreserveSig] int SetSampleTime(long time);
        [PreserveSig] int GetSampleDuration(out long duration);
        [PreserveSig] int SetSampleDuration(long duration);
        [PreserveSig] int GetBufferCount(out uint count);
        [PreserveSig] int GetBufferByIndex(uint index, [MarshalAs(UnmanagedType.Interface)] out IMFMediaBuffer? buffer);
        [PreserveSig] int ConvertToContiguousBuffer([MarshalAs(UnmanagedType.Interface)] out IMFMediaBuffer? buffer);
        [PreserveSig] int AddBuffer([MarshalAs(UnmanagedType.Interface)] IMFMediaBuffer? buffer);
        [PreserveSig] int RemoveBufferByIndex(uint index);
        [PreserveSig] int RemoveAllBuffers();
        [PreserveSig] int GetTotalLength(out uint length);
        [PreserveSig] int CopyToBuffer([MarshalAs(UnmanagedType.Interface)] IMFMediaBuffer? buffer);

    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint streamIndex, out int selected);
        [PreserveSig] int SetStreamSelection(uint streamIndex, int selected);
        [PreserveSig] int GetNativeMediaType(uint streamIndex, uint mediaTypeIndex, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType? mediaType);
        [PreserveSig] int GetCurrentMediaType(uint streamIndex, [MarshalAs(UnmanagedType.Interface)] out IMFMediaType? mediaType);
        [PreserveSig] int SetCurrentMediaType(uint streamIndex, IntPtr reserved, [MarshalAs(UnmanagedType.Interface)] IMFMediaType? mediaType);
        [PreserveSig] int SetCurrentPosition(in Guid timeFormat, IntPtr position);
        [PreserveSig] int ReadSample(uint streamIndex, uint controlFlags, out uint actualStreamIndex, out uint streamFlags, out long timestamp, [MarshalAs(UnmanagedType.Interface)] out IMFSample? sample);
        [PreserveSig] int Flush(uint streamIndex);
        [PreserveSig] int GetServiceForStream(uint streamIndex, in Guid service, in Guid iid, out IntPtr value);
        [PreserveSig] int GetPresentationAttribute(uint streamIndex, in Guid attribute, IntPtr value);
    }
}

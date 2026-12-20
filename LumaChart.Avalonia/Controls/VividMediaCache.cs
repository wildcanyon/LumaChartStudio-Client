using Avalonia.Media.Imaging;
using SkiaSharp;
using AvaloniaColor = Avalonia.Media.Color;

namespace LumaChart.Avalonia.Controls;

public sealed class VividMediaFrame
{
    public VividMediaFrame(Bitmap bitmap, int durationMs, byte[] sourceBytes)
    {
        Bitmap = bitmap;
        DurationMs = Math.Max(20, durationMs);
        SourceBytes = sourceBytes;
    }
    public Bitmap Bitmap { get; }
    public int DurationMs { get; }
    public byte[] SourceBytes { get; }
}

public sealed class VividMediaEntry : IDisposable
{
    private readonly long startedAt = Environment.TickCount64;
    private readonly Dictionary<(int Frame, uint Color, int Strength), Bitmap> tinted = [];
    public VividMediaEntry(IReadOnlyList<VividMediaFrame> frames, string name)
    {
        Frames = frames;
        Name = name;
    }
    public IReadOnlyList<VividMediaFrame> Frames { get; }
    public string Name { get; }
    public bool IsAnimated => Frames.Count > 1;

    public Bitmap CurrentFrame()
    {
        if (Frames.Count <= 1) return Frames[0].Bitmap;
        var total = 0;
        foreach (var frame in Frames) total += frame.DurationMs;
        if (total <= 0) return Frames[0].Bitmap;
        var position = (int)((Environment.TickCount64 - startedAt) % total);
        foreach (var frame in Frames)
        {
            if (position < frame.DurationMs) return frame.Bitmap;
            position -= frame.DurationMs;
        }
        return Frames[^1].Bitmap;
    }

    private int CurrentFrameIndex()
    {
        if (Frames.Count <= 1) return 0;
        var total = 0;
        foreach (var frame in Frames) total += frame.DurationMs;
        if (total <= 0) return 0;
        var position = (int)((Environment.TickCount64 - startedAt) % total);
        for (var i = 0; i < Frames.Count; i++)
        {
            if (position < Frames[i].DurationMs) return i;
            position -= Frames[i].DurationMs;
        }
        return Frames.Count - 1;
    }

    public Bitmap GetTintedFrame(AvaloniaColor tint, int strengthPercent)
    {
        var index = CurrentFrameIndex();
        var strength = Math.Clamp(strengthPercent, 0, 100);
        if (strength <= 0) return Frames[index].Bitmap;
        var colorKey = (uint)((tint.R << 16) | (tint.G << 8) | tint.B);
        var key = (index, colorKey, strength);
        if (tinted.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var source = SKBitmap.Decode(Frames[index].SourceBytes);
            if (source == null) return Frames[index].Bitmap;
            using var output = new SKBitmap(new SKImageInfo(
                source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            var ratio = strength / 100.0;
            for (var y = 0; y < source.Height; y++)
            {
                for (var x = 0; x < source.Width; x++)
                {
                    var pixel = source.GetPixel(x, y);
                    var alpha = pixel.Alpha;
                    var r = (byte)Math.Clamp((int)Math.Round(pixel.Red * (1 - ratio) + tint.R * ratio), 0, 255);
                    var g = (byte)Math.Clamp((int)Math.Round(pixel.Green * (1 - ratio) + tint.G * ratio), 0, 255);
                    var b = (byte)Math.Clamp((int)Math.Round(pixel.Blue * (1 - ratio) + tint.B * ratio), 0, 255);
                    output.SetPixel(x, y, new SKColor(r, g, b, alpha));
                }
            }
            using var image = SKImage.FromBitmap(output);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            if (png == null) return Frames[index].Bitmap;
            using var stream = new MemoryStream(png.ToArray(), writable: false);
            var bitmap = new Bitmap(stream);
            tinted[key] = bitmap;
            return bitmap;
        }
        catch
        {
            return Frames[index].Bitmap;
        }
    }

    public void Dispose()
    {
        foreach (var frame in Frames) frame.Bitmap.Dispose();
        foreach (var bitmap in tinted.Values) bitmap.Dispose();
        tinted.Clear();
    }
}

/// <summary>Decodes embedded image/gif data once per content hash and caches frames.</summary>
public static class VividMediaCache
{
    private static readonly Dictionary<string, VividMediaEntry?> Cache = new(StringComparer.Ordinal);
    private static readonly List<string> Order = [];

    public static VividMediaEntry? Get(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch { return null; }
        if (bytes.Length == 0) return null;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }
        var entry = Decode(bytes);
        lock (Cache)
        {
            if (Cache.ContainsKey(key)) return Cache[key];
            Cache[key] = entry;
            Order.Add(key);
            while (Order.Count > 64)
            {
                var old = Order[0];
                Order.RemoveAt(0);
                if (Cache.Remove(old, out var oldEntry)) oldEntry?.Dispose();
            }
        }
        return entry;
    }

    public static bool IsAnimated(string? base64)
    {
        var entry = Get(base64);
        return entry?.IsAnimated == true;
    }

    private static VividMediaEntry? Decode(byte[] bytes)
    {
        try
        {
            var isGif = bytes.Length > 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' &&
                        bytes[2] == (byte)'F' && bytes[3] == (byte)'8';
            if (isGif)
            {
                try
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    using var codec = SKCodec.Create(stream);
                    if (codec != null && codec.FrameCount > 1)
                    {
                        var frames = new List<VividMediaFrame>();
                        var info = codec.Info;
                        var frameInfos = codec.FrameInfo;
                        for (var i = 0; i < codec.FrameCount; i++)
                        {
                            using var bitmap = new SKBitmap(new SKImageInfo(
                                info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                            var prior = i > 0 ? i - 1 : -1;
                            var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels(),
                                new SKCodecOptions(i, prior));
                            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                            {
                                if (frames.Count == 0) throw new InvalidOperationException("GIF 帧解码失败");
                                break;
                            }
                            using var image = SKImage.FromBitmap(bitmap);
                            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                            if (png == null) throw new InvalidOperationException("GIF 帧编码失败");
                            var pngBytes = png.ToArray();
                            using var pngStream = new MemoryStream(pngBytes, writable: false);
                            var frameBitmap = new Bitmap(pngStream);
                            var duration = i < frameInfos.Length ? frameInfos[i].Duration : 100;
                            frames.Add(new VividMediaFrame(frameBitmap, duration, pngBytes));
                        }
                        if (frames.Count > 1) return new VividMediaEntry(frames, "GIF");
                        foreach (var frame in frames) frame.Bitmap.Dispose();
                    }
                }
                catch
                {
                    // Fall through to the platform bitmap decoder (first frame).
                }
            }
            using var memory = new MemoryStream(bytes, writable: false);
            var bitmapImage = new Bitmap(memory);
            return new VividMediaEntry([new VividMediaFrame(bitmapImage, 100, bytes)], "");
        }
        catch
        {
            return null;
        }
    }
}

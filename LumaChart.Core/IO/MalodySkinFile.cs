using System.Globalization;
using System.Text;

namespace LumaChart.Core.IO;

/// <summary>
/// Builds a MalodyV SkinFile protobuf (.asm) containing the storyboard layers
/// as custom image modules (usage=99, type=5000). MalodyV's play scene loads a
/// per-chart skin through <c>meta.mode_ext.skin</c> (ScenePlay.PrepareSkin →
/// Skin.CreateFromASMFile) and renders its custom modules over the playfield;
/// unlike meta.bga / legacy .uis this path is consumed by MalodyV playback.
/// Field numbers follow MalodyV's SkinFile / SkinFile.Types.* protobuf schema.
/// </summary>
public static class MalodySkinFile
{
    private const int UsageCustom = 99;
    private const int TypeCustomImage = 5000;
    private const int TypeCustomVideo = 5005;
    private const int AnimateMoveX = 1;
    private const int AnimateMoveY = 2;
    private const int AnimateAlpha = 10;
    private const int SkinLayerBackground = 1;
    private const int EaseLinear = 1;

    /// <summary>
    /// Builds SkinFile bytes for the supplied storyboard layers and, when
    /// <paramref name="videoFile"/> is set, a CustomVideo module (type=5005) so
    /// MalodyV's SkinRuntimeVideo plays the chart's background video. The video
    /// module uses the Module.Image field as its resource descriptor
    /// (file, width/height %, repeat=1 looping, fps=100 → playbackSpeed 1.0;
    /// SkinRuntimeVideo.Setup reads image.file, image.repeat==1 and image.fps/100).
    /// </summary>
    public static byte[] Build(IEnumerable<UisLayerSpec> layers, string? creator = null, string? title = null, string? videoFile = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var modules = new List<byte[]>();
        var nid = 100000;
        foreach (var layer in layers)
            modules.Add(BuildModule(layer, ref nid));
        var video = (videoFile ?? string.Empty).Trim();
        if (video.Length > 0)
            modules.Add(BuildVideoModule(video));

        var top = new MemoryStream();
        WriteMessage(top, 1, BuildMeta(title, creator));
        foreach (var module in modules) WriteMessage(top, 3, module);
        return top.ToArray();
    }

    private static byte[] BuildVideoModule(string videoFile)
    {
        using var ms = new MemoryStream();
        WriteInt(ms, 1, UsageCustom);
        WriteInt(ms, 2, TypeCustomVideo);
        using (var meta = new MemoryStream())
        {
            WriteString(meta, 1, "LumaChart");
            WriteString(meta, 3, "bgvideo");
            WriteMessage(ms, 3, meta.ToArray());
        }
        using (var param = new MemoryStream())
        {
            WriteInt(param, 2, 4);            // Middle
            WriteFloat(param, 4, 50f);        // x 50%
            WriteFloat(param, 5, 50f);        // y 50%
            WriteInt(param, 6, 100);          // alpha 100
            WriteInt(param, 7, SkinLayerBackground);
            WriteInt(param, 8, 8000);         // below storyboard image layers (order 10000 + zindex)
            WriteMessage(ms, 6, param.ToArray());
        }
        using (var image = new MemoryStream())
        {
            WriteString(image, 1, videoFile);
            WriteInt(image, 4, 100);          // fps: playbackSpeed = fps / 100
            WriteInt(image, 5, 1);            // repeat == 1 → set_isLooping(true)
            WriteFloat(image, 6, 100f);       // width 100%
            WriteFloat(image, 7, 100f);       // height 100%
            WriteMessage(ms, 7, image.ToArray());
        }
        return ms.ToArray();
    }

    private static byte[] BuildMeta(string? title, string? creator)
    {
        using var ms = new MemoryStream();
        WriteString(ms, 1, string.IsNullOrWhiteSpace(title) ? "LumaChart Storyboard" : title.Trim());
        WriteString(ms, 3, string.IsNullOrWhiteSpace(creator) ? "wildcanyon" : creator.Trim());
        return ms.ToArray();
    }

    private static byte[] BuildModule(UisLayerSpec layer, ref int nid)
    {
        using var ms = new MemoryStream();
        WriteInt(ms, 1, UsageCustom);
        WriteInt(ms, 2, TypeCustomImage);

        // meta { creator, desc = layer name }
        using (var meta = new MemoryStream())
        {
            WriteString(meta, 1, "LumaChart");
            WriteString(meta, 3, layer.Name);
            WriteMessage(ms, 3, meta.ToArray());
        }

        var opacity = (int)Math.Clamp(Math.Round(layer.OpacityPercent), 0, 100);
        var start = Math.Max(0, layer.StartMs);
        var end = Math.Max(start + 1, layer.EndMs);
        var fadeIn = Math.Clamp(layer.FadeInMs, 0, end - start);
        var fadeOut = Math.Clamp(layer.FadeOutMs, 0, end - start);
        var baseAlpha = (start > 0.5 || fadeIn > 0.5) ? 0 : opacity;
        var (px, py) = ParsePosition(layer.Position);

        // param
        using (var param = new MemoryStream())
        {
            WriteInt(param, 2, MapAnchor(layer.Anchor)); // ModuleParamAnchor
            WriteFloat(param, 4, (float)px);
            WriteFloat(param, 5, (float)py);
            WriteInt(param, 6, baseAlpha);
            WriteInt(param, 7, SkinLayerBackground);
            WriteInt(param, 8, 10000 + Math.Clamp(layer.ZIndex, -9999, 99999));
            WriteMessage(ms, 6, param.ToArray());
        }

        // image { file, width%, height% }
        using (var image = new MemoryStream())
        {
            WriteString(image, 1, layer.TextureFile.Trim());
            var (width, height) = ParseSize(layer.Size);
            if (width > 0.001) WriteFloat(image, 6, (float)width);
            if (height > 0.001) WriteFloat(image, 7, (float)height);
            WriteMessage(ms, 7, image.ToArray());
        }

        // animations (field 20 repeated ModuleAnimation)
        if (fadeIn > 0.5)
            WriteAnimation(ms, AnimateAlpha, start, start + fadeIn, 0, opacity, ref nid);
        else if (baseAlpha == 0)
            WriteAnimation(ms, AnimateAlpha, start, start + 1, opacity, opacity, ref nid);

        if (fadeOut > 0.5)
            WriteAnimation(ms, AnimateAlpha, Math.Max(start, end - fadeOut), end, opacity, 0, ref nid);
        else if (opacity > 0)
            WriteAnimation(ms, AnimateAlpha, end, end + 1, opacity, 0, ref nid);

        var distance = Math.Max(0, layer.MotionDistancePx);
        if (distance > 0.5)
        {
            var motionEnd = start + Math.Max(1, fadeIn > 0.5 ? fadeIn : Math.Min(end - start, 1000));
            switch ((layer.MotionKind ?? string.Empty).Trim())
            {
                case "上浮" or "up":
                    WriteMoveAnimation(ms, AnimateMoveY, start, motionEnd, py + distance / 720.0 * 100.0, py, ref nid);
                    break;
                case "下滑" or "down":
                    WriteMoveAnimation(ms, AnimateMoveY, start, motionEnd, py - distance / 720.0 * 100.0, py, ref nid);
                    break;
                case "从右滑入" or "right":
                    WriteMoveAnimation(ms, AnimateMoveX, start, motionEnd, px + distance / 1280.0 * 100.0, px, ref nid);
                    break;
                case "从左滑入" or "left":
                    WriteMoveAnimation(ms, AnimateMoveX, start, motionEnd, px - distance / 1280.0 * 100.0, px, ref nid);
                    break;
            }
        }
        return ms.ToArray();
    }

    private static void WriteMoveAnimation(Stream stream, int type, double start, double end, double from, double to, ref int nid)
    {
        using var anim = new MemoryStream();
        WriteInt(anim, 1, type);
        WriteFloat(anim, 2, (float)start);
        WriteFloat(anim, 3, (float)end);
        WriteFloat(anim, 4, (float)from);
        WriteFloat(anim, 5, (float)to);
        WriteInt(anim, 11, EaseLinear);
        WriteInt(anim, 12, nid++);
        WriteMessage(stream, 20, anim.ToArray());
    }

    private static void WriteAnimation(Stream stream, int type, double start, double end, double from, double to, ref int nid)
    {
        using var anim = new MemoryStream();
        WriteInt(anim, 1, type);
        WriteFloat(anim, 2, (float)start);
        WriteFloat(anim, 3, (float)end);
        WriteFloat(anim, 4, (float)from);
        WriteFloat(anim, 5, (float)to);
        WriteInt(anim, 11, EaseLinear);
        WriteInt(anim, 12, nid++);
        WriteMessage(stream, 20, anim.ToArray());
    }

    /// <summary>Old .uis anchor 1..9 (numpad: 7 = top-left) → SkinFile ModuleParamAnchor (0 = LeftTop .. 4 = Middle .. 8 = RightBottom).</summary>
    public static int MapAnchor(int uiAnchor) => Math.Clamp(uiAnchor, 1, 9) switch
    {
        1 => 6, 2 => 7, 3 => 8,
        4 => 3, 5 => 4, 6 => 5,
        7 => 0, 8 => 1, 9 => 2,
        _ => 4
    };

    internal static (double X, double Y) ParsePosition(string? text)
    {
        var parts = (text ?? string.Empty).Split(',');
        return (ParsePercentOrNumber(parts.Length > 0 ? parts[0] : null, 50), ParsePercentOrNumber(parts.Length > 1 ? parts[1] : null, 50));
    }

    internal static (double Width, double Height) ParseSize(string? text)
    {
        var parts = (text ?? string.Empty).Split(',');
        var width = ParsePercentOrNumber(parts.Length > 0 ? parts[0] : null, 100);
        var height = parts.Length > 1 ? ParsePercentOrNumber(parts[1], 100) : 100;
        if (width <= 0.001) width = 100;
        if (height <= 0.001) height = 100;
        return (width, height);
    }

    private static double ParsePercentOrNumber(string? text, double fallback)
    {
        var clean = (text ?? string.Empty).Trim().TrimEnd('%').Trim();
        var plus = clean.IndexOf('+');
        if (plus > 0) clean = clean[..plus].Trim();
        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value : fallback;
    }

    // ------------------------------------------------------------------ protobuf wire writer
    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static void WriteTag(Stream stream, int field, int wireType) =>
        WriteVarint(stream, ((ulong)(uint)field << 3) | (uint)wireType);

    private static void WriteInt(Stream stream, int field, long value)
    {
        WriteTag(stream, field, 0);
        WriteVarint(stream, unchecked((ulong)value));
    }

    private static void WriteFloat(Stream stream, int field, float value)
    {
        WriteTag(stream, field, 5);
        Span<byte> buffer = stackalloc byte[4];
        BitConverter.TryWriteBytes(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteString(Stream stream, int field, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteTag(stream, field, 2);
        WriteVarint(stream, (ulong)bytes.Length);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteMessage(Stream stream, int field, byte[] message)
    {
        WriteTag(stream, field, 2);
        WriteVarint(stream, (ulong)message.Length);
        stream.Write(message, 0, message.Length);
    }
}

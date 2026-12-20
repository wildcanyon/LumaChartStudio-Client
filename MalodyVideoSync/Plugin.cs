using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Malody.Chart;
using Malody.Play;
using Malody.Scene.Play.Note;
using Malody.Scene.Play.Skin.Module;
using UnityEngine;
using UnityEngine.Video;

namespace LumaVideoSync;

[BepInPlugin("cc.lumachart.videosync", "LumaChart Video Sync", "0.1.25")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger;

    public override void Load()
    {
        Logger = Log;
        try
        {
            var pluginRoot = BepInEx.Paths.PluginPath;
            if (!string.IsNullOrEmpty(pluginRoot))
            {
                var directory = System.IO.Path.Combine(pluginRoot, "LumaVideoSync");
                System.IO.Directory.CreateDirectory(directory);
                DebugLogPath = System.IO.Path.Combine(directory, "sync-debug.log");
            }
        }
        catch { }
        AddComponent<VideoSyncBehaviour>();
        AddComponent<BumperLayerBehaviour>();
        Log.LogInfo("LumaChart Video Sync loaded: Luma aligned skin video now follows Malody chart audio time; 4KSP bumper layer fix active.");
    }

    internal static string? DebugLogPath;
    internal static void LogDebug(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(DebugLogPath)) return;
            System.IO.File.AppendAllText(DebugLogPath, System.DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + "\n");
        }
        catch { }
    }
}

/// <summary>
/// MalodyV's 4KSP renderer keeps long-note layers above 2-lane bumper heads.
/// Luma's editor draws bumpers on top of holds, so exported charts with
/// overlapping holds/bumpers lose the bumper under the hold head/body.
/// This late-order pass measures lane-sized hold bodies and raises wide
/// bumper sprites above every hold in the same sorting layer. It works for
/// both play and editor scenes because it operates on SpriteRenderer bounds,
/// not on gameplay note classes.
/// </summary>
public sealed class BumperLayerBehaviour : MonoBehaviour
{
    private float nextScan;
    private float nextLog;
    private SpriteRenderer[] renderers = System.Array.Empty<SpriteRenderer>();
    private readonly Dictionary<int, (SpriteRenderer Renderer, int Order, int Layer)> raisedRenderers = new();

    public void LateUpdate()
    {
        var now = Time.unscaledTime;
        if (now >= nextScan)
        {
            nextScan = now + 0.2f;
            renderers = UnityEngine.Object.FindObjectsOfType<SpriteRenderer>();
        }
        if (renderers.Length == 0) return;

        // Lane scale is taken from vertical long-note bodies in each sorting layer.
        var bodyWidths = new Dictionary<int, List<float>>();
        var holdMaxOrder = new Dictionary<int, int>();
        foreach (var r in renderers)
        {
            if (r == null || r.sprite == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Bounds b;
            try { b = r.bounds; } catch { continue; }
            if (b.size.x <= 0.0001f || b.size.y <= 0.0001f) continue;
            if (b.size.y <= b.size.x * 1.6f) continue;
            var layer = r.sortingLayerID;
            if (!bodyWidths.TryGetValue(layer, out var widths))
            {
                widths = new List<float>();
                bodyWidths[layer] = widths;
            }
            widths.Add(b.size.x);
            if (!holdMaxOrder.TryGetValue(layer, out var order) || r.sortingOrder > order)
                holdMaxOrder[layer] = r.sortingOrder;
        }

        var raised = 0;
        var wide = 0;
        var currentBumpers = new HashSet<int>();
        var allWidths = new List<float>();
        var targetLayer = 0;
        var targetMax = int.MinValue;
        var targetCount = 0;
        foreach (var pair in bodyWidths)
        {
            allWidths.AddRange(pair.Value);
            if (pair.Value.Count > targetCount)
            {
                targetCount = pair.Value.Count;
                targetLayer = pair.Key;
                targetMax = holdMaxOrder[pair.Key];
            }
        }
        if (allWidths.Count == 0) return;
        allWidths.Sort();
        var lane = allWidths[allWidths.Count / 2];
        if (lane <= 0.0001f) return;
        // Exact 4KSP kind path: PlayNoteKey.szw is the parsed NoteVivid, whose
        // Kind is NoteSp(1), Hold(2), Mine(6), MineNoteSp(7), SpecialNoteSp(8).
        // This catches every bumper regardless of sprite size and raises all
        // its renderers above hold heads (native order 208 in Gazer).
        var exactBumpers = 0;
        try
        {
            foreach (var k in UnityEngine.Object.FindObjectsOfType<PlayNoteKey>())
            {
                if (k == null || k.gameObject == null || !k.gameObject.activeInHierarchy) continue;
                var nv = k.szw as Malody.Chart.iqy.NoteVivid;
                if (nv == null) continue;
                var kind = nv._bzsl_k__BackingField;
                if (!(kind == Malody.Chart.iqy.VividNoteKind.NoteSp || kind == Malody.Chart.iqy.VividNoteKind.MineNoteSp ||
                      kind == Malody.Chart.iqy.VividNoteKind.SpecialNoteSp)) continue;
                exactBumpers++;
                foreach (var r in new[] { k.head, k.body, k.tail })
                {
                    if (r == null || !r.enabled || r.sprite == null) continue;
                    var id = r.GetInstanceID();
                    if (!raisedRenderers.ContainsKey(id))
                        raisedRenderers[id] = (r, r.sortingOrder, r.sortingLayerID);
                    currentBumpers.Add(id);
                    r.sortingLayerID = targetLayer;
                    r.sortingOrder = 30000 + (r.sortingOrder & 3);
                }
                raised++;
            }
        }
        catch { }

        foreach (var r in renderers)
        {
            if (r == null || r.sprite == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Bounds b;
            try { b = r.bounds; } catch { continue; }
            if (b.size.x <= 0.0001f || b.size.y <= 0.0001f) continue;
            // Bumpers are short, two-lane-wide note heads. Holds and singles are
            // one lane wide; tall hold bodies are excluded by the height test.
            var isWide = b.size.x > lane * 1.35f;
            var isShort = b.size.y < lane * 1.35f;
            if (!isWide || !isShort) continue;
            wide++;
            var id = r.GetInstanceID();
            if (!raisedRenderers.ContainsKey(id))
                raisedRenderers[id] = (r, r.sortingOrder, r.sortingLayerID);
            currentBumpers.Add(id);
            var target = 30000 + (r.sortingOrder & 3);
            r.sortingLayerID = targetLayer;
            r.sortingOrder = target;
            raised++;
        }

        // Note objects are pooled. A renderer raised while it was a bumper can
        // be reused later for a hold head; if we leave it at 30000 the hold can
        // again cover a bumper (same sortingOrder). Restore every previously
        // raised renderer that is not a bumper in this frame.
        var restoreIds = new List<int>();
        foreach (var pair in raisedRenderers)
        {
            if (currentBumpers.Contains(pair.Key)) continue;
            var entry = pair.Value;
            if (entry.Renderer == null) { restoreIds.Add(pair.Key); continue; }
            entry.Renderer.sortingOrder = entry.Order;
            entry.Renderer.sortingLayerID = entry.Layer;
            restoreIds.Add(pair.Key);
        }
        foreach (var id in restoreIds) raisedRenderers.Remove(id);

        if (now >= nextLog && (wide > 0 || bodyWidths.Count > 0))
        {
            nextLog = now + 2f;
            var sample = "";
            try
            {
                var keys = UnityEngine.Object.FindObjectsOfType<PlayNoteKey>();
                sample = $" pk={keys.Length}";
                foreach (var k in keys)
                {
                    var h = k != null ? k.head : null;
                    if (h == null) continue;
                    sample += $" h[{h.sprite?.name}:{h.bounds.size.x:0.##}x{h.bounds.size.y:0.##}/{h.sortingOrder}]";
                    if (sample.Length > 160) break;
                }
            }
            catch { }
            Plugin.LogDebug($"bumper-layer renders={renderers.Length} layers={bodyWidths.Count} lane={lane:0.###} wide={wide} exact={exactBumpers} raised={raised} targetLayer={targetLayer} targetMax={targetMax}{sample}");
        }
    }
}

/// <summary>
/// MalodyV's SkinRuntimeVideo starts its Unity VideoPlayer during skin setup and
/// then only Play/Pause()s it (it never seeks to the chart clock). That makes it
/// a separate clock from Luma's ffmpeg alignment preview, so a positive/negative
/// alignment offset baked into the video still drifts on scene load, pause,
/// resume, seek and retry. This component is the single timing authority for
/// Luma-exported aligned videos: every frame while the chart audio is loaded it
/// drives the VideoPlayer clock from the real audio clock.
/// </summary>
public sealed class VideoSyncBehaviour : MonoBehaviour
{
    private const double SeekToleranceSeconds = 0.04;
    private const double SeekCooldownSeconds = 0.3;
    private const double RefreshIntervalSeconds = 0.25;
    private ChartPlayer chart;
    private SkinRuntimeVideo[] videos = System.Array.Empty<SkinRuntimeVideo>();
    private bool[] videoManaged = System.Array.Empty<bool>();
    private float nextRefresh;
    private float nextSeekAllowed;
    private float nextDiagnosticAt;
    private bool logged;

    public void Update()
    {
        var now = Time.unscaledTime;
        if (now >= nextRefresh || chart == null)
            Refresh(now);
        if (chart == null) return;

        var audio = chart.szb;
        var ready = audio != null && audio.vnh;
        // ChartPlayer.IsPlaying (field szd) is the gameplay clock state. The
        // audio adapter's own IsPlaying can report false on the FMOD output
        // backend even while the chart is running, so use both as OR.
        var playing = ready && (chart.szd || audio.bend);
        var seconds = 0.0;
        var lengthSeconds = 0.0;
        double rawTime = 0.0, rawLength = 0.0;
        if (ready)
        {
            rawTime = audio.beka;
            rawLength = audio.bene;
            if (double.IsFinite(rawTime) && double.IsFinite(rawLength))
            {
                // bso.Time is milliseconds on the FMOD backend. Only treat it as
                // seconds when the length is confidently in the 1..1000 second
                // range; a missing/zero Length must NOT switch to seconds (that
                // made target jump past the video end and froze the picture).
                var milliseconds = !(rawLength > 0.5 && rawLength < 1000.0);
                seconds = milliseconds ? rawTime / 1000.0 : rawTime;
                lengthSeconds = rawLength > 0.5 ? (milliseconds ? rawLength / 1000.0 : rawLength) : 0.0;
            }
        }

        for (var i = 0; i < videos.Length; i++)
        {
            if (!videoManaged[i]) continue;
            var video = videos[i];
            if (video == null) continue;
            var vp = video.player;
            if (vp == null) continue;
            if (!logged && now >= nextDiagnosticAt)
            {
                nextDiagnosticAt = now + 2f;
                var vp0 = video.player;
                Plugin.LogDebug($"state ready={ready} chartPlaying={chart.szd} audioPlaying={(ready && audio != null && audio.bend)} time={(ready ? audio!.beka : 0):0.##} len={(ready ? audio!.bene : 0):0.##} vp={(vp0 != null ? vp0.isPrepared + "/" + vp0.isPlaying + "/" + vp0.time + "/" + vp0.length : "null")} url={(vp0 != null ? vp0.url : "")}");
            }
            if (!ready || !playing)
            {
                // Leave the skin's own Play/Pause behaviour alone until the real
                // chart audio is loaded and playing. Pausing here during loading
                // could leave the video stuck paused forever (no background at
                // all) if the audio backend reports a different loaded state.
                // Once audio is playing, the seek below rewinds any pre-roll.
                continue;
            }
            if (!vp.isPrepared) continue;
            // Sanity fallback: if we somehow got seconds larger than the video
            // while rawTime/1000 fits, reinterpret as milliseconds.
            if (vp.length > 1.0 && seconds > vp.length + 2.0 && seconds / 1000.0 <= vp.length + 2.0)
                seconds /= 1000.0;

            var target = System.Math.Max(0.0, seconds);
            if (lengthSeconds > 0.01)
            {
                if (target >= lengthSeconds)
                    target = vp.isLooping ? target % lengthSeconds : System.Math.Max(0.0, lengthSeconds - 0.001);
                target = System.Math.Min(target, lengthSeconds - 0.001);
            }
            if (!vp.isPlaying) vp.Play();
            if (now >= nextSeekAllowed && System.Math.Abs(vp.time - target) > SeekToleranceSeconds)
            {
                nextSeekAllowed = now + (float)SeekCooldownSeconds;
                vp.time = target;
                if (!logged)
                {
                    logged = true;
                    var msg = $"Luma video synced to chart audio: url={vp.url} raw={rawTime:0.###} audio={seconds:0.###}s rawLength={rawLength:0.###} videoLength={lengthSeconds:0.###}s playerLength={vp.length:0.###}s playerTime={vp.time:0.###}s";
                    Plugin.Logger?.LogInfo(msg);
                    Plugin.LogDebug(msg);
                }
            }
        }
    }

    private void Refresh(float now)
    {
        nextRefresh = now + (float)RefreshIntervalSeconds;
        chart = UnityEngine.Object.FindObjectOfType<ChartPlayer>();
        var found = UnityEngine.Object.FindObjectsOfType<SkinRuntimeVideo>();
        var managed = new System.Collections.Generic.List<SkinRuntimeVideo>();
        var flags = new System.Collections.Generic.List<bool>();
        foreach (var video in found)
        {
            var vp = video != null ? video.player : null;
            var url = vp != null && !string.IsNullOrEmpty(vp.url) ? vp.url.Replace('\\', '/') : string.Empty;
            var fileName = System.IO.Path.GetFileName(url);
            var isLuma = url.IndexOf("luma_aligned_video", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                fileName.StartsWith("video_", System.StringComparison.OrdinalIgnoreCase);
            managed.Add(video);
            flags.Add(isLuma);
            if (!isLuma) continue;
        }
        videos = managed.ToArray();
        videoManaged = flags.ToArray();
        logged = false;
    }
}

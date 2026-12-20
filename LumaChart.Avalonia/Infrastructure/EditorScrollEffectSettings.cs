using System.Text.Json;

namespace LumaChart.Avalonia.Infrastructure;

/// <summary>
/// Global editor option "编辑器内实现 SV 及 VSM 效果". Stored beside the other
/// LumaChart local settings so it works for native timing charts as well as 4KSP
/// charts without changing the exported chart file.
/// </summary>
internal static class EditorScrollEffectSettings
{
    private const string FileName = "editor-scroll-effects.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private sealed class State
    {
        public bool Enabled { get; set; }
    }

    public static string FilePath => Path.Combine(AvaloniaAppPaths.LocalDataRoot, FileName);

    public static bool Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath), JsonOptions);
            return state?.Enabled == true;
        }
        catch
        {
            return false;
        }
    }

    public static void Save(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(AvaloniaAppPaths.LocalDataRoot);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new State { Enabled = enabled }, JsonOptions));
        }
        catch
        {
            // A settings write failure must never break editing.
        }
    }
}

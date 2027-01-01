using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LumaChart.Avalonia.Rendering;
using LumaChart.Core.Vivid;

namespace LumaChart.Avalonia.Controls;

/// <summary>One preset in the quick decoration placement panel.</summary>
public sealed record QuickDecorationPreset(
    int Kind, string Glyph, VividNoteStyle Style, double Scale, bool Ordered, bool Straight,
    double ScaleX = 1.0, double ScaleY = 1.0, double WidthLanes = 0, double HeightBeats = 0,
    bool WidthOrdered = false, string FontFamily = "",
    string MediaData = "", string MediaName = "", bool MediaTint = false, double MediaTintStrength = 100,
    double Rotation = 0, int GlyphMode = 0);

/// <summary>In-editor 4KSP note picker with 可用/更多 note tabs, color grid, eyedropper and extra note kinds.</summary>
public sealed partial class VividNotePalette : UserControl
{
    private const string ColorToolEntryHint = "请在快捷工具栏打开「颜色工具」（可移动窗口：基本颜色 / 色号盘 / 自定义颜色 / 渐变与分段不透明度）。";
    private List<string> quickFontLabelValues = [];
    private List<string> quickFontFamilyValues = [];
    private LumaComboBox? quickFontSelector;
    private TextBlock? quickFontPreviewText;
    private TextBlock? quickFontSupportLabel;
    private string quickFontFamily = "";
    private Action<string, string>? quickMediaSetter;

    private static readonly (string Label, int Width, bool Strict, bool Mine, bool Hold, int Kind, string? Color)[] UsablePresets =
    [
        ("单轨单键", 1, false, false, false, 0, null),
        ("长条", 1, false, false, true, 2, null),
        ("bumper", 2, false, false, false, 1, null),
        ("严判bumper", 2, true, false, false, 1, null),
        ("单轨地雷", 1, false, true, false, 0, null),
        ("bumper地雷", 2, false, true, false, 1, null)
    ];

    private static readonly (string Label, string? Color, string Id)[] PresetColors =
    [
        ("默认", null, "Default"),
        ("粉", "#FFB3CE", "Pink"),
        ("绿", "#9BE8B5", "Green"),
        ("橙", "#FFC07A", "Orange"),
        ("灰", "#C3C9D1", "Gray"),
        ("蓝", "#9FC0FF", "Blue"),
        ("红", "#FF9AA4", "Red")
    ];

    private static readonly string[] VividCurveNames = ["B", "S", "Si", "So", "SiSi", "SoSi", "SoSo"];
    private static readonly string[] QuarterWidthNumbers =
        Enumerable.Range(1, 16).Select(number => number.ToString()).ToArray();
    private readonly List<Button> usableButtons = [];
    private readonly Dictionary<int, Button> kindButtons = [];
    private readonly Button[] widthButtons = new Button[4];
    private readonly CheckBox strictBox;
    private readonly CheckBox mineBox;
    private readonly Button[] colorButtons = [];
    private readonly TextBox customColorBox;
    private readonly VividColorRing colorRing;
    private readonly StackPanel flagsRow;
    private readonly StackPanel colorRow;
    private readonly StackPanel singleOptionRow;
    private readonly StackPanel backgroundPanel;
    private readonly StackPanel scriptPanel = new() { Spacing = 4, IsVisible = false };
    private readonly TextBox scriptBox = new();
    private readonly StackPanel flickPanel;
    private readonly StackPanel maskShapePanel = new() { Spacing = 3 };
    private readonly Button[] maskShapeButtons = new Button[5];
    private readonly Button[] maskCurveButtons = new Button[9];
    private readonly StackPanel decalOptionsPanel = new() { Spacing = 4 };
    private readonly CheckBox decalMuteSoundBox = new();
    private readonly LumaComboBox decalWidthCombo = new();
    private readonly CheckBox sideColorBox;
    private readonly CheckBox dragHoldBox;
    private readonly CheckBox playSoundBox;
    private readonly Button[] opacityButtons = new Button[6];
    private readonly Button[] directionButtons = new Button[4];
    private readonly CheckBox exLabelBox;
    private readonly CheckBox flickGlobalBox;
    private readonly Slider bgCenterSlider;
    private readonly Slider bgWidthSlider;
    private readonly Slider bgDensitySlider;
    private readonly Slider bgAmpBeforeSlider;
    private readonly Slider bgAmpAfterSlider;
    private readonly TextBox bgCenterInput = new();
    private readonly TextBox bgWidthInput = new();
    private readonly TextBlock bgInputHint = new();
    private readonly TextBox overallWidthBox = new();
    private readonly Button overallWidthApplyButton = new();
    private readonly TextBlock overallWidthHint = new();
    private readonly LumaComboBox bgCurveCombo = new();
    private readonly CheckBox bgFreeBox;
    private readonly CheckBox bgFreePlacementBox;
    private readonly TextBlock bgNodeInfo;
    private readonly Button[] bgNodeButtons = new Button[2];
    private readonly StackPanel bgPresetRow;
    private readonly List<(string Name, double Sx, double Ex, double Sw, double Ew, int Before, int After)> savedShapes = [];
    private readonly StackPanel exPanel;
    private readonly VividNotePreview preview;
    private readonly TextBlock summary;
    private readonly Button convertButton;
    private readonly StackPanel usablePanel;
    private readonly StackPanel morePanel;
    private readonly StackPanel trackPanel;
    private readonly Button trackTabButton;
    private readonly StackPanel sdvxPanel;
    private readonly WrapPanel sdvxEffectTogglePanel = new() { Orientation = Orientation.Horizontal };
    private readonly List<(int Id, Button Button)> sdvxEffectToggles = [];
    private readonly LumaComboBox sdvxWidthCombo = new();
    private readonly TextBlock sdvxEffectHint = new();
    private readonly CheckBox sdvxFreeBox;
    private readonly CheckBox sdvxOobBox;
    private readonly CheckBox sdvxSeamlessBox;
    private readonly CheckBox sdvxSoundBox;
    private readonly CheckBox sdvxPreviewBox;
    private readonly CheckBox sdvxLiveFxBox;
    private readonly StackPanel sdvxWidthRow;
    private readonly StackPanel arcCurveRow = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly LumaComboBox arcCurveCombo = new();
    private readonly TextBox sdvxCustomColorBox = new();
    private readonly VividColorRing sdvxColorRing = new();
    private readonly CheckBox oobPlacementBox = new();
    private readonly CheckBox laneDetachBox = new() { Content = "实验性：取消定轨（放置任意 Note 不吸附轨道）", FontSize = 11 };
    private readonly CheckBox hideOobLabelsBox = new() { Content = "隐藏超界轨道上方提示文字（超界 ±N）", FontSize = 11 };
    private readonly CheckBox hideVerticalGuidesBox = new() { Content = "隐藏轨道之间的竖直分隔线", FontSize = 11 };
    private readonly CheckBox notesAboveMaskBox = new() { Content = "其他 Note 显示在遮蔽/染色 Note 上方（默认开）", FontSize = 11, IsChecked = true };
    public event Action<bool>? LaneDetachRequested;
    public event Action<bool>? HideOobLabelsRequested;
    public event Action<bool>? HideVerticalGuidesRequested;
    public event Action<bool>? NotesAboveMaskRequested;
    private readonly TextBox oobStartBox = new();
    private readonly TextBox oobEndBox = new();
    private readonly LumaComboBox oobLeftCombo = new();
    private readonly LumaComboBox oobRightCombo = new();
    private readonly LumaComboBox oobSubColumnCombo = new();
    private readonly LumaComboBox oobWidthCombo = new();
    private readonly Button oobAddButton = new();
    private readonly TextBlock oobTrackStatusText = new();
    private readonly StackPanel oobTrackListPanel = new() { Spacing = 3 };
    private readonly List<VividOobTrack> oobTrackEditor = [];
    private VividOobTrack? copiedOobTrack;
    private readonly CheckBox wideKeyBox = new();
    private readonly LumaComboBox wideKeyCombo = new();
    private readonly Slider viewDistanceSlider = new() { Minimum = -200, Maximum = 200, TickFrequency = 50, Width = 180, Height = 24 };
    private readonly TextBlock viewDistanceValue = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#FFD2E6")) };
    private readonly CheckBox viewDistanceLegacyScaleBox = new();
    private readonly CheckBox editorScrollEffectsBox = new();
    private readonly CheckBox subColumnPlacementBox = new();
    private readonly CheckBox subColumnStretchBox = new();
    private readonly LumaComboBox subColumnWidthPreset = new();
    private readonly TextBox subColumnWidthBox = new() { Width = 62, PlaceholderText = "1-16", FontSize = 11 };
    private readonly Button subColumnWidthApplyButton = new();
    private int subColumnWidthValue = 4;
    private int decalWidthValue = 4;
    private int tintFrontWidthValue = 4;
    private int tintBackWidthValue = 4;
    private readonly LumaComboBox decalFrontWidthCombo = new();
    private readonly LumaComboBox decalBackWidthCombo = new();
    private bool syncingExperiments;
    private readonly LumaComboBox sdvxStrengthCombo = new();
    private readonly Button[] sdvxOpacityButtons = new Button[4];
    private readonly List<Button> sdvxColorButtons = [];
    private readonly Grid widthRow;
    private readonly Button usableTabButton;
    private readonly Button moreTabButton;
    private DispatcherTimer? eyedropperTimer;
    private bool eyedropperReady;
    private bool eyedropperPickedDown;
    private VividNoteStyle style;
    // Per-note-kind remembered option state. VividNoteStyle.Normalized() clears
    // switches that do not apply to the current kind (left/right color, drag
    // hold, flick direction/global color, EX label, background options...);
    // without this memory, switching to another kind and back lost them.
    private readonly Dictionary<int, VividNoteStyle> kindMemory = new();
    private int activeTab;
    private bool syncing;

    public event Action<VividNoteStyle, bool>? StyleRequested;
    public event Action<double, double, double, double, int, int>? BackgroundShapePresetRequested;
    public event Action? BackgroundRestorePlacementRequested;
    public event Action? BackgroundResetOriginalRequested;
    public event Action<int>? NoteOverallWidthRequested;

    /// <summary>Toggle the SDVX arc/big note preview on the timeline editor.</summary>
    public event Action<bool>? SdvxPreviewToggleRequested;
    public event Action<bool>? OutOfBoundsSettingsRequested;
    public event Action<int, int>? OobNewTrackSettingsChanged;
    public int OobNewSubColumn => Math.Clamp(oobSubColumnCombo.SelectedIndex, 0, 3);
    public int OobNewWidthQuarters => Math.Clamp(oobWidthCombo.SelectedIndex + 1, 1, 4);
    public event Action<bool, int>? WideKeySettingsRequested;
    public event Action<int>? ViewDistanceRequested;
    public event Action<bool>? ViewDistanceModeRequested;
    public event Action<bool>? EditorScrollEffectsToggleRequested;
    public event Action<bool>? SubColumnPlacementRequested;
    /// <summary>(width, applyToSelection): width always becomes the placement width.</summary>
    public event Action<int, bool>? SubColumnWidthRequested;
    /// <summary>Current track mask/tint placement width in quarter-lane slots (1..16).</summary>
    public event Action<int>? TrackDecalWidthRequested;
    /// <summary>Tint Note front/back widths in quarter-lane slots (1..16 each).</summary>
    public event Action<int, int>? DecalWidthPairRequested;
    /// <summary>Start ghost preview placement for a quick-decoration preset.</summary>
    public event Action<QuickDecorationPreset>? QuickDecorationPreviewRequested;
    /// <summary>Quick-decoration options changed while a preview may be active.</summary>
    public event Action<QuickDecorationPreset>? QuickDecorationOptionsChanged;
    public event Action<string?>? QuickFontImportRequested;
    public event Action<string?>? QuickMediaImportRequested;
    private Func<QuickDecorationPreset>? quickDecorationPresetBuilder;
    /// <summary>Current quick-decoration preset built from the visible quick options and current brush style.</summary>
    public QuickDecorationPreset? CurrentQuickDecorationPreset => quickDecorationPresetBuilder?.Invoke();

    /// <summary>Updates the quick multimedia decoration source (base64 image/gif).</summary>
    public void SetImportedMedia(string name, string base64)
    {
        quickMediaSetter?.Invoke(name, base64);
    }

    private void UpdateQuickFontPreview()
    {
        var coverage = CustomFontRegistry.ComputeCoverageForFamily(quickFontFamily);
        if (quickFontPreviewText != null)
        {
            var unavailable = coverage.StartsWith("未安装", StringComparison.Ordinal) ||
                              coverage.StartsWith("未检测", StringComparison.Ordinal);
            try
            {
                quickFontPreviewText.FontFamily = string.IsNullOrWhiteSpace(quickFontFamily) || unavailable
                    ? FontFamily.Default
                    : new FontFamily(quickFontFamily);
            }
            catch
            {
                quickFontPreviewText.FontFamily = FontFamily.Default;
            }
        }
        if (quickFontSupportLabel != null)
            quickFontSupportLabel.Text = $"覆盖：{coverage}";
    }

    /// <summary>Adds a newly imported font to the selector, selects it and refreshes the preview.</summary>
    public void AddImportedFont(CustomFontEntry entry)
    {
        var index = quickFontFamilyValues.FindIndex(
            family => string.Equals(family, entry.FamilyUri, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            quickFontLabelValues.Add($"{entry.FamilyName}（自定义，{entry.Coverage}）");
            quickFontFamilyValues.Add(entry.FamilyUri);
            index = quickFontFamilyValues.Count - 1;
            if (quickFontSelector != null)
            {
                quickFontSelector.ItemsSource = null;
                quickFontSelector.ItemsSource = quickFontLabelValues;
            }
        }
        if (quickFontSelector != null) quickFontSelector.SelectedIndex = index;
        quickFontFamily = entry.FamilyUri;
        UpdateQuickFontPreview();
        if (quickDecorationPresetBuilder?.Invoke() is { } preset)
            QuickDecorationOptionsChanged?.Invoke(preset);
    }
    public event Action<List<VividOobTrack>>? OobTracksChangedRequested;
    public event Action<VividOobTrack>? OobTrackCopyRequested;
    public event Action? OobTrackPasteAtPlayheadRequested;

    public VividNoteStyle SelectedStyle => style.Normalized();
    public Func<double>? PlayheadBeatProvider { get; set; }

    public VividNotePalette(VividNoteStyle initial)
    {
        style = initial.Normalized();

        usableTabButton = MakeTabButton("标准note", "VividNotePicker.Tab.Usable");
        moreTabButton = MakeTabButton("其他note", "VividNotePicker.Tab.More");
        trackTabButton = MakeTabButton("轨道类", "VividNotePicker.Tab.Track");
        usableTabButton.Click += (_, _) => { activeTab = 0; RefreshTabs(); };
        moreTabButton.Click += (_, _) => { activeTab = 1; RefreshTabs(); };
        trackTabButton.Click += (_, _) => { activeTab = 2; RefreshTabs(); };
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { usableTabButton, moreTabButton, trackTabButton }
        };

        // ---------- 便捷放置装饰（遮蔽/染色/背景装饰 + 字母数字符号鬼影放置） ----------
        var quickDecorationPanel = new StackPanel { Spacing = 4 };
        quickDecorationPanel.Children.Add(new TextBlock
        {
            Text = "便捷放置装饰", FontSize = 12, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#E8EEF4"))
        });
        quickDecorationPanel.Children.Add(new TextBlock
        {
            Text = "选择类型/预设 → 预览放置：鬼影跟随鼠标移动，单击放置时底边吸附并贴住最近的小节/节拍线；Ctrl+滚轮缩放，右键/Esc 退出。有序=4轨半格8槽，任意=横向自由可出界。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        var quickDecorTypes = new[] { "背景装饰", "遮蔽", "染色", "多媒体" };
        var quickDecorCategories = new[]
        {
            "默认形状", "大写字母", "小写字母", "数字", "特殊符号", "多语言", "Emoji", "自定义文字", "其他"
        };
        var hiragana = "あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよらりるれろわをん";
        var katakana = "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヲン";
        string[] TextElements(string value)
        {
            var result = new List<string>();
            var enumerator = StringInfo.GetTextElementEnumerator(value);
            while (enumerator.MoveNext()) result.Add(enumerator.GetTextElement());
            return result.ToArray();
        }
        var multiSections = new (string Label, string[] Glyphs)[]
        {
            ("平假名", hiragana.Select(ch => ch.ToString()).ToArray()),
            ("片假名", katakana.Select(ch => ch.ToString()).ToArray()),
            ("藏文", TextElements("ཀཁགངཅཆཇཉཏཐདནཔཕབམཙཚཛཝཞཟའཡརལཤསཧཨ")),
            ("韩文", TextElements("ㄱㄴㄷㄹㅁㅂㅅㅇㅈㅊㅋㅌㅍㅎㅏㅑㅓㅕㅗㅛㅜㅠㅡㅣ가나다라마바사아자차카타파하")),
            ("俄文", TextElements("АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя")),
            ("注音符号", TextElements("ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐㄑㄒㄓㄔㄕㄖㄗㄘㄙㄚㄛㄜㄝㄞㄟㄠㄡㄢㄣㄤㄥㄦ"))
        };
        var emojiSamples =
            "😀😃😄😁😆😅😂🤣😊😇🙂🙃😉😍😘😎🤩🥳🤔😴😢😭😡🤯🥰👍👎👏🙏💖✨🔥⭐🎵🎶🎮🎯💯✅❌";
        var quickDecorByCategory = new Dictionary<string, string[]>
        {
            ["默认形状"] = ["默认形状"],
            ["大写字母"] = Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()).ToArray(),
            ["小写字母"] = Enumerable.Range(0, 26).Select(i => ((char)('a' + i)).ToString()).ToArray(),
            ["数字"] = Enumerable.Range(0, 10).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray(),
            ["特殊符号"] = "!@#$%^&*()-_=+[]{};:'\",.<>/?\\|~`".Select(ch => ch.ToString())
                .Concat(TextElements("★☆♠♣♥♦♪♫→←↑↓✓✗※℃©®™")).ToArray(),
            ["多语言"] = multiSections.SelectMany(section => section.Glyphs).ToArray(),
            ["Emoji"] = TextElements(emojiSamples),
            ["自定义文字"] = ["输入汉字"],
            // 便捷装饰「其他」分类：背景装饰 / 遮蔽 / 染色 三种类型都支持。
            ["其他"] = ["音乐波形", "锯齿"]
        };
        var quickDecorSections = new Dictionary<string, (string Label, string[] Glyphs)[]>
        {
            ["多语言"] = multiSections,
            ["Emoji"] = [("Emoji", quickDecorByCategory["Emoji"])],
            ["特殊符号"] = [("特殊符号", quickDecorByCategory["特殊符号"])]
        };
        var quickShapeLabels = new[] { "方形", "左上", "左下", "右上", "右下" };
        var quickDecorTypeCombo = new LumaComboBox
        {
            ItemsSource = quickDecorTypes, FontSize = 11, MinHeight = 30, Width = 110,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        AutomationProperties.SetAutomationId(quickDecorTypeCombo, "VividNotePicker.QuickDecoration.Type");
        var quickDecorCategoryCombo = new LumaComboBox
        {
            ItemsSource = quickDecorCategories, FontSize = 11, MinHeight = 30, Width = 110,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        var quickDecorPresetCombo = new LumaComboBox
        {
            ItemsSource = quickDecorByCategory["默认形状"], FontSize = 11, MinHeight = 30, Width = 110,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        AutomationProperties.SetAutomationId(quickDecorCategoryCombo, "VividNotePicker.QuickDecoration.Category");
        AutomationProperties.SetAutomationId(quickDecorPresetCombo, "VividNotePicker.QuickDecoration.Preset");
        var quickDecorTypeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        quickDecorTypeRow.Children.Add(new TextBlock { Text = "类型", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        var quickDecorTypeTable = new WrapPanel { Orientation = Orientation.Horizontal };
        var quickDecorTypeButtons = new Button[quickDecorTypes.Length];
        for (var typeIndex0 = 0; typeIndex0 < quickDecorTypes.Length; typeIndex0++)
        {
            var capturedType = typeIndex0;
            var typeButton = MakeChoiceButton(quickDecorTypes[typeIndex0], 10);
            typeButton.MinWidth = 0;
            AutomationProperties.SetAutomationId(typeButton, $"VividNotePicker.QuickDecoration.Type.{capturedType}");
            typeButton.Click += (_, _) =>
            {
                quickDecorTypeCombo.SelectedIndex = capturedType;
                for (var i = 0; i < quickDecorTypeButtons.Length; i++)
                    ApplyChosen(quickDecorTypeButtons[i], i == capturedType);
            };
            quickDecorTypeButtons[typeIndex0] = typeButton;
            quickDecorTypeTable.Children.Add(typeButton);
        }
        quickDecorTypeRow.Children.Add(quickDecorTypeTable);
        quickDecorationPanel.Children.Add(quickDecorTypeRow);

        var quickDecorRow = new StackPanel { Spacing = 4 };
        var quickDecorCategoryTable = new WrapPanel { Orientation = Orientation.Horizontal };
        var quickDecorCategoryButtons = new Button[quickDecorCategories.Length];
        for (var categoryIndex0 = 0; categoryIndex0 < quickDecorCategories.Length; categoryIndex0++)
        {
            var capturedCategory = categoryIndex0;
            var categoryButton = MakeChoiceButton(quickDecorCategories[categoryIndex0], 10);
            categoryButton.MinWidth = 0;
            categoryButton.Padding = new Thickness(6, 2);
            AutomationProperties.SetAutomationId(categoryButton, $"VividNotePicker.QuickDecoration.Category.{capturedCategory}");
            categoryButton.Click += (_, _) =>
            {
                quickDecorCategoryCombo.SelectedIndex = capturedCategory;
                for (var i = 0; i < quickDecorCategoryButtons.Length; i++)
                    ApplyChosen(quickDecorCategoryButtons[i], i == capturedCategory);
            };
            quickDecorCategoryButtons[categoryIndex0] = categoryButton;
            quickDecorCategoryTable.Children.Add(categoryButton);
        }
        quickDecorRow.Children.Add(quickDecorCategoryTable);
        var quickDecorPresetTable = new WrapPanel { Orientation = Orientation.Horizontal };
        var quickDecorPresetScroll = new ScrollViewer
        {
            Content = quickDecorPresetTable, MaxHeight = 176,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(quickDecorPresetScroll, "VividNotePicker.QuickDecoration.PresetTable");
        quickDecorRow.Children.Add(quickDecorPresetScroll);
        quickDecorationPanel.Children.Add(quickDecorRow);
        var quickDecorPresetButtons = new List<(int Index, Button Button)>();
        var quickDecorSyncing = false;
        var quickOrderedBox = new CheckBox { Content = "有序放置", FontSize = 11, IsChecked = true };
        var quickFreeBox = new CheckBox { Content = "任意放置", FontSize = 11, IsChecked = false };
        var quickScaleX = 1.0;
        var quickScaleY = 1.0;
        var quickWidthLanes = 0.0;
        var quickHeightBeats = 0.0;
        var quickOpacityValue = 50;
        var quickWidthOrdered = false;
        var quickRotationValue = 0.0;
        var quickGlyphMode = 0;
        var quickWaveDensity = 4.0;
        var quickWaveAmpBefore = 1.0;
        var quickWaveAmpAfter = 1.0;
        var quickWaveLengthBeats = 2.0;
        var quickWaveWidthLanes = 1.0;
        // 多媒体装饰：图片/GIF 以 base64 内嵌保存，支持缩放/宽高/透明度与染色浓度。
        var quickMediaData = "";
        var quickMediaName = "";
        var quickMediaTint = false;
        var quickMediaTintStrength = 100.0;
        var quickMediaPanel = new StackPanel { Spacing = 4, IsVisible = false };
        var quickWavePanel = new StackPanel { Spacing = 3, IsVisible = false };
        var quickMediaImportRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var quickMediaPathBox = new TextBox
        {
            Width = 240, Height = 28, FontSize = 10,
            PlaceholderText = "图片/GIF 路径，留空打开选择器"
        };
        AutomationProperties.SetAutomationId(quickMediaPathBox, "VividNotePicker.QuickDecoration.MediaPath");
        var quickMediaImportButton = new Button { Content = "导入图片/GIF", Height = 28, FontSize = 10 };
        ApplyButtonBase(quickMediaImportButton);
        AutomationProperties.SetAutomationId(quickMediaImportButton, "VividNotePicker.QuickDecoration.MediaImport");
        ToolTip.SetTip(quickMediaImportButton, "支持 PNG/JPG/BMP/WebP/GIF/TIFF 等可解码图片；GIF 保存全部帧并播放。文件内容内嵌到谱面，不依赖原路径。");
        quickMediaImportRow.Children.Add(quickMediaPathBox);
        quickMediaImportRow.Children.Add(quickMediaImportButton);
        quickMediaPanel.Children.Add(quickMediaImportRow);
        var quickMediaNameText = new TextBlock
        {
            Text = "未选择图片", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9FB0BD")),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 480
        };
        AutomationProperties.SetAutomationId(quickMediaNameText, "VividNotePicker.QuickDecoration.MediaName");
        quickMediaPanel.Children.Add(quickMediaNameText);
        var quickMediaTintRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var quickMediaTintBox = new CheckBox { Content = "染色", FontSize = 10, IsChecked = false };
        AutomationProperties.SetAutomationId(quickMediaTintBox, "VividNotePicker.QuickDecoration.MediaTint");
        var quickMediaTintStrengthBox = new TextBox
        {
            Width = 52, Height = 26, FontSize = 10, Text = "100"
        };
        AutomationProperties.SetAutomationId(quickMediaTintStrengthBox, "VividNotePicker.QuickDecoration.MediaTintStrength");
        ToolTip.SetTip(quickMediaTintStrengthBox, "染色浓度 0–100%。颜色取自上方快捷颜色。");
        quickMediaTintRow.Children.Add(quickMediaTintBox);
        quickMediaTintRow.Children.Add(new TextBlock
        {
            Text = "染色浓度%", FontSize = 10, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        quickMediaTintRow.Children.Add(quickMediaTintStrengthBox);
        quickMediaPanel.Children.Add(quickMediaTintRow);
        quickDecorationPanel.Children.Add(quickMediaPanel);
        quickMediaImportButton.Click += (_, _) =>
            QuickMediaImportRequested?.Invoke(quickMediaPathBox.Text);
        quickMediaTintBox.IsCheckedChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            quickMediaTint = quickMediaTintBox.IsChecked == true;
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickMediaTintStrengthBox.LostFocus += (_, _) =>
        {
            if (double.TryParse(quickMediaTintStrengthBox.Text, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var strength))
            {
                quickMediaTintStrength = Math.Clamp(strength, 0, 100);
                quickMediaTintStrengthBox.Text = quickMediaTintStrength.ToString("0.##", CultureInfo.InvariantCulture);
                QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
            }
        };
        // Explicit mask/tint shape buttons. The category/preset combo above is
        // for background decoration glyphs only, so形状 selection can never be
        // swallowed by a stale glyphItemsSource.
        var quickShapeButtons = new Button[quickShapeLabels.Length];
        var quickShapePanel = new WrapPanel { Orientation = Orientation.Horizontal, IsVisible = false };
        for (var shapeIndex = 0; shapeIndex < quickShapeLabels.Length; shapeIndex++)
        {
            var capturedShape = shapeIndex;
            var shapeButton = MakeChoiceButton(quickShapeLabels[shapeIndex], 10);
            shapeButton.MinWidth = 0;
            AutomationProperties.SetAutomationId(shapeButton, $"VividNotePicker.QuickDecoration.Shape.{shapeIndex}");
            shapeButton.Click += (_, _) =>
            {
                style = style with { Direction = capturedShape };
                // Picking a basic shape switches the glyph category back to
                // "默认形状" so the basic shape is not overridden by a character.
                quickDecorSyncing = true;
                try
                {
                    quickDecorCategoryCombo.SelectedIndex = 0;
                    quickDecorPresetCombo.SelectedIndex = 0;
                }
                finally { quickDecorSyncing = false; }
                NormalizeState();
                NotifyChanged();
                RefreshQuickDecorPresets();
                for (var i = 0; i < quickShapeButtons.Length; i++)
                    ApplyChosen(quickShapeButtons[i], i == capturedShape);
                QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
            };
            quickShapeButtons[shapeIndex] = shapeButton;
            quickShapePanel.Children.Add(shapeButton);
        }
        quickDecorationPanel.Children.Add(quickShapePanel);
        // Custom Han/kana text input: each character becomes a quick decoration
        // preset after conversion (simplified, traditional and Japanese scripts
        // all go through the same UTF-16 character conversion).
        var quickHanRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var quickHanInput = new TextBox
        {
            Width = 190, Height = 28, FontSize = 11, PlaceholderText = "任意Unicode字符/整段文字"
        };
        AutomationProperties.SetAutomationId(quickHanInput, "VividNotePicker.QuickDecoration.CustomText");
        var quickWholeTextBox = new CheckBox { Content = "整段", FontSize = 10, IsChecked = false };
        AutomationProperties.SetAutomationId(quickWholeTextBox, "VividNotePicker.QuickDecoration.CustomTextWhole");
        ToolTip.SetTip(quickWholeTextBox, "勾选：把输入的一段文字作为一个整体字符装饰；不勾选：按 Unicode 字符/字素拆分为多个预设。");
        var quickHanApply = new Button { Content = "转为装饰", Height = 28, FontSize = 10 };
        ApplyButtonBase(quickHanApply);
        AutomationProperties.SetAutomationId(quickHanApply, "VividNotePicker.QuickDecoration.CustomTextApply");
        quickHanRow.Children.Add(quickHanInput);
        quickHanRow.Children.Add(quickWholeTextBox);
        quickHanRow.Children.Add(quickHanApply);
        quickDecorationPanel.Children.Add(quickHanRow);
        // Quick decorations need their own color controls: the main palette color
        // grid lives on the "其他 note" tab and is not visible while this panel is
        // open in "轨道类".
        var quickColorRow = new WrapPanel { Orientation = Orientation.Horizontal };
        quickColorRow.Children.Add(new TextBlock { Text = "颜色", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        var quickColorItems = new[]
        {
            ("白", "#FFFFFF"), ("红", "#FF5C68"), ("橙", "#FF9A2E"), ("黄", "#FFD84D"),
            ("绿", "#67E08A"), ("青", "#3EC7FF"), ("蓝", "#4C8DFF"), ("紫", "#C49CFF"),
            ("粉", "#FF8FD0")
        };
        for (var colorIndex = 0; colorIndex < quickColorItems.Length; colorIndex++)
        {
            var (label, hex) = quickColorItems[colorIndex];
            var capturedHex = (string?)hex;
            var colorButton = MakeChoiceButton(label, 10);
            colorButton.MinWidth = 0;
            colorButton.Padding = new Thickness(6, 2);
            AutomationProperties.SetAutomationId(colorButton, $"VividNotePicker.QuickDecoration.Color.{colorIndex}");
            colorButton.Click += (_, _) =>
            {
                style = style with { Color = capturedHex };
                NormalizeState();
                NotifyChanged();
                QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
            };
            quickColorRow.Children.Add(colorButton);
        }
        // 颜色选择已统一迁到可移动的「颜色工具」窗口；便捷装饰这里只提示入口。
        quickDecorationPanel.Children.Add(new TextBlock
        {
            Text = "颜色：" + ColorToolEntryHint,
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        var quickColorCustomRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var quickColorBox = new TextBox
        {
            Width = 96, Height = 26, FontSize = 11, PlaceholderText = "#RRGGBB"
        };
        AutomationProperties.SetAutomationId(quickColorBox, "VividNotePicker.QuickDecoration.Color");
        var quickColorApply = new Button { Content = "应用颜色", Height = 26, FontSize = 10 };
        ApplyButtonBase(quickColorApply);
        AutomationProperties.SetAutomationId(quickColorApply, "VividNotePicker.QuickDecoration.ColorApply");
        quickColorApply.Click += (_, _) =>
        {
            var normalized = VividNoteStyle.NormalizeColor(quickColorBox.Text);
            if (normalized == null)
            {
                quickColorBox.Text = style.Color ?? "";
                return;
            }
            style = style with { Color = normalized };
            NormalizeState();
            NotifyChanged();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickColorCustomRow.Children.Add(quickColorBox);
        quickColorCustomRow.Children.Add(quickColorApply);
        // quickColorCustomRow 保留对象只为兼容旧代码路径，不再加入界面。
        AutomationProperties.SetAutomationId(quickOrderedBox, "VividNotePicker.QuickDecoration.Ordered");
        AutomationProperties.SetAutomationId(quickFreeBox, "VividNotePicker.QuickDecoration.Free");
        ToolTip.SetTip(quickOrderedBox, "默认开启：在 4 轨各 1/2 的 8 个判定范围（半轨槽）内生成鬼影，不可超出轨道。");
        ToolTip.SetTip(quickFreeBox, "开启后取消有序槽限制：横向无限制且可超越轨道；纵向仍跟随鼠标并吸附到小节线。");
        var quickDecorModeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        quickDecorModeRow.Children.Add(quickOrderedBox);
        quickDecorModeRow.Children.Add(quickFreeBox);
        quickDecorationPanel.Children.Add(quickDecorModeRow);
        // 字体选择：自动 + 本机系统字体 + 未安装的免费网络字体（带覆盖标注）。
        var quickFontLabels = new List<string> { "自动（按字符回退）" };
        var quickFontFamilies = new List<string> { "" };
        var installedFontNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var fontFamily in FontManager.Current.SystemFonts)
                installedFontNames.Add(fontFamily.Name);
        }
        catch
        {
            // 某些平台不暴露系统字体枚举；后面的精选列表仍可用。
        }
        string QuickFontCoverage(string name)
        {
            var lower = name.ToLowerInvariant();
            if (lower.Contains("himalaya")) return "藏文/拉丁";
            if (lower.Contains("malgun") || lower.Contains("gulim") || lower.Contains("batang") ||
                lower.Contains("dotum") || lower.Contains("gungsuh") || lower.Contains("nanum"))
                return "韩语/拉丁/汉字";
            if (lower.Contains("emoji")) return "Emoji/符号";
            if (lower.Contains("symbol") || lower.Contains("dingbat") || lower.Contains("wingding"))
                return "符号/部分Emoji";
            if (lower.Contains("jhenghei") || lower.Contains("mingliu") || lower.Contains("pmingliu"))
                return "拉丁/汉字/注音";
            if (lower.Contains("gothic") || lower.Contains("meiryo") || lower.Contains("mincho") ||
                lower.Contains("yu ") || lower.Contains("noto sans jp") || lower.Contains("m plus") ||
                lower.Contains("kosugi") || lower.Contains("biz ud"))
                return "拉丁/汉字/假名";
            if (lower.Contains("yahei") || lower.Contains("simsun") || lower.Contains("simhei") ||
                lower.Contains("kaiti") || lower.Contains("fangsong") || lower.Contains("dengxian") ||
                lower.Contains("jhenghei") || lower.Contains("noto sans sc") || lower.Contains("noto serif sc") ||
                lower.Contains("source han") || lower.Contains("wenkai") || lower.Contains("smiley") ||
                lower.Contains("alibaba") || lower.Contains("harmonyos") || lower.Contains("misans"))
                return "拉丁/汉字";
            if (lower.Contains("mono") || lower.Contains("impact") || lower.Contains("bahnschrift") ||
                lower.Contains("segoe") || lower.Contains("arial") || lower.Contains("calibri") ||
                lower.Contains("consolas") || lower.Contains("georgia") || lower.Contains("times") ||
                lower.Contains("verdana") || lower.Contains("tahoma") || lower.Contains("fira") ||
                lower.Contains("jetbrains") || lower.Contains("code"))
                return "拉丁";
            return "覆盖由字体决定";
        }
        foreach (var familyName in installedFontNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            quickFontLabels.Add($"{familyName}（{QuickFontCoverage(familyName)}）");
            quickFontFamilies.Add(familyName);
        }
        var curatedFreeFonts = new[]
        {
            ("Noto Sans SC", "拉丁/汉字"), ("Noto Serif SC", "拉丁/汉字"),
            ("Noto Sans JP", "拉丁/汉字/假名"), ("Noto Serif JP", "拉丁/汉字/假名"),
            ("Source Han Sans SC", "拉丁/汉字"), ("Source Han Serif SC", "拉丁/汉字"),
            ("Source Han Sans JP", "拉丁/汉字/假名"), ("LXGW WenKai", "拉丁/汉字"),
            ("Smiley Sans", "拉丁/汉字"), ("Alibaba PuHuiTi", "拉丁/汉字"),
            ("HarmonyOS Sans SC", "拉丁/汉字"), ("MiSans", "拉丁/汉字"),
            ("JetBrains Mono", "拉丁"), ("Fira Code", "拉丁"), ("Source Code Pro", "拉丁"),
            ("BIZ UDPGothic", "拉丁/汉字/假名"), ("M PLUS 1", "拉丁/汉字/假名"),
            ("Kosugi Maru", "拉丁/汉字/假名")
        };
        foreach (var (familyName, coverage) in curatedFreeFonts)
        {
            if (installedFontNames.Contains(familyName)) continue;
            quickFontLabels.Add($"{familyName}（{coverage}，未安装）");
            quickFontFamilies.Add(familyName);
        }
        CustomFontRegistry.EnsureLoaded();
        foreach (var custom in CustomFontRegistry.Entries)
        {
            quickFontLabels.Add($"{custom.FamilyName}（自定义，{custom.Coverage}）");
            quickFontFamilies.Add(custom.FamilyUri);
        }
        quickFontLabelValues = quickFontLabels;
        quickFontFamilyValues = quickFontFamilies;
        var quickFontRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        quickFontRow.Children.Add(new TextBlock
        {
            Text = "字体", FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        var quickFontCombo = new LumaComboBox
        {
            ItemsSource = quickFontLabels, FontSize = 10, MinHeight = 28, Width = 240,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        AutomationProperties.SetAutomationId(quickFontCombo, "VividNotePicker.QuickDecoration.Font");
        quickFontSelector = quickFontCombo;
        quickFontRow.Children.Add(quickFontCombo);
        var quickFontImportButton = new Button { Content = "导入字体", FontSize = 10, Padding = new Thickness(8, 3), MinHeight = 28 };
        AutomationProperties.SetAutomationId(quickFontImportButton, "VividNotePicker.QuickDecoration.FontImport");
        ToolTip.SetTip(quickFontImportButton, "导入 .ttf/.otf 自定义字体；文件复制到用户目录并随谱面保存字体引用，重启后自动加载。下方路径框可粘贴字体路径；留空则打开文件选择器。");
        quickDecorationPanel.Children.Add(quickFontRow);
        var quickFontPathBox = new TextBox
        {
            Width = 300, Height = 26, FontSize = 10, PlaceholderText = "字体文件路径（.ttf/.otf），留空打开选择器",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetAutomationId(quickFontPathBox, "VividNotePicker.QuickDecoration.FontPath");
        ToolTip.SetTip(quickFontPathBox, "可粘贴本地字体文件完整路径；点击「导入字体」按路径导入，留空时打开系统文件选择器。");
        quickFontRow.Children.Add(quickFontImportButton);
        quickFontImportButton.Click += (_, _) => QuickFontImportRequested?.Invoke(quickFontPathBox.Text);
        quickDecorationPanel.Children.Add(quickFontPathBox);
        var quickFontPreview = new TextBlock
        {
            Text = "Aa 汉字 かな 한 Я ཀ ㄅ ★ 😀 🎵",
            FontSize = 19, FontFamily = FontFamily.Default, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#F0F4F8")), Margin = new Thickness(0, 2, 0, 0)
        };
        AutomationProperties.SetAutomationId(quickFontPreview, "VividNotePicker.QuickDecoration.FontPreview");
        quickFontPreviewText = quickFontPreview;
        quickDecorationPanel.Children.Add(quickFontPreview);
        var quickFontSupport = new TextBlock
        {
            Text = "覆盖：自动（按字符回退）", FontSize = 10, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse("#9FB0BD"))
        };
        AutomationProperties.SetAutomationId(quickFontSupport, "VividNotePicker.QuickDecoration.FontCoverage");
        quickFontSupportLabel = quickFontSupport;
        quickDecorationPanel.Children.Add(quickFontSupport);
        var quickGlyphModeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        quickGlyphModeRow.Children.Add(new TextBlock
        {
            Text = "字符形式", FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        var quickGlyphModeLabels = new[] { "自动", "几何", "彩色" };
        var quickGlyphModeButtons = new Button[quickGlyphModeLabels.Length];
        for (var glyphModeIndex = 0; glyphModeIndex < quickGlyphModeLabels.Length; glyphModeIndex++)
        {
            var capturedMode = glyphModeIndex;
            var glyphModeButton = MakeChoiceButton(quickGlyphModeLabels[glyphModeIndex], 10);
            glyphModeButton.MinWidth = 0;
            AutomationProperties.SetAutomationId(glyphModeButton, $"VividNotePicker.QuickDecoration.GlyphMode.{capturedMode}");
            ToolTip.SetTip(glyphModeButton, capturedMode switch
            {
                1 => "几何：把字符轮廓转换为矢量形状（支持旋转/缩放/染色）；Emoji 等彩色字形无轮廓时回退彩色文本",
                2 => "彩色：使用字体本身的彩色字形直接绘制（适合 Emoji/彩色字体）",
                _ => "自动：优先几何轮廓，无法生成轮廓时自动回退彩色文本"
            });
            glyphModeButton.Click += (_, _) =>
            {
                quickGlyphMode = capturedMode;
                for (var i = 0; i < quickGlyphModeButtons.Length; i++)
                    ApplyChosen(quickGlyphModeButtons[i], i == capturedMode);
                QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
            };
            quickGlyphModeButtons[glyphModeIndex] = glyphModeButton;
            quickGlyphModeRow.Children.Add(glyphModeButton);
        }
        ApplyChosen(quickGlyphModeButtons[0], true);
        quickDecorationPanel.Children.Add(quickGlyphModeRow);
        UpdateQuickFontPreview();
        ToolTip.SetTip(quickFontCombo,
            "字体预览显示多语言样例；下方实时标注实际覆盖（拉丁/汉字/假名/韩语/俄语/藏文/注音/Emoji/符号）。未安装字体会明确标注并使用系统回退。");
        // 便捷字号设置：整体缩放/宽度/高度(拍号区间)/透明度。
        var quickSizePanel = new StackPanel { Spacing = 4 };
        quickSizePanel.Children.Add(new TextBlock
        {
            Text = "便捷字号设置", FontSize = 11, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        var quickSizeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var quickScaleBox = new TextBox { Width = 48, Height = 26, FontSize = 11, Text = "1.0" };
        AutomationProperties.SetAutomationId(quickScaleBox, "VividNotePicker.QuickDecoration.Scale");
        ToolTip.SetTip(quickScaleBox, "字号/整体缩放：接受小数与数字，例如 1.25 或 24.5（字符、背景和遮罩统一放大）。");
        quickSizeRow.Children.Add(new TextBlock { Text = "字号/整体", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        quickSizeRow.Children.Add(quickScaleBox);
        var quickWidthBox = new TextBox { Width = 58, Height = 26, FontSize = 11, PlaceholderText = "自动" };
        AutomationProperties.SetAutomationId(quickWidthBox, "VividNotePicker.QuickDecoration.Width");
        quickSizeRow.Children.Add(new TextBlock { Text = "宽(轨)", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        quickSizeRow.Children.Add(quickWidthBox);
        var quickWidthOrderedBox = new CheckBox { Content = "有序修改", FontSize = 10, IsChecked = false };
        AutomationProperties.SetAutomationId(quickWidthOrderedBox, "VividNotePicker.QuickDecoration.WidthOrdered");
        ToolTip.SetTip(quickWidthOrderedBox, "开启后宽度按 4 轨各 1/4 的 16 个值量化（每档 0.25 轨，范围 0.25–4 轨）。");
        quickSizeRow.Children.Add(quickWidthOrderedBox);
        var quickOpacityBox = new TextBox { Width = 48, Height = 26, FontSize = 11, Text = "50" };
        AutomationProperties.SetAutomationId(quickOpacityBox, "VividNotePicker.QuickDecoration.Opacity");
        quickSizeRow.Children.Add(new TextBlock { Text = "透明%", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        quickSizeRow.Children.Add(quickOpacityBox);
        var quickRotationBox = new TextBox { Width = 48, Height = 26, FontSize = 11, Text = "0" };
        AutomationProperties.SetAutomationId(quickRotationBox, "VividNotePicker.QuickDecoration.Rotation");
        ToolTip.SetTip(quickRotationBox, "旋转角度（度，支持小数；Ctrl+Shift+Alt+滚轮调整）。");
        quickSizeRow.Children.Add(new TextBlock { Text = "旋转°", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        quickSizeRow.Children.Add(quickRotationBox);
        quickSizePanel.Children.Add(quickSizeRow);
        var quickHeightRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        quickHeightRow.Children.Add(new TextBlock { Text = "持续时间轴(拍到拍)", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        var quickHeightStartBox = new TextBox { Width = 92, Height = 26, FontSize = 10, PlaceholderText = "234,1/2 或 234.5" };
        var quickHeightEndBox = new TextBox { Width = 92, Height = 26, FontSize = 10, PlaceholderText = "235,1/4 或 235.25" };
        AutomationProperties.SetAutomationId(quickHeightStartBox, "VividNotePicker.QuickDecoration.HeightStart");
        AutomationProperties.SetAutomationId(quickHeightEndBox, "VividNotePicker.QuickDecoration.HeightEnd");
        quickHeightRow.Children.Add(quickHeightStartBox);
        quickHeightRow.Children.Add(new TextBlock { Text = "→", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        quickHeightRow.Children.Add(quickHeightEndBox);
        quickSizePanel.Children.Add(quickHeightRow);
        var quickOpacityPresets = new WrapPanel { Orientation = Orientation.Horizontal };
        quickOpacityPresets.Children.Add(new TextBlock { Text = "透明度", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
        foreach (var opacity in new[] { 15, 25, 50, 75, 100 })
        {
            var capturedOpacity = opacity;
            var opacityButton = MakeChoiceButton($"{opacity}%", 10);
            opacityButton.MinWidth = 0;
            opacityButton.Padding = new Thickness(5, 2);
            AutomationProperties.SetAutomationId(opacityButton, $"VividNotePicker.QuickDecoration.Opacity.{opacity}");
            opacityButton.Click += (_, _) =>
            {
                quickOpacityBox.Text = capturedOpacity.ToString(CultureInfo.InvariantCulture);
                quickOpacityValue = capturedOpacity;
                style = style with { Opacity = capturedOpacity };
                NormalizeState();
                NotifyChanged();
                QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
            };
            quickOpacityPresets.Children.Add(opacityButton);
        }
        quickSizePanel.Children.Add(quickOpacityPresets);
        var quickSizeApply = new Button { Content = "应用字号", Height = 28, FontSize = 10 };
        ApplyButtonBase(quickSizeApply);
        AutomationProperties.SetAutomationId(quickSizeApply, "VividNotePicker.QuickDecoration.SizeApply");
        quickSizePanel.Children.Add(quickSizeApply);
        quickSizePanel.Children.Add(new TextBlock
        {
            Text = "字号/整体与宽(轨)直接作用于鬼影和落点；持续时间轴按拍数输入起点→终点（如 234,1/2 或 234.5 → 235,1/4 或 235.25），高度=终点−起点；留空=1分度。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        quickDecorationPanel.Children.Add(quickSizePanel);
        bool TryParseQuickNumber(string? text, out double value)
        {
            value = 0;
            var trimmed = (text ?? "").Trim();
            if (trimmed.Length == 0) return false;
            var slash = trimmed.IndexOf('/');
            if (slash > 0 && slash < trimmed.Length - 1 &&
                double.TryParse(trimmed[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) &&
                double.TryParse(trimmed[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) &&
                Math.Abs(denominator) > 1e-12)
            {
                value = numerator / denominator;
                return double.IsFinite(value);
            }
            return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   double.IsFinite(value);
        }
        bool TryParseQuickBeat(string? text, out double beat)
        {
            beat = 0;
            var trimmed = (text ?? "").Trim();
            if (trimmed.Length == 0) return false;
            var comma = trimmed.IndexOf(',');
            if (comma > 0 && comma < trimmed.Length - 1)
            {
                if (!TryParseQuickNumber(trimmed[..comma], out var whole) ||
                    !TryParseQuickNumber(trimmed[(comma + 1)..], out var fraction))
                    return false;
                beat = whole + fraction;
                return double.IsFinite(beat);
            }
            return TryParseQuickNumber(trimmed, out beat);
        }
        quickSizeApply.Click += (_, _) =>
        {
            if (TryParseQuickNumber(quickScaleBox.Text, out var overall) && overall > 0)
            {
                quickScaleX = Math.Clamp(overall, 0.05, 16.0);
                quickScaleY = quickScaleX;
            }
            if (TryParseQuickNumber(quickWidthBox.Text, out var widthLanes) && widthLanes > 0)
                quickWidthLanes = Math.Clamp(widthLanes, 0.01, 16.0);
            else quickWidthLanes = 0;
            if (TryParseQuickBeat(quickHeightStartBox.Text, out var heightStart) &&
                TryParseQuickBeat(quickHeightEndBox.Text, out var heightEnd) && heightEnd > heightStart)
                quickHeightBeats = heightEnd - heightStart;
            else quickHeightBeats = 0;
            if (TryParseQuickNumber(quickRotationBox.Text, out var rotationValue) && double.IsFinite(rotationValue))
                quickRotationValue = Math.Clamp(rotationValue, -360, 360);
            if (double.TryParse((quickOpacityBox.Text ?? "").Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var opacityValue) && double.IsFinite(opacityValue))
            {
                var opacity = (int)Math.Round(Math.Clamp(opacityValue, 5, 100));
                quickOpacityValue = opacity;
                style = style with { Opacity = opacity };
                NormalizeState();
                NotifyChanged();
            }
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        // 「其他」分类（音乐波形 / 锯齿）的快捷功能：密度、前幅度、后幅度。
        // 三种便捷装饰类型都复用这些参数，背景装饰绘制波形条带，遮蔽/染色绘制波形裁剪/染色条带。
        quickWavePanel.Children.Add(new TextBlock
        {
            Text = "其他形状功能（背景装饰 / 遮蔽 / 染色均生效）", FontSize = 10, FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#9FB9CC"))
        });
        var quickWaveRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddQuickWaveField(string label, string value, string id, Action<double> apply)
        {
            var box = new TextBox { Width = 48, Height = 26, FontSize = 11, Text = value, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetAutomationId(box, id);
            box.LostFocus += (_, _) =>
            {
                if (TryParseQuickNumber(box.Text, out var parsed))
                {
                    apply(parsed);
                    QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
                }
            };
            quickWaveRow.Children.Add(new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) });
            quickWaveRow.Children.Add(box);
        }
        AddQuickWaveField("长度(拍)", "2", "VividNotePicker.QuickDecoration.WaveLength", value =>
        {
            quickWaveLengthBeats = Math.Clamp(value, 0.05, 256);
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        });
        AddQuickWaveField("宽度(轨)", "1", "VividNotePicker.QuickDecoration.WaveWidth", value =>
        {
            quickWaveWidthLanes = Math.Clamp(value, 0.05, 16);
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        });
        AddQuickWaveField("波形密度", "4", "VividNotePicker.QuickDecoration.WaveDensity", value =>
        {
            quickWaveDensity = Math.Clamp(value, 1, 64);
            style = style with { BgWaveDensity = quickWaveDensity };
            NotifyChanged();
        });
        AddQuickWaveField("起始幅度%", "100", "VividNotePicker.QuickDecoration.WaveAmpBefore", value =>
        {
            quickWaveAmpBefore = Math.Clamp(value / 100.0, 0, 2);
            style = style with { BgAmpBefore = quickWaveAmpBefore };
            NotifyChanged();
        });
        AddQuickWaveField("结束幅度%", "100", "VividNotePicker.QuickDecoration.WaveAmpAfter", value =>
        {
            quickWaveAmpAfter = Math.Clamp(value / 100.0, 0, 2);
            style = style with { BgAmpAfter = quickWaveAmpAfter };
            NotifyChanged();
        });
        quickWavePanel.Children.Add(quickWaveRow);
        quickWavePanel.Children.Add(new TextBlock
        {
            Text = "长度(拍)=装饰纵向持续时间；宽度(轨)=横向宽度（1=一整条标准轨）；密度=每拍周期数（1–64）；幅度 0–200%。修改后立即更新鬼影，放置后可继续改参数并应用。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        quickDecorationPanel.Children.Add(quickWavePanel);
        var quickDecorButton = new Button { Content = "预览放置", MinWidth = 100, Height = 30 };
        ApplyButtonBase(quickDecorButton);
        AutomationProperties.SetAutomationId(quickDecorButton, "VividNotePicker.QuickDecoration.Preview");
        ToolTip.SetTip(quickDecorButton, "进入鬼影预览：鼠标移动，单击时吸附并贴住最近的小节/节拍线，Ctrl+滚轮缩放；右键/Esc 退出。");
        quickDecorationPanel.Children.Add(quickDecorButton);
        QuickDecorationPreset BuildQuickPreset()
        {
            var typeIndex = Math.Clamp(quickDecorTypeCombo.SelectedIndex, 0, quickDecorTypes.Length - 1);
            var kind = typeIndex switch { 0 => 10, 1 => 30, 2 => 31, _ => 40 };
            var glyph = "";
            var categoryIndex = Math.Clamp(quickDecorCategoryCombo.SelectedIndex, 0, quickDecorCategories.Length - 1);
            var options = quickDecorByCategory[quickDecorCategories[categoryIndex]];
            var presetIndex = Math.Clamp(quickDecorPresetCombo.SelectedIndex, 0, Math.Max(0, options.Length - 1));
            var presetName = options[presetIndex];
            var isOtherCategory = string.Equals(quickDecorCategories[categoryIndex], "其他", StringComparison.Ordinal);
            var waveCurve = isOtherCategory
                ? (string.Equals(presetName, "锯齿", StringComparison.Ordinal) ? 8 : 7)
                : -1;
            if (kind != 40 && !isOtherCategory && !string.Equals(presetName, "默认形状", StringComparison.Ordinal))
                glyph = presetName;
            var baseStyle = style.Normalized();
            var quickStyle = kind is 30 or 31
                ? baseStyle with
                {
                    Kind = kind,
                    Direction = Math.Clamp(style.Direction, 0, 4),
                    Curve = waveCurve >= 0 ? waveCurve : 0,
                    BgWaveDensity = quickWaveDensity,
                    BgAmpBefore = quickWaveAmpBefore,
                    BgAmpAfter = quickWaveAmpAfter,
                    Opacity = kind == 31 ? quickOpacityValue : baseStyle.Opacity
                }
                : baseStyle with
                {
                    Kind = kind,
                    Curve = waveCurve >= 0 ? waveCurve : 0,
                    BgWaveDensity = quickWaveDensity,
                    BgAmpBefore = quickWaveAmpBefore,
                    BgAmpAfter = quickWaveAmpAfter,
                    Opacity = quickOpacityValue
                };
            // 「其他」分类自带长度/宽度输入，不再要求先点上方通用「应用字号」。
            var effectiveWidthLanes = isOtherCategory ? quickWaveWidthLanes : quickWidthLanes;
            var effectiveHeightBeats = isOtherCategory ? quickWaveLengthBeats : quickHeightBeats;
            return new QuickDecorationPreset(
                kind, glyph, quickStyle, 1.0,
                quickOrderedBox.IsChecked == true, false,
                isOtherCategory ? 1.0 : quickScaleX, isOtherCategory ? 1.0 : quickScaleY,
                effectiveWidthLanes, effectiveHeightBeats,
                quickWidthOrdered, quickFontFamily,
                quickMediaData, quickMediaName, quickMediaTint, quickMediaTintStrength,
                quickRotationValue, quickGlyphMode);
        }
        quickDecorationPresetBuilder = BuildQuickPreset;
        void UpdateQuickDecorSelectionVisuals()
        {
            var typeIndex = Math.Clamp(quickDecorTypeCombo.SelectedIndex, 0, quickDecorTypes.Length - 1);
            var categoryIndex = Math.Clamp(quickDecorCategoryCombo.SelectedIndex, 0, quickDecorCategories.Length - 1);
            var presetIndex = quickDecorPresetCombo.SelectedIndex;
            for (var i = 0; i < quickDecorTypeButtons.Length; i++)
                ApplyChosen(quickDecorTypeButtons[i], i == typeIndex);
            for (var i = 0; i < quickDecorCategoryButtons.Length; i++)
                ApplyChosen(quickDecorCategoryButtons[i], i == categoryIndex);
            foreach (var (index, button) in quickDecorPresetButtons)
                ApplyChosen(button, index == presetIndex);
        }
        void RenderQuickDecorPresetTable()
        {
            var categoryIndex = Math.Clamp(quickDecorCategoryCombo.SelectedIndex, 0, quickDecorCategories.Length - 1);
            var categoryName = quickDecorCategories[categoryIndex];
            var options = quickDecorByCategory[categoryName];
            quickDecorPresetTable.Children.Clear();
            quickDecorPresetButtons.Clear();
            var sections = quickDecorSections.TryGetValue(categoryName, out var grouped)
                ? grouped
                : [("", options)];
            var flatIndex = 0;
            foreach (var (sectionLabel, glyphs) in sections)
            {
                var sectionPanel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 10, 6) };
                if (!string.IsNullOrEmpty(sectionLabel) && sections.Length > 1)
                {
                    sectionPanel.Children.Add(new TextBlock
                    {
                        Text = sectionLabel, FontSize = 10, FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#9FB9CC"))
                    });
                }
                var grid = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var glyph in glyphs)
                {
                    var capturedPreset = flatIndex++;
                    var glyphButton = MakeChoiceButton(glyph, glyph.Length <= 2 ? 13 : 11);
                    glyphButton.MinWidth = 0;
                    glyphButton.MinHeight = 28;
                    glyphButton.Padding = new Thickness(glyph.Length <= 2 ? 7 : 5, 2);
                    AutomationProperties.SetAutomationId(glyphButton,
                        $"VividNotePicker.QuickDecoration.Preset.{capturedPreset}");
                    glyphButton.Click += (_, _) =>
                    {
                        quickDecorPresetCombo.SelectedIndex = capturedPreset;
                        foreach (var (index, button) in quickDecorPresetButtons)
                            ApplyChosen(button, index == capturedPreset);
                        QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
                    };
                    grid.Children.Add(glyphButton);
                    quickDecorPresetButtons.Add((capturedPreset, glyphButton));
                }
                sectionPanel.Children.Add(grid);
                quickDecorPresetTable.Children.Add(sectionPanel);
            }
            UpdateQuickDecorSelectionVisuals();
        }
        void RefreshQuickDecorPresets()
        {
            var typeIndex = Math.Clamp(quickDecorTypeCombo.SelectedIndex, 0, quickDecorTypes.Length - 1);
            var wasSyncing = quickDecorSyncing;
            quickDecorSyncing = true;
            try
            {
                quickDecorCategoryCombo.IsEnabled = true;
                quickDecorRow.IsVisible = typeIndex != 3;
                quickMediaPanel.IsVisible = typeIndex == 3;
                var activeCategoryIndex = Math.Clamp(quickDecorCategoryCombo.SelectedIndex, 0, quickDecorCategories.Length - 1);
                var activeOptions = quickDecorByCategory[quickDecorCategories[activeCategoryIndex]];
                quickDecorPresetCombo.ItemsSource = activeOptions;
                if (quickDecorPresetCombo.SelectedIndex < 0 ||
                    quickDecorPresetCombo.SelectedIndex >= activeOptions.Length)
                    quickDecorPresetCombo.SelectedIndex = 0;
                RenderQuickDecorPresetTable();
                quickWavePanel.IsVisible = typeIndex != 3 &&
                    string.Equals(quickDecorCategories[activeCategoryIndex], "其他", StringComparison.Ordinal);
                quickShapePanel.IsVisible = typeIndex is 1 or 2;
                if (typeIndex is 1 or 2)
                {
                    var isBasic = activeCategoryIndex == 0;
                    for (var i = 0; i < quickShapeButtons.Length; i++)
                    {
                        ApplyChosen(quickShapeButtons[i], isBasic && style.Direction == i);
                        quickShapeButtons[i].IsEnabled = isBasic;
                    }
                }
                UpdateQuickDecorSelectionVisuals();
            }
            finally { quickDecorSyncing = wasSyncing; }
        }
        quickDecorTypeCombo.SelectionChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            var typeIndex = Math.Clamp(quickDecorTypeCombo.SelectedIndex, 0, quickDecorTypes.Length - 1);
            var kind = typeIndex switch { 0 => 10, 1 => 30, 2 => 31, _ => 40 };
            // Drive the main palette's active kind as well, so the color grid,
            // background options and mask/tint shape buttons reflect the quick
            // decoration type instead of staying stuck on the previous kind.
            style = style.Normalized() with
            {
                Kind = kind,
                Direction = kind is 30 or 31 ? Math.Clamp(style.Direction, 0, 4) : style.Direction,
                Opacity = kind is 10 or 31 or 40 ? quickOpacityValue : style.Opacity
            };
            NormalizeState();
            NotifyChanged();
            RefreshQuickDecorPresets();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickDecorCategoryCombo.SelectionChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            RefreshQuickDecorPresets();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickDecorPresetCombo.SelectionChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            UpdateQuickDecorSelectionVisuals();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickOrderedBox.IsCheckedChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            quickDecorSyncing = true;
            try
            {
                if (quickOrderedBox.IsChecked == true) quickFreeBox.IsChecked = false;
                else if (quickFreeBox.IsChecked != true) quickFreeBox.IsChecked = true;
            }
            finally { quickDecorSyncing = false; }
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickFreeBox.IsCheckedChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            quickDecorSyncing = true;
            try
            {
                if (quickFreeBox.IsChecked == true) quickOrderedBox.IsChecked = false;
                else if (quickOrderedBox.IsChecked != true) quickOrderedBox.IsChecked = true;
            }
            finally { quickDecorSyncing = false; }
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickWidthOrderedBox.IsCheckedChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            quickWidthOrdered = quickWidthOrderedBox.IsChecked == true;
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickFontCombo.SelectionChanged += (_, _) =>
        {
            if (quickDecorSyncing) return;
            var fontIndex = Math.Clamp(quickFontCombo.SelectedIndex, 0, quickFontFamilies.Count - 1);
            quickFontFamily = quickFontFamilies[fontIndex];
            // Picking a real font should be immediately visible: if the current
            // decoration is still using the basic shape / default preset, switch
            // the preset category to uppercase letters so the selected font is
            // rendered by the ghost right away.
            if (!string.IsNullOrEmpty(quickFontFamily) &&
                Math.Clamp(quickDecorCategoryCombo.SelectedIndex, 0, quickDecorCategories.Length - 1) == 0)
            {
                quickDecorSyncing = true;
                try
                {
                    quickDecorCategoryCombo.SelectedIndex = Array.IndexOf(quickDecorCategories, "大写字母");
                    quickDecorPresetCombo.SelectedIndex = 0;
                }
                finally { quickDecorSyncing = false; }
                RefreshQuickDecorPresets();
            }
            UpdateQuickFontPreview();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickHanApply.Click += (_, _) =>
        {
            var inputText = quickHanInput.Text ?? string.Empty;
            var characters = new List<string>();
            if (quickWholeTextBox.IsChecked == true)
            {
                // The entire typed phrase is one glyph decoration (spaces are
                // collapsed at the edges only, internal spaces are preserved).
                var whole = inputText.Trim();
                if (whole.Length > 0) characters.Add(whole);
            }
            else
            {
                // Split by Unicode text elements so emoji ZWJ sequences,
                // surrogate pairs and combining marks become one glyph each.
                var enumerator = StringInfo.GetTextElementEnumerator(inputText);
                while (enumerator.MoveNext())
                {
                    var item = enumerator.GetTextElement();
                    if (string.IsNullOrWhiteSpace(item)) continue;
                    if (!characters.Contains(item)) characters.Add(item);
                }
            }
            if (characters.Count == 0) return;
            quickDecorByCategory["自定义文字"] = characters.ToArray();
            quickDecorSyncing = true;
            try
            {
                quickDecorTypeCombo.SelectedIndex = 0;
                quickDecorCategoryCombo.SelectedIndex = Array.IndexOf(quickDecorCategories, "自定义文字");
                style = style.Normalized() with { Kind = 10, Opacity = quickOpacityValue };
            }
            finally { quickDecorSyncing = false; }
            NormalizeState();
            NotifyChanged();
            RefreshQuickDecorPresets();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        quickMediaSetter = (name, data) =>
        {
            quickMediaName = name;
            quickMediaData = data;
            quickMediaNameText.Text = $"已选择：{name}";
            quickMediaPathBox.Text = "";
            quickDecorSyncing = true;
            try
            {
                quickDecorTypeCombo.SelectedIndex = 3;
                style = style.Normalized() with { Kind = 40, Opacity = quickOpacityValue };
            }
            finally { quickDecorSyncing = false; }
            NormalizeState();
            NotifyChanged();
            RefreshQuickDecorPresets();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        };
        RefreshQuickDecorPresets();
        quickDecorButton.Click += (_, _) => QuickDecorationPreviewRequested?.Invoke(BuildQuickPreset());

        Control BuildStandardPresetPanel(string automationPrefix)
        {
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new TextBlock
            {
                Text = "MalodyV 可识别的标准 note（单轨单键 / 长条 / bumper / 严判bumper / 单轨地雷 / bumper地雷）",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
                TextWrapping = TextWrapping.Wrap
            });
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            for (var i = 0; i < UsablePresets.Length; i++)
            {
                var preset = UsablePresets[i];
                var button = MakeChoiceButton(preset.Label, 11);
                AutomationProperties.SetAutomationId(button, $"VividNotePicker.{automationPrefix}.{i}");
                var captured = preset;
                button.Click += (_, _) =>
                {
                    style = new VividNoteStyle(captured.Width, captured.Strict, captured.Mine, captured.Hold)
                    {
                        Kind = captured.Kind,
                        Color = captured.Color
                    }.Normalized();
                    NormalizeState();
                    NotifyChanged();
                };
                usableButtons.Add(button);
                wrap.Children.Add(button);
            }
            panel.Children.Add(wrap);
            return panel;
        }

        // ---------- 标准 note 标签页 ----------
        usablePanel = new StackPanel { Spacing = 6 };
        usablePanel.Children.Add(BuildStandardPresetPanel("Usable"));

        // ---------- 其他 note 标签页（同时显示标准 note，避免来回切换） ----------
        morePanel = new StackPanel { Spacing = 6, IsVisible = false };
        morePanel.Children.Add(BuildStandardPresetPanel("MoreStandard"));
        morePanel.Children.Add(new TextBlock
        {
            Text = "其他 note：划键 / EX / 背景装饰，以及可组合的宽度/严判/地雷选项（导出时按规则转化为 MalodyV 可用音符）",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var kindRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (kind, label, id) in new[]
                 {
                     (0, "单键", "Single"),
                     (2, "长条", "Hold"),
                     (1, "bumper", "Bumper"),
                     (11, "长条bumper", "LongBumper"),
                     (12, "单键bumper", "SingleBumper"),
                     (13, "flick划键", "Flick"),
                     (9, "EX发光键", "Ex"),
                     (10, "背景装饰", "Background"),
                     (30, "轨道遮蔽", "TrackMask"),
                     (31, "轨道染色", "TrackTint")
                 })
        {
            var button = MakeChoiceButton(label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Kind.{id}");
            ToolTip.SetTip(button, kind switch
            {
                2 => "长条 / Hold（可跨 1–4 轨）",
                1 => "bumper（2/3/4 轨）",
                11 => "长条bumper：垂直扩展 bumper，期间需要连打；导出为普通长条",
                12 => "单键bumper：只占 1 轨的 bumper；导出为普通单键",
                13 => "flick 划键：可选择 ← → ↑ ↓ 方向与跨度；导出为普通单键",
                9 => "EX 发光键：默认亮橙色，可换色；导出为严判 bumper",
                10 => "背景装饰：长条式半透明虚化层，可拼贴、不参与重叠；导出删除",
                30 => "轨道遮蔽：单击放置当前分度一整格，隐藏该格轨道/小节线/底板/频谱图；方向按钮选择方形/斜切A/斜切B/四角",
                31 => "轨道染色：单击放置当前分度一整格的半透明轨道染色区域；颜色取当前 Note 颜色",
                _ => "单键芯片（可跨 1–4 轨）"
            });
            var capturedKind = kind;
            button.Click += (_, _) => SelectKind(capturedKind);
            kindButtons[kind] = button;
            kindRow.Children.Add(button);
        }
        morePanel.Children.Add(kindRow);
        // 脚本效果 Note：简化成「预设 + 幅度/时间/曲线/恢复」四个直白参数。
        // 不再要求手写 "类型|幅度=...;时间=..." 长脚本；放下 Note 后在编辑页立即生效。
        scriptPanel.Children.Add(new TextBlock
        {
            Text = "脚本效果 Note：选预设 → 调参数 → 点「应用脚本效果」；放置后在编辑页始终生效，无需额外开关。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var scriptPresetNames = new[] { "区域倒转", "单轨静止", "扩大视角", "音符横向移动", "滤镜:黑白", "滤镜:反色", "滤镜:霓虹" };
        var scriptPresetCombo = new LumaComboBox
        {
            ItemsSource = scriptPresetNames, FontSize = 11, MinHeight = 30, Width = 190,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        AutomationProperties.SetAutomationId(scriptPresetCombo, "VividNotePicker.Script.Preset");
        var scriptParamRow = new WrapPanel { Orientation = Orientation.Horizontal };
        TextBox MakeScriptParamBox(string value, string id, double width = 50)
        {
            var box = new TextBox { Width = width, Height = 26, FontSize = 11, Text = value, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(box, id);
            return box;
        }
        scriptParamRow.Children.Add(new TextBlock { Text = "幅度", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
        var scriptAmpBox = MakeScriptParamBox("1", "VividNotePicker.Script.Amplitude");
        scriptParamRow.Children.Add(scriptAmpBox);
        scriptParamRow.Children.Add(new TextBlock { Text = "时间", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
        var scriptTimeBox = MakeScriptParamBox("0.5", "VividNotePicker.Script.Time");
        scriptParamRow.Children.Add(scriptTimeBox);
        scriptParamRow.Children.Add(new TextBlock { Text = "曲线", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
        var scriptCurveCombo = new LumaComboBox
        {
            ItemsSource = VividNoteStyle.ArcCurveTypes, FontSize = 10, MinHeight = 26, Width = 68,
            HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = 0
        };
        AutomationProperties.SetAutomationId(scriptCurveCombo, "VividNotePicker.Script.Curve");
        scriptParamRow.Children.Add(scriptCurveCombo);
        scriptParamRow.Children.Add(new TextBlock { Text = "恢复秒", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) });
        var scriptRestoreBox = MakeScriptParamBox("0", "VividNotePicker.Script.Restore");
        scriptParamRow.Children.Add(scriptRestoreBox);
        scriptPanel.Children.Add(scriptPresetCombo);
        scriptPanel.Children.Add(scriptParamRow);
        string BuildScriptFromControls()
        {
            var amp = double.TryParse(scriptAmpBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.IsFinite(a) ? Math.Clamp(a, 0.05, 4) : 1;
            var time = double.TryParse(scriptTimeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && double.IsFinite(t) ? Math.Clamp(t, 0.05, 16) : 0.5;
            var restore = double.TryParse(scriptRestoreBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && double.IsFinite(r) ? Math.Clamp(r, 0, 60) : 0;
            var curve = VividNoteStyle.ArcCurveTypes[Math.Clamp(scriptCurveCombo.SelectedIndex, 0, VividNoteStyle.ArcCurveTypes.Length - 1)];
            return $"{scriptPresetNames[Math.Clamp(scriptPresetCombo.SelectedIndex, 0, scriptPresetNames.Length - 1)]}|幅度={amp:0.###};时间={time:0.###};曲线={curve};恢复={restore:0.###}";
        }
        void ApplyScriptSelection()
        {
            var script = BuildScriptFromControls();
            scriptBox.Text = script;
            style = style with { Kind = 50, ScriptEffect = script };
            NormalizeState();
            NotifyChanged();
            QuickDecorationOptionsChanged?.Invoke(BuildQuickPreset());
        }
        scriptPresetCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            // 选预设即给出合理默认值，再点应用（或直接放置）即可。
            var defaults = scriptPresetCombo.SelectedIndex switch
            {
                2 => (1.35, 0.5, 2.0), 3 => (1.0, 1.0, 2.0), _ => (1.0, 0.5, 0.0)
            };
            scriptAmpBox.Text = defaults.Item1.ToString("0.###", CultureInfo.InvariantCulture);
            scriptTimeBox.Text = defaults.Item2.ToString("0.###", CultureInfo.InvariantCulture);
            scriptRestoreBox.Text = defaults.Item3.ToString("0.###", CultureInfo.InvariantCulture);
            scriptCurveCombo.SelectedIndex = scriptPresetCombo.SelectedIndex == 1 || scriptPresetCombo.SelectedIndex >= 4 ? 1 : 0;
            ApplyScriptSelection();
        };
        scriptBox.IsVisible = false;
        AutomationProperties.SetAutomationId(scriptBox, "VividNotePicker.Script.Effect");
        var applyScriptButton = MakeChoiceButton("应用脚本效果", 11);
        AutomationProperties.SetAutomationId(applyScriptButton, "VividNotePicker.Script.Apply");
        applyScriptButton.Click += (_, _) => ApplyScriptSelection();
        scriptPanel.Children.Add(applyScriptButton);
        scriptPanel.Children.Add(new TextBlock
        {
            Text = "脚本 Note 的起点→终点拍 = 效果持续时间。幅度：视角缩放倍数 / 横向移动轨数（1=1轨）；时间(秒)：缓入时长，横向移动时为一个完整摆动周期；曲线：缓入/缓出曲线；恢复(秒)：到终点后平滑恢复的时长（0=结束时立刻还原）。效果仅在播放头进入该拍范围时生效。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        // 脚本效果 Note 已删除：脚本移到 Timing → 风味4K 标签页，不再作为 Note 放置。

        // ---------- 轨道类标签页（4KSP 音弧 / 天键 / 超界与轨道实验） ----------
        trackPanel = new StackPanel { Spacing = 6, IsVisible = false };
        var trackDecorPanel = new StackPanel { Spacing = 6 };
        var trackOobPanel = new StackPanel { Spacing = 6 };
        var trackAdvancedPanel = new StackPanel { Spacing = 6 };
        // ---------- SDVX (Luma-only) note kinds ----------
        var sdvxKindRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var sdvxHint = new TextBlock
        {
            Text = "SDVX 音符（Luma 专属）：音弧=模拟激光（B 曲线，默认蓝色、按所选颜色；不导出 MalodyV）；大音符=左右 FX 橙键（默认橙色；导出为两轨 bumper / 两轨长条）。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        };
        trackAdvancedPanel.Children.Add(sdvxHint);
        var sdvxArcButton = MakeChoiceButton("SDVX 音弧", 11);
        AutomationProperties.SetAutomationId(sdvxArcButton, "VividNotePicker.Kind.SdvxArc");
        ToolTip.SetTip(sdvxArcButton, "SDVX 音弧（模拟激光）：按住拖动，松开位置即终点；默认 1/2 轨宽；B 曲线");
        sdvxArcButton.Click += (_, _) => SelectKind(20);
        kindButtons[20] = sdvxArcButton;
        sdvxKindRow.Children.Add(sdvxArcButton);
        var sdvxBigButton = MakeChoiceButton("SDVX 大音符 FX（跨两轨橙）", 11);
        AutomationProperties.SetAutomationId(sdvxBigButton, "VividNotePicker.Kind.SdvxBig");
        ToolTip.SetTip(sdvxBigButton, "SDVX 大音符（FX）：左右各跨两轨的橙色音符；点击放置，向上拖可拉成长条");
        sdvxBigButton.Click += (_, _) => SelectKind(21);
        kindButtons[21] = sdvxBigButton;
        sdvxKindRow.Children.Add(sdvxBigButton);
        var arcButton = MakeChoiceButton("Arc 音弧（多曲线）", 11);
        AutomationProperties.SetAutomationId(arcButton, "VividNotePicker.Kind.Arc");
        ToolTip.SetTip(arcButton, "Arcive 音弧：与 SDVX 音弧同交互，可选 B / S / SO / SI / SOSO / SISI / SISO / SOSI 曲线");
        arcButton.Click += (_, _) => SelectKind(22);
        kindButtons[22] = arcButton;
        sdvxKindRow.Children.Add(arcButton);
        var skyButton = MakeChoiceButton("天键（任意 X）", 11);
        AutomationProperties.SetAutomationId(skyButton, "VividNotePicker.Kind.Sky");
        ToolTip.SetTip(skyButton, "天键：可在 4 轨内任意 X 放置的单键；只有完全同拍同 X 同宽才算重叠");
        skyButton.Click += (_, _) => SelectKind(23);
        kindButtons[23] = skyButton;
        sdvxKindRow.Children.Add(skyButton);
        trackAdvancedPanel.Children.Add(sdvxKindRow);

        sdvxPanel = new StackPanel { Spacing = 4, IsVisible = false };
        sdvxPanel.Children.Add(new TextBlock
        {
            Text = "SDVX 音符选项（放置后选中音符再改色/音效会立即应用；预览与实时音效可在编辑界面关闭）",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        sdvxFreeBox = new CheckBox { Content = "任意位置放置（关闭：吸附 8 个半轨槽，4 轨可放 8 个相邻音弧）", FontSize = 11 };
        sdvxOobBox = new CheckBox { Content = "允许超界放置（无视 4 轨左右边界）", FontSize = 11 };
        sdvxSeamlessBox = new CheckBox { Content = "无缝连接（从选中/鼠标附近音弧的终点接续；仅 Luma 生效）", FontSize = 11 };
        sdvxSoundBox = new CheckBox { Content = "播放 Key 音（关闭：静音）", FontSize = 11 };
        sdvxPreviewBox = new CheckBox { Content = "在编辑界面显示 SDVX 音符预览", FontSize = 11, IsChecked = true };
        sdvxLiveFxBox = new CheckBox { Content = "实时音频效果作用于音乐（播放时按音符位置实时滤波/增益）", FontSize = 11, IsChecked = true };
        AutomationProperties.SetAutomationId(sdvxFreeBox, "VividNotePicker.Sdvx.Free");
        AutomationProperties.SetAutomationId(sdvxOobBox, "VividNotePicker.Sdvx.Oob");
        AutomationProperties.SetAutomationId(sdvxSeamlessBox, "VividNotePicker.Sdvx.Seamless");
        AutomationProperties.SetAutomationId(sdvxSoundBox, "VividNotePicker.Sdvx.Sound");
        AutomationProperties.SetAutomationId(sdvxPreviewBox, "VividNotePicker.Sdvx.Preview");
        AutomationProperties.SetAutomationId(sdvxLiveFxBox, "VividNotePicker.Sdvx.LiveFx");
        sdvxFreeBox.IsCheckedChanged += (_, _) => { if (syncing) return; style = style with { SdvxFreePlacement = sdvxFreeBox.IsChecked == true }; NormalizeState(); NotifyChanged(); };
        sdvxOobBox.IsCheckedChanged += (_, _) => { if (syncing) return; style = style with { SdvxOutOfBounds = sdvxOobBox.IsChecked == true }; NormalizeState(); NotifyChanged(); };
        sdvxSeamlessBox.IsCheckedChanged += (_, _) => { if (syncing) return; style = style with { SdvxSeamless = sdvxSeamlessBox.IsChecked == true }; NormalizeState(); NotifyChanged(); };
        sdvxSoundBox.IsCheckedChanged += (_, _) => { if (syncing) return; style = style with { PlaySound = sdvxSoundBox.IsChecked == true }; NormalizeState(); NotifyChanged(); };
        sdvxPreviewBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            SdvxPreviewToggleRequested?.Invoke(sdvxPreviewBox.IsChecked == true);
        };
        sdvxPanel.Children.Add(sdvxFreeBox);
        sdvxPanel.Children.Add(sdvxOobBox);
        sdvxPanel.Children.Add(sdvxSeamlessBox);
        sdvxPanel.Children.Add(sdvxSoundBox);
        sdvxPanel.Children.Add(sdvxPreviewBox);
        sdvxLiveFxBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            LumaChart.Avalonia.Audio.SdvxEffectRuntimeState.Enabled = sdvxLiveFxBox.IsChecked == true;
        };
        sdvxPanel.Children.Add(sdvxLiveFxBox);

        // SDVX arc width (lanes) — default 0.5 lane. Hidden for big notes:
        // SDVX big notes have no width concept (always span two lanes).
        sdvxWidthRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        sdvxWidthRow.Children.Add(new TextBlock { Text = "音弧宽度", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        sdvxWidthCombo.ItemsSource = new[] { "0.25 轨", "0.5 轨（默认）", "0.75 轨", "1 轨", "1.5 轨", "2 轨" };
        sdvxWidthCombo.FontSize = 11;
        sdvxWidthCombo.Width = 150;
        AutomationProperties.SetAutomationId(sdvxWidthCombo, "VividNotePicker.Sdvx.Width");
        sdvxWidthCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var widths = new[] { 0.25, 0.5, 0.75, 1.0, 1.5, 2.0 };
            style = style with { SdvxWidthLanes = widths[Math.Clamp(sdvxWidthCombo.SelectedIndex, 0, widths.Length - 1)] };
            NormalizeState();
            NotifyChanged();
        };
        sdvxWidthRow.Children.Add(sdvxWidthCombo);
        sdvxPanel.Children.Add(sdvxWidthRow);
        arcCurveRow.Children.Add(new TextBlock { Text = "弧线类型", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        arcCurveCombo.ItemsSource = VividNoteStyle.ArcCurveTypes;
        arcCurveCombo.FontSize = 11;
        arcCurveCombo.Width = 150;
        AutomationProperties.SetAutomationId(arcCurveCombo, "VividNotePicker.Arc.Curve");
        arcCurveCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var curves = VividNoteStyle.ArcCurveTypes;
            style = style with { SdvxCurveType = curves[Math.Clamp(arcCurveCombo.SelectedIndex, 0, curves.Length - 1)] };
            NormalizeState();
            NotifyChanged();
        };
        arcCurveRow.Children.Add(arcCurveCombo);
        sdvxPanel.Children.Add(arcCurveRow);

        // SDVX note opacity (default 50%) — square style.
        var sdvxOpacityRow = new WrapPanel { Orientation = Orientation.Horizontal };
        sdvxOpacityRow.Children.Add(new TextBlock { Text = "不透明度", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        var opacityValues = new[] { 25, 50, 75, 100 };
        for (var i = 0; i < opacityValues.Length; i++)
        {
            var value = opacityValues[i];
            var button = MakeChoiceButton($"{value}%", 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Sdvx.Opacity.{value}");
            button.Click += (_, _) => { style = style with { SdvxOpacity = value }; NormalizeState(); NotifyChanged(); };
            sdvxOpacityButtons[i] = button;
            sdvxOpacityRow.Children.Add(button);
        }
        sdvxPanel.Children.Add(sdvxOpacityRow);

        // Special audio effects: one multi-select surface. Clicking effect buttons
        // toggles bits in SdvxEffectMask; selected effects are combined (OR), never
        // replaced by a separate "primary effect" dropdown.
        sdvxPanel.Children.Add(new TextBlock
        {
            Text = "特殊音频效果（多选：点选/取消，多个效果同时叠加生效）",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            TextWrapping = TextWrapping.Wrap
        });
        sdvxPanel.Children.Add(sdvxEffectTogglePanel);
        var clearCombo = new Button { Content = "清空全部效果", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(clearCombo);
        AutomationProperties.SetAutomationId(clearCombo, "VividNotePicker.Sdvx.EffectClear");
        clearCombo.Click += (_, _) => { style = style with { SdvxEffectMask = 0, SdvxEffect = 0 }; NormalizeState(); NotifyChanged(); };
        sdvxPanel.Children.Add(clearCombo);
        var sdvxComboHint = new TextBlock { FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#FFD2E6")), TextWrapping = TextWrapping.Wrap };
        sdvxPanel.Children.Add(sdvxComboHint);
        // Keep the current selection visible as a clear line; NormalizeState fills it.
        sdvxPanel.Tag = sdvxComboHint;
        var sdvxStrengthRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        sdvxStrengthRow.Children.Add(new TextBlock { Text = "音效强度", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        sdvxStrengthCombo.ItemsSource = new[] { "50%", "100%（默认）", "150%", "200%" };
        sdvxStrengthCombo.FontSize = 11;
        sdvxStrengthCombo.Width = 130;
        AutomationProperties.SetAutomationId(sdvxStrengthCombo, "VividNotePicker.Sdvx.Strength");
        sdvxStrengthCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var strengths = new[] { 50, 100, 150, 200 };
            style = style with { SdvxEffectStrength = strengths[Math.Clamp(sdvxStrengthCombo.SelectedIndex, 0, strengths.Length - 1)] };
            NormalizeState();
            NotifyChanged();
        };
        sdvxStrengthRow.Children.Add(sdvxStrengthCombo);
        sdvxPanel.Children.Add(sdvxStrengthRow);
        sdvxPanel.Children.Add(new TextBlock
        {
            Text = "SDVX 实时音频：FX 长条在按住期间对音乐施加 LPF/HPF/BPF/PEAK 滤波；激光按音弧持续区间施加增益/PEAK 扫频；Slam/FX SFX 在起点施加短促增益/滤波冲击。播放时实时生效（需开启播放）；关闭下方开关即旁路。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var sdvxEffectRow2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        sdvxEffectRow2.Children.Add(new TextBlock { Text = "音效说明", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), VerticalAlignment = VerticalAlignment.Top });
        sdvxEffectHint.FontSize = 10;
        sdvxEffectHint.Foreground = new SolidColorBrush(Color.Parse("#FFD2E6"));
        sdvxEffectHint.TextWrapping = TextWrapping.Wrap;
        sdvxEffectHint.MaxWidth = 250;
        sdvxEffectRow2.Children.Add(sdvxEffectHint);
        sdvxPanel.Children.Add(sdvxEffectRow2);

        // SDVX quick colors: default blue/red for arcs, orange for FX.
        var sdvxColorRow = new WrapPanel { Orientation = Orientation.Horizontal };
        sdvxColorRow.Children.Add(new TextBlock { Text = "SDVX 颜色", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        foreach (var (label, color, id) in new[]
                 {
                     ("蓝", "#3EC7FF", "Blue"),
                     ("红", "#FF5C68", "Red"),
                     ("橙", "#FF9A2E", "Orange"),
                     ("紫", "#C49CFF", "Purple")
                 })
        {
            var button = MakeChoiceButton(label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Sdvx.Color.{id}");
            var captured = (string?)color;
            button.Click += (_, _) => { style = style with { Color = captured }; NormalizeState(); NotifyChanged(); };
            sdvxColorButtons.Add(button);
            sdvxColorRow.Children.Add(button);
        }
        sdvxPanel.Children.Add(new TextBlock
        {
            Text = "颜色：" + ColorToolEntryHint,
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        var sdvxCustomRow = new WrapPanel { Orientation = Orientation.Horizontal };
        sdvxCustomColorBox.Width = 105;
        sdvxCustomColorBox.Height = 26;
        sdvxCustomColorBox.FontSize = 11;
        sdvxCustomColorBox.PlaceholderText = "#RRGGBB";
        AutomationProperties.SetAutomationId(sdvxCustomColorBox, "VividNotePicker.Sdvx.Color.CustomBox");
        var sdvxApplyCustom = new Button { Content = "自定义设色", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(sdvxApplyCustom);
        sdvxApplyCustom.Click += (_, _) =>
        {
            var normalized = VividNoteStyle.NormalizeColor(sdvxCustomColorBox.Text);
            if (normalized == null) { sdvxComboHint.Text = "颜色格式无效：请输入 #RRGGBB 或 #AARRGGBB"; return; }
            style = style with { Color = normalized };
            NormalizeState();
            NotifyChanged();
        };
        var sdvxRingToggle = MakeChoiceButton("色彩环 ▾", 11);
        AutomationProperties.SetAutomationId(sdvxRingToggle, "VividNotePicker.Sdvx.Color.RingToggle");
        var sdvxRingPanel = new StackPanel { IsVisible = false, Children = { sdvxColorRing } };
        sdvxRingToggle.Click += (_, _) => sdvxRingPanel.IsVisible = !sdvxRingPanel.IsVisible;
        sdvxColorRing.Height = 128;
        sdvxColorRing.Width = 160;
        sdvxColorRing.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(sdvxColorRing, "VividNotePicker.Sdvx.Color.Ring");
        sdvxColorRing.ColorPicked += color =>
        {
            style = style with { Color = color };
            sdvxCustomColorBox.Text = color;
            NormalizeState();
            NotifyChanged();
        };
        sdvxCustomRow.Children.Add(sdvxCustomColorBox);
        sdvxCustomRow.Children.Add(sdvxApplyCustom);
        sdvxCustomRow.Children.Add(sdvxRingToggle);
        // SDVX 色号/色环输入已迁到「颜色工具」，原控件不再加入音符编辑面板。
        trackAdvancedPanel.Children.Add(sdvxPanel);

        var experimentsPanel = new StackPanel { Spacing = 4 };
        experimentsPanel.Children.Add(new TextBlock
        {
            Text = "4KSP 实验功能（Luma 专属）", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#FFD2E6"))
        });
        oobPlacementBox.Content = "启用超界放置（只显示下方已添加的超界段，不再自动生成全轨道）";
        oobPlacementBox.FontSize = 11;
        AutomationProperties.SetAutomationId(oobPlacementBox, "VividNotePicker.Oob.Enable");
        experimentsPanel.Children.Add(oobPlacementBox);
        AutomationProperties.SetAutomationId(laneDetachBox, "VividNotePicker.Experimental.LaneDetach");
        ToolTip.SetTip(laneDetachBox, "实验性显示/放置：开启后，普通 Note（单键/长条/flick/EX 等）放置时保留鼠标的精确横向位置，不再吸附轨道列；随谱面保存。");
        laneDetachBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            LaneDetachRequested?.Invoke(laneDetachBox.IsChecked == true);
        };
        experimentsPanel.Children.Add(laneDetachBox);
        AutomationProperties.SetAutomationId(hideOobLabelsBox, "VividNotePicker.Oob.HideLabels");
        ToolTip.SetTip(hideOobLabelsBox, "隐藏每条超界轨道上方的「超界 -1 / 超界 5」提示文字；轨道框、分度线与放置功能不受影响。随谱面保存。");
        hideOobLabelsBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            HideOobLabelsRequested?.Invoke(hideOobLabelsBox.IsChecked == true);
        };
        experimentsPanel.Children.Add(hideOobLabelsBox);
        AutomationProperties.SetAutomationId(hideVerticalGuidesBox, "VividNotePicker.HideVerticalGuides");
        ToolTip.SetTip(hideVerticalGuidesBox, "编辑器全局显示：隐藏主轨各轨道之间的竖直分隔线（外边框保留）；对所有谱面立即生效并记住。");
        hideVerticalGuidesBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            HideVerticalGuidesRequested?.Invoke(hideVerticalGuidesBox.IsChecked == true);
        };
        experimentsPanel.Children.Add(hideVerticalGuidesBox);
        AutomationProperties.SetAutomationId(notesAboveMaskBox, "VividNotePicker.NotesAboveMask");
        ToolTip.SetTip(notesAboveMaskBox, "开启（默认）：普通/装饰 Note 绘制在遮蔽与染色 Note 之上，不会被遮蔽盖住；关闭则遮蔽/染色层盖在 Note 上方。随谱面保存。");
        notesAboveMaskBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            NotesAboveMaskRequested?.Invoke(notesAboveMaskBox.IsChecked == true);
        };
        experimentsPanel.Children.Add(notesAboveMaskBox);
        experimentsPanel.Children.Add(new TextBlock
        {
            Text = "添加超界段（位置 + 拍数范围：xx拍到xx拍）", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#FFD2E6"))
        });
        var oobAddPanel = new StackPanel { Spacing = 4 };
        var oobSideColsRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,6,*,6,Auto"),
            MinWidth = 0
        };
        oobLeftCombo.ItemsSource = new[] { "左侧", "右侧" };
        oobLeftCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        oobLeftCombo.FontSize = 11; oobLeftCombo.MinHeight = 32;
        AutomationProperties.SetAutomationId(oobLeftCombo, "VividNotePicker.Oob.NewSide");
        Grid.SetColumn(oobLeftCombo, 0);
        oobSideColsRow.Children.Add(oobLeftCombo);
        // 1..10 standard tracks per side; each standard track can be split
        // into four quarter-width OOB tracks (40 per side).
        oobRightCombo.ItemsSource = Enumerable.Range(1, 10).Select(n => "第" + n + "轨").ToArray();
        oobRightCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        oobRightCombo.FontSize = 11; oobRightCombo.MinHeight = 32;
        AutomationProperties.SetAutomationId(oobRightCombo, "VividNotePicker.Oob.NewPosition");
        ToolTip.SetTip(oobRightCombo, "标准超界轨位置（1–10）：第1轨最靠近主轨，第10轨最远；每轨可再分4个1/4槽位");
        Grid.SetColumn(oobRightCombo, 2);
        oobSideColsRow.Children.Add(oobRightCombo);
        oobAddButton.Content = "＋添加超界段";
        ApplyButtonBase(oobAddButton);
        oobAddButton.FontSize = 11;
        oobAddButton.MinHeight = 32;
        oobAddButton.Padding = new Thickness(8, 4);
        AutomationProperties.SetAutomationId(oobAddButton, "VividNotePicker.Oob.Add");
        oobAddButton.Click += (_, _) => AddOobTrackFromInputs();
        Grid.SetColumn(oobAddButton, 4);
        oobSideColsRow.Children.Add(oobAddButton);
        var oobPointsRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,6,Auto,6,*"),
            MinWidth = 0
        };
        oobStartBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        oobStartBox.FontSize = 11; oobStartBox.MinHeight = 32;
        oobStartBox.PlaceholderText = "起点拍 如 234,1/2";
        AutomationProperties.SetAutomationId(oobStartBox, "VividNotePicker.Oob.NewStart");
        Grid.SetColumn(oobStartBox, 0);
        oobPointsRow.Children.Add(oobStartBox);
        var oobPointsArrow = new TextBlock { Text = "→", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(oobPointsArrow, 2);
        oobPointsRow.Children.Add(oobPointsArrow);
        oobEndBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        oobEndBox.FontSize = 11; oobEndBox.MinHeight = 32;
        oobEndBox.PlaceholderText = "终点拍 如 234.5";
        AutomationProperties.SetAutomationId(oobEndBox, "VividNotePicker.Oob.NewEnd");
        Grid.SetColumn(oobEndBox, 4);
        oobPointsRow.Children.Add(oobEndBox);
        var oobQuarterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        oobQuarterRow.Children.Add(new TextBlock { Text = "槽位", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        oobSubColumnCombo.ItemsSource = new[] { "1/4", "2/4", "3/4", "4/4" };
        oobSubColumnCombo.SelectedIndex = 0; oobSubColumnCombo.Width = 76; oobSubColumnCombo.FontSize = 11;
        AutomationProperties.SetAutomationId(oobSubColumnCombo, "VividNotePicker.Oob.NewSubColumn");
        ToolTip.SetTip(oobSubColumnCombo, "在标准超界轨内部的1/4槽位（从外侧向主轨方向按时间轴X递增排列）");
        oobQuarterRow.Children.Add(oobSubColumnCombo);
        oobQuarterRow.Children.Add(new TextBlock { Text = "宽度", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        oobWidthCombo.ItemsSource = new[] { "1/4", "1/2", "3/4", "1" };
        oobWidthCombo.SelectedIndex = 3; oobWidthCombo.Width = 76; oobWidthCombo.FontSize = 11;
        AutomationProperties.SetAutomationId(oobWidthCombo, "VividNotePicker.Oob.NewWidth");
        ToolTip.SetTip(oobWidthCombo, "超界轨道宽度（1/4、1/2、3/4、1个标准轨）；1/4为最小单位");
        oobQuarterRow.Children.Add(oobWidthCombo);
        oobSubColumnCombo.SelectionChanged += (_, _) =>
            OobNewTrackSettingsChanged?.Invoke(OobNewSubColumn, OobNewWidthQuarters);
        oobWidthCombo.SelectionChanged += (_, _) =>
            OobNewTrackSettingsChanged?.Invoke(OobNewSubColumn, OobNewWidthQuarters);
        oobAddPanel.Children.Add(oobSideColsRow);
        oobAddPanel.Children.Add(oobPointsRow);
        oobAddPanel.Children.Add(oobQuarterRow);
        experimentsPanel.Children.Add(oobAddPanel);
        experimentsPanel.Children.Add(new TextBlock
        {
            Text = "已添加的超界段（每条只画所选位置的单条虚影轨道；超界轨道内画轨道框+小节线，轨道外不画任何东西）：",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        experimentsPanel.Children.Add(oobTrackListPanel);
        var oobPasteButton = MakeChoiceButton("轨道粘贴（当前红线位置）", 11);
        AutomationProperties.SetAutomationId(oobPasteButton, "VividNotePicker.Oob.PasteAtPlayhead");
        ToolTip.SetTip(oobPasteButton, "先点击任意超界轨道的「复制」，再在这里点击轨道粘贴：把轨道内容与装饰复制到当前红线拍位，并放到相同侧向/轨道位置");
        oobPasteButton.Click += (_, _) => PasteOobTrackAtPlayhead();
        experimentsPanel.Children.Add(oobPasteButton);
        oobTrackStatusText.FontSize = 10;
        oobTrackStatusText.Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"));
        oobTrackStatusText.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(oobTrackStatusText, "VividNotePicker.Oob.Status");
        experimentsPanel.Children.Add(oobTrackStatusText);
        experimentsPanel.Children.Add(new TextBlock
        {
            Text = "时间单位为「拍」：起点拍 → 终点拍，拍号与时间轴左侧拍号一致（从 1 起）；例如 234,1/2 与 234.5 等价，均表示时间轴上的第 234.5 拍。每条记录支持复制、粘贴、槽位/宽度调整；「复制」会连轨道内的 Note、遮蔽与染色一起复制，「轨道粘贴」把整条轨道放到当前红线、相同轨道位置。按 Enter、失焦或点「＋添加超界段」提交，数值随谱面保存。\n1–10 是标准轨道位置，不是数量：左侧第1轨/右侧第1轨最靠近主轨，第10轨最远；每轨可设4个1/4槽位与1/4–1轨宽度，左右各最多40个1/4轨道（加主轨16个，共96个轨道）。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        wideKeyBox.Content = "1-20K 适配（实时切换 1-20K 轨道数，bumper 随轨道数自动左蓝中紫右红）";
        wideKeyBox.FontSize = 11;
        AutomationProperties.SetAutomationId(wideKeyBox, "VividNotePicker.WideKey.Enable");
        var wideRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        wideRow.Children.Add(new TextBlock { Text = "轨道数", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        wideKeyCombo.ItemsSource = Enumerable.Range(1, 20).Select(k => k + "K").ToArray();
        wideKeyCombo.Width = 84; wideKeyCombo.FontSize = 11;
        AutomationProperties.SetAutomationId(wideKeyCombo, "VividNotePicker.WideKey.Count");
        wideRow.Children.Add(wideKeyCombo);
        trackAdvancedPanel.Children.Add(wideKeyBox);
        trackAdvancedPanel.Children.Add(wideRow);
        var distanceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        distanceRow.Children.Add(new TextBlock { Text = "视距大小", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        viewDistanceSlider.Value = 0;
        AutomationProperties.SetAutomationId(viewDistanceSlider, "VividNotePicker.ViewDistance");
        viewDistanceSlider.PropertyChanged += (_, e) =>
        {
            if (syncingExperiments || e.Property != Slider.ValueProperty) return;
            var value = (int)Math.Round(viewDistanceSlider.Value);
            viewDistanceValue.Text = (value >= 0 ? "+" : "") + value + "%";
            ViewDistanceRequested?.Invoke(value);
        };
        distanceRow.Children.Add(viewDistanceSlider);
        distanceRow.Children.Add(viewDistanceValue);
        trackAdvancedPanel.Children.Add(distanceRow);
        trackAdvancedPanel.Children.Add(new TextBlock
        {
            Text = "视距（默认视角升高+拉远）：正值 = 视角升高并拉远，远端拍距压缩、轨道向上方收窄、Note 远处变小，同样高度看到更多拍；负值 = 靠近放大。勾选下方可保留旧版整体缩放。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        viewDistanceLegacyScaleBox.Content = "旧版：视距整体缩放轨道（可选）";
        viewDistanceLegacyScaleBox.FontSize = 11;
        viewDistanceLegacyScaleBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            ViewDistanceModeRequested?.Invoke(viewDistanceLegacyScaleBox.IsChecked == true);
        };
        AutomationProperties.SetAutomationId(viewDistanceLegacyScaleBox, "VividNotePicker.ViewDistance.LegacyScale");
        ToolTip.SetTip(viewDistanceLegacyScaleBox, "关闭（默认）：视角升高+拉远的透视效果（远端压缩、轨道收窄、Note 变小）；开启：保留旧版轨道整体横向缩放，不再有透视");
        trackAdvancedPanel.Children.Add(viewDistanceLegacyScaleBox);
        editorScrollEffectsBox.Content = "编辑器内实现 SV 及 VSM 效果（开启后编辑页预览滚动效果）";
        editorScrollEffectsBox.FontSize = 11;
        editorScrollEffectsBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            EditorScrollEffectsToggleRequested?.Invoke(editorScrollEffectsBox.IsChecked == true);
        };
        AutomationProperties.SetAutomationId(editorScrollEffectsBox, "VividNotePicker.EditorScrollEffects");
        ToolTip.SetTip(editorScrollEffectsBox, "开启后：原生 timing 的 SV（Scroll/Jump）与 4KSP 的 VSM scrollspeed/velocity 效果在编辑页面中按滚动坐标预览；关闭则编辑页保持线性时间轴");
        trackAdvancedPanel.Children.Add(editorScrollEffectsBox);
        subColumnPlacementBox.Content = "实验：16 轨放置（每轨再分 1/4，开启后不能导出）";
        subColumnPlacementBox.FontSize = 11;
        subColumnPlacementBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            SubColumnPlacementRequested?.Invoke(subColumnPlacementBox.IsChecked == true);
        };
        AutomationProperties.SetAutomationId(subColumnPlacementBox, "VividNotePicker.SubColumnPlacement");
        ToolTip.SetTip(subColumnPlacementBox, "实验功能：4 条轨道各分成 4 个放置槽（共 16 轨），用于 Luma 内编辑和预览自动游玩；启用后该谱面不能导出 MalodyV 包");
        trackAdvancedPanel.Children.Add(subColumnPlacementBox);
        // The old "allow horizontal stretch" checkbox is retired from the UI:
        // 16-track placement now always follows the numeric 1..16 width selector,
        // and existing per-note widths keep rendering when 16-track placement is off.
        subColumnStretchBox.IsVisible = false;
        subColumnStretchBox.IsEnabled = false;
        // Width selection scheme: one numeric 1..16 selector (quarter-lane units)
        // plus an optional "apply to selected" action. Width applies to the next
        // placement without selecting anything. Width > 1 no longer requires a
        // separate stretch switch.
        var subPresetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        subPresetRow.Children.Add(new TextBlock
        {
            Text = "放置宽度 (1-16)", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center
        });
        subColumnWidthPreset.ItemsSource = QuarterWidthNumbers;
        subColumnWidthPreset.FontSize = 11;
        subColumnWidthPreset.MinHeight = 30;
        subColumnWidthPreset.Width = 78;
        subColumnWidthPreset.HorizontalAlignment = HorizontalAlignment.Left;
        subColumnWidthPreset.IsEnabled = false;
        AutomationProperties.SetAutomationId(subColumnWidthPreset, "VividNotePicker.SubColumnWidthPreset");
        ToolTip.SetTip(subColumnWidthPreset, "直接选择数字 1–16（单位 1/4 轨）。无需选中 Note，下一次放置生效；>1 自动横向跨子轨，不依赖额外开关。");
        subPresetRow.Children.Add(subColumnWidthPreset);
        subColumnWidthApplyButton.Content = "应用到选中";
        ApplyButtonBase(subColumnWidthApplyButton);
        subColumnWidthApplyButton.FontSize = 10;
        subColumnWidthApplyButton.IsEnabled = false;
        ToolTip.SetTip(subColumnWidthApplyButton, "把当前数字宽度另写到已选中 Note（只影响这些选中项）");
        AutomationProperties.SetAutomationId(subColumnWidthApplyButton, "VividNotePicker.SubColumnWidthApply");
        subPresetRow.Children.Add(subColumnWidthApplyButton);
        trackAdvancedPanel.Children.Add(subPresetRow);
        void CommitSubColumnWidth(bool applyToSelection)
        {
            if (syncingExperiments) return;
            SubColumnWidthRequested?.Invoke(Math.Clamp(subColumnWidthValue, 1, 16), applyToSelection);
        }
        subColumnWidthPreset.SelectionChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            var index = subColumnWidthPreset.SelectedIndex;
            if (index < 0 || index > 15) return;
            var width = index + 1;
            subColumnWidthValue = width;
            CommitSubColumnWidth(applyToSelection: false);
        };
        subColumnWidthApplyButton.Click += (_, _) => CommitSubColumnWidth(applyToSelection: true);
        void UpdateSubColumnWidthControls()
        {
            var placementOn = subColumnPlacementBox.IsChecked == true;
            subColumnWidthPreset.IsEnabled = placementOn;
            subColumnWidthApplyButton.IsEnabled = placementOn;
        }
        subColumnPlacementBox.IsCheckedChanged += (_, _) => UpdateSubColumnWidthControls();
        // Track-category sub tabs: keep quick decorations, OOB controls and the
        // remaining experiments separate instead of one very long track page.
        trackOobPanel.Children.Add(experimentsPanel);
        trackDecorPanel.Children.Add(quickDecorationPanel);
        var trackSubHost = new StackPanel { Spacing = 6 };
        var trackSubBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var trackSubLabels = new[] { "便捷装饰", "超界", "音弧/实验" };
        var trackSubButtons = new Button[trackSubLabels.Length];
        void ShowTrackSub(int index)
        {
            index = Math.Clamp(index, 0, trackSubLabels.Length - 1);
            trackSubHost.Children.Clear();
            trackSubHost.Children.Add(index switch
            {
                0 => trackDecorPanel,
                1 => trackOobPanel,
                _ => trackAdvancedPanel
            });
            for (var i = 0; i < trackSubButtons.Length; i++)
                if (trackSubButtons[i] != null)
                    trackSubButtons[i].Opacity = i == index ? 1.0 : 0.62;
        }
        for (var i = 0; i < trackSubLabels.Length; i++)
        {
            var subIndex = i;
            var subButton = MakeChoiceButton(trackSubLabels[i], 11);
            AutomationProperties.SetAutomationId(subButton, $"VividNotePicker.TrackTab.{subIndex}");
            subButton.Click += (_, _) => ShowTrackSub(subIndex);
            trackSubButtons[i] = subButton;
            trackSubBar.Children.Add(subButton);
        }
        trackPanel.Children.Add(trackSubBar);
        trackPanel.Children.Add(trackSubHost);
        ShowTrackSub(0);

        void NotifyOobEnabled()
        {
            if (syncingExperiments) return;
            OutOfBoundsSettingsRequested?.Invoke(oobPlacementBox.IsChecked == true);
        }
        oobPlacementBox.IsCheckedChanged += (_, _) =>
        {
            if (syncingExperiments) return;
            UpdateOobInputAvailability();
            NotifyOobEnabled();
        };
        // Pressing Enter in either measure-line box adds the segment directly.
        oobStartBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddOobTrackFromInputs(); e.Handled = true; } };
        oobEndBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddOobTrackFromInputs(); e.Handled = true; } };
        void NotifyWide()
        {
            if (syncingExperiments) return;
            WideKeySettingsRequested?.Invoke(wideKeyBox.IsChecked == true, Math.Clamp(wideKeyCombo.SelectedIndex + 1, 1, 20));
        }
        wideKeyBox.IsCheckedChanged += (_, _) => NotifyWide();
        wideKeyCombo.SelectionChanged += (_, _) => NotifyWide();
        syncingExperiments = true;
        // No default OOB segment and no default beat range: both measure boxes
        // start empty and the user adds every segment explicitly.
        oobStartBox.Text = "";
        oobEndBox.Text = "";
        oobLeftCombo.SelectedIndex = 0;
        oobRightCombo.SelectedIndex = 0;
        wideKeyCombo.SelectedIndex = 3;
        oobTrackStatusText.Text = "尚未添加超界段；启用后不会自动生成轨道。请选择位置（第1–10轨）、槽位/宽度并填写拍数范围（如 234,1/2 → 234.5）再点「＋添加超界段」。";
        UpdateOobInputAvailability();
        syncingExperiments = false;

        widthRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,*,*") };
        widthRow.Children.Add(new TextBlock
        {
            Text = "note宽",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        for (var i = 0; i < 4; i++)
        {
            var width = i + 1;
            var button = new Button
            {
                Content = width.ToString(),
                FontSize = 13,
                Height = 28,
                Margin = new Thickness(2, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ApplyButtonBase(button);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Width.{width}");
            var capturedWidth = width;
            button.Click += (_, _) => SetWidth(capturedWidth);
            widthButtons[i] = button;
            Grid.SetColumn(button, i + 1);
            widthRow.Children.Add(button);
        }
        morePanel.Children.Add(widthRow);

        strictBox = new CheckBox { Content = "S 严判", FontSize = 12 };
        mineBox = new CheckBox { Content = "B 地雷", FontSize = 12 };
        AutomationProperties.SetAutomationId(strictBox, "VividNotePicker.Strict");
        AutomationProperties.SetAutomationId(mineBox, "VividNotePicker.Mine");
        strictBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = strictBox.IsChecked == true
                ? style with { Strict = true, Mine = false }
                : style with { Strict = false };
            NormalizeState();
            NotifyChanged();
        };
        mineBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = mineBox.IsChecked == true
                ? style with { Strict = false, Mine = true }
                : style with { Mine = false };
            NormalizeState();
            NotifyChanged();
        };
        flagsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "标记", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#8D989F")), VerticalAlignment = VerticalAlignment.Center },
                strictBox, mineBox
            }
        };
        morePanel.Children.Add(flagsRow);

        // Color presets + custom hex + color grid + eyedropper.
        colorRow = new StackPanel { Spacing = 4 };
        colorRow.Children.Add(new TextBlock
        {
            Text = "颜色（单键 / 长条 / bumper / 地雷 / EX / 背景；也可在色盘或屏幕吸色）",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"))
        });
        var colorWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < PresetColors.Length; i++)
        {
            var preset = PresetColors[i];
            var button = MakeChoiceButton(preset.Label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Color.{preset.Id}");
            var capturedColor = preset.Color;
            button.Click += (_, _) =>
            {
                style = style with { Color = capturedColor };
                NormalizeState();
                NotifyChanged();
            };
            colorButtons = colorButtons.Append(button).ToArray();
            colorWrap.Children.Add(button);
        }
        colorRow.Children.Add(colorWrap);
        customColorBox = new TextBox
        {
            PlaceholderText = "#RRGGBB 或 #AARRGGBB",
            FontSize = 11,
            Width = 140,
            Height = 26
        };
        AutomationProperties.SetAutomationId(customColorBox, "VividNotePicker.Color.Custom");
        var applyColor = new Button { Content = "设色", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(applyColor);
        applyColor.Click += (_, _) => ApplyCustomColor();
        var eyedropper = new Button { Content = "吸色", FontSize = 11, Padding = new Thickness(7, 2), Height = 26 };
        ApplyButtonBase(eyedropper);
        AutomationProperties.SetAutomationId(eyedropper, "VividNotePicker.Color.Eyedropper");
        ToolTip.SetTip(eyedropper, "吸色笔：点击后，再点击屏幕任意位置拾取颜色");
        eyedropper.Click += (_, _) => StartEyedropper();
        var customRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { customColorBox, applyColor, eyedropper }
        };
        colorRow.Children.Add(customRow);
        colorRing = new VividColorRing { Height = 128, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(colorRing, "VividNotePicker.Color.Ring");
        ToolTip.SetTip(colorRing, "颜色环带：点击外环选色相，点击内方块选饱和度/亮度");
        colorRing.ColorPicked += color =>
        {
            style = style with { Color = color };
            NormalizeState();
            NotifyChanged();
        };
        var colorRingToggle = MakeChoiceButton("配色盘 ▾", 11);
        AutomationProperties.SetAutomationId(colorRingToggle, "VividNotePicker.Color.RingToggle");
        ToolTip.SetTip(colorRingToggle, "展开 / 收起颜色环带（默认折叠节省空间）");
        var colorRingPanel = new StackPanel { IsVisible = false, Children = { colorRing } };
        colorRingToggle.Click += (_, _) => colorRingPanel.IsVisible = !colorRingPanel.IsVisible;
        colorRow.Children.Add(colorRingToggle);
        colorRow.Children.Add(colorRingPanel);
        morePanel.Children.Add(new TextBlock
        {
            Text = "颜色 / 渐变 / 不透明度：" + ColorToolEntryHint,
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });

        // Single-only options.
        sideColorBox = new CheckBox { Content = "左右染色（左两轨蓝，右两轨红）", FontSize = 11 };
        dragHoldBox = new CheckBox { Content = "拉长放置长条（向上拖拽）", FontSize = 11 };
        AutomationProperties.SetAutomationId(sideColorBox, "VividNotePicker.Single.SideColor");
        AutomationProperties.SetAutomationId(dragHoldBox, "VividNotePicker.Single.DragHold");
        ToolTip.SetTip(sideColorBox, "全局开关：开启后整张谱所有普通单键（含已放置与之后放置的）使用左蓝右红配色；自定义颜色优先");
        ToolTip.SetTip(dragHoldBox, "开启后，单键模式按住向上拖动，会转为长条并放在结束点；不拖动仍是单键");
        sideColorBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { SideColor = sideColorBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        dragHoldBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { DragHold = dragHoldBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        singleOptionRow = new StackPanel { Spacing = 3, Children = { sideColorBox, dragHoldBox } };

        // Background decoration options.
        backgroundPanel = new StackPanel { Spacing = 4 };
        backgroundPanel.Children.Add(new TextBlock
        {
            Text = "背景装饰：点击或向上拖拽生成长条式装饰；可自由重叠拼贴，不参与重叠检测。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")),
            TextWrapping = TextWrapping.Wrap
        });
        var opacityRow = new WrapPanel { Orientation = Orientation.Horizontal };
        opacityRow.Children.Add(new TextBlock
        {
            Text = "透明度",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        for (var i = 0; i < 6; i++)
        {
            var opacity = i switch { 0 => 5, 1 => 15, 2 => 25, 3 => 50, 4 => 75, _ => 100 };
            var button = new Button
            {
                Content = $"{opacity}%",
                FontSize = 11,
                Padding = new Thickness(7, 3),
                Margin = new Thickness(0, 0, 4, 0)
            };
            ApplyButtonBase(button);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Background.Opacity{opacity}");
            var capturedOpacity = opacity;
            button.Click += (_, _) =>
            {
                style = style with { Opacity = capturedOpacity };
                NormalizeState();
                NotifyChanged();
            };
            opacityButtons[i] = button;
            opacityRow.Children.Add(button);
        }
        backgroundPanel.Children.Add(opacityRow);
        var bgNodeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bgNodeRow.Children.Add(new TextBlock { Text = "节点", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        for (var i = 0; i < 2; i++)
        {
            var node = i;
            var button = MakeChoiceButton(i == 0 ? "◀ 节点" : "节点 ▶", 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Background.Node{i}");
            button.Click += (_, _) =>
            {
                style = style with { BgNode = Math.Clamp(style.BgNode + (node == 0 ? -1 : 1), 0, 31) };
                NormalizeState(); NotifyChanged();
            };
            bgNodeButtons[i] = button;
            bgNodeRow.Children.Add(button);
        }
        backgroundPanel.Children.Add(bgNodeRow);
        bgCenterSlider = MakeOptionSlider("中心X", -100, 200, 1, style.BgCenterX * 100);
        bgWidthSlider = MakeOptionSlider("宽度", 2, 400, 1, style.BgWidth * 100);
        bgCenterSlider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgCenterX = bgCenterSlider.Value / 100.0 };
            NormalizeState();
            NotifyChanged();
        };
        bgWidthSlider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgWidth = bgWidthSlider.Value / 100.0 };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(MakeSliderRow("中心X%", bgCenterSlider));
        backgroundPanel.Children.Add(MakeSliderRow("宽度%", bgWidthSlider));
        var bgManualRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        TextBlock ManualLabel(string text) => new()
        {
            Text = text, FontSize = 10, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        };
        bgManualRow.Children.Add(ManualLabel("中心X%"));
        foreach (var box in new[] { bgCenterInput, bgWidthInput })
        {
            box.Width = 58; box.FontSize = 11; box.MinHeight = 30; box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        AutomationProperties.SetAutomationId(bgCenterInput, "VividNotePicker.Background.CenterInput");
        AutomationProperties.SetAutomationId(bgWidthInput, "VividNotePicker.Background.WidthInput");
        ToolTip.SetTip(bgCenterInput, "手动输入中心X百分比（相对常规轨宽；超界列可为负数或超过100%），按 Enter 或点「应用」");
        ToolTip.SetTip(bgWidthInput, "手动输入背景宽度百分比（2%–400%），按 Enter 或点「应用」");
        bgManualRow.Children.Add(bgCenterInput);
        bgManualRow.Children.Add(ManualLabel("%  宽"));
        bgManualRow.Children.Add(bgWidthInput);
        bgManualRow.Children.Add(ManualLabel("%"));
        var bgApplyInputs = MakeChoiceButton("应用", 10);
        bgApplyInputs.Padding = new Thickness(7, 4);
        AutomationProperties.SetAutomationId(bgApplyInputs, "VividNotePicker.Background.ApplyInputs");
        bgApplyInputs.Click += (_, _) => ApplyBackgroundManualInputs();
        bgManualRow.Children.Add(bgApplyInputs);
        backgroundPanel.Children.Add(bgManualRow);
        bgCenterInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyBackgroundManualInputs(); e.Handled = true; } };
        bgWidthInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyBackgroundManualInputs(); e.Handled = true; } };
        bgInputHint.FontSize = 10;
        bgInputHint.Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"));
        bgInputHint.TextWrapping = TextWrapping.Wrap;
        bgInputHint.Text = "中心X / 宽度可直接输入百分比（宽度 2–400%）；「恢复放置点」回到该背景被放置的虚影列位置与列宽，「恢复原始」对超界背景不会再跑到主轨中间。";
        AutomationProperties.SetAutomationId(bgInputHint, "VividNotePicker.Background.InputHint");
        backgroundPanel.Children.Add(bgInputHint);
        bgNodeInfo = new TextBlock
        {
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#FFD2E6")),
            TextWrapping = TextWrapping.Wrap
        };
        backgroundPanel.Children.Add(bgNodeInfo);
        var fineRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddFine(string label, double dx, double dw)
        {
            var b = MakeChoiceButton(label, 10);
            b.Click += (_, _) =>
            {
                style = style with { BgCenterX = style.BgCenterX + dx, BgWidth = style.BgWidth + dw };
                NormalizeState(); NotifyChanged();
            };
            fineRow.Children.Add(b);
        }
        AddFine("X-1%", -0.01, 0);
        AddFine("X+1%", 0.01, 0);
        AddFine("宽-1%", 0, -0.01);
        AddFine("宽+1%", 0, 0.01);
        var restorePlacement = MakeChoiceButton("恢复放置点", 10);
        AutomationProperties.SetAutomationId(restorePlacement, "VividNotePicker.Background.RestorePlacement");
        ToolTip.SetTip(restorePlacement, "把中心点与宽度恢复到该背景被放置的轨道位置（超界背景回到所在虚影列，不回主轨中间）");
        restorePlacement.Click += (_, _) => BackgroundRestorePlacementRequested?.Invoke();
        fineRow.Children.Add(restorePlacement);
        var resetNode = MakeChoiceButton("恢复原始", 10);
        AutomationProperties.SetAutomationId(resetNode, "VividNotePicker.Background.ResetOriginal");
        ToolTip.SetTip(resetNode, "宽度/曲线恢复默认；超界背景锚定在自己的虚影列，不会移动到主轨中间");
        resetNode.Click += (_, _) => BackgroundResetOriginalRequested?.Invoke();
        fineRow.Children.Add(resetNode);
        backgroundPanel.Children.Add(fineRow);
        bgCurveCombo.ItemsSource = VividCurveNames;
        bgCurveCombo.FontSize = 11;
        bgCurveCombo.MinHeight = 28;
        bgCurveCombo.Width = 110;
        bgCurveCombo.SelectedIndex = Math.Clamp(style.BgAfterCurve, 0, VividCurveNames.Length - 1);
        AutomationProperties.SetAutomationId(bgCurveCombo, "VividNotePicker.Background.NextCurve");
        ToolTip.SetTip(bgCurveCombo, "直接选择当前节点到下一节点的曲线类型（B/S/Si/So/SiSi/SoSi/SoSo），不再轮流点击切换。");
        bgCurveCombo.SelectionChanged += (_, _) =>
        {
            if (syncing || bgCurveCombo.SelectedIndex < 0) return;
            style = style with { BgAfterCurve = Math.Clamp(bgCurveCombo.SelectedIndex, 0, VividCurveNames.Length - 1) };
            NormalizeState();
            NotifyChanged();
        };
        var curveRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        curveRow.Children.Add(new TextBlock { Text = "当前节点 → 下一节点曲线", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        curveRow.Children.Add(bgCurveCombo);
        backgroundPanel.Children.Add(curveRow);
        var bgWaveRow = new WrapPanel { Orientation = Orientation.Horizontal };
        bgWaveRow.Children.Add(new TextBlock { Text = "新形状", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        void AddBgWaveButton(string label, int shape)
        {
            var button = MakeChoiceButton(label, 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Background.Shape{shape}");
            button.Click += (_, _) =>
            {
                style = style with { Curve = shape };
                NormalizeState();
                NotifyChanged();
            };
            bgWaveRow.Children.Add(button);
        }
        AddBgWaveButton("普通", 0);
        AddBgWaveButton("音乐波形", 7);
        AddBgWaveButton("锯齿", 8);
        backgroundPanel.Children.Add(bgWaveRow);
        bgDensitySlider = MakeOptionSlider("波形密度", 1, 32, 1, Math.Clamp(style.BgWaveDensity, 1, 32));
        bgAmpBeforeSlider = MakeOptionSlider("前幅度", 0, 200, 1, style.BgAmpBefore * 100);
        bgAmpAfterSlider = MakeOptionSlider("后幅度", 0, 200, 1, style.BgAmpAfter * 100);
        bgDensitySlider.ValueChanged += (_, _) => { if (!syncing) { style = style with { BgWaveDensity = bgDensitySlider.Value }; NotifyChanged(); } };
        bgAmpBeforeSlider.ValueChanged += (_, _) => { if (!syncing) { style = style with { BgAmpBefore = bgAmpBeforeSlider.Value / 100.0 }; NotifyChanged(); } };
        bgAmpAfterSlider.ValueChanged += (_, _) => { if (!syncing) { style = style with { BgAmpAfter = bgAmpAfterSlider.Value / 100.0 }; NotifyChanged(); } };
        backgroundPanel.Children.Add(MakeSliderRow("波形密度", bgDensitySlider));
        backgroundPanel.Children.Add(MakeSliderRow("前幅度%", bgAmpBeforeSlider));
        backgroundPanel.Children.Add(MakeSliderRow("后幅度%", bgAmpAfterSlider));
        backgroundPanel.Children.Add(new TextBlock
        {
            Text = "音乐波形 / 锯齿：密度为纵向重复次数；中心点沿用上方中心X；前后幅度分别控制起点与终点振幅。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });
        bgFreeBox = new CheckBox { Content = "便捷超界（无视左右边界放置）", FontSize = 11 };
        AutomationProperties.SetAutomationId(bgFreeBox, "VividNotePicker.Background.FreeBounds");
        bgFreeBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgFreeBounds = bgFreeBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(bgFreeBox);
        bgFreePlacementBox = new CheckBox { Content = "任意位置摆放（关闭时吸附四列中心 / 列间中带）", FontSize = 11 };
        AutomationProperties.SetAutomationId(bgFreePlacementBox, "VividNotePicker.Background.FreePlacement");
        bgFreePlacementBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { BgFreePlacement = bgFreePlacementBox.IsChecked == true };
            NormalizeState(); NotifyChanged();
        };
        backgroundPanel.Children.Add(bgFreePlacementBox);
        bgPresetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bgPresetRow.Children.Add(new TextBlock { Text = "形状", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
        void AddPresetButton(string label, double sx, double ex, double sw, double ew, int before, int after)
        {
            var b = MakeChoiceButton(label, 10);
            b.Click += (_, _) => BackgroundShapePresetRequested?.Invoke(sx, ex, sw, ew, before, after);
            bgPresetRow.Children.Add(b);
        }
        AddPresetButton("矩形", 0.5, 0.5, 0.5, 0.5, 0, 0);
        AddPresetButton("收窄", 0.5, 0.5, 0.65, 0.25, 0, 0);
        AddPresetButton("扩张", 0.5, 0.5, 0.25, 0.65, 0, 0);
        AddPresetButton("斜切", 0.35, 0.65, 0.32, 0.32, 0, 0);
        AddPresetButton("曲线条", 0.5, 0.5, 0.45, 0.45, 2, 3);
        var saveShape = MakeChoiceButton("保存图形", 10);
        saveShape.Click += (_, _) =>
        {
            var saved = (Name: $"图形{savedShapes.Count + 1}", Sx: style.BgCenterX, Ex: style.BgCenterX,
                Sw: style.BgWidth, Ew: style.BgWidth, Before: style.BgBeforeCurve, After: style.BgAfterCurve);
            savedShapes.Add(saved);
            AddPresetButton(saved.Name, saved.Sx, saved.Ex, saved.Sw, saved.Ew, saved.Before, saved.After);
        };
        bgPresetRow.Children.Add(saveShape);
        backgroundPanel.Children.Add(bgPresetRow);
        playSoundBox = new CheckBox { Content = "播放 Key 音（全局：应用到所有背景装饰）", FontSize = 11 };
        AutomationProperties.SetAutomationId(playSoundBox, "VividNotePicker.Background.PlaySound");
        ToolTip.SetTip(playSoundBox, "关闭后背景装饰不再发出 Key 音；开启时仍随谱面触发 Key 音");
        playSoundBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { PlaySound = playSoundBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        backgroundPanel.Children.Add(playSoundBox);

        // Flick options.
        flickPanel = new StackPanel { Spacing = 3 };
        var directionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        directionRow.Children.Add(new TextBlock
        {
            Text = "划键方向",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        });
        for (var i = 0; i < 4; i++)
        {
            var direction = i;
            var button = MakeChoiceButton(i switch { 0 => "←", 1 => "→", 2 => "↑", _ => "↓" }, 12);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.Flick.Direction{direction}");
            var capturedDirection = direction;
            button.Click += (_, _) =>
            {
                style = style with { Direction = capturedDirection };
                NormalizeState();
                NotifyChanged();
            };
            directionButtons[i] = button;
            directionRow.Children.Add(button);
        }
        flickPanel.Children.Add(directionRow);
        flickGlobalBox = new CheckBox { Content = "跟随全局染色（左蓝 / 右红 / 上绿 / 下紫）", FontSize = 11 };
        AutomationProperties.SetAutomationId(flickGlobalBox, "VividNotePicker.Flick.GlobalColor");
        ToolTip.SetTip(flickGlobalBox, "开启后未单独染色的 flick 按方向着色；关闭恢复白色；自定义颜色不受影响");
        flickGlobalBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { FlickGlobalColor = flickGlobalBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        flickPanel.Children.Add(flickGlobalBox);

        // Track mask/tint shape options: square plus the four corner-anchored
        // half-cell triangles. Buttons apply to both mask (30) and tint (31).
        maskShapePanel.Children.Add(new TextBlock
        {
            Text = "遮蔽 / 染色形状", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        var maskShapeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var maskShapeLabels = new[] { "方形", "左上", "左下", "右上", "右下" };
        for (var i = 0; i < maskShapeLabels.Length; i++)
        {
            var shape = i;
            var button = MakeChoiceButton(maskShapeLabels[i], 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.MaskShape.{shape}");
            ToolTip.SetTip(button, shape switch
            {
                0 => "整格方形",
                1 => "左上三角形：直角在左上角，占左上半个格子",
                2 => "左下三角形：直角在左下角，占左下半个格子",
                3 => "右上三角形：直角在右上角，占右上半个格子",
                _ => "右下三角形：直角在右下角，占右下半个格子"
            });
            button.Click += (_, _) =>
            {
                // Keep the current kind (mask 30 / tint 31); only the shape changes.
                style = style with { Direction = shape };
                NormalizeState();
                NotifyChanged();
            };
            maskShapeButtons[shape] = button;
            maskShapeRow.Children.Add(button);
        }
        maskShapePanel.Children.Add(maskShapeRow);
        maskShapePanel.Children.Add(new TextBlock
        {
            Text = "曲线形状（B / S / SO / SI 及组合；“无”使用上方 5 种直线形状）",
            FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), TextWrapping = TextWrapping.Wrap
        });
        var maskCurveRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var maskCurveLabels = new[] { "无", "B", "S", "SO", "SI", "SOSO", "SISI", "SISO", "SOSI" };
        for (var i = 0; i < maskCurveLabels.Length; i++)
        {
            var curve = i;
            var button = MakeChoiceButton(maskCurveLabels[i], 11);
            AutomationProperties.SetAutomationId(button, $"VividNotePicker.MaskCurve.{curve}");
            ToolTip.SetTip(button, curve == 0
                ? "不使用曲线，沿用上方方形/四角形状"
                : $"遮蔽/染色曲线：{maskCurveLabels[curve]}（纵向条带按该曲线弯折）");
            button.Click += (_, _) =>
            {
                style = style with { Curve = curve };
                NormalizeState();
                NotifyChanged();
            };
            maskCurveButtons[curve] = button;
            maskCurveRow.Children.Add(button);
        }
        maskShapePanel.Children.Add(maskCurveRow);
        maskShapePanel.Children.Add(new TextBlock
        {
            Text = "单击放当前分度一整格，按住拖动放长条；超界轨道上使用相同形状。选择曲线后，条带会按 B/S/SO/SI 等曲线弯折，阴影/染色共用这些形状。",
            FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), TextWrapping = TextWrapping.Wrap
        });

        // Options shared by track mask and track tint decorations.
        decalOptionsPanel.Children.Add(new TextBlock
        {
            Text = "遮蔽 / 染色选项", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2"))
        });
        decalMuteSoundBox.Content = "播放 Key 音（全局：应用到所有遮蔽/染色）";
        decalMuteSoundBox.FontSize = 11;
        AutomationProperties.SetAutomationId(decalMuteSoundBox, "VividNotePicker.Decal.PlayKeySound");
        ToolTip.SetTip(decalMuteSoundBox, "与背景装饰 Note 的 Key 音开关一致：勾选时遮蔽/染色在自己的起点（长条终点）播放 Key 音；取消勾选则静音。修改应用到所有遮蔽/染色。");
        decalMuteSoundBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { PlaySound = decalMuteSoundBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        decalOptionsPanel.Children.Add(decalMuteSoundBox);
        var decalWidthRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        decalWidthRow.Children.Add(new TextBlock
        {
            Text = "宽度 (1-16)", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center
        });
        decalWidthCombo.ItemsSource = QuarterWidthNumbers;
        decalWidthCombo.FontSize = 11;
        decalWidthCombo.MinHeight = 30;
        decalWidthCombo.Width = 78;
        decalWidthCombo.HorizontalAlignment = HorizontalAlignment.Left;
        decalWidthCombo.SelectedIndex = Math.Clamp(decalWidthValue, 1, 16) - 1;
        ToolTip.SetTip(decalWidthCombo, "遮蔽/染色放置宽度（单位 1/4 轨）：1 = 1/4 轨，4 = 1 轨，16 = 4 轨。选择后无需选中，下一次放置生效。");
        AutomationProperties.SetAutomationId(decalWidthCombo, "VividNotePicker.Decal.Width");
        decalWidthRow.Children.Add(decalWidthCombo);
        var decalWidthHint = new TextBlock
        {
            Text = "1/4轨单位；1=1/4轨 · 4=1轨 · 16=4轨", FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), VerticalAlignment = VerticalAlignment.Center
        };
        decalWidthRow.Children.Add(decalWidthHint);
        decalOptionsPanel.Children.Add(decalWidthRow);
        decalWidthCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var index = decalWidthCombo.SelectedIndex;
            if (index < 0 || index > 15) return;
            decalWidthValue = index + 1;
            tintFrontWidthValue = decalWidthValue;
            tintBackWidthValue = decalWidthValue;
            SyncTintWidthCombos();
            TrackDecalWidthRequested?.Invoke(decalWidthValue);
        };

        // Tint front/back widths: separate start/end widths in 1/4-lane units.
        var tintWidthRow = new WrapPanel { Orientation = Orientation.Horizontal };
        tintWidthRow.Children.Add(new TextBlock
        {
            Text = "染色前宽", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0)
        });
        decalFrontWidthCombo.ItemsSource = QuarterWidthNumbers;
        decalFrontWidthCombo.SelectedIndex = Math.Clamp(tintFrontWidthValue, 1, 16) - 1;
        decalFrontWidthCombo.FontSize = 11; decalFrontWidthCombo.MinHeight = 28; decalFrontWidthCombo.Width = 66;
        AutomationProperties.SetAutomationId(decalFrontWidthCombo, "VividNotePicker.Decal.FrontWidth");
        ToolTip.SetTip(decalFrontWidthCombo, "染色 Note 起始端宽度（1/4 轨单位，4=1 轨）；选中染色 Note 时或鬼影预览时也可用 Ctrl+Q+滚轮调整前宽度。");
        tintWidthRow.Children.Add(decalFrontWidthCombo);
        tintWidthRow.Children.Add(new TextBlock
        {
            Text = "后宽", FontSize = 10, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0)
        });
        decalBackWidthCombo.ItemsSource = QuarterWidthNumbers;
        decalBackWidthCombo.SelectedIndex = Math.Clamp(tintBackWidthValue, 1, 16) - 1;
        decalBackWidthCombo.FontSize = 11; decalBackWidthCombo.MinHeight = 28; decalBackWidthCombo.Width = 66;
        AutomationProperties.SetAutomationId(decalBackWidthCombo, "VividNotePicker.Decal.BackWidth");
        ToolTip.SetTip(decalBackWidthCombo, "染色 Note 结束端宽度（1/4 轨单位，4=1 轨）；选中染色 Note 时或鬼影预览时也可用 Ctrl+W+滚轮调整后宽度。");
        tintWidthRow.Children.Add(decalBackWidthCombo);
        tintWidthRow.Children.Add(new TextBlock
        {
            Text = "Ctrl+Q/W+滚轮调前/后宽", FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9AA4AA")), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        });
        decalOptionsPanel.Children.Add(tintWidthRow);
        decalFrontWidthCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var index = decalFrontWidthCombo.SelectedIndex;
            if (index < 0 || index > 15) return;
            tintFrontWidthValue = index + 1;
            DecalWidthPairRequested?.Invoke(tintFrontWidthValue, tintBackWidthValue);
        };
        decalBackWidthCombo.SelectionChanged += (_, _) =>
        {
            if (syncing) return;
            var index = decalBackWidthCombo.SelectedIndex;
            if (index < 0 || index > 15) return;
            tintBackWidthValue = index + 1;
            DecalWidthPairRequested?.Invoke(tintFrontWidthValue, tintBackWidthValue);
        };

        exLabelBox = new CheckBox { Content = "显示 EX 标识", FontSize = 11 };
        AutomationProperties.SetAutomationId(exLabelBox, "VividNotePicker.Ex.ShowLabel");
        exLabelBox.IsCheckedChanged += (_, _) =>
        {
            if (syncing) return;
            style = style with { ShowExLabel = exLabelBox.IsChecked == true };
            NormalizeState();
            NotifyChanged();
        };
        exPanel = new StackPanel { Spacing = 3, Children = { exLabelBox } };

        // Whole-note width (applies to every selected note, not just the brush).
        var overallWidthLine = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,6,58,6,Auto"),
            MinWidth = 0
        };
        var overallWidthLabel = new TextBlock
        {
            Text = "Note整体宽度（1–4轨）", FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(overallWidthLabel, 0);
        overallWidthLine.Children.Add(overallWidthLabel);
        overallWidthBox.FontSize = 11; overallWidthBox.MinHeight = 32; overallWidthBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        overallWidthBox.PlaceholderText = "1-4";
        AutomationProperties.SetAutomationId(overallWidthBox, "VividNotePicker.OverallWidth.Input");
        ToolTip.SetTip(overallWidthBox, "输入 1–4（轨宽），按 Enter 或点「应用到选中」修改所有选中 Note 的整体宽度");
        Grid.SetColumn(overallWidthBox, 2);
        overallWidthLine.Children.Add(overallWidthBox);
        overallWidthApplyButton.Content = "应用到选中";
        ApplyButtonBase(overallWidthApplyButton);
        overallWidthApplyButton.FontSize = 11; overallWidthApplyButton.MinHeight = 32;
        overallWidthApplyButton.Padding = new Thickness(8, 4);
        AutomationProperties.SetAutomationId(overallWidthApplyButton, "VividNotePicker.OverallWidth.Apply");
        Grid.SetColumn(overallWidthApplyButton, 4);
        overallWidthLine.Children.Add(overallWidthApplyButton);
        overallWidthHint.FontSize = 10;
        overallWidthHint.Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"));
        overallWidthHint.TextWrapping = TextWrapping.Wrap;
        overallWidthHint.Text = "整体宽度：修改所有选中 Note 的宽度并同步当前画笔；背景装饰会同时调整全部节点宽度。";
        AutomationProperties.SetAutomationId(overallWidthHint, "VividNotePicker.OverallWidth.Hint");
        void ApplyOverallWidth()
        {
            if (syncing) return;
            if (!int.TryParse(overallWidthBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) ||
                width < 1 || width > 4)
            {
                overallWidthHint.Text = "整体宽度请输入 1–4 的整数；当前未改动。";
                overallWidthHint.Foreground = new SolidColorBrush(Color.Parse("#FF9A8A"));
                return;
            }
            overallWidthHint.Text = "整体宽度：修改所有选中 Note 的宽度并同步当前画笔；背景装饰会同时调整全部节点宽度。";
            overallWidthHint.Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"));
            style = style with { Width = width, SdvxWidthLanes = width };
            NormalizeState();
            NoteOverallWidthRequested?.Invoke(width);
        }
        overallWidthApplyButton.Click += (_, _) => ApplyOverallWidth();
        overallWidthBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyOverallWidth(); e.Handled = true; } };
        var overallWidthPanel = new StackPanel
        {
            Spacing = 2,
            Children = { overallWidthLine, overallWidthHint }
        };

        preview = new VividNotePreview { Height = 88 };
        summary = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFB8D9")),
            TextWrapping = TextWrapping.Wrap
        };
        var hint = new TextBlock
        {
            Text = "点击样式即成为当前画笔，可直接放置；选中已有 Note 后可点「转换选中 Note」。",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#98A2A8")),
            TextWrapping = TextWrapping.Wrap
        };
        convertButton = new Button { Content = "转换选中 Note", MinWidth = 130, Height = 30, IsEnabled = false };
        ApplyButtonBase(convertButton);
        AutomationProperties.SetAutomationId(convertButton, "VividNotePicker.ConvertSelection");
        convertButton.Click += (_, _) => StyleRequested?.Invoke(style.Normalized(), true);

        Content = new ScrollViewer
        {
            // The host window supplies a fixed width/height; this scroll viewer
            // fills it without a Viewbox scale. That keeps text/checkbox metrics
            // identical to native Luma and prevents clipped or overlapped labels.
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Margin = new Thickness(0, 0, 10, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Spacing = 7,
                Children =
                {
                    new TextBlock
                    {
                        Text = "4KSP · 音符样式（统一面板）",
                        FontSize = 15,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#F1F5F8"))
                    },
                    tabs,
                    overallWidthPanel,
                    usablePanel,
                    morePanel,
                    trackPanel,
                    singleOptionRow,
                    backgroundPanel,
                    flickPanel,
                    maskShapePanel,
                    decalOptionsPanel,
                    exPanel,
                    preview,
                    summary,
                    hint,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { convertButton }
                    }
                }
            }
        };
        RefreshTabs();
        NormalizeState();
        kindMemory[style.Kind] = style;
        vividVariantApplier = flavor4K =>
        {
            // 官方 4KSP(MAV) 只保留官方兼容音符；扩展类型与整个轨道类面板只在 风味4K 显示。
            foreach (var flavorKind in new[] { 10, 11, 12, 13, 30, 31, 50 })
                if (kindButtons.TryGetValue(flavorKind, out var flavorButton))
                    flavorButton.IsVisible = flavor4K;
            trackTabButton.IsVisible = flavor4K;
            if (!flavor4K && activeTab == 2)
            {
                activeTab = 0;
                RefreshTabs();
            }
            if (!flavor4K && style.Kind is 10 or 11 or 12 or 13 or 30 or 31 or 50)
                SetSelectedStyle(VividNoteStyle.Default);
        };
    }

    private Action<bool>? vividVariantApplier;
    public void SetVividVariant(bool flavor4K) => vividVariantApplier?.Invoke(flavor4K);

    public void SetCanConvert(bool canConvert) => convertButton.IsEnabled = canConvert;

    public void SetSelectedStyle(VividNoteStyle next)
    {
        kindMemory[style.Kind] = style;
        style = next.Normalized();
        kindMemory[style.Kind] = style;
        NormalizeState();
    }

    /// <summary>
    /// Keeps the palette's remembered single-note state in sync with the
    /// document-wide 左右染色 switch (ChartDocument.Vivid.SingleSideColor).
    /// Does not raise StyleRequested: the document is the source of truth.
    /// </summary>
    private void UpdateOobInputAvailability()
    {
        var enabled = oobPlacementBox.IsChecked == true;
        oobLeftCombo.IsEnabled = oobRightCombo.IsEnabled = oobSubColumnCombo.IsEnabled = oobWidthCombo.IsEnabled =
            oobStartBox.IsEnabled = oobEndBox.IsEnabled = oobAddButton.IsEnabled = enabled;
    }

    private void ShowOobStatus(string text, bool error)
    {
        oobTrackStatusText.Text = text;
        oobTrackStatusText.Foreground = new SolidColorBrush(Color.Parse(error ? "#FF9A8A" : "#9AA4AA"));
    }

    private void AddOobTrackFromInputs()
    {
        if (syncingExperiments) return;
        if (oobPlacementBox.IsChecked != true)
        {
            ShowOobStatus("请先勾选「启用超界放置」，再选择位置并填写拍数范围添加超界段。", true);
            return;
        }
        if (!VividBeatPoint.TryParseDisplay(oobStartBox.Text, out var start, out var startText) ||
            !VividBeatPoint.TryParseDisplay(oobEndBox.Text, out var end, out var endText))
        {
            ShowOobStatus("拍数格式应为「拍数」或「拍数,分数」，例如 234、234,1/2 或 234.5；数字无效时不会添加。", true);
            return;
        }
        if (end <= start + 1e-9)
        {
            ShowOobStatus($"终点 {endText} 必须晚于起点 {startText}；本次未添加超界段。", true);
            return;
        }
        var side = oobLeftCombo.SelectedIndex == 1 ? 1 : -1;
        var position = Math.Clamp(oobRightCombo.SelectedIndex + 1, 1, VividChartData.MaxOverflowColumnsPerSide);
        var subColumn = Math.Clamp(oobSubColumnCombo.SelectedIndex, 0, 3);
        var widthQuarters = Math.Clamp(oobWidthCombo.SelectedIndex + 1, 1, 4);
        var sideLabel = side < 0 ? "左侧" : "右侧";
        if (oobTrackEditor.Any(t => t.Side == side && t.Position == position &&
                                    t.SubColumn == subColumn && t.WidthQuarters == widthQuarters &&
                                    Math.Abs(t.StartBeat - start) < 1e-6 && Math.Abs(t.EndBeat - end) < 1e-6))
        {
            ShowOobStatus($"重复的超界段：{startText} → {endText}（{sideLabel}第{position}轨·{subColumn + 1}/4）未重复添加。", true);
            return;
        }
        var track = new VividOobTrack
        {
            Side = side, Position = position, SubColumn = subColumn, WidthQuarters = widthQuarters,
            StartBeat = start, EndBeat = end, StartPoint = startText, EndPoint = endText
        };
        oobTrackEditor.Add(track);
        oobStartBox.Text = "";
        oobEndBox.Text = "";
        RebuildOobTrackEditor();
        NotifyOobTracksChanged();
        ShowOobStatus($"已添加超界段：{sideLabel}第{position}轨·槽{subColumn + 1}/4·宽{widthQuarters}/4 · {startText} → {endText}", false);
    }

    private void NotifyOobTracksChanged()
    {
        if (syncingExperiments) return;
        OobTracksChangedRequested?.Invoke(oobTrackEditor.Select(t => t.Clone()).ToList());
    }

    private void PasteOobTrackAtPlayhead()
    {
        if (copiedOobTrack == null)
        {
            ShowOobStatus("请先点击任意超界轨道的「复制」，再点击「轨道粘贴」。", true);
            return;
        }
        // The editor owns the chart mutation: it pastes the copied lane content
        // (notes, masks and tints) at the current red line in one undo step,
        // then refreshes this palette through SetOobTracks.
        OobTrackPasteAtPlayheadRequested?.Invoke();
    }

    private void StretchOobTrack(int index, double factor)
    {
        if (index < 0 || index >= oobTrackEditor.Count) return;
        var track = oobTrackEditor[index];
        var duration = track.EndBeat - track.StartBeat;
        if (duration <= 1e-9) return;
        var next = Math.Max(1.0 / 1920.0, duration * factor);
        track.EndBeat = track.StartBeat + next;
        track.EndPoint = VividBeatPoint.FormatDisplay(track.EndBeat);
        RebuildOobTrackEditor();
        NotifyOobTracksChanged();
        ShowOobStatus($"超界段 #{index + 1} 已调整为 {VividBeatPoint.FormatDisplay(track, false)} → {VividBeatPoint.FormatDisplay(track, true)} 拍（倍率 {factor:0.##}）", false);
    }

    private void RebuildOobTrackEditor()
    {
        oobTrackListPanel.Children.Clear();
        for (var index = 0; index < oobTrackEditor.Count; index++)
        {
            var capturedIndex = index;
            var track = oobTrackEditor[index];
            track.EnsureMeasurePoints();
            var row = new StackPanel { Spacing = 3, Margin = new Thickness(0, 2, 0, 2) };
            var rowTop = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*,6,Auto"), MinWidth = 0 };
            var rowPoints = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,Auto,6,*"), MinWidth = 0 };
            var sideCombo = new LumaComboBox { ItemsSource = new[] { "左侧", "右侧" }, FontSize = 12, SelectedIndex = track.Side < 0 ? 0 : 1, MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(sideCombo, $"VividNotePicker.Oob.Track{capturedIndex}.Side");
            sideCombo.SelectionChanged += (_, _) =>
            {
                if (syncingExperiments || capturedIndex >= oobTrackEditor.Count) return;
                oobTrackEditor[capturedIndex].Side = sideCombo.SelectedIndex == 0 ? -1 : 1;
                NotifyOobTracksChanged();
                ShowOobStatus($"超界段 #{capturedIndex + 1} 已更新侧向并写入谱面。", false);
            };
            var colsCombo = new LumaComboBox { ItemsSource = Enumerable.Range(1, 10).Select(n => "第" + n + "轨").ToArray(), FontSize = 12, SelectedIndex = Math.Clamp(track.Position, 1, 10) - 1, MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(colsCombo, $"VividNotePicker.Oob.Track{capturedIndex}.Position");
            ToolTip.SetTip(colsCombo, "标准轨位置（1–10）：第1轨最靠近主轨，第10轨最远；每轨可再分4个1/4槽位");
            colsCombo.SelectionChanged += (_, _) =>
            {
                if (syncingExperiments || capturedIndex >= oobTrackEditor.Count) return;
                oobTrackEditor[capturedIndex].Position = Math.Clamp(colsCombo.SelectedIndex + 1, 1, 10);
                NotifyOobTracksChanged();
                ShowOobStatus($"超界段 #{capturedIndex + 1} 位置更新为第{Math.Clamp(colsCombo.SelectedIndex + 1, 1, 10)}轨。", false);
            };
            var subCombo = new LumaComboBox { ItemsSource = new[] { "1/4", "2/4", "3/4", "4/4" }, FontSize = 12, SelectedIndex = Math.Clamp(track.SubColumn, 0, 3), MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(subCombo, $"VividNotePicker.Oob.Track{capturedIndex}.SubColumn");
            ToolTip.SetTip(subCombo, "1/4轨道槽位：1/4→4/4");
            subCombo.SelectionChanged += (_, _) =>
            {
                if (syncingExperiments || capturedIndex >= oobTrackEditor.Count) return;
                oobTrackEditor[capturedIndex].SubColumn = Math.Clamp(subCombo.SelectedIndex, 0, 3);
                NotifyOobTracksChanged();
                ShowOobStatus($"超界段 #{capturedIndex + 1} 槽位更新为 {Math.Clamp(subCombo.SelectedIndex, 0, 3) + 1}/4。", false);
            };
            var widthCombo = new LumaComboBox { ItemsSource = new[] { "1/4", "1/2", "3/4", "1" }, FontSize = 12, SelectedIndex = Math.Clamp(track.WidthQuarters, 1, 4) - 1, MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(widthCombo, $"VividNotePicker.Oob.Track{capturedIndex}.Width");
            ToolTip.SetTip(widthCombo, "轨道宽度：1/4、1/2、3/4 或 1 个标准轨");
            widthCombo.SelectionChanged += (_, _) =>
            {
                if (syncingExperiments || capturedIndex >= oobTrackEditor.Count) return;
                oobTrackEditor[capturedIndex].WidthQuarters = Math.Clamp(widthCombo.SelectedIndex + 1, 1, 4);
                NotifyOobTracksChanged();
                ShowOobStatus($"超界段 #{capturedIndex + 1} 宽度更新为 {Math.Clamp(widthCombo.SelectedIndex + 1, 1, 4)}/4 标准轨。", false);
            };
            var startBox = new TextBox
            {
                Text = VividBeatPoint.FormatDisplay(track, end: false),
                FontSize = 12, MinHeight = 32, PlaceholderText = "起点拍 如 234,1/2", HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var endBox = new TextBox
            {
                Text = VividBeatPoint.FormatDisplay(track, end: true),
                FontSize = 12, MinHeight = 32, PlaceholderText = "终点拍 如 234.5", HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetAutomationId(startBox, $"VividNotePicker.Oob.Track{capturedIndex}.Start");
            AutomationProperties.SetAutomationId(endBox, $"VividNotePicker.Oob.Track{capturedIndex}.End");
            void CommitPoints()
            {
                if (syncingExperiments || capturedIndex >= oobTrackEditor.Count) return;
                var target = oobTrackEditor[capturedIndex];
                if (!VividBeatPoint.TryParseDisplay(startBox.Text, out var s, out var startText) ||
                    !VividBeatPoint.TryParseDisplay(endBox.Text, out var e, out var endText))
                {
                    startBox.Text = VividBeatPoint.Format(target, end: false);
                    endBox.Text = VividBeatPoint.Format(target, end: true);
                    ShowOobStatus("拍数格式应为「拍数」或「拍数,分数」，例如 234、234,1/2 或 234.5；已恢复该段原值，未写入无效数值。", true);
                    return;
                }
                if (e <= s + 1e-9)
                {
                    startBox.Text = VividBeatPoint.Format(target, end: false);
                    endBox.Text = VividBeatPoint.Format(target, end: true);
                    ShowOobStatus($"终点 {endText} 必须晚于起点 {startText}；已恢复原值，未写入无效范围。", true);
                    return;
                }
                if (Math.Abs(target.StartBeat - s) < 1e-9 && Math.Abs(target.EndBeat - e) < 1e-9 &&
                    target.StartPoint == startText && target.EndPoint == endText)
                    return;
                target.StartBeat = s;
                target.EndBeat = e;
                target.StartPoint = startText;
                target.EndPoint = endText;
                startBox.Text = startText;
                endBox.Text = endText;
                NotifyOobTracksChanged();
                ShowOobStatus($"超界段 #{capturedIndex + 1} 已更新：{startText} → {endText}（已写入谱面，保存后仍保留）", false);
            }
            startBox.LostFocus += (_, _) => CommitPoints();
            endBox.LostFocus += (_, _) => CommitPoints();
            startBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitPoints(); e.Handled = true; } };
            endBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitPoints(); e.Handled = true; } };
            var remove = MakeChoiceButton("删除", 10);
            AutomationProperties.SetAutomationId(remove, $"VividNotePicker.Oob.Track{capturedIndex}.Remove");
            remove.Click += (_, _) =>
            {
                if (capturedIndex >= oobTrackEditor.Count) return;
                oobTrackEditor.RemoveAt(capturedIndex);
                RebuildOobTrackEditor();
                NotifyOobTracksChanged();
                ShowOobStatus($"已删除超界段 #{capturedIndex + 1}（保存后生效）。", false);
            };
            var copy = MakeChoiceButton("复制轨道", 10);
            ToolTip.SetTip(copy, "复制整条超界轨道的范围、音符、遮蔽、染色与轨道位置");
            AutomationProperties.SetAutomationId(copy, $"VividNotePicker.Oob.Track{capturedIndex}.Copy");
            copy.Click += (_, _) =>
            {
                if (capturedIndex >= oobTrackEditor.Count) return;
                copiedOobTrack = oobTrackEditor[capturedIndex].Clone();
                OobTrackCopyRequested?.Invoke(copiedOobTrack.Clone());
                RebuildOobTrackEditor();
                ShowOobStatus($"已复制超界轨道 #{capturedIndex + 1}（含轨道内 Note/遮蔽/染色）：{(copiedOobTrack.Side < 0 ? "左侧" : "右侧")}第{copiedOobTrack.Position}轨 {VividBeatPoint.Format(copiedOobTrack, false)} → {VividBeatPoint.Format(copiedOobTrack, true)} 拍；点击「轨道粘贴」在红线处粘贴", false);
            };
            var paste = MakeChoiceButton("粘贴", 10);
            paste.IsEnabled = copiedOobTrack != null;
            AutomationProperties.SetAutomationId(paste, $"VividNotePicker.Oob.Track{capturedIndex}.Paste");
            paste.Click += (_, _) => PasteOobTrackAtPlayhead();
            var rowActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            rowActions.Children.Add(copy);
            rowActions.Children.Add(paste);
            var tintBox = new TextBox
            {
                Text = track.TintColor ?? string.Empty,
                Width = 82, FontSize = 10, MinHeight = 28, PlaceholderText = "#RRGGBB"
            };
            ToolTip.SetTip(tintBox, "超界轨道整体染色（#RRGGBB，留空取消）");
            void CommitTint()
            {
                if (capturedIndex >= oobTrackEditor.Count) return;
                var target = oobTrackEditor[capturedIndex];
                var normalized = VividNoteStyle.NormalizeColor(tintBox.Text) ?? string.Empty;
                target.TintColor = normalized.Length == 0 ? null : normalized;
                tintBox.Text = target.TintColor ?? string.Empty;
                NotifyOobTracksChanged();
                ShowOobStatus(target.TintColor == null
                    ? $"超界段 #{capturedIndex + 1} 已取消整体染色"
                    : $"超界段 #{capturedIndex + 1} 整体染色 {target.TintColor}", false);
            }
            tintBox.LostFocus += (_, _) => CommitTint();
            tintBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitTint(); e.Handled = true; } };
            rowActions.Children.Add(tintBox);
            Grid.SetColumn(sideCombo, 0);
            rowTop.Children.Add(sideCombo);
            Grid.SetColumn(colsCombo, 2);
            rowTop.Children.Add(colsCombo);
            Grid.SetColumn(remove, 4);
            rowTop.Children.Add(remove);
            Grid.SetColumn(startBox, 0);
            rowPoints.Children.Add(startBox);
            var arrow = new TextBlock { Text = "→", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")) };
            Grid.SetColumn(arrow, 2);
            rowPoints.Children.Add(arrow);
            Grid.SetColumn(endBox, 4);
            rowPoints.Children.Add(endBox);
            var rowGeometry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            rowGeometry.Children.Add(new TextBlock { Text = "槽位", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
            rowGeometry.Children.Add(subCombo);
            rowGeometry.Children.Add(new TextBlock { Text = "宽度", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")), VerticalAlignment = VerticalAlignment.Center });
            rowGeometry.Children.Add(widthCombo);
            row.Children.Add(rowTop);
            row.Children.Add(rowGeometry);
            row.Children.Add(rowPoints);
            row.Children.Add(rowActions);
            oobTrackListPanel.Children.Add(row);
        }
    }

    public void SetOobTracks(IEnumerable<VividOobTrack> tracks)
    {
        var wasSyncing = syncingExperiments;
        syncingExperiments = true;
        try
        {
            oobTrackEditor.Clear();
            oobTrackEditor.AddRange(tracks.Select(t =>
            {
                var clone = t.Clone();
                clone.Side = clone.Side < 0 ? -1 : 1;
                clone.Position = Math.Clamp(clone.Position, 1, 10);
                clone.SubColumn = Math.Clamp(clone.SubColumn, 0, 3);
                clone.WidthQuarters = Math.Clamp(clone.WidthQuarters, 1, 4);
                clone.EnsureMeasurePoints();
                return clone;
            }));
            RebuildOobTrackEditor();
            if (oobTrackEditor.Count == 0)
                ShowOobStatus("尚未添加超界段；启用后不会自动生成轨道。请选择位置（第1–10轨）、槽位/宽度并填写拍数范围（如 234,1/2 → 234.5）再点「＋添加超界段」。", false);
            else if (oobTrackStatusText.Text?.StartsWith("尚未添加", StringComparison.Ordinal) == true ||
                     oobTrackStatusText.Text?.StartsWith("已删除", StringComparison.Ordinal) == true)
                ShowOobStatus($"已保存 {oobTrackEditor.Count} 条超界段；每条只画所选位置的单条虚影轨道与范围内小节线。", false);
        }
        finally { syncingExperiments = wasSyncing; }
    }

    public void SetExperimentSettings(bool oobEnabled, bool wideEnabled, int keyCount,
        int viewDistancePercent = 0, bool legacyScaleViewDistance = false, bool editorScrollEffectsEnabled = false,
        bool subColumnPlacementEnabled = false, bool subColumnStretchEnabled = false, bool hideOobLabels = false,
        bool hideVerticalGuides = false, bool showNotesAboveMask = true, bool laneDetach = false)
    {
        syncingExperiments = true;
        try
        {
            oobPlacementBox.IsChecked = oobEnabled;
            laneDetachBox.IsChecked = laneDetach;
            hideOobLabelsBox.IsChecked = hideOobLabels;
            hideVerticalGuidesBox.IsChecked = hideVerticalGuides;
            notesAboveMaskBox.IsChecked = showNotesAboveMask;
            wideKeyBox.IsChecked = wideEnabled;
            wideKeyCombo.SelectedIndex = Math.Clamp(keyCount, 1, 20) - 1;
            wideKeyCombo.IsEnabled = wideEnabled;
            viewDistanceSlider.Value = Math.Clamp(viewDistancePercent, -200, 200);
            viewDistanceValue.Text = (viewDistancePercent >= 0 ? "+" : "") + Math.Clamp(viewDistancePercent, -200, 200) + "%";
            viewDistanceLegacyScaleBox.IsChecked = legacyScaleViewDistance;
            editorScrollEffectsBox.IsChecked = editorScrollEffectsEnabled;
            subColumnPlacementBox.IsChecked = subColumnPlacementEnabled;
            subColumnStretchBox.IsChecked = subColumnPlacementEnabled && subColumnStretchEnabled;
            subColumnStretchBox.IsEnabled = subColumnPlacementEnabled;
            subColumnStretchBox.IsVisible = false;
            // Numeric 1..16 selector is usable whenever 16-track placement is on;
            // no separate stretch switch is required for widths > 1.
            subColumnWidthPreset.IsEnabled = subColumnPlacementEnabled;
            subColumnWidthApplyButton.IsEnabled = subColumnPlacementEnabled;
            subColumnWidthPreset.SelectedIndex = Math.Clamp(subColumnWidthValue, 1, 16) - 1;
            subColumnWidthBox.Text = subColumnWidthValue.ToString(CultureInfo.InvariantCulture);
            UpdateOobInputAvailability();
        }
        finally { syncingExperiments = false; }
    }

    /// <summary>Keeps the mask/tint width box in sync with the editor brush.</summary>
    public void SetTrackDecalWidth(int width)
    {
        width = Math.Clamp(width, 1, 16);
        var changed = decalWidthValue != width;
        decalWidthValue = width;
        var index = width - 1;
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            if (changed)
            {
                tintFrontWidthValue = width;
                tintBackWidthValue = width;
            }
            if (decalWidthCombo.SelectedIndex != index) decalWidthCombo.SelectedIndex = index;
            SyncTintWidthCombos();
        }
        finally { syncing = wasSyncing; }
    }

    public void SetTintWidths(int front, int back)
    {
        tintFrontWidthValue = Math.Clamp(front, 1, 16);
        tintBackWidthValue = Math.Clamp(back, 1, 16);
        SyncTintWidthCombos();
    }

    private void SyncTintWidthCombos()
    {
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            var frontIndex = Math.Clamp(tintFrontWidthValue, 1, 16) - 1;
            var backIndex = Math.Clamp(tintBackWidthValue, 1, 16) - 1;
            if (decalFrontWidthCombo.SelectedIndex != frontIndex) decalFrontWidthCombo.SelectedIndex = frontIndex;
            if (decalBackWidthCombo.SelectedIndex != backIndex) decalBackWidthCombo.SelectedIndex = backIndex;
        }
        finally { syncing = wasSyncing; }
    }

    /// <summary>Keeps the palette's numeric width selector in sync without raising the change event.</summary>
    public void SetSubColumnPlacementWidth(int width)
    {
        width = Math.Clamp(width, 1, 16);
        subColumnWidthValue = width;
        var wasSyncing = syncingExperiments;
        syncingExperiments = true;
        try
        {
            var index = width - 1;
            if (subColumnWidthPreset.SelectedIndex != index)
                subColumnWidthPreset.SelectedIndex = index;
            var text = width.ToString(CultureInfo.InvariantCulture);
            if (!string.Equals(subColumnWidthBox.Text, text, StringComparison.Ordinal))
                subColumnWidthBox.Text = text;
        }
        finally { syncingExperiments = wasSyncing; }
    }

    /// <summary>Shows the result of an OOB track paste performed by the editor.</summary>
    public void SetOobStatus(string text, bool error = false) => ShowOobStatus(text, error);

    private static int OverallWidthForStyle(VividNoteStyle value) => value.Kind switch
    {
        20 or 22 or 23 => Math.Clamp((int)Math.Round(value.SdvxWidthLanes), 1, 4),
        21 => 2,
        _ => Math.Clamp(value.Width, 1, 4)
    };

    private void ApplyBackgroundManualInputs()
    {
        if (syncing) return;
        var centerText = (bgCenterInput.Text ?? string.Empty).Trim().TrimEnd('%');
        var widthText = (bgWidthInput.Text ?? string.Empty).Trim().TrimEnd('%');
        if (!double.TryParse(centerText, NumberStyles.Float, CultureInfo.InvariantCulture, out var centerPercent) ||
            !double.TryParse(widthText, NumberStyles.Float, CultureInfo.InvariantCulture, out var widthPercent))
        {
            bgInputHint.Text = "手动输入无效：中心X 和宽度都请输入数字（百分比），例如中心X 12.5、宽度 25。";
            bgInputHint.Foreground = new SolidColorBrush(Color.Parse("#FF9A8A"));
            return;
        }
        if (centerPercent < bgCenterSlider.Minimum - 1e-6 || centerPercent > bgCenterSlider.Maximum + 1e-6)
        {
            bgInputHint.Text = $"中心X 超出当前可编辑范围：{bgCenterSlider.Minimum:0.#}% ~ {bgCenterSlider.Maximum:0.#}%（超界列范围会随已添加的超界段扩展）。";
            bgInputHint.Foreground = new SolidColorBrush(Color.Parse("#FF9A8A"));
            return;
        }
        if (widthPercent < 2 || widthPercent > 400)
        {
            bgInputHint.Text = "宽度请输入 2%–400% 之间的数值；当前未改动。";
            bgInputHint.Foreground = new SolidColorBrush(Color.Parse("#FF9A8A"));
            return;
        }
        style = style with { BgCenterX = centerPercent / 100.0, BgWidth = widthPercent / 100.0 };
        NormalizeState();
        NotifyChanged();
        bgInputHint.Text = $"已应用手动输入：中心X {centerPercent:0.###}% · 宽度 {widthPercent:0.###}%。";
        bgInputHint.Foreground = new SolidColorBrush(Color.Parse("#9AA4AA"));
    }

    /// <summary>
    /// Keeps the background center slider wide enough for the current OOB
    /// workspace (official track = 0%..100%; extra columns extend past both).
    /// </summary>
    public void SetBackgroundCenterRange(double minPercent, double maxPercent)
    {
        if (!double.IsFinite(minPercent) || !double.IsFinite(maxPercent) || maxPercent <= minPercent) return;
        var wasSyncing = syncing;
        syncing = true;
        try
        {
            bgCenterSlider.Minimum = Math.Min(-800, minPercent);
            bgCenterSlider.Maximum = Math.Max(800, maxPercent);
            bgCenterSlider.Value = Math.Clamp(bgCenterSlider.Value, bgCenterSlider.Minimum, bgCenterSlider.Maximum);
        }
        finally { syncing = wasSyncing; }
    }

    public void SetGlobalSideColor(bool enabled)
    {
        var single = kindMemory.TryGetValue(0, out var remembered) ? remembered : VividNoteStyle.Default;
        kindMemory[0] = (single with { Kind = 0, SideColor = enabled }).Normalized();
        if (style.Kind == 0 && style.SideColor != enabled)
        {
            style = style with { SideColor = enabled };
            NormalizeState();
        }
    }

    private Button MakeTabButton(string text, string id)
    {
        var button = MakeChoiceButton(text, 12);
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private static Button MakeChoiceButton(string text, double fontSize)
    {
        var button = new Button
        {
            Content = text,
            FontSize = Math.Max(fontSize, 11.5),
            Padding = new Thickness(10, 5),
            Margin = new Thickness(0, 0, 5, 5),
            MinHeight = 32
        };
        ApplyButtonBase(button);
        return button;
    }

    private static void ApplyButtonBase(Button button)
    {
        button.Background = new SolidColorBrush(Color.Parse("#22282D"));
        button.BorderBrush = new SolidColorBrush(Color.Parse("#343C42"));
        button.BorderThickness = new Thickness(1);
        button.Foreground = new SolidColorBrush(Color.Parse("#C3CBD1"));
        button.CornerRadius = new CornerRadius(6);
        button.MinHeight = 32;
    }

    private static void ApplyChosen(Button button, bool chosen)
    {
        button.Background = new SolidColorBrush(Color.Parse(chosen ? "#3B4650" : "#22282D"));
        button.BorderBrush = new SolidColorBrush(Color.Parse(chosen ? "#FFB8D9" : "#343C42"));
        button.Foreground = new SolidColorBrush(Color.Parse(chosen ? "#FFE3F1" : "#C3CBD1"));
        button.BorderThickness = new Thickness(chosen ? 1.5 : 1);
    }

    private void RefreshTabs()
    {
        usablePanel.IsVisible = activeTab == 0;
        morePanel.IsVisible = activeTab == 1;
        trackPanel.IsVisible = activeTab == 2;
        ApplyChosen(usableTabButton, activeTab == 0);
        ApplyChosen(moreTabButton, activeTab == 1);
        ApplyChosen(trackTabButton, activeTab == 2);
    }

    private void SelectKind(int kind)
    {
        // Save the current kind's effective state (including switches that are
        // hidden for other kinds) so returning to this kind restores them.
        kindMemory[style.Kind] = style;
        var color = style.Color;
        if (kind == 10 && string.IsNullOrWhiteSpace(color)) color = "#4C8DFF";
        VividNoteStyle next;
        if (kindMemory.TryGetValue(kind, out var remembered))
        {
            next = remembered with { Kind = kind, Color = color };
        }
        else
        {
            var width = style.Width;
            if (kind == 12) width = 1;
            else if (kind == 1) width = Math.Max(width, 2);
            if (kind is 20 or 21 or 22 or 23) color = null;
            var strict = kind is 0 or 1 or 2 or 11 or 12 or 13 && style.Strict;
            var mine = kind is 0 or 1 or 2 or 11 or 13 && style.Mine;
            if (kind is 9 or 10 or 12) mine = false;
            if (kind is 9 or 10) strict = false;
            if (strict && mine) mine = false;
            next = new VividNoteStyle(width, strict, mine, kind == 2)
            {
                Kind = kind,
                Color = color,
                SideColor = kind == 0 && style.SideColor,
                DragHold = kind == 0 && style.DragHold,
                PlaySound = style.PlaySound,
                Opacity = style.Opacity,
                Direction = kind is 13 or 30 or 31 ? style.Direction : 0,
                Angle = kind == 10 ? style.Angle : 0,
                Curve = kind is 10 or 30 or 31 ? style.Curve : 0,
                FlickGlobalColor = kind == 13 && style.FlickGlobalColor,
                ShowExLabel = kind == 9 ? style.ShowExLabel : true,
                BgNode = kind == 10 ? style.BgNode : 0,
                BgCenterX = kind == 10 ? style.BgCenterX : 0.5,
                BgWidth = kind == 10 ? style.BgWidth : 0.25,
                BgBeforeCurve = kind == 10 ? style.BgBeforeCurve : 0,
                BgAfterCurve = kind == 10 ? style.BgAfterCurve : 0,
                BgWaveDensity = style.BgWaveDensity,
                BgAmpBefore = style.BgAmpBefore,
                BgAmpAfter = style.BgAmpAfter,
                BgFreeBounds = kind == 10 && style.BgFreeBounds,
                BgFreePlacement = kind == 10 && style.BgFreePlacement
            };
        }
        if (kind == 12) next = next with { Width = 1 };
        else if (kind == 1) next = next with { Width = Math.Max(next.Width, 2) };
        style = next.Normalized();
        kindMemory[style.Kind] = style;
        NormalizeState();
        NotifyChanged();
    }

    private void SetWidth(int width)
    {
        if (style.Kind == 12) width = 1;
        else if (style.Kind == 1) width = Math.Max(width, 2);
        style = style with { Width = width };
        NormalizeState();
        NotifyChanged();
    }

    private void ApplyCustomColor()
    {
        var normalized = VividNoteStyle.NormalizeColor(customColorBox.Text);
        if (normalized == null)
        {
            summary.Text = "颜色格式无效：请输入 #RRGGBB 或 #AARRGGBB";
            return;
        }
        style = style with { Color = normalized };
        NormalizeState();
        NotifyChanged();
    }

    private void StartEyedropper()
    {
        summary.Text = "吸色中：请点击屏幕任意位置取色…";
        eyedropperReady = false;
        eyedropperPickedDown = false;
        eyedropperTimer?.Stop();
        eyedropperTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        eyedropperTimer.Tick += (_, _) => PollEyedropper();
        eyedropperTimer.Start();
    }

    private void PollEyedropper()
    {
        const int VkLButton = 0x01;
        var down = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        if (!eyedropperReady)
        {
            if (!down) eyedropperReady = true;
            return;
        }
        if (!down)
        {
            eyedropperPickedDown = false;
            return;
        }
        if (eyedropperPickedDown) return;
        eyedropperPickedDown = true;
        eyedropperTimer?.Stop();
        if (!GetCursorPos(out var point)) return;
        var hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return;
        var pixel = GetPixel(hdc, point.X, point.Y);
        _ = ReleaseDC(IntPtr.Zero, hdc);
        if (pixel == 0xFFFFFFFF) return;
        var color = Color.FromRgb((byte)(pixel & 0xFF), (byte)((pixel >> 8) & 0xFF), (byte)((pixel >> 16) & 0xFF));
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        style = style with { Color = hex };
        NormalizeState();
        NotifyChanged();
        summary.Text = $"已吸取颜色：{hex}";
    }

    private static Slider MakeOptionSlider(string _, double min, double max, double tick, double value) => new()
    {
        Minimum = min,
        Maximum = max,
        TickFrequency = tick,
        Value = value,
        Width = 170,
        Height = 22
    };

    private static StackPanel MakeSliderRow(string label, Slider slider) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children =
        {
            new TextBlock
            {
                Text = label,
                FontSize = 11,
                Width = 32,
                Foreground = new SolidColorBrush(Color.Parse("#D7DDE2")),
                VerticalAlignment = VerticalAlignment.Center
            },
            slider
        }
    };

    private void NotifyChanged() => StyleRequested?.Invoke(style.Normalized(), false);

    private static int NearestSdvxWidthIndex(double lanes)
    {
        var widths = new[] { 0.25, 0.5, 0.75, 1.0, 1.5, 2.0 };
        var best = 0;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < widths.Length; i++)
        {
            var d = Math.Abs(widths[i] - lanes);
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    private void NormalizeState()
    {
        style = style.Normalized();
        syncing = true;
        try
        {
            strictBox.IsChecked = style.Strict;
            mineBox.IsChecked = style.Mine;
            flagsRow.IsVisible = style.Kind is 0 or 1 or 2 or 11 or 12 or 13;
            mineBox.IsEnabled = style.Kind != 12;
            widthRow.IsVisible = style.Kind is not (20 or 21 or 22 or 23 or 30 or 31);
            sdvxPanel.IsVisible = style.Kind is 20 or 21 or 22 or 23;
            sdvxFreeBox.IsVisible = style.Kind is 20 or 22;
            sdvxOobBox.IsVisible = style.Kind is 20 or 22;
            sdvxSeamlessBox.IsVisible = style.Kind is 20 or 22;
            sdvxWidthRow.IsVisible = style.Kind is 20 or 22 or 23;
            arcCurveRow.IsVisible = style.Kind is 20 or 22;
            arcCurveCombo.SelectedIndex = Array.IndexOf(VividNoteStyle.ArcCurveTypes, VividNoteStyle.NormalizeArcCurveType(style.SdvxCurveType));
            sdvxWidthCombo.SelectedIndex = style.Kind is 20 or 22 or 23
                ? NearestSdvxWidthIndex(style.SdvxWidthLanes)
                : 1;
            for (var i = 0; i < sdvxOpacityButtons.Length; i++)
                ApplyChosen(sdvxOpacityButtons[i], style.SdvxOpacity == (i switch { 0 => 25, 1 => 50, 2 => 75, _ => 100 }));
            sdvxFreeBox.IsChecked = style.SdvxFreePlacement;
            sdvxOobBox.IsChecked = style.SdvxOutOfBounds;
            sdvxSeamlessBox.IsChecked = style.SdvxSeamless;
            sdvxSoundBox.IsChecked = style.PlaySound;
            var strengths = new[] { 50, 100, 150, 200 };
            sdvxStrengthCombo.SelectedIndex = Array.IndexOf(strengths, style.SdvxEffectStrength) is var strengthIndex && strengthIndex >= 0 ? strengthIndex : 1;
            var effectList = SdvxEffectCatalog.ForKind(style.Kind);
            var activeMask = style.EffectiveSdvxEffectMask;
            sdvxEffectTogglePanel.Children.Clear();
            sdvxEffectToggles.Clear();
            var selectedNames = new List<string>();
            foreach (var effect in effectList)
            {
                if (effect.Id == 0) continue;
                var effectId = effect.Id;
                var button = MakeChoiceButton(effect.Name, 10);
                AutomationProperties.SetAutomationId(button, $"VividNotePicker.Sdvx.Effect.{effect.Id}");
                ToolTip.SetTip(button, effect.Description);
                var chosen = (activeMask & (1 << effectId)) != 0;
                ApplyChosen(button, chosen);
                button.Click += (_, _) =>
                {
                    var mask = style.EffectiveSdvxEffectMask;
                    var bit = 1 << effectId;
                    mask = (mask & bit) != 0 ? mask & ~bit : mask | bit;
                    var first = mask != 0 ? System.Numerics.BitOperations.TrailingZeroCount(mask) : 0;
                    style = style with { SdvxEffectMask = mask, SdvxEffect = first };
                    NormalizeState();
                    NotifyChanged();
                };
                sdvxEffectToggles.Add((effectId, button));
                sdvxEffectTogglePanel.Children.Add(button);
                if (chosen) selectedNames.Add(effect.Name);
            }
            sdvxEffectHint.Text = effectList.Count <= 1
                ? "当前类型无可用特殊效果"
                : "多选：点击多个效果即叠加；再次点击取消。当前组合（" + selectedNames.Count + "）：" +
                  (selectedNames.Count == 0 ? "无" : string.Join(" + ", selectedNames));
            var hintBlock = sdvxPanel.Tag as TextBlock;
            if (hintBlock != null)
                hintBlock.Text = selectedNames.Count == 0 ? "当前：无特殊效果" : "当前组合：" + string.Join(" + ", selectedNames);
            for (var i = 0; i < sdvxColorButtons.Count; i++)
            {
                var expected = i switch { 0 => "#3EC7FF", 1 => "#FF5C68", 2 => "#FF9A2E", _ => "#C49CFF" };
                ApplyChosen(sdvxColorButtons[i], string.Equals(style.Color, expected, StringComparison.OrdinalIgnoreCase));
            }
            if (style.Color != null)
            {
                sdvxColorRing.SelectedColor = style.Color;
                if (!sdvxCustomColorBox.IsFocused) sdvxCustomColorBox.Text = style.Color;
            }
            colorRow.IsVisible = style.Kind is not (20 or 21 or 22 or 23 or 30);
            singleOptionRow.IsVisible = style.Kind == 0;
            backgroundPanel.IsVisible = style.Kind == 10;
            scriptPanel.IsVisible = style.Kind == 50;
            scriptBox.Text = style.Kind == 50 ? style.ScriptEffect ?? "" : "";
            flickPanel.IsVisible = style.Kind == 13;
            maskShapePanel.IsVisible = style.Kind is 30 or 31;
            decalOptionsPanel.IsVisible = style.Kind is 30 or 31;
            exPanel.IsVisible = style.Kind == 9;
            decalMuteSoundBox.IsChecked = style.PlaySound;
            if (decalWidthCombo.SelectedIndex != Math.Clamp(decalWidthValue, 1, 16) - 1)
                decalWidthCombo.SelectedIndex = Math.Clamp(decalWidthValue, 1, 16) - 1;
            SyncTintWidthCombos();
            exLabelBox.IsChecked = style.ShowExLabel;
            flickGlobalBox.IsChecked = style.FlickGlobalColor;
            bgFreeBox.IsChecked = style.BgFreeBounds;
            bgFreePlacementBox.IsChecked = style.BgFreePlacement;
            bgCenterSlider.Value = style.BgCenterX * 100;
            bgWidthSlider.Value = style.BgWidth * 100;
            bgDensitySlider.Value = Math.Clamp(style.BgWaveDensity, bgDensitySlider.Minimum, bgDensitySlider.Maximum);
            bgAmpBeforeSlider.Value = Math.Clamp(style.BgAmpBefore * 100, bgAmpBeforeSlider.Minimum, bgAmpBeforeSlider.Maximum);
            bgAmpAfterSlider.Value = Math.Clamp(style.BgAmpAfter * 100, bgAmpAfterSlider.Minimum, bgAmpAfterSlider.Maximum);
            if (!bgCenterInput.IsFocused)
                bgCenterInput.Text = (style.BgCenterX * 100).ToString("0.###", CultureInfo.InvariantCulture);
            if (!bgWidthInput.IsFocused)
                bgWidthInput.Text = (style.BgWidth * 100).ToString("0.###", CultureInfo.InvariantCulture);
            if (!overallWidthBox.IsFocused)
                overallWidthBox.Text = OverallWidthForStyle(style).ToString(CultureInfo.InvariantCulture);
            if (bgCurveCombo.SelectedIndex != Math.Clamp(style.BgAfterCurve, 0, VividCurveNames.Length - 1))
                bgCurveCombo.SelectedIndex = Math.Clamp(style.BgAfterCurve, 0, VividCurveNames.Length - 1);
            bgNodeInfo.Text = $"节点 #{style.BgNode + 1}：中心X {style.BgCenterX * 100:0.#}% · 宽度 {style.BgWidth * 100:0.#}% · 下一段曲线 {(style.BgAfterCurve >= 0 && style.BgAfterCurve < VividCurveNames.Length ? VividCurveNames[style.BgAfterCurve] : "B")}";
            bgNodeButtons[0].Content = $"◀ 节点 #{style.BgNode + 1}";
            bgNodeButtons[1].Content = $"节点 #{style.BgNode + 1} ▶";
            sideColorBox.IsChecked = style.SideColor;
            dragHoldBox.IsChecked = style.DragHold;
            playSoundBox.IsChecked = style.PlaySound;
            for (var i = 0; i < 6; i++)
            {
                var opacity = i switch { 0 => 5, 1 => 15, 2 => 25, 3 => 50, 4 => 75, _ => 100 };
                ApplyChosen(opacityButtons[i], style.Kind == 10 && style.Opacity == opacity);
            }
            for (var i = 0; i < 4; i++)
            {
                ApplyChosen(directionButtons[i], style.Kind == 13 && style.Direction == i);
                ApplyChosen(widthButtons[i], style.Width == i + 1);
            }
            for (var i = 0; i < maskShapeButtons.Length; i++)
                ApplyChosen(maskShapeButtons[i], style.Kind is 30 or 31 && style.Direction == i);
            for (var i = 0; i < maskCurveButtons.Length; i++)
            {
                if (maskCurveButtons[i] != null)
                    ApplyChosen(maskCurveButtons[i], style.Kind is 30 or 31 &&
                                                   (int)Math.Round(Math.Clamp(style.Curve, 0, 8)) == i);
            }
            foreach (var (kind, button) in kindButtons)
                ApplyChosen(button, style.Kind == kind);
            for (var i = 0; i < UsablePresets.Length && i < usableButtons.Count; i++)
            {
                var p = UsablePresets[i];
                ApplyChosen(usableButtons[i], style.Kind == p.Kind && style.Width == p.Width &&
                                              style.Strict == p.Strict && style.Mine == p.Mine &&
                                              style.Color == VividNoteStyle.NormalizeColor(p.Color));
            }
            for (var i = 0; i < PresetColors.Length && i < colorButtons.Length; i++)
                ApplyChosen(colorButtons[i], style.Color == VividNoteStyle.NormalizeColor(PresetColors[i].Color));
            colorRing.SelectedColor = style.Color;
            customColorBox.Text = style.Color ?? "";
            preview.Style = style;
            preview.InvalidateVisual();

            var conversion = style.Kind switch
            {
                20 => "导出：不导出（SDVX 音弧仅 Luma 生效；B 曲线/超界/无缝连接/实时音效均为 Luma 专属）",
                21 => "导出：两轨 bumper（长条→两条普通长条；SDVX 颜色/形状/实时音效仅 Luma 生效）",
                10 => $"导出：不转化，删除（透明度 {style.Opacity}%；Key 音{(style.PlaySound ? "开" : "关")}）",
                9 => "导出：严判 2 轨 bumper（EX 外观与颜色仅 Luma 生效）",
                11 => $"导出：{style.Width} 条普通长条（严判/地雷/颜色去除）",
                12 => "导出：普通单键",
                13 => $"导出：{style.Width} 个普通单键（方向/颜色/严判/地雷去除）",
                30 => "导出：不导出（Luma 专属轨道遮蔽装饰；保存后保留）",
                31 => "导出：不导出（Luma 专属轨道局部染色；保存后保留）",
                2 => $"导出：{style.Width} 条普通长条（严判/地雷/颜色去除）",
                1 when style.Width == 2 => style.Mine ? "导出：两轨地雷 bumper（type 7）"
                    : style.Strict ? "导出：两轨严判 bumper（type 8）" : "导出：两轨 bumper（type 1）",
                1 => $"导出：{style.Width} 个普通单键",
                0 when style.Width == 1 => style.Mine ? "导出：单宽地雷（type 6）" : "导出：普通单键",
                _ => $"导出：{style.Width} 个普通单键"
            };
            var widthText = style.Kind is 20 or 21
                ? ""
                : style.Kind is 30 or 31
                    ? $"（宽 {decalWidthValue}/4 轨 = {decalWidthValue / 4.0:0.##} 轨）"
                    : $"（宽 {style.Width}）";
            summary.Text = $"当前：{style.Label}{widthText}" +
                           (style.Color != null ? $" · {style.Color}" : "") +
                           $" · 不透明度 {style.SdvxOpacity}%" +
                           $" · 音效强度 {style.SdvxEffectStrength}%" +
                           (style.Kind == 0 && style.SideColor ? " · 左右染色" : "") +
                           (style.Kind is 20 or 21 ? $" · Key 音{(style.PlaySound ? "开" : "关")}" : "") +
                           (style.Kind is 30 or 31 ? $" · Key 音{(style.PlaySound ? "开" : "关")}" : "") +
                           "\n" + conversion;
        }
        finally
        {
            syncing = false;
        }
    }

    // ---- minimal Win32 eyedropper ---------------------------------------
    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);
}

/// <summary>4x8 pastel/vivid color grid (click a swatch to select a hex color).</summary>
internal sealed class VividColorGrid : Control
{
    private const int Columns = 8;
    private const int Rows = 4;
    private string? selectedColor;

    public string? SelectedColor
    {
        get => selectedColor;
        set
        {
            selectedColor = VividNoteStyle.NormalizeColor(value);
            InvalidateVisual();
        }
    }

    public event Action<string>? ColorPicked;

    protected override Size MeasureOverride(Size availableSize) => new(330, 62);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 8 || h < 8) return;
        var cellW = w / Columns;
        var cellH = h / Rows;
        for (var row = 0; row < Rows; row++)
        {
            for (var col = 0; col < Columns; col++)
            {
                var color = SwatchColor(col, row);
                var rect = new Rect(col * cellW + 1.5, row * cellH + 1.5, Math.Max(2, cellW - 3), Math.Max(2, cellH - 3));
                context.DrawRectangle(new SolidColorBrush(color), null, rect, 3, 3);
                var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                if (string.Equals(selectedColor, hex, StringComparison.OrdinalIgnoreCase))
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2), rect.Inflate(0.5), 3, 3);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (p.X < 0 || p.Y < 0 || p.X >= Bounds.Width || p.Y >= Bounds.Height) return;
        var col = Math.Clamp((int)(p.X / (Bounds.Width / Columns)), 0, Columns - 1);
        var row = Math.Clamp((int)(p.Y / (Bounds.Height / Rows)), 0, Rows - 1);
        var color = SwatchColor(col, row);
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        selectedColor = hex;
        InvalidateVisual();
        ColorPicked?.Invoke(hex);
        e.Handled = true;
    }

    internal static Color SwatchColor(int col, int row)
    {
        var hue = col * 360.0 / Columns;
        var (sat, val) = row switch
        {
            0 => (0.30, 1.00),
            1 => (0.48, 1.00),
            2 => (0.68, 1.00),
            _ => (0.78, 0.82)
        };
        return Hsv(hue, sat, val);
    }

    internal static Color Hsv(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        var c = value * saturation;
        var x = c * (1 - Math.Abs((hue / 60) % 2 - 1));
        var m = value - c;
        double r = 0, g = 0, b = 0;
        if (hue < 60) { r = c; g = x; }
        else if (hue < 120) { r = x; g = c; }
        else if (hue < 180) { g = c; b = x; }
        else if (hue < 240) { g = x; b = c; }
        else if (hue < 300) { r = x; b = c; }
        else { r = c; b = x; }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>Hue ring + inner saturation/value square (full-gamut color picker).</summary>
internal sealed class VividColorRing : Control
{
    private double hue;
    private double saturation = 0.35;
    private double value = 1.0;
    private string? selectedColor;

    public string? SelectedColor
    {
        get => selectedColor;
        set
        {
            selectedColor = VividNoteStyle.NormalizeColor(value);
            if (selectedColor != null)
            {
                var c = Color.Parse(selectedColor);
                RgbToHsv(c, out hue, out saturation, out this.value);
            }
            InvalidateVisual();
        }
    }

    public event Action<string>? ColorPicked;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var cx = 66.0;
        var cy = 64.0;
        const double outer = 46;
        const double inner = 27;
        const int segments = 72;
        for (var i = 0; i < segments; i++)
        {
            var a0 = i * 2 * Math.PI / segments;
            var a1 = (i + 1) * 2 * Math.PI / segments;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(cx + Math.Cos(a0) * outer, cy + Math.Sin(a0) * outer), true);
                ctx.LineTo(new Point(cx + Math.Cos(a1) * outer, cy + Math.Sin(a1) * outer));
                ctx.LineTo(new Point(cx + Math.Cos(a1) * inner, cy + Math.Sin(a1) * inner));
                ctx.LineTo(new Point(cx + Math.Cos(a0) * inner, cy + Math.Sin(a0) * inner));
                ctx.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(VividColorGrid.Hsv(i * 360.0 / segments, 0.92, 1)), null, geometry);
        }
        var size = 34.0;
        var sv = new Rect(cx - size / 2, cy - size / 2, size, size);
        for (var row = 0; row < 7; row++)
        {
            for (var col = 0; col < 7; col++)
            {
                var color = VividColorGrid.Hsv(hue, col / 6.0, 1 - row / 6.0);
                context.DrawRectangle(new SolidColorBrush(color), null,
                    new Rect(sv.X + sv.Width * col / 7.0, sv.Y + sv.Height * row / 7.0,
                        sv.Width / 7.0 + 0.5, sv.Height / 7.0 + 0.5));
            }
        }
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#1B2024")), 1.5), sv);
        // hue marker
        var angle = hue * Math.PI / 180.0;
        var mid = (outer + inner) / 2;
        var marker = new Point(cx + Math.Cos(angle) * mid, cy + Math.Sin(angle) * mid);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2.2), marker, 5, 5);
        context.DrawEllipse(new SolidColorBrush(Color.Parse("#1B2024")), null, marker, 2.4, 2.4);
        // sv marker
        var svPoint = new Point(sv.X + saturation * sv.Width, sv.Y + (1 - value) * sv.Height);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), svPoint, 3.6, 3.6);
        context.DrawEllipse(new SolidColorBrush(Color.Parse("#1B2024")), null, svPoint, 1.6, 1.6);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        UpdateFromPoint(e.GetPosition(this));
        e.Handled = true;
    }

    private void UpdateFromPoint(Point p)
    {
        var cx = 66.0;
        var cy = 64.0;
        var dx = p.X - cx;
        var dy = p.Y - cy;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist >= 27 && dist <= 48)
        {
            hue = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360) % 360;
        }
        else if (Math.Abs(dx) <= 17 && Math.Abs(dy) <= 17)
        {
            saturation = Math.Clamp((dx + 17) / 34.0, 0, 1);
            value = Math.Clamp(1 - (dy + 17) / 34.0, 0, 1);
        }
        else
        {
            return;
        }
        var color = VividColorGrid.Hsv(hue, saturation, value);
        selectedColor = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        InvalidateVisual();
        ColorPicked?.Invoke(selectedColor);
    }

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        v = max;
        s = max <= 0 ? 0 : delta / max;
        if (delta <= 1e-9) { h = 0; return; }
        if (max == r) h = 60 * (((g - b) / delta) % 6);
        else if (max == g) h = 60 * ((b - r) / delta + 2);
        else h = 60 * ((r - g) / delta + 4);
        if (h < 0) h += 360;
    }
}

/// <summary>Four-lane preview of the selected 4KSP style.</summary>
internal sealed class VividNotePreview : Control
{
    public VividNoteStyle Style { get; set; } = VividNoteStyle.Default;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4) return;
        var track = new Rect(4, 4, w - 8, h - 8);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#0E1215")),
            new Pen(new SolidColorBrush(Color.Parse("#2B3338")), 1), track, 3, 3);
        var laneWidth = track.Width / 4;
        var lanePen = new Pen(new SolidColorBrush(Color.Parse("#39454E")), 1);
        for (var i = 1; i < 4; i++)
            context.DrawLine(lanePen,
                new Point(track.X + laneWidth * i, track.Y + 2),
                new Point(track.X + laneWidth * i, track.Bottom - 2));
        for (var i = 0; i < 4; i++)
        {
            var text = new FormattedText(
                (i + 1).ToString(),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                9,
                new SolidColorBrush(Color.Parse("#73808A")));
            context.DrawText(text, new Point(track.X + laneWidth * (i + 0.5) - 3, track.Bottom - 14));
        }

        var style = Style.Normalized();
        var span = Math.Clamp(style.Width, 1, 4);
        var lane = span == 1 ? 1 : 0;
        if (style.Kind == 12) lane = 0;
        var pad = Math.Max(3.0, laneWidth * 0.05);
        var left = track.X + laneWidth * lane + pad;
        var width = laneWidth * span - pad * 2;
        var plateHeight = Math.Max(16.0, track.Height * 0.46);
        var y = track.Y + (track.Height - 14 - plateHeight) / 2;
        var rect = new Rect(left, y, width, plateHeight);
        var custom = VividNoteVisuals.ParseColor(style.Color);

        if (style.Kind == 10)
        {
            var c = VividNoteVisuals.BackgroundColor(style.Color);
            var alpha = (byte)Math.Clamp(255 * style.Opacity / 100, 0, 255);
            var body = new Rect(rect.X, rect.Y - 6, rect.Width, rect.Height + 12);
            var center = body.Center;
            using (context.PushTransform(Matrix.CreateTranslation(center.X, center.Y)))
            using (context.PushTransform(Matrix.CreateRotation(style.Angle * Math.PI / 180.0)))
            using (context.PushTransform(Matrix.CreateTranslation(-center.X, -center.Y)))
                context.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)), null, body, style.Curve == 0 ? 2 : 8, style.Curve == 0 ? 2 : 8);
            return;
        }
        if (style.Kind == 9)
        {
            var orange = custom ?? Color.Parse("#FF9A2E");
            var lighter = VividNoteVisuals.Lighten(orange, 0.25);
            for (var i = 4; i >= 1; i--)
                context.DrawRectangle(null,
                    new Pen(new SolidColorBrush(Color.FromArgb((byte)(30 + (4 - i) * 22), lighter.R, lighter.G, lighter.B)), 2.2),
                    rect.Inflate(i * 2.6), 5, 5);
            context.DrawRectangle(new SolidColorBrush(lighter),
                new Pen(new SolidColorBrush(VividNoteVisuals.Lighten(orange, 0.55)), 1.4), rect, 3, 3);
            if (style.ShowExLabel)
            {
                var ex = new FormattedText("EX", System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold),
                    Math.Max(9, rect.Height * 0.42), new SolidColorBrush(Color.Parse("#5A3210")));
                context.DrawText(ex, new Point(rect.Center.X - ex.Width / 2, rect.Center.Y - ex.Height / 2));
            }
            return;
        }
        if (style.Kind == 2)
        {
            var bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2) : VividNoteVisuals.HoldColor(lane, span);
            if (style.Mine) bodyColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.1) : Color.Parse("#171010");
            var body = new Rect(rect.X, rect.Y - 5, rect.Width, rect.Height + 10);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(205, bodyColor.R, bodyColor.G, bodyColor.B)),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#F1F1FF")), style.Mine ? 2.2 : 1.4), body, 3, 3);
            context.DrawRectangle(new SolidColorBrush(style.Mine ? Color.Parse("#120C0C") : Color.Parse("#F5F6FA")),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#8E949E")), 1.2), rect, 3, 3);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind == 11)
        {
            var fill = style.Mine ? (custom ?? Color.Parse("#0A0808"))
                : (custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.15)
                : span == 1 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                : VividNoteVisuals.BumperColor(span, lane));
            var body = new Rect(rect.X, rect.Y - 5, rect.Width, rect.Height + 10);
            context.DrawRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : Color.Parse("#EDEDFF")), 1.8), body, 3, 3);
            if (!style.Mine)
            {
                using (context.PushClip(body))
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1.8);
                    for (var x = body.Left - body.Height; x < body.Right + body.Height; x += 11)
                        context.DrawLine(pen, new Point(x, body.Bottom), new Point(x + body.Height, body.Top));
                }
            }
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), body.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind is 12 or 13)
        {
            var flickDirectionColor = style.Direction switch
            {
                0 => Color.Parse("#6AA9FF"),
                1 => Color.Parse("#FF7A88"),
                2 => Color.Parse("#8FE3A8"),
                _ => Color.Parse("#C49CFF")
            };
            var fill = style.Mine ? (custom ?? Color.Parse("#080808"))
                : custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
                : style.Kind == 12 ? VividNoteVisuals.BumperColor(2, lane < 2 ? 0 : 2)
                : style.FlickGlobalColor ? flickDirectionColor : Color.Parse("#F3F4F8");
            context.DrawRectangle(new SolidColorBrush(fill),
                new Pen(new SolidColorBrush(style.Mine ? Color.Parse("#FF1F2B") : VividNoteVisuals.Darker(fill, 0.3)), style.Mine ? 2.4 : 1.3), rect, 3, 3);
            if (style.Kind == 12 && !style.Mine)
            {
                using (context.PushClip(rect))
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(95, 255, 255, 255)), 1.8);
                    for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += 10)
                        context.DrawLine(pen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
                }
            }
            if (style.Kind == 13)
                DrawArrowPreview(context, rect, style.Direction,
                    fill.R * 0.299 + fill.G * 0.587 + fill.B * 0.114 > 175 ? Color.Parse("#3D4654") : Colors.White);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.6), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Mine)
        {
            context.DrawRectangle(new SolidColorBrush(custom ?? Color.Parse("#050505")),
                new Pen(new SolidColorBrush(Color.Parse("#FF1F2B")), 2.4), rect, 3, 3);
            if (style.Strict)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 1.8), rect.Deflate(3), 2, 2);
            return;
        }
        if (style.Kind == 1)
        {
            var color = custom ?? VividNoteVisuals.BumperColor(span, lane);
            if (custom != null) color = VividNoteVisuals.Lighten(color, 0.2);
            context.DrawRectangle(new SolidColorBrush(color), null, rect, 3, 3);
            using (context.PushClip(rect))
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(100, 255, 255, 255)), 2.0);
                for (var x = rect.Left - rect.Height; x < rect.Right + rect.Height; x += 11)
                    context.DrawLine(pen, new Point(x, rect.Bottom), new Point(x + rect.Height, rect.Top));
            }
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#EDEDFF")), 1.4), rect, 3, 3);
            if (style.Strict)
            {
                var inner = rect.Deflate(Math.Max(3, rect.Height * 0.2));
                if (inner.Width > 2 && inner.Height > 2)
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#FFFFFF")), 2.0), inner, 2, 2);
            }
            return;
        }
        var fillColor = custom != null ? VividNoteVisuals.Lighten(custom.Value, 0.2)
            : style.SideColor ? VividNoteVisuals.HoldColor(lane, span) : Color.Parse("#F3F4F8");
        context.DrawRectangle(new SolidColorBrush(fillColor),
            new Pen(new SolidColorBrush(VividNoteVisuals.Darker(fillColor, 0.3)), 1.2), rect, 3, 3);
        if (style.Strict)
        {
            var inner = rect.Deflate(Math.Max(2.5, rect.Height * 0.2));
            if (inner.Width > 2 && inner.Height > 2)
                context.DrawRectangle(null, new Pen(
                    new SolidColorBrush(custom != null || style.SideColor ? Color.Parse("#FFFFFF") : Color.Parse("#6A7380")), 1.8), inner, 2, 2);
        }
    }

    private static void DrawArrowPreview(DrawingContext context, Rect rect, int direction, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 2.0);
        var cx = rect.Center.X;
        var cy = rect.Center.Y;
        for (var i = -1; i <= 1; i++)
        {
            var ox = direction switch { 0 => i * 5, 1 => i * 5 + 5, _ => 0 } + (direction >= 2 ? i * 5 : 0);
            var oy = direction >= 2 ? i * 4 + (direction == 2 ? 4 : -4) : 0;
            Point a, b, c;
            switch (direction)
            {
                case 0:
                    a = new Point(cx + ox - 3 + i * 4, cy - 4); b = new Point(cx + ox - 7 + i * 4, cy); c = new Point(cx + ox - 3 + i * 4, cy + 4); break;
                case 1:
                    a = new Point(cx + ox - 1 + i * 4, cy - 4); b = new Point(cx + ox + 3 + i * 4, cy); c = new Point(cx + ox - 1 + i * 4, cy + 4); break;
                case 2:
                    a = new Point(cx - 4, cy + oy - 1 + i * 4); b = new Point(cx, cy + oy - 5 + i * 4); c = new Point(cx + 4, cy + oy - 1 + i * 4); break;
                default:
                    a = new Point(cx - 4, cy + oy + 1 + i * 4); b = new Point(cx, cy + oy + 5 + i * 4); c = new Point(cx + 4, cy + oy + 1 + i * 4); break;
            }
            context.DrawLine(pen, a, b);
            context.DrawLine(pen, b, c);
        }
    }
}

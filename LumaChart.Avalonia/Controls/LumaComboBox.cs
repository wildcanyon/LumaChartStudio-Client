using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LumaChart.Avalonia;

/// <summary>
/// ComboBox whose selected-item face always follows SelectedItem/SelectedIndex.
/// Avalonia 12's ComboBox keeps a stale SelectionBoxItem / face container after
/// the selection changes (ready-made ComboBoxItem items, programmatic selection,
/// UIA selection). This subclass re-feeds the template's PART_ContentPresenter
/// directly from SelectedItem on every change, so every dropdown built with it
/// always shows the real selected value.
/// </summary>
public sealed class LumaComboBox : ComboBox
{
    private bool syncing;
    private int retryCount;

    protected override Type StyleKeyOverride => typeof(ComboBox);

    public LumaComboBox()
    {
        SelectionChanged += (_, _) => ScheduleSync();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == SelectedItemProperty || e.Property == SelectedIndexProperty ||
                e.Property == IsEditableProperty || e.Property == PlaceholderTextProperty)
                ScheduleSync();
        };
        AttachedToVisualTree += (_, _) => { retryCount = 0; ScheduleSync(); };
        Loaded += (_, _) => { retryCount = 0; ScheduleSync(); };
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        retryCount = 0;
        ScheduleSync();
    }

    private void ScheduleSync() => Dispatcher.UIThread.Post(SyncFace, DispatcherPriority.Loaded);

    private void SyncFace()
    {
        if (syncing || IsEditable) return;
        // Avalonia 12 Fluent ComboBox template: outer ContentPresenter
        // (PART_ContentPresenter) is the whole face; inside it the actual text
        // host is a ContentControl named "ContentPresenter". Feed that inner
        // host directly from SelectedItem so the stale SelectionBoxItem never
        // keeps the old text, while the glyph/background/popup stay intact.
        var host = this.GetVisualDescendants().OfType<ContentControl>()
            .FirstOrDefault(c => !ReferenceEquals(c, this) && c.Name == "ContentPresenter");
        if (host == null)
        {
            if (retryCount++ < 12)
                DispatcherTimer.RunOnce(ScheduleSync, TimeSpan.FromMilliseconds(70));
            return;
        }
        var text = DisplayText();
        if (host.Content is string existing && existing == text) return;
        try
        {
            syncing = true;
            host.Content = text;
            host.InvalidateMeasure();
            host.InvalidateVisual();
        }
        finally
        {
            syncing = false;
        }
    }

    private string DisplayText()
    {
        var item = SelectedItem;
        if (item == null) return PlaceholderText ?? "";
        if (item is ComboBoxItem cbi) return cbi.Content as string ?? cbi.Content?.ToString() ?? "";
        if (item is string s) return s;
        if (item is TextBlock tb) return tb.Text ?? "";
        return item.ToString() ?? "";
    }
}

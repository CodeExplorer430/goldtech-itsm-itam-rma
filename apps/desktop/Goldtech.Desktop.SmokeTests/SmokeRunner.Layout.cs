using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Rma;
using Goldtech.Desktop.Views;
using Goldtech.Desktop.Views.AiDraft;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// All-pages layout walk at fixed window sizes, and the AI editor. A size the host cannot give the window is reported as
/// INFO "NOT TESTED", never as a pass. The "simulated" sizes are the effective pixel sizes of scaled screens applied to the
/// window: size simulation only, text and pixel rounding at that DPI are not exercised.
/// </summary>
internal sealed partial class SmokeRunner
{
    private static readonly (double Width, double Height, string Note)[] LayoutSizes =
    [
        (1000, 600, ""), (1024, 768, ""), (1180, 720, ""), (1280, 720, ""), (1366, 768, ""), (1440, 900, ""),
        (1920, 1000, ""), (1920, 1080, ""), (2560, 1440, ""),
        (1093, 614, "size simulation of 1366x768 at 125%, not DPI"), (911, 512, "size simulation of 1366x768 at 150%, not DPI"),
        (1024, 576, "size simulation of 1280x720 at 125%, not DPI"), (853, 480, "size simulation of 1280x720 at 150%, not DPI"),
    ];

    /// <summary>Sizes the window; false when the host did not give that size (work area clamp).</summary>
    private async Task<bool> TryResizeAsync(double width, double height)
    {
        // The app lowers its own minimums to the work area at startup; do the same for a smaller simulated screen.
        _window.MinWidth = Math.Min(1000, width);
        _window.MinHeight = Math.Min(600, height);
        _window.Width = width;
        _window.Height = height;
        _window.UpdateLayout();
        await FlushAsync();
        var area = SystemParameters.WorkArea;
        return width <= area.Width + 1 && height <= area.Height + 1
            && Math.Abs(_window.ActualWidth - width) <= 2 && Math.Abs(_window.ActualHeight - height) <= 2;
    }

    private void NotTested(string id, double width, double height) => report.Info(id, $"NOT TESTED at {width:0}x{height:0}: the host clamped the window",
        $"actual={_window.ActualWidth:0}x{_window.ActualHeight:0} workArea={SystemParameters.WorkArea.Width:0}x{SystemParameters.WorkArea.Height:0}");

    /// <summary>Opens one synthetic asset and RMA case so the detail views, and the controls in their DataTemplates, are on screen.</summary>
    private async Task OpenModuleRecordsAsync()
    {
        foreach (var module in _window.Shell.Modules)
        {
            if (module.Content is AssetRepairViewModel assets)
            {
                await assets.LoadAssetsCommand.ExecuteAsync(null);
                if (assets.Assets.FirstOrDefault() is { } asset)
                {
                    await assets.OpenAssetCommand.ExecuteAsync(asset);
                }
            }
            else if (module.Content is RmaWorkbenchViewModel rma)
            {
                await rma.RefreshCommand.ExecuteAsync(null);
                if (rma.Results.FirstOrDefault() is { } serviceCase)
                {
                    await rma.OpenCaseCommand.ExecuteAsync(serviceCase);
                }
            }
        }
    }

    /// <summary>The queue pages, each with the action that shows it and (for page switches) the element focus must land in.</summary>
    private IEnumerable<(string Name, Action Open, Func<DependencyObject?>? Host)> Pages()
    {
        var shell = _window.Shell;
        yield return ("queue", () => Execute(Binding(Key.Q, ModifierKeys.Alt)), null);
        yield return ("workspace", () => Execute(Binding(Key.F2, ModifierKeys.None)), () => Descendants<WorkspacePage>(_window).FirstOrDefault());
        foreach (var module in shell.Modules.Where(m => m.Capability.State != CapabilityState.Unavailable))
        {
            yield return ($"module-{module.Kind}", () => shell.OpenModuleCommand.Execute(module),
                () => Descendants<ContentControl>(_window).FirstOrDefault(c => ReferenceEquals(c.Content, module.Content)));
        }
    }

    private async Task SettleAsync()
    {
        await FlushAsync();
        await WaitUntilAsync(() => !_window.Shell.Detail.IsBusy);
        await FlushAsync();
        await FlushAsync();
    }

    private async Task CheckPageQualityAsync()
    {
        var nameProblems = new List<string>();
        var focusProblems = new List<string>();
        var switches = 0;
        var tested = 0;
        await OpenModuleRecordsAsync();

        foreach (var (width, height, note) in LayoutSizes)
        {
            var id = $"Q1.layout.{width:0}x{height:0}";
            if (!await TryResizeAsync(width, height))
            {
                NotTested(id, width, height);
                continue;
            }

            tested++;
            var problems = new List<string>();
            var gridScroll = "not measured";
            if (_window.IsCompact != _window.ActualWidth < Goldtech.Desktop.MainWindow.CompactBelowWidth)
            {
                problems.Add($"compact={_window.IsCompact}");
            }

            var templated = 0;
            foreach (var (page, open, host) in Pages())
            {
                open();
                await SettleAsync();
                if (host?.Invoke() is { } root)
                {
                    switches++;
                    if (FocusManager.GetFocusedElement(_window) is not DependencyObject focused || !IsInside(focused, root))
                    {
                        focusProblems.Add($"{page} @{width:0}: focus is not inside the new page");
                    }
                }

                if (page == "queue")
                {
                    gridScroll = await CheckQueueGridAsync(width, problems);
                }

                templated += AppControls().Count(c => c.TemplatedParent is ContentPresenter);
                problems.AddRange(LayoutProblems(page));
                nameProblems.AddRange(NameProblems(page));
                if (width is 1000 or 1280 or 911 or 853 || height is 1080) // every size would slow the run past its watchdog
                {
                    Capture($"06-{page}-{width:0}x{height:0}");
                }
            }

            Check(id, $"No control is clipped or squeezed at {width:0}x{height:0}{(note.Length > 0 ? $" ({note})" : string.Empty)}", problems.Count == 0,
                problems.Count == 0 ? $"compact={_window.IsCompact} gridScrollableWidth={gridScroll} templateControls={templated}"
                    : $"gridScrollableWidth={gridScroll}; " + string.Join("; ", problems.Distinct().Take(8)));
        }

        Check("Q1.layout", "At least one window size was really tested", tested > 0, $"tested={tested} of {LayoutSizes.Length}");
        Check("Q2.names", "Every interactive control exposes an accessible name and visible button text is contained in it (WCAG 2.5.3)", nameProblems.Count == 0,
            nameProblems.Count == 0 ? $"{tested} sizes" : string.Join("; ", nameProblems.Distinct().Take(12)));
        Check("Q5.focus", "Switching to the workspace or a module moves focus into the new page", switches > 0 && focusProblems.Count == 0,
            focusProblems.Count == 0 ? $"{switches} switches" : string.Join("; ", focusProblems.Take(8)));
        await TryResizeAsync(1280, 720);
        Execute(Binding(Key.Q, ModifierKeys.Alt));
        await SettleAsync();
        await CheckLiveRegionsAsync();
    }

    /// <summary>With a row selected the grid must not scroll sideways from 1000 px up; the summary pane must stay on screen at every size.</summary>
    private async Task<string> CheckQueueGridAsync(double width, List<string> problems)
    {
        var queue = _window.Shell.Queue;
        queue.SelectedTicket ??= queue.Tickets.FirstOrDefault();
        await SettleAsync();
        var page = Descendants<QueuePage>(_window).FirstOrDefault();
        var grid = Descendants<DataGrid>(_window).FirstOrDefault(g => AutomationProperties.GetName(g) == "Assigned jobs queue");
        var scroller = grid is null ? null : Descendants<ScrollViewer>(grid).FirstOrDefault();
        var pane = (page?.Content as Grid)?.Children.OfType<Border>().FirstOrDefault(b => Grid.GetColumn(b) == 2);
        if (grid is null || scroller is null || pane is null || grid.SelectedItem is null || grid.ActualHeight <= 20)
        {
            problems.Add($"queue: gridHeight={grid?.ActualHeight:0} scroller={scroller is not null} pane={pane is not null} selected={grid?.SelectedItem is not null}");
            return "not measured";
        }

        if (width >= 1000 && scroller.ScrollableWidth > 0.5)
        {
            problems.Add($"queue: grid scrolls sideways by {scroller.ScrollableWidth:0} px with a row selected");
        }

        var bounds = pane.TransformToAncestor(_window).TransformBounds(new Rect(0, 0, pane.ActualWidth, pane.ActualHeight));
        if (bounds.Right > _window.ActualWidth + 1.5 || pane.ActualWidth < 200)
        {
            problems.Add($"queue: summary pane right={bounds.Right:0} width={pane.ActualWidth:0} in a {_window.ActualWidth:0} px window");
        }

        return $"{scroller.ScrollableWidth:0}";
    }

    /// <summary>Visible controls written by this app, including those from DataTemplates; library control-template parts are left out.</summary>
    private IEnumerable<Control> AppControls() => Descendants<Control>(_window).Where(c => c.IsVisible && c.TemplatedParent is null or ContentPresenter
        && c is TextBoxBase or (ButtonBase and not DataGridColumnHeader) or ComboBox or DataGrid or PasswordBox);

    private IEnumerable<string> LayoutProblems(string page)
    {
        foreach (var c in AppControls().Where(c => c.ActualWidth > 0))
        {
            var label = $"{page}: {c.GetType().Name} '{AutomationProperties.GetName(c)}'";
            if (c is TextBoxBase or ButtonBase && c.ActualWidth < (c is TextBoxBase ? 120 : c is CheckBox or RadioButton ? 16 : 40))
            {
                yield return $"{label} only {c.ActualWidth:0} px wide";
            }

            var scroller = Ancestor<ScrollViewer>(c);
            var reference = (FrameworkElement)(scroller ?? (DependencyObject)_window);
            var bounds = c.TransformToAncestor(reference).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            var limit = scroller is null ? _window.ActualWidth
                : scroller.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled ? scroller.ViewportWidth : double.PositiveInfinity;
            if (bounds.Right > limit + 1.5)
            {
                yield return $"{label} extends {bounds.Right - limit:0} px past the visible width";
            }

            if (scroller is null && bounds.Bottom > _window.ActualHeight + 1.5)
            {
                yield return $"{label} extends {bounds.Bottom - _window.ActualHeight:0} px below the window and cannot be scrolled to";
            }
        }
    }

    private async Task CheckAiEditorAsync()
    {
        var detail = _window.Shell.Detail;
        foreach (var (width, height) in new[] { (1000.0, 600.0), (1180.0, 720.0) })
        {
            var id = $"Q7.ai-editor.{width:0}";
            if (!await TryResizeAsync(width, height))
            {
                NotTested(id, width, height);
                continue;
            }

            Execute(Binding(Key.F2, ModifierKeys.None));
            await SettleAsync();
            detail.NewWorkLog = "Synthetic smoke note: replaced 1 fan, retest passed on 2026-01-05";
            detail.OpenAiEditorCommand.Execute(null);
            await SettleAsync();
            if (Descendants<AiDraftEditorView>(_window).FirstOrDefault() is not { IsVisible: true } editor || detail.AiEditor is not { } model)
            {
                report.Fail(id, "AI editor opens in the workspace", $"open={detail.IsAiEditorOpen} canDocument={detail.CanDocument}");
                continue;
            }

            await model.RequestSuggestionCommand.ExecuteAsync(null);
            await SettleAsync();
            var problems = LayoutProblems("ai-editor").ToList();
            // WPF sets a layout clip on an element that was arranged smaller than it needs.
            problems.AddRange(Descendants<FrameworkElement>(editor).Prepend(editor)
                .Where(e => e.IsVisible && e.TemplatedParent is null or ContentPresenter && e is Control or TextBlock or Border
                    && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(e) is not null)
                .Select(e => $"{e.GetType().Name} '{AutomationProperties.GetName(e)}' is layout-clipped"));
            editor.BringIntoView();
            await FlushAsync();
            Capture($"07-ai-editor-{width:0}");
            Check(id, $"AI editor with a suggestion is not clipped at {width:0}x{height:0}", problems.Count == 0,
                problems.Count == 0 ? $"editorWidth={editor.ActualWidth:0} state={model.State}" : string.Join("; ", problems.Take(8)));

            var cancel = Descendants<Button>(editor).FirstOrDefault(b => b.Content is "Cancel request");
            Check($"Q8.escape.{width:0}", "'Cancel request' is marked IsCancel (a real Escape press is on the manual checklist)", cancel is { IsCancel: true },
                $"found={cancel is not null} isCancel={cancel?.IsCancel}");
            model.DiscardCommand.Execute(null);
            detail.NewWorkLog = string.Empty;
            await SettleAsync();
        }

        await TryResizeAsync(1280, 720);
        Execute(Binding(Key.Q, ModifierKeys.Alt));
        await SettleAsync();
    }
}

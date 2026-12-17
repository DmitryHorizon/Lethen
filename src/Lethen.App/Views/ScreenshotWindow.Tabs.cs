using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotWindow
{
    private sealed class ScreenshotTab(
        ScreenshotDocument document, Func<byte[],Task<bool>> copy, Func<byte[],bool> saveToHistory,
        Func<byte[],Task<bool>> insert, Func<OcrPixels,Task> ocr)
    {
        private ScreenshotEdit[] _transferred = [];
        private bool _savedToFile;
        public ScreenshotTool Tool { get; set; } = ScreenshotTool.None;
        public ScreenshotDocument Document { get; } = document;
        public Func<byte[],Task<bool>> Copy { get; } = copy;
        public Func<byte[],bool> SaveToHistory { get; } = saveToHistory;
        public Func<byte[],Task<bool>> Insert { get; } = insert;
        public Func<OcrPixels,Task> Ocr { get; } = ocr;
        private DateTime CapturedAt { get; } = DateTime.Now;
        public string Title => $"Lethen {CapturedAt:yyyy-MM-dd HH:mm:ss}";
        public string CompactTitle => $"Lethen {CapturedAt:HH:mm:ss}";
        public string PngFileName => $"Lethen {CapturedAt:yyyy-MM-dd HH-mm-ss}.png";
        public bool HasUnsavedEdits => (_savedToFile || Document.CanUndo) && !Document.Edits.SequenceEqual(_transferred);
        public void MarkTransferred(bool savedToFile=false)
        {
            _transferred = Document.Edits.ToArray();
            _savedToFile = savedToFile;
        }
    }

    private readonly List<ScreenshotTab> _tabs = [];
    private readonly Func<bool>? _confirmDiscard;
    private ScreenshotTab _activeTab = null!;
    private ScreenshotTab? _queuedTab;
    private readonly StackPanel _tabStrip = new() { Orientation = Orientation.Horizontal };
    private readonly DockPanel _tabBar = new() { ClipToBounds = true };
    private readonly StackPanel _hiddenTabs = new();
    private Button _overflowButton = null!;
    private Popup _overflowPopup = null!;
    private const double MinimumTabWidth = 142, MaximumTabWidth = 236, OverflowWidth = 34, TabGap = 3;
    private bool _switchingTab, _closingApproved;
    private ScreenshotTab? _draggedTab;
    private const string TabDragFormat = "Lethen.ScreenshotTab";

    internal bool CanAddCapture(int width, int height) => _tabs.Count < 32 && CanRetainImage(width,height);

    private bool CanRetainImage(int width,int height) =>
        _tabs.Sum(tab=>tab.Document.RetainedPixels) + (long)width*height <= 96_000_000;

    internal void ShowCaptureLimit()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _status.Text = S("ShotTabLimit");
    }

    internal void AddCapture(ScreenshotDocument document, Func<byte[],Task<bool>> copy, Func<byte[],bool> saveToHistory,
        Func<byte[],Task<bool>> insert, Func<OcrPixels,Task> ocr)
    {
        var tab = new ScreenshotTab(document, copy, saveToHistory, insert, ocr);
        _tabs.Add(tab);
        if (_busy) { _queuedTab = tab; RefreshTabStrip(); }
        else ActivateTab(tab);
    }

    private FrameworkElement CreateTabStrip()
    {
        _overflowButton = new Button
        {
            Width = 30, Height = 28, Margin = new Thickness(4, 0, 0, 0),
            Style = (Style)FindResource("IconButton"), Content = MakeIcon("IconChevron"), Visibility = Visibility.Collapsed
        };
        _overflowButton.SetResourceReference(AutomationProperties.NameProperty, "ShotHiddenTabs");
        _overflowButton.SetResourceReference(ToolTipService.ToolTipProperty, "ShotHiddenTabs");
        DockPanel.SetDock(_overflowButton, Dock.Right);
        _tabBar.Children.Add(_overflowButton);
        _tabBar.Children.Add(_tabStrip);
        _tabBar.SizeChanged += (_,e) => { if (e.WidthChanged) RefreshTabStrip(); };
        var scroll = new ScrollViewer
        {
            Style = (Style)FindResource("HistoryScrollViewer"), Content = _hiddenTabs, MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        var panel = new Border { Width = 320, Padding = new Thickness(6), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = scroll };
        panel.SetResourceReference(Border.BackgroundProperty, "PopupSurface");
        panel.SetResourceReference(Border.BorderBrushProperty, "Border");
        _overflowPopup = new Popup
        {
            Child = panel, StaysOpen = false, AllowsTransparency = true, PlacementTarget = _overflowButton,
            Placement = PlacementMode.Bottom, HorizontalOffset = _overflowButton.Width - panel.Width, VerticalOffset = 4
        };
        bool openedByKey = false;
        _overflowButton.PreviewKeyDown += (_,e) => { if (e.Key is Key.Space or Key.Enter) openedByKey = true; };
        _overflowButton.PreviewMouseDown += (_,_) => openedByKey = false;
        _overflowButton.Click += (_,_) =>
        {
            _overflowPopup.IsOpen = !_overflowPopup.IsOpen;
            if (_overflowPopup.IsOpen && openedByKey)
                _hiddenTabs.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            openedByKey = false;
        };
        _hiddenTabs.PreviewKeyDown += (_,e) =>
        {
            if (e.Key != Key.Escape) return;
            _overflowPopup.IsOpen = false;
            _overflowButton.Focus();
            e.Handled = true;
        };
        Closed += (_,_) => _overflowPopup.IsOpen = false;
        RefreshTabStrip();
        var bar = new Border { Margin = new Thickness(20, 4, 20, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = _tabBar };
        bar.SetResourceReference(Border.BorderBrushProperty, "Border");
        return bar;
    }

    private void RefreshTabStrip()
    {
        double width = _tabBar.ActualWidth;
        bool overflow = width > 0 && _tabs.Count * MinimumTabWidth > width;
        double tabSpace = width - (overflow ? OverflowWidth : 0);
        int count = overflow ? Math.Max(1, (int)(tabSpace / MinimumTabWidth)) : _tabs.Count;
        var visible = _tabs.Take(count).ToArray();
        if (overflow && !visible.Contains(_activeTab)) visible[^1] = _activeTab;
        double tabWidth = width > 0 ? Math.Min(MaximumTabWidth, tabSpace / Math.Max(1, count)) : MaximumTabWidth;
        _tabStrip.Children.Clear();
        _hiddenTabs.Children.Clear();
        _overflowButton.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
        if (!overflow) _overflowPopup.IsOpen = false;
        foreach (var tab in visible)
        {
            var row = CreateTabRow(tab, inPopup: false, compact: tabWidth < 204);
            row.Width = Math.Max(1, tabWidth - TabGap);
            _tabStrip.Children.Add(row);
        }
        if (overflow)
            foreach (var tab in _tabs.Except(visible)) _hiddenTabs.Children.Add(CreateTabRow(tab, inPopup: true, compact: false));
    }

    private Border CreateTabRow(ScreenshotTab tab, bool inPopup, bool compact)
    {
        bool active = ReferenceEquals(tab, _activeTab);
        var row = new Grid { Height = 34 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var surface = new Border
        {
            Child = row, CornerRadius = inPopup ? new CornerRadius(7) : new CornerRadius(9, 9, 0, 0),
            Style = (Style)FindResource("ScreenshotTabSurface"), Tag = active, AllowDrop = !inPopup,
            Margin = inPopup ? new Thickness(0) : new Thickness(0, 0, TabGap, 0)
        };
        var select = new Button
        {
            Content = new TextBlock { Text = compact ? tab.CompactTitle : tab.Title, TextTrimming = TextTrimming.CharacterEllipsis },
            Style = (Style)FindResource("ScreenshotTabTitle"), FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal
        };
        AutomationProperties.SetName(select, tab.Title);
        HoverTip(select, tab.Title);
        select.Click += (_,_) => { _overflowPopup.IsOpen = false; ActivateTab(tab); if (IsActive) Viewport.Focus(); };

        var icon = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons"), Text = "\uE8BB", FontSize = 10 };
        var close = new Button
        {
            Width = 26, Height = 26, MinHeight = 26, Margin = new Thickness(0, 0, 4, 0), Content = icon,
            Style = (Style)FindResource("IconButton")
        };
        var closeLabel = S("ShotCloseTab");
        AutomationProperties.SetName(close, $"{closeLabel}: {tab.Title}");
        HoverTip(close, closeLabel);
        close.Click += (_,_) => CloseTab(tab);
        row.Children.Add(select);
        Grid.SetColumn(close, 1);
        row.Children.Add(close);
        if (active)
        {
            var marker = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
            marker.SetResourceReference(Border.BackgroundProperty, "Accent");
            Grid.SetColumnSpan(marker, 2);
            row.Children.Add(marker);
        }
        surface.PreviewMouseDown += (_,e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            CloseTab(tab);
        };
        if (inPopup) return surface;
        Point? start = null;
        select.PreviewMouseLeftButtonDown += (_,e) => start = e.GetPosition(_tabStrip);
        select.PreviewMouseLeftButtonUp += (_,_) => start = null;
        select.PreviewMouseMove += (_,e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { start = null; return; }
            if (start is not Point origin) return;
            var delta = e.GetPosition(_tabStrip) - origin;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            _draggedTab = tab;
            try { DragDrop.DoDragDrop(select, new DataObject(TabDragFormat, "tab"), DragDropEffects.Move); }
            finally { _draggedTab = null; }
        };
        surface.DragOver += (_,e) =>
        {
            e.Effects = _draggedTab is not null && e.Data.GetDataPresent(TabDragFormat, false) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        surface.Drop += (_,e) =>
        {
            if (_draggedTab is not {} moved || !_tabs.Contains(moved) || moved == tab) return;
            var index = _tabs.IndexOf(tab);
            _tabs.Remove(moved);
            _tabs.Insert(index, moved);
            e.Handled = true;
            Dispatcher.BeginInvoke(() => RefreshTabStrip(), DispatcherPriority.Loaded);
        };
        return surface;
    }

    private void ActivateTab(ScreenshotTab tab)
    {
        if (ReferenceEquals(tab, _activeTab) || !_tabs.Contains(tab)) return;
        if (_busy) { _queuedTab = tab; return; }
        if (!FinishPendingEdits()) return;
        Viewport.CancelDraft();
        _previewCancellation?.Cancel();
        _detailPending = false;
        _revision++;
        _activeTab = tab;
        UpdateTemplate();
        _full = null;
        _switchingTab = true;
        try
        {
            // Wait for the rendered image before revealing a tab with edits or masks.
            Viewport.SetImage(_document.CanUndo ? null : _document.Source, _document.Width, _document.Height);
            Viewport.Fit();
        }
        finally { _switchingTab = false; }
        RefreshOptions();
        if(_document.CanUndo)_status.Text=S("ShotPreparing");else ShowToolStatus();
        RefreshTabStrip();
        SchedulePreview();
    }

    private void CloseTab(ScreenshotTab tab)
    {
        int index = _tabs.IndexOf(tab);
        if (index < 0 || (_busy && tab == _activeTab) || !ConfirmDiscard([tab])) return;
        if (_tabs.Count == 1) { _closingApproved = true; Close(); return; }
        if (tab == _activeTab) { Viewport.SetComposition(null); FinishAnnotationEdits(false); }
        _tabs.RemoveAt(index);
        if (tab == _queuedTab) _queuedTab = null;
        if (tab == _activeTab) ActivateTab(_tabs[Math.Min(index, _tabs.Count - 1)]);
        else RefreshTabStrip();
    }

    internal bool ApproveApplicationExit()
    {
        if (!ConfirmDiscard(_tabs)) return false;
        _closingApproved = true;
        return true;
    }

    private bool ConfirmDiscard(IEnumerable<ScreenshotTab> tabs)
    {
        if (!tabs.Any(tab => tab.HasUnsavedEdits) && !((HasPendingComposition || TextPreview is not null || StepPreview is not null || Viewport.HasShapeDraft) && tabs.Contains(_activeTab))) return true;
        return _confirmDiscard?.Invoke() ?? (MessageBox.Show(this, S("ShotDiscardEdits"), S("ShotTitle"), MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
    }
}

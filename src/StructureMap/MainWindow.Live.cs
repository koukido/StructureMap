using System.Windows;
using System.Windows.Controls;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow
{
    private Guid _liveDocument = Guid.NewGuid();
    private long _revision;
    private bool _liveEnabled;
    private bool _followLive = true;
    private bool _compact;
    private bool _showCompactPanels;
    private LiveMark? _lastMark;
    private readonly Queue<string> _activity = new();
    private static readonly SemaphoreSlim PresentationGate = new(1,1);
    private Task<bool>? _pendingFrame;
    private sealed record LiveResult(long revision,object mark,bool? presented = null);
    internal static bool WasPresented(LiveAnswer answer) => answer.Result is not LiveResult { presented:false };
    internal static bool AcceptsLiveDocument(Guid id) => OpenWindows().Any(w=>w._liveEnabled && w._liveDocument == id);

    internal static void ShowQueueProgress(int accepted,int completed,int pending,bool paused,string message)
    {
        foreach (var w in OpenWindows().Where(window=>window._liveEnabled && window._demo is null))
        {
            w.DemoBar.Visibility = Visibility.Visible;
            w.DemoNext.Visibility = Visibility.Collapsed;
            w.DemoPlay.Visibility = Visibility.Collapsed;
            w.DemoOverview.Visibility = Visibility.Collapsed;
            w.EditQueueToggle.Content = paused ? UiStrings.T("继续队列") : UiStrings.T("暂停队列");
            w.EditQueueToggle.IsEnabled = pending > 0 || paused;
            w.CancelQueueButton.Visibility = paused && pending > 0 ? Visibility.Visible : Visibility.Collapsed;
            w.DemoStatus.Text = UiStrings.F("{0} · {1}/{2} · 待处理 {3} · {4}", (paused ? UiStrings.T("队列暂停") : UiStrings.T("协作队列")), completed, accepted, pending, message);
            w.DemoStatus.ToolTip = w.DemoStatus.Text;
        }
    }

    private void ResetLiveDocument()
    {
        _liveDocument = Guid.NewGuid();
        _revision = 0;
        _lastMark = null;
        _activity.Clear();
        EnableLive(false);
    }

    internal void EnableLive(bool enabled)
    {
        _liveEnabled = enabled;
        if (!enabled) { _lastMark = null; CanvasView.CancelLiveMotion(); }
        LiveButton.Content = enabled ? UiStrings.T("协作开") : UiStrings.T("协作");
        LiveButton.ToolTip = enabled ? UiStrings.F("本机协作已开启 · 进程 {0}", Environment.ProcessId) : UiStrings.T("本机协作关闭");
        EditQueueToggle.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled) CancelQueueButton.Visibility = Visibility.Collapsed;
        if (!enabled && _demo is null) DemoBar.Visibility = Visibility.Collapsed;
        if (enabled && Application.Current is App { Edits: { } queue }) queue.Publish();
        RefreshLiveMark();
    }

    private void LiveClick(object sender,RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = LiveButton };
        var enabled = new MenuItem { Header = UiStrings.T("允许本机协作"), IsCheckable = true, IsChecked = _liveEnabled };
        enabled.Click += (_,_) => EnableLive(enabled.IsChecked);
        var follow = new MenuItem { Header = UiStrings.T("跟随协作位置"), IsCheckable = true, IsChecked = _followLive };
        follow.Click += (_,_) => _followLive = follow.IsChecked;
        var activity = new MenuItem { Header = UiStrings.T("查看改动记录"), IsEnabled = _activity.Count > 0 };
        activity.Click += (_,_) =>
        {
            var history = new Window
            {
                Owner = this, Title = UiStrings.T("协作记录"), Width = 450, Height = 350,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new ListBox { ItemsSource = _activity.Reverse().ToArray(), Margin = new(12) }
            };
            history.Show();
        };
        menu.Items.Add(enabled); menu.Items.Add(follow); menu.Items.Add(activity);
        menu.IsOpen = true;
    }

    private void RefreshLiveMark()
    {
        if (CanvasView.Page is null) return;
        LiveStatus.Visibility = _liveEnabled ? Visibility.Visible : Visibility.Collapsed;
        var mark = _liveEnabled ? _lastMark : null;
        CanvasView.CollaborationMark = mark?.PageId == Current.Id ? mark : null;
        var page = mark is not null ? _session.Document.Pages.FirstOrDefault(p => p.Id == mark.PageId)?.Title : null;
        LiveStatus.Text = mark is null ? UiStrings.T("本机协作 · 等待操作") :
            UiStrings.F("协作 · {0} · {1}：{2}", page, mark.Action, mark.Subject);
        LiveStatus.ToolTip = _activity.Count > 0 ? string.Join("\n",_activity.Reverse().Take(12)) : LiveStatus.Text;
        CanvasView.Redraw();
    }

    private object DescribeLive() => new
    {
        documentId = _liveDocument, revision = _revision, title = _session.Document.Title, pageId = Current.Id,
        pages = _session.Document.Pages.Select(p => new { p.Id, p.Title, nodes = p.Nodes.Count, edges = p.Edges.Count }).ToArray()
    };

    private static IEnumerable<MainWindow> OpenWindows() => Application.Current.Windows.OfType<MainWindow>();

    internal static async Task<LiveAnswer> DispatchLiveAsync(LiveEdit edit,CancellationToken token)
    {
        if (edit.Op is "list" or "read") return DispatchLive(edit);
        await PresentationGate.WaitAsync(token);
        try
        {
            var target = OpenWindows().FirstOrDefault(w=>w._liveEnabled && w._liveDocument == edit.DocumentId);
            if (target is null) return DispatchLive(edit);
            if (edit.Op == "save") return DispatchLive(edit);
            if (target.WindowState == WindowState.Minimized || !target.IsVisible || target.CanvasView.IsNavigating)
                return new(false,"用户正在切换画面或窗口已最小化；请稍后重试。");
            if (OpenWindows().Any(w=>w._pendingFrame is { IsCompleted:false }))
                return new(false,"用户正在等待上一笔显示，请先将对应画布恢复可见。");
            if (target._followLive && target.Current.Id != edit.PageId && !target.CanvasView.IsManipulating &&
                !target.Inspector.IsKeyboardFocusWithin && target._session.Document.ParentOf(edit.PageId) is { } parent &&
                (edit.Revision is null || edit.Revision == target._revision))
            {
                if (parent.Page.Id != target.Current.Id)
                {
                    target.ShowPage(parent.Page.Id,fit:true);
                    await Task.Delay(420,token);
                }
                await target.EnterChildPage(parent.Node);
            }
            var reply = DispatchLive(edit);
            if (!reply.Ok || target._lastMark is not { } mark || mark.PageId != target.Current.Id) return reply;
            // The next operation cannot be applied until the target canvas has drawn this one
            // and the completed frame has been held on screen long enough to inspect it.
            var frame = target._pendingFrame = target.CanvasView.AnimateLive(edit.Op,mark);
            var presented = false;
            try
            {
                presented = await frame.WaitAsync(TimeSpan.FromSeconds(9),token);
                if (presented) await Task.Delay(1500,token);
            }
            catch (TimeoutException) { /* Keep the unfinished frame pending. Never skip to the next edit. */ }
            return reply.Result is LiveResult result ? reply with { Result = result with { presented = presented } } : reply;
        }
        finally { PresentationGate.Release(); }
    }

    internal static LiveAnswer DispatchLive(LiveEdit edit)
    {
        var eligible = OpenWindows().Where(window => window._liveEnabled);
        if (edit.Op == "list") return new(true,Result:eligible.Select(window => window.DescribeLive()).ToArray());
        var target = eligible.FirstOrDefault(window => window._liveDocument == edit.DocumentId);
        if (target is null) return new(false,UiStrings.T("文档已切换、已关闭或未开启本机协作。"));
        if (edit.Op == "read") return new(true,Result:target._session.Document);
        if (edit.Revision.HasValue && target._revision != edit.Revision)
            return new(false,UiStrings.T("文档已有新修改；请重新读取并核对。"));
        if (target.CanvasView.IsManipulating || target.CanvasView.IsNavigating || target.Inspector.IsKeyboardFocusWithin ||
            !target.IsEnabled || target.OwnedWindows.OfType<Window>().Any(w => w.IsVisible && (w is ProjectPicker or ExportPicker)))
            return new(false,"用户正在编辑或操作对话框；请稍后重试。");
        if (edit.Op == "save")
        {
            try
            {
                target._file = Library.Save(target._session.Document,target._file);
                target._session.MarkSaved();
                target.RefreshStatus();
                return new(true,Result:new { path = target._file, revision = target._revision });
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            { return new(false,e.Message); }
        }
        try
        {
            var mark = LiveEdits.Apply(target._session.Document,edit);
            target._lastMark = mark;
            while (target._activity.Count >= 250) target._activity.Dequeue();
            target._activity.Enqueue($"{DateTime.Now:HH:mm:ss}  {mark.Action}  {mark.Subject}");
            if (target._followLive && mark.PageId != target.Current.Id) target.ShowPage(mark.PageId,fit:true);
            if (mark.PageId == target.Current.Id && edit.Op == "removeNode")
                target.ShowPage(mark.PageId,fit:false,preserve:true);
            target.Changed(recreateInspector:true);
            if (target._followLive && mark.PageId == target.Current.Id && mark.Bounds is { } bounds)
                target.CanvasView.Reveal(bounds);
            target.RefreshLiveMark();
            return new(true,Result:new LiveResult(target._revision,new
                { mark.PageId, mark.Id, mark.Action, mark.Subject, mark.EdgeId, mark.RowId,
                  bounds = WireBox(mark.Bounds), previous = WireBox(mark.Previous) }));
        }
        catch (ArgumentException e) { return new(false,e.Message); }
    }

    private static object? WireBox(Box? value) => value is { } box
        ? new { box.X, box.Y, box.Width, box.Height } : null;

    private static MainWindow? FindOpen(string? path) => path is null ? null :
        OpenWindows().FirstOrDefault(w => string.Equals(w._file,path,StringComparison.OrdinalIgnoreCase));

    private void CompareClick(object sender,RoutedEventArgs e)
    {
        var dialog = new ProjectPicker(Library,_file) { Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner };
        if (dialog.ShowDialog() != true || dialog.Document is not { } document) return;
        var other = FindOpen(dialog.SavedPath);
        if (other == this) { ShowError(UiStrings.T("这个项目已在当前窗口打开，请选择另一份项目。")); return; }
        var openNow = other is null;
        if (other is null)
        {
            other = new MainWindow();
            other.SetDocument(document,dialog.SavedPath,dialog.ImportedPath);
        }
        Tile(this,other);
        if (openNow) other.Show();
        other.Activate();
    }

    internal static void Tile(MainWindow left,MainWindow right)
    {
        var area = SystemParameters.WorkArea;
        var half = area.Width / 2;
        Arrange(left,area.Left,half);
        Arrange(right,area.Left + half,area.Width-half);
        void Arrange(MainWindow window,double x,double width)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.WindowState = WindowState.Normal;
            window.Left = x;
            window.Top = area.Top;
            window.Width = Math.Max(window.MinWidth,width);
            window.Height = Math.Max(window.MinHeight,area.Height);
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(window.FitCurrentPage));
        }
    }

    private void UpdateCompactLayout()
    {
        var next = ActualWidth < 1180;
        if (_compact == next) return;
        _compact = next;
        ApplyCompactLayout();
    }

    private void ToggleCompactPanels(object sender,RoutedEventArgs e)
    {
        _showCompactPanels = !_showCompactPanels;
        ApplyCompactLayout();
    }

    private void ToggleOutline(object sender,RoutedEventArgs e) => ApplyCompactLayout();

    private void ApplyCompactLayout()
    {
        PanelButton.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
        var outline=OutlineButton.IsChecked==true;
        OutlineColumn.Width = new GridLength(outline ? (_compact ? 156 : 195) : 0);
        OutlinePanel.Visibility = outline ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.Width = new GridLength(_compact ? (_showCompactPanels ? 225 : 0) : 286);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(FitCurrentPage));
    }
}

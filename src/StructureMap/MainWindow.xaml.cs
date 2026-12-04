using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow : Window
{
    private EditSession _session = new(Sample.Create());
    internal static readonly ProjectLibrary Library = new(Environment.GetEnvironmentVariable("STRUCTUREMAP_DATA_ROOT") is { Length: > 0 } root
        ? root : AppContext.BaseDirectory);
    private readonly bool _confirmClose;
    private string? _file;
    private bool _refresh, _ready;
    private TextBox? _nameEditor;
    private DiagramPage Current => CanvasView.Page ?? _session.Document.Pages[0];
    private sealed record PageItem(Guid Id, string Title, string KindLabel);
    private sealed record NodeItem(Guid Id, string Title, Brush Color);
    private sealed record Choice<T>(T Value, string Name);

    public MainWindow() : this(confirmClose: true) { }

    internal MainWindow(bool confirmClose,bool? hardwareCanvas = null)
    {
        _confirmClose = confirmClose;
        InitializeComponent();
        FontFamily=UiLanguage.Font;
        BuildVersionButton.Content = $"v{BuildVersion}";
        if (hardwareCanvas ?? confirmClose)
        {
            CanvasView.HardwareCanvas = true;
            var gpu = new GpuCanvasHost(CanvasView);
            gpu.Status += (name,error) => { GpuLabel.Text = name; GpuLabel.ToolTip = error ?? UiStrings.T("Direct2D 硬件画布；不使用软件回退"); };
            CanvasSite.Children.Add(gpu);
        }
        FillChoices(NodeKindPicker, Enum.GetValues<NodeKind>().Where(k=>!k.IsMarkup()), GraphPainter.KindName, NodeKind.TextBox);
        CanvasView.PlaceKind=NodeKind.TextBox;
        FillChoices(DirectionPicker, Enum.GetValues<Direction>(), DirectionName, Direction.Forward);
        NodeKindPicker.SelectionChanged += (_,_) =>
        {
            if (NodeKindPicker.SelectedItem is Choice<NodeKind> c) CanvasView.PlaceKind = c.Value;
        };
        DirectionPicker.SelectionChanged += (_,_) =>
        {
            if (DirectionPicker.SelectedItem is Choice<Direction> c) CanvasView.ConnectDirection = c.Value;
        };
        CanvasView.Selected += () => { RefreshOutline(); RefreshInspector(); RefreshStatus(); };
        CanvasView.Edited += () => Changed(recreateInspector: true);
        CanvasView.ToolChanged += PaintTools;
        CanvasView.ViewChanged += () => ZoomLabel.Text = $"{CanvasView.Zoom:P0}";
        CanvasView.EditName += () => { OpenInspector(); _nameEditor?.Focus(); _nameEditor?.SelectAll(); };
        CanvasView.EnterChild += async node => await EnterChildPage(node);
        CanvasView.EditPropertiesRequested += OpenInspector;
        CanvasView.EditMarkupRequested += () => { OpenInspector(); (_annotationEditor??_nameEditor)?.Focus(); };
        CanvasView.DeleteRequested += DeleteSelection;
        CanvasView.DisconnectRequested += DisconnectEdge;
        CanvasView.PasteRequested += at => PasteNodes(at);
        CanvasView.AddPageRequested += AddPage;
        CanvasView.AddInterfaceRequested += AddPort;
        CanvasView.CreateChildRequested += CreateChildPage;
        CanvasView.FitRequested += FitCurrentPage;
        _ready = true;
        ShowPage(_session.Document.Pages[0].Id, fit: false);
        PaintTools();
        UpdateSnap();
        Loaded += (_,_) => FitCurrentPage();
        Closed += (_,_) => CanvasView.CancelLiveMotion();
        SizeChanged += (_,_) => UpdateCompactLayout();
    }

    internal void SetDocument(DiagramDocument document, string? path, string? importedFrom = null)
    {
        ResetLiveDocument();
        _session = new(document);
        _file = path;
        _importedFrom = importedFrom;
        RecordSavedFile(path);
        CanvasView.Mode = Tool.Select;
        ShowPage(document.Pages[0].Id, fit: true);
    }

    private void ShowPage(Guid pageId, bool fit, bool preserve = false)
    {
        var page = _session.Document.Pages.FirstOrDefault(p => p.Id == pageId) ?? _session.Document.Pages[0];
        CanvasView.CancelLiveMotion();
        CanvasView.SetPage(page,preserve);
        RefreshPages();
        RefreshStatus();
        if (fit) FitCurrentPage();
        RefreshLiveMark();
    }

    private void RefreshPages()
    {
        var before = _refresh;
        _refresh = true;
        try
        {
            var pages = _session.Document.Pages.Select(p => new PageItem(p.Id,p.Title,GraphPainter.PageKindName(p.Kind))).ToArray();
            PageList.ItemsSource = pages;
            PageList.SelectedItem = pages.FirstOrDefault(x => x.Id == Current.Id);
            RemovePageButton.IsEnabled = pages.Length > 1;
        }
        finally { _refresh = before; }
    }

    private void RefreshOutline()
    {
        if (!_ready || CanvasView.Page is null) return;
        var before = _refresh;
        _refresh = true;
        try
        {
            var term = SearchBox.Text.Trim();
            var items = Current.Nodes.Where(n => term.Length == 0 ||
                n.Title.Contains(term,StringComparison.CurrentCultureIgnoreCase) ||
                n.Detail.Contains(term,StringComparison.CurrentCultureIgnoreCase) ||
                n.Notes.Contains(term,StringComparison.CurrentCultureIgnoreCase))
                .Select(n => new NodeItem(n.Id,n.Title,n.Kind.IsMarkup()?GraphPainter.MarkupInk(n.MarkupColor):GraphPainter.NodeColor(n.Kind))).ToArray();
            OutlineList.ItemsSource = items;
            OutlineList.SelectedItem = CanvasView.Nodes.Count == 1 ? items.FirstOrDefault(n => CanvasView.Nodes.Contains(n.Id)) : null;
        }
        finally { _refresh = before; }
    }

    private void Changed(bool recreateInspector = false)
    {
        if (!_ready) return;
        if (_session.Commit()) _revision++;
        RefreshPages();
        RefreshOutline();
        RefreshStatus();
        if (recreateInspector) RefreshInspector();
        CanvasView.Redraw();
    }

    private void RefreshStatus()
    {
        if (!_ready) return;
        ProjectTitle.Text = _session.Document.Title;
        PageTitle.Text = Current.Title;
        RefreshParentPage();
        PageNotes.Text = Current.Notes.Split('\n')[0].Trim();
        PageBadge.Text = GraphPainter.PageKindName(Current.Kind);
        Counts.Text = UiStrings.F("{0} 节点   ·   {1} 关系", Current.Nodes.Count, Current.Edges.Count);
        RefreshFileStatus();
        StatusText.Text = ToolName(CanvasView.Mode) +
            (CanvasView.Mode is Tool.Place ? UiStrings.F(" · 点击画布放置{0}", GraphPainter.KindName(CanvasView.PlaceKind)) :
             CanvasView.Mode is Tool.Rectangle ? " · "+UiStrings.T("在画布拖出矩形节点 (R)") :
             CanvasView.Mode is Tool.Region ? " · "+UiStrings.T("在画布拖出分组框") :
             CanvasView.Mode is Tool.Annotation ? " · "+UiStrings.T("在画布点击放置批注") : "");
        AddPortButton.IsEnabled = SelectedTable is { Interfaces.Count: < PortLayout.MaxRows };
        AlignButton.IsEnabled = CanvasView.Nodes.Count>0;
        InsertJunctionButton.IsEnabled = CanvasView.EdgeId.HasValue;
        ZoomLabel.Text = $"{CanvasView.Zoom:P0}";
        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;
        Title = $"{_session.Document.Title}{(_session.Dirty ? " *" : "")} | StructureMap v{BuildVersion}";
    }

    private static string ToolName(Tool t) => t switch { Tool.Place => UiStrings.T("放置节点"), Tool.Connect => UiStrings.T("连接节点"), Tool.Pan => UiStrings.T("平移画布"), Tool.Rectangle => UiStrings.T("矩形"), Tool.Region => UiStrings.T("分组框"), Tool.Annotation => UiStrings.T("批注"), _ => UiStrings.T("选择") };
    private static string DirectionName(Direction d) => d switch { Direction.Both => UiStrings.T("双向"), Direction.None => UiStrings.T("无方向"), _ => UiStrings.T("单向") };
    private static string SideName(Side s) => s switch { Side.Left => UiStrings.T("左侧"), Side.Top => UiStrings.T("上侧"), Side.Right => UiStrings.T("右侧"), Side.Bottom => UiStrings.T("下侧"), _ => UiStrings.T("自动") };
    private static string RouteName(RouteKind r) => r switch { RouteKind.Curve => UiStrings.T("曲线"), RouteKind.Straight => UiStrings.T("直线"), _ => UiStrings.T("折线") };

    private void PaintTools()
    {
        Paint(SelectButton,Tool.Select); Paint(PlaceButton,Tool.Place);
        Paint(ConnectButton,Tool.Connect); Paint(PanButton,Tool.Pan);
        Paint(RectangleButton,Tool.Rectangle);
        Paint(RegionButton,Tool.Region); Paint(AnnotationButton,Tool.Annotation);
        RefreshStatus();
        void Paint(Button b, Tool t)
        {
            var selected = CanvasView.Mode == t;
            bool rail=b!=PlaceButton && b!=RegionButton && b!=AnnotationButton;
            b.Background = selected ? GraphPainter.ColorOf("#E7EFFC") : rail ? GraphPainter.ColorOf("#F1F4F8") : Brushes.White;
            b.Foreground = selected ? GraphPainter.ToolInk : GraphPainter.Ink;
            b.BorderBrush = GraphPainter.ColorOf(selected ? "#B8CBE9" : rail ? "#F1F4F8" : "#DFE5E9");
        }
    }

    private void PageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && !_refresh && PageList.SelectedItem is PageItem item && item.Id != Current.Id)
            ShowPage(item.Id,fit: true);
    }
    private void OutlineSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && !_refresh && OutlineList.SelectedItem is NodeItem item) CanvasView.FocusNode(item.Id);
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) => RefreshOutline();
    private void AddPageClick(object sender, RoutedEventArgs e) => AddPage();
    private void AddPage()
    {
        if (_session.Document.Pages.Count >= 128) return;
        var page = new DiagramPage { Title = UiStrings.F("图页 {0}", _session.Document.Pages.Count + 1), Kind = PageKind.Free };
        _session.Document.Pages.Add(page);
        Changed();
        ShowPage(page.Id,fit:true);
        _nameEditor?.Focus();
        _nameEditor?.SelectAll();
    }
    private void RemovePageClick(object sender, RoutedEventArgs e)
    {
        if (_session.Document.Pages.Count <= 1) return;
        var index = _session.Document.Pages.IndexOf(Current);
        if (_session.Document.ParentOf(Current.Id) is { } owner) owner.Node.ChildPageId = null;
        _session.Document.Pages.RemoveAt(index);
        Changed();
        ShowPage(_session.Document.Pages[Math.Min(index,_session.Document.Pages.Count-1)].Id,fit:true);
    }

    private void SetTool(Tool t) { CanvasView.Focus(); CanvasView.Mode = t; }
    private void SelectToolClick(object sender, RoutedEventArgs e) => SetTool(Tool.Select);
    private void PlaceToolClick(object sender, RoutedEventArgs e) => SetTool(Tool.Place);
    private void ConnectToolClick(object sender, RoutedEventArgs e) => SetTool(Tool.Connect);
    private void PanToolClick(object sender, RoutedEventArgs e) => SetTool(Tool.Pan);
    private void FitClick(object sender, RoutedEventArgs e) => FitCurrentPage();
    private void ZoomOutClick(object sender, RoutedEventArgs e) => CanvasView.ZoomAt(1/1.2,CanvasView.CenterScreen);
    private void ZoomInClick(object sender, RoutedEventArgs e) => CanvasView.ZoomAt(1.2,CanvasView.CenterScreen);
    private void SnapClick(object sender, RoutedEventArgs e) => UpdateSnap();
    private void UpdateSnap()
    {
        CanvasView.Snap = SnapCheck.IsChecked == true;
        CanvasView.SmartAlign = AutoAlignCheck.IsChecked == true;
        SnapCheck.Background = CanvasView.Snap ? GraphPainter.ColorOf("#D5EFE9") : SystemColors.ControlBrush;
        AutoAlignCheck.Background = CanvasView.SmartAlign ? GraphPainter.ColorOf("#D5EFE9") : SystemColors.ControlBrush;
        SnapCheck.ToolTip = UiStrings.F("网格吸附：{0} (G)", (CanvasView.Snap ? UiStrings.T("开") : UiStrings.T("关")));
        AutoAlignCheck.ToolTip = UiStrings.F("自动对齐：{0} (A)；按住 Alt 临时关闭吸附",CanvasView.SmartAlign ? UiStrings.T("开") : UiStrings.T("关"));
        CanvasView.Redraw();
    }
    private void AlignClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=AlignButton, Placement=PlacementMode.Bottom };
        CanvasView.AddAlignmentItems(menu.Items);
        menu.IsOpen=true;
    }
    private void UndoClick(object sender, RoutedEventArgs e) => Undo(false);
    private void RedoClick(object sender, RoutedEventArgs e) => Undo(true);

    private void Undo(bool redo)
    {
        var id = Current.Id;
        CanvasView.CancelGesture();
        if (redo ? _session.Redo() : _session.Undo())
        {
            _revision++;
            _lastMark = null;
            ShowPage(id,fit: false,preserve: true);
        }
    }

    private void DeleteSelection()
    {
        if (CanvasView.Nodes.Count == 0 && CanvasView.EdgeId is null) return;
        var edges = new HashSet<Guid>();
        if (CanvasView.EdgeId is Guid id) edges.Add(id);
        Current.Remove(CanvasView.Nodes,edges);
        CanvasView.SelectNodes([]);
        Changed();
    }

    private void DisconnectEdge(Guid id)
    {
        if (Current.Edges.RemoveAll(e=>e.Id==id)==0) return;
        if (CanvasView.EdgeId==id) CanvasView.SelectNodes([]);
        Changed();
    }

    private void RectangleToolClick(object sender,RoutedEventArgs e) => SetTool(Tool.Rectangle);
    private void RegionClick(object sender,RoutedEventArgs e) => SetTool(Tool.Region);
    private void AnnotationClick(object sender,RoutedEventArgs e) => SetTool(Tool.Annotation);

    private void CopyNodes()
    {
        if (CanvasView.Nodes.Count == 0) return;
        var item = new DiagramPage { Nodes = Current.Nodes.Where(n => CanvasView.Nodes.Contains(n.Id))
                .Select(n=>n.CopyAt(n.X,n.Y,keepId:true)).ToList(),
            Edges = Current.Edges.Where(e => CanvasView.Nodes.Contains(e.From) && CanvasView.Nodes.Contains(e.To)).ToList() };
        try { Clipboard.SetText(DocumentFile.Encode(new DiagramDocument { Pages = [item] })); }
        catch (System.Runtime.InteropServices.ExternalException) { ShowError(UiStrings.T("剪贴板被其他应用占用。")); }
    }

    private void PasteNodes(Pt? at = null)
    {
        DiagramPage page;
        try { if (!Clipboard.ContainsText()) return; page = DocumentFile.Decode(Clipboard.GetText()).Pages[0]; }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or System.Runtime.InteropServices.ExternalException) { return; }
        if (page.Nodes.Count == 0 || Current.Nodes.Count + page.Nodes.Count > 5000 || Current.Edges.Count + page.Edges.Count > 12000) return;
        var ids = new Dictionary<Guid,Guid>();
        var bounds = page.Nodes.Select(n => n.Bounds).Aggregate((a,b) => a.Union(b));
        var target = at ?? CanvasView.ToWorld(CanvasView.CenterScreen)+new Pt(20,20);
        var delta = target - bounds.Center;
        foreach (var n in page.Nodes)
        {
            var copy = n.CopyAt(Math.Clamp(n.X+delta.X,-999999,999999),Math.Clamp(n.Y+delta.Y,-999999,999999));
            Current.Nodes.Add(copy); ids[n.Id] = copy.Id;
        }
        foreach (var e in page.Edges) Current.Edges.Add(e.Remap(ids));
        CanvasView.SelectNodes(ids.Values);
        Changed();
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (!_ready || CanvasView.InlineInput?.IsKeyboardFocusWithin==true) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.S: CanvasView.Focus(); Save(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; return;
                case Key.O: Open(); e.Handled = true; return;
                case Key.N: New(); e.Handled = true; return;
            }
        }
        if (e.OriginalSource is TextBoxBase or ComboBox || Keyboard.FocusedElement is TextBoxBase or ComboBox) return;
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z: Undo(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
                case Key.Y: Undo(true); break;
                case Key.C: CopyNodes(); break;
                case Key.V: PasteNodes(); break;
                case Key.A: CanvasView.SelectNodes(Current.Nodes.Select(n=>n.Id)); break;
                default: return;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Q: SetTool(Tool.Select); break;
                case Key.N: SetTool(Tool.Place); break;
                case Key.R: SetTool(Tool.Rectangle); break;
                case Key.C: SetTool(Tool.Connect); break;
                case Key.H: SetTool(Tool.Pan); break;
                case Key.G: SnapCheck.IsChecked = SnapCheck.IsChecked != true; UpdateSnap(); break;
                case Key.A: AutoAlignCheck.IsChecked = AutoAlignCheck.IsChecked != true; UpdateSnap(); break;
                case Key.F: FitCurrentPage(); break;
                case Key.F2:
                    if (CanvasView.Nodes.Count==1 && Current.Nodes.FirstOrDefault(n=>CanvasView.Nodes.Contains(n.Id)) is { } node)
                    {
                        if (node.Kind.IsMarkup()) { OpenInspector(); _nameEditor?.Focus(); _nameEditor?.SelectAll(); }
                        else CanvasView.BeginInlineEdit(node,GraphCanvas.InlineField.Title);
                    }
                    else { OpenInspector(); _nameEditor?.Focus(); _nameEditor?.SelectAll(); }
                    break;
                case Key.Delete: DeleteSelection(); break;
                case Key.Escape: SetTool(Tool.Select); CanvasView.CancelGesture(); CanvasView.SelectNodes([]); break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void SaveClick(object sender, RoutedEventArgs e) => Save(false);
    private bool CanLeave()
    {
        if (!_session.Dirty) return true;
        return MessageBox.Show(this,UiStrings.T("当前项目有未保存的修改。是否保存？"),UiStrings.T("逻辑结构绘图工具"),MessageBoxButton.YesNoCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel) switch
        { MessageBoxResult.Yes => Save(false), MessageBoxResult.No => true, _ => false };
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (_ready && _confirmClose) { CanvasView.Focus(); e.Cancel = !CanLeave(); }
    }

    private void NewClick(object sender, RoutedEventArgs e) => New();
    private void New() { CanvasView.Focus(); if (CanLeave()) SetDocument(DiagramDocument.Empty(),null); }
    private void OpenClick(object sender, RoutedEventArgs e) => Open();
    private void Open()
    {
        CanvasView.Focus();
        if (!CanLeave()) return;
        var dialog = new ProjectPicker(Library,_file) { Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner };
        if (dialog.ShowDialog()==true && dialog.Document is { } doc)
        {
            if (FindOpen(dialog.SavedPath) is { } open && open != this) { open.Activate(); return; }
            SetDocument(doc,dialog.SavedPath,dialog.ImportedPath);
        }
    }
    internal void OpenPath(string path)
    {
        try { path=Path.GetFullPath(path); bool managed=Library.Manages(path); SetDocument(DocumentFile.Read(path),managed ? path : null,managed ? null : path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or ArgumentException)
        { ShowError(ex.Message); }
    }
    private void SampleClick(object sender, RoutedEventArgs e)
    {
        if (CanLeave()) SetDocument(Sample.Create(),null);
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        CanvasView.Focus();
        var dialog = new ExportPicker(_session.Document,Current.Id,Library.ExportRoot) { Owner=this };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var (folder,count) = DiagramExport.WriteBatch(Library,_session.Document,dialog.Pages,dialog.Formats,CanvasView);
            StatusText.Text = UiStrings.F("已导出 {0} 个文件", count);
            MessageBox.Show(this,UiStrings.F("已导出 {0} 个文件：\n\n{1}", count, folder),UiStrings.T("导出完成"),MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException)
        { ShowError(ex.Message); }
    }

    private void ShowError(string text) => MessageBox.Show(this,text,UiStrings.T("操作未完成"),MessageBoxButton.OK,MessageBoxImage.Warning);
    private void LanguageClick(object sender,RoutedEventArgs e) => UiLanguage.ShowMenu(LanguageButton,this);

    private static void FillChoices<T>(ComboBox box, IEnumerable<T> values, Func<T,string> label, T selected)
    {
        var items = values.Select(v => new Choice<T>(v,label(v))).ToArray();
        box.DisplayMemberPath = nameof(Choice<T>.Name);
        box.ItemsSource = items;
        box.SelectedItem = items.FirstOrDefault(i => EqualityComparer<T>.Default.Equals(i.Value,selected));
    }
}

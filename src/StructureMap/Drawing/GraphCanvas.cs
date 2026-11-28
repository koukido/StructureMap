using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

public enum Tool { Select, Place, Connect, Pan }

public sealed class GraphCanvas : FrameworkElement
{
    private enum Gesture { Idle, Move, Resize, Box, Pan, Link }
    private static readonly Brush BoxFill = GraphPainter.ColorOf("#22087D70");
    private Gesture _gesture;
    private Pt _origin, _mouse, _panStart;
    private readonly Dictionary<Guid, Pt> _start = [];
    private Box _sizeStart;
    private Guid? _sizeNode, _hover;
    private Guid? _linkFrom;
    private Port _linkPort;
    private bool _extended, _moved;
    private Pt _offset = new(60, 60);
    private double _scale = 1;
    private Tool _tool;

    public GraphCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
    }

    public DiagramPage? Page { get; private set; }
    public HashSet<Guid> Nodes { get; } = [];
    public Guid? EdgeId { get; private set; }
    public double Zoom => _scale;
    public bool Snap { get; set; }
    public NodeKind PlaceKind { get; set; }
    public Direction ConnectDirection { get; set; } = Direction.Forward;
    public event Action? Selected;
    public event Action? Edited;
    public event Action? ViewChanged;
    public event Action? ToolChanged;
    public event Action? EditName;

    public Tool Mode
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            CancelGesture();
            _tool = value;
            Cursor = value switch { Tool.Pan => Cursors.Hand, Tool.Connect or Tool.Place => Cursors.Cross, _ => Cursors.Arrow };
            ToolChanged?.Invoke();
            Redraw();
        }
    }

    public void SetPage(DiagramPage page, bool preserveSelection = false)
    {
        CancelGesture();
        Page = page;
        if (preserveSelection)
        {
            Nodes.IntersectWith(page.Nodes.Select(n => n.Id));
            if (!page.Edges.Any(e => e.Id == EdgeId)) EdgeId = null;
        }
        else { Nodes.Clear(); EdgeId = null; }
        _hover = null;
        NotifySelection();
    }

    public void SelectNodes(IEnumerable<Guid> ids)
    {
        Nodes.Clear();
        Nodes.UnionWith(ids);
        EdgeId = null;
        NotifySelection();
    }

    private void SelectEdge(Guid? id)
    {
        Nodes.Clear();
        EdgeId = id;
        NotifySelection();
    }

    public void Fit()
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;
        var bounds = Page is not null && Page.Nodes.Count > 0 ? GraphPainter.Bounds(Page) : new Box(0,0,640,380);
        _scale = Math.Clamp(Math.Min((ActualWidth - 108) / Math.Max(bounds.Width,1),
                                    (ActualHeight - 98) / Math.Max(bounds.Height,1)),.15,1.20);
        _offset = new Pt(ActualWidth/2, ActualHeight/2) - bounds.Center * _scale;
        UpdateView();
    }

    public void ZoomAt(double ratio, Pt where)
    {
        var world = ToWorld(where);
        _scale = Math.Clamp(_scale * ratio, .12, 5);
        _offset = where - world * _scale;
        UpdateView();
    }

    public Pt CenterScreen => new(ActualWidth / 2,ActualHeight / 2);
    public Pt ToWorld(Pt screen) => (screen - _offset) * (1 / _scale);
    public Pt ToScreen(Pt world) => world * _scale + _offset;
    private void UpdateView() { ViewChanged?.Invoke(); Redraw(); }
    private void NotifySelection() { Selected?.Invoke(); Redraw(); }
    private void Commit() { Edited?.Invoke(); Redraw(); }
    internal const double GridStep = 16;
    internal Pt Offset => _offset;
    internal Guid? Hover => _hover;
    internal Box? SelectionBox => _gesture == Gesture.Box ? Box.Between(_origin,_mouse) : null;
    internal (Pt Start, Pt End)? Draft
    {
        get
        {
            if (_linkFrom is not Guid id || Page?.Nodes.FirstOrDefault(n => n.Id == id) is not { } n) return null;
            var tip = ToWorld(_mouse);
            var port = _linkPort.Side == Side.Auto ? new Port(Routing.Facing(n.Bounds,tip)) : _linkPort;
            return (Routing.Anchor(n.Bounds,port),tip);
        }
    }
    internal event Action? FrameRequested;
    internal bool HardwareCanvas { get; set; }
    internal void Redraw()
    {
        if (HardwareCanvas) FrameRequested?.Invoke();
        else InvalidateVisual();
    }
    private double GridPosition(double d) => Math.Clamp(Snap ? Math.Round(d / GridStep) * GridStep : d,-999999,999999);

    public void FocusNode(Guid id)
    {
        var n = Page?.Nodes.FirstOrDefault(n => n.Id == id);
        if (n is null) return;
        SelectNodes([id]);
        _offset = CenterScreen - n.Bounds.Center * _scale;
        UpdateView();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (HardwareCanvas) return;
        var screen = new Rect(0,0,ActualWidth,ActualHeight);
        dc.DrawRectangle(GraphPainter.Paper,null,screen);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(screen));
        var step = GridStep * _scale;
        while (step < 9) step *= 2;
        var gridPen = new Pen(GraphPainter.Grid,.65);
        for (var y = (_offset.Y % step + step) % step; y < ActualHeight; y += step)
            dc.DrawLine(gridPen,new(0,y),new(ActualWidth,y));
        for (var x = (_offset.X % step + step) % step; x < ActualWidth; x += step)
            dc.DrawLine(gridPen,new(x,0),new(x,ActualHeight));

        if (Page is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.PushTransform(new MatrixTransform(_scale,0,0,_scale,_offset.X,_offset.Y));
            foreach (var e in GraphPainter.Routes(Page)) GraphPainter.Edge(dc,e,e.Edge.Id == EdgeId,dpi);
            foreach (var n in Page.Nodes)
            {
                var sel = Nodes.Contains(n.Id);
                GraphPainter.Node(dc,n,sel,_hover == n.Id || _linkFrom == n.Id,sel || _hover == n.Id,dpi);
            }
            if (Draft is { } draft)
            {
                var (p,tip) = draft;
                dc.DrawLine(new Pen(GraphPainter.Accent,1.6) { DashStyle = DashStyles.Dash },GraphPainter.W(p),GraphPainter.W(tip));
                dc.DrawEllipse(GraphPainter.Accent,null,GraphPainter.W(p),4.4,4.4);
            }
            if (Page.Nodes.Count == 0)
            {
                dc.Pop();
                var text = GraphPainter.Text("空画布",16,GraphPainter.Muted,dpi,160,true);
                dc.DrawText(text,new Point(CenterScreen.X - text.Width/2,CenterScreen.Y - text.Height/2));
            }
            else dc.Pop();
        }
        if (_gesture == Gesture.Box)
        {
            var r = Box.Between(_origin,_mouse);
            dc.DrawRectangle(BoxFill,new Pen(GraphPainter.Accent,1),GraphPainter.R(r));
        }
        dc.Pop();
    }

    private DiagramNode? FindNode(Pt p) => Page?.Nodes.LastOrDefault(n => n.Bounds.Contains(p));
    private DiagramEdge? FindEdge(Pt p)
    {
        if (Page is null) return null;
        var best = 8 / _scale;
        DiagramEdge? result = null;
        foreach (var e in GraphPainter.Routes(Page))
        {
            if (GraphPainter.EdgeText(e.Edge).Length > 0)
            {
                var center = e.Path.LabelPosition();
                var width = Math.Min(204,GraphPainter.Text(GraphPainter.EdgeText(e.Edge),11,GraphPainter.Muted,1,190).Width + 14);
                if (new Box(center.X-width/2,center.Y-11,width,22).Contains(p)) return e.Edge;
            }
            var d = e.Path.Distance(p);
            if (d <= best) { best = d; result = e.Edge; }
        }
        return result;
    }

    private (DiagramNode? Node, Port Port) FindPort(Pt world, bool restricted)
    {
        if (Page is null) return (null,new(Side.Auto));
        foreach (var n in Enumerable.Reverse(Page.Nodes))
        {
            if (restricted && !Nodes.Contains(n.Id) && _hover != n.Id) continue;
            foreach (var port in Routing.Ports)
                if ((Routing.Anchor(n.Bounds,port) - world).Length <= 8 / _scale) return (n,port);
        }
        return (null,new(Side.Auto));
    }

    public void AddAt(Pt world)
    {
        if (Page is null || Page.Nodes.Count >= 5000) return;
        var n = new DiagramNode { Kind = PlaceKind, Title = "新" + GraphPainter.KindName(PlaceKind), X = GridPosition(world.X-95), Y = GridPosition(world.Y-41) };
        Page.Nodes.Add(n);
        Mode = Tool.Select;
        SelectNodes([n.Id]);
        Commit();
        EditName?.Invoke();
    }

    private void Link(DiagramNode to, Port toPort)
    {
        if (Page is null || _linkFrom is not Guid from || from == to.Id || Page.Edges.Count >= 12000) return;
        var e = Page.Connect(from,to.Id,_linkPort.Side,toPort.Side);
        e.FromOffset = _linkPort.Offset;
        e.ToOffset = toPort.Offset;
        e.Direction = ConnectDirection;
        _linkFrom = null;
        _gesture = Gesture.Idle;
        SelectEdge(e.Id);
        Commit();
    }

    internal bool BeginPrimary(Pt screen, bool extended, int clicks = 1)
    {
        if (Page is null) return false;
        _origin = _mouse = screen;
        _extended = extended;
        _moved = false;
        var world = ToWorld(screen);
        if (Mode == Tool.Pan) { BeginPan(screen); return true; }
        if (Mode == Tool.Place) { AddAt(world); return false; }

        var node = FindNode(world);
        if (Mode == Tool.Select && !extended && Nodes.Count == 1 &&
            Page.Nodes.FirstOrDefault(n => Nodes.Contains(n.Id)) is { } resize &&
            (world - ResizePoint(resize.Bounds)).Length <= 7 / _scale)
        {
            _sizeStart = resize.Bounds; _sizeNode = resize.Id; _gesture = Gesture.Resize;
            return true;
        }
        var port = FindPort(world,Mode == Tool.Select);
        if (Mode == Tool.Connect && _linkFrom is not null && (port.Node ?? node) is { } target && target.Id != _linkFrom)
        {
            Link(target,port.Port);
            return false;
        }
        if (Mode == Tool.Connect || port.Node is not null)
        {
            var from = port.Node ?? node;
            if (from is null)
            {
                _linkFrom = null; Redraw();
                return false;
            }
            _linkFrom = from.Id;
            _linkPort = port.Port;
            _gesture = Gesture.Link;
            SelectNodes([from.Id]);
            return true;
        }

        if (node is not null)
        {
            if (clicks > 1)
            {
                SelectNodes([node.Id]);
                EditName?.Invoke();
                return false;
            }
            if (extended)
            {
                if (!Nodes.Add(node.Id)) { Nodes.Remove(node.Id); NotifySelection(); return false; }
            }
            else if (!Nodes.Contains(node.Id)) { Nodes.Clear(); Nodes.Add(node.Id); }
            EdgeId = null;
            NotifySelection();
            _start.Clear();
            foreach (var n in Page.Nodes.Where(n => Nodes.Contains(n.Id))) _start[n.Id] = new(n.X,n.Y);
            _gesture = Gesture.Move;
            return true;
        }

        if (FindEdge(world) is { } edge)
        {
            SelectEdge(edge.Id);
            if (clicks > 1) EditName?.Invoke();
            return false;
        }

        if (!extended) SelectNodes([]);
        _gesture = Gesture.Box;
        return true;
    }

    internal void MovePointer(Pt p)
    {
        _mouse = p;
        if (Page is null) return;
        var delta = p - _origin;
        if (_gesture == Gesture.Pan) { _offset = _panStart + delta; UpdateView(); return; }
        var world = ToWorld(p);
        if (_gesture == Gesture.Move && (_moved || delta.Length >= 2))
        {
            _moved = true;
            foreach (var n in Page.Nodes)
                if (_start.TryGetValue(n.Id,out var old))
                {
                    var d = delta * (1/_scale);
                    n.X = GridPosition(old.X + d.X); n.Y = GridPosition(old.Y + d.Y);
                }
        }
        if (_gesture == Gesture.Resize && Page.Nodes.FirstOrDefault(n => n.Id == _sizeNode) is { } r)
        {
            r.Width = Math.Clamp(GridPosition(_sizeStart.Width+delta.X/_scale),92,2000);
            r.Height = Math.Clamp(GridPosition(_sizeStart.Height+delta.Y/_scale),60,2000);
        }
        var next = (FindPort(world,true).Node ?? FindNode(world))?.Id;
        if (_hover != next || _gesture != Gesture.Idle || _linkFrom is not null)
        {
            _hover = next;
            Redraw();
        }
    }

    internal void EndPointer(Pt screen)
    {
        if (Page is null) return;
        MovePointer(screen);
        var op = _gesture;
        _gesture = Gesture.Idle;
        if (op is Gesture.Move or Gesture.Resize) Commit();
        if (op == Gesture.Box && (screen - _origin).Length > 4)
        {
            var rect = Box.Between(ToWorld(_origin),ToWorld(screen));
            var found = Page.Nodes.Where(n => rect.Intersects(n.Bounds)).Select(n => n.Id).ToArray();
            if (!_extended) Nodes.Clear();
            Nodes.UnionWith(found);
            EdgeId = null;
            NotifySelection();
        }
        if (op == Gesture.Link)
        {
            var world = ToWorld(screen);
            var port = FindPort(world,false);
            var n = port.Node ?? FindNode(world);
            if (n is not null && n.Id != _linkFrom) Link(n,port.Port);
            else if (Mode != Tool.Connect) _linkFrom = null;
        }
        Redraw();
    }

    internal static Pt ResizePoint(Box box) => new(box.Right-13,box.Bottom-13);
    internal void BeginPan(Pt screen) { _origin = screen; _panStart = _offset; _gesture = Gesture.Pan; }
    internal void EndHover() { if (_gesture == Gesture.Idle) { _hover = null; Redraw(); } }

    public void CancelGesture()
    {
        if (Page is not null && _gesture == Gesture.Move)
            foreach (var n in Page.Nodes)
                if (_start.TryGetValue(n.Id,out var p)) { n.X = p.X; n.Y = p.Y; }
        if (Page is not null && _gesture == Gesture.Resize && Page.Nodes.FirstOrDefault(n => n.Id == _sizeNode) is { } r)
        { r.Width = _sizeStart.Width; r.Height = _sizeStart.Height; }
        _gesture = Gesture.Idle;
        _linkFrom = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Redraw();
    }

    private static Pt P(Point point) => new(point.X,point.Y);
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle) return;
        Focus();
        var p = P(e.GetPosition(this));
        if (e.ChangedButton == MouseButton.Middle) { BeginPan(p); CaptureMouse(); }
        else if (BeginPrimary(p,(Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0,e.ClickCount)) CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); MovePointer(P(e.GetPosition(this))); }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle) return;
        EndPointer(P(e.GetPosition(this)));
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(Math.Pow(1.14,e.Delta / 120d),P(e.GetPosition(this)));
        e.Handled = true;
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        EndHover();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_gesture != Gesture.Idle) CancelGesture();
    }
}

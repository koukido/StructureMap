using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

public enum Tool { Select, Place, Connect, Pan, Rectangle, Region, Annotation }

public sealed partial class GraphCanvas : FrameworkElement
{
    private enum Gesture { Idle, Move, Resize, Box, Pan, Link, Rectangle }
    private static readonly Brush BoxFill = GraphPainter.ColorOf("#22087D70");
    private Gesture _gesture;
    private Pt _origin, _mouse, _panStart;
    private readonly Dictionary<Guid, Pt> _start = [];
    private Box _sizeStart;
    private Pt _resizeStored;
    private Guid? _sizeNode, _hover;
    private Pt _moveAnchor, _moveMin, _moveMax;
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
    internal bool IsManipulating => _gesture != Gesture.Idle || _contextMenuOpen || _linkFrom.HasValue || _inlineEditor is not null;
    internal LiveMark? CollaborationMark { get; set; }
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
    public event Action<DiagramNode>? EnterChild;

    public Tool Mode
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            CancelGesture();
            _tool = value;
            Cursor = value switch { Tool.Pan => Cursors.Hand, Tool.Connect or Tool.Place or Tool.Rectangle => Cursors.Cross, _ => Cursors.Arrow };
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
        var bounds = Page is not null && Page.Nodes.Count > 0 ? GraphPainter.Bounds(Page) : new Box(0,0,640,380);
        FitBounds(bounds);
    }

    internal void FitBounds(Box bounds)
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;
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
            return (_linkPort.Side==Side.Auto ? n.Bounds.Center : Routing.Anchor(n.Bounds,_linkPort),tip);
        }
    }
    internal event Action? FrameRequested;
    internal bool HardwareCanvas { get; set; }
    internal void Redraw()
    {
        if (HardwareCanvas) FrameRequested?.Invoke();
        else InvalidateVisual();
    }
    private double GridPosition(double d) => Math.Clamp(Snap ? RoundGrid(d) : d,-1000000,1000000);

    public void FocusNode(Guid id)
    {
        var n = Page?.Nodes.FirstOrDefault(n => n.Id == id);
        if (n is null) return;
        SelectNodes([id]);
        _offset = CenterScreen - n.Bounds.Center * _scale;
        UpdateView();
    }

    internal void Reveal(Box box)
    {
        var p = ToScreen(new(box.X,box.Y));
        var q = ToScreen(new(box.Right,box.Bottom));
        if (p.X >= 14 && p.Y >= 20 && q.X <= ActualWidth-14 && q.Y <= ActualHeight-8) return;
        // Fit rather than center only the last edit, so the relationship to nearby nodes stays visible.
        Fit();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (HardwareCanvas) return;
        DrawSurface(dc,includeTools:true);
    }

    internal Box VisibleWorldBounds => Box.Between(ToWorld(new(0,0)),ToWorld(new(ActualWidth,ActualHeight)));

    internal void DrawSurface(DrawingContext dc,bool includeTools)
    {
        var screen = new Rect(0,0,ActualWidth,ActualHeight);
        dc.DrawRectangle(GraphPainter.Paper,null,screen);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(screen));
        var step = VisibleGridStep * _scale;
        var gridPen = new Pen(includeTools && Snap ? SnapGridInk : GraphPainter.Grid,.65);
        for (var y = (_offset.Y % step + step) % step; y < ActualHeight; y += step)
            dc.DrawLine(gridPen,new(0,y),new(ActualWidth,y));
        for (var x = (_offset.X % step + step) % step; x < ActualWidth; x += step)
            dc.DrawLine(gridPen,new(x,0),new(x,ActualHeight));
        if (includeTools)
        {
            var pen=new Pen(GuideInk,1.35){DashStyle=DashStyles.Dash};
            if (GuideX is double x) { x=x*Zoom+Offset.X; dc.DrawLine(pen,new(x,0),new(x,ActualHeight)); }
            if (GuideY is double y) { y=y*Zoom+Offset.Y; dc.DrawLine(pen,new(0,y),new(ActualWidth,y)); }
        }

        if (Page is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.PushTransform(new MatrixTransform(_scale,0,0,_scale,_offset.X,_offset.Y));
            if (!includeTools) GraphPainter.DrawPage(dc,Page,dpi);
            else
            {
                foreach (var n in Page.Nodes.Where(n=>n.Kind==NodeKind.Region))
                    GraphPainter.Markup(dc,n,Nodes.Contains(n.Id),ShowsResize(n.Id),dpi);
                foreach (var e in GraphPainter.Routes(Page)) GraphPainter.Edge(dc,e,e.Edge.Id == EdgeId,dpi);
                foreach (var n in Page.Nodes)
                {
                    if (n.Kind==NodeKind.Region) continue;
                    var sel = Nodes.Contains(n.Id);
                    GraphPainter.Node(dc,n,sel,_hover == n.Id || _linkFrom == n.Id,ShowsBodyPorts(n.Id),dpi,ShowsResize(n.Id));
                }
                if (CollaborationMark?.Bounds is Box mark)
                {
                    var ink = GraphPainter.ColorOf("#C56010");
                    if (CollaborationMark.Previous is Box previous)
                        dc.DrawRoundedRectangle(null,new Pen(ink,1.5) { DashStyle = DashStyles.Dash },GraphPainter.R(previous.Inflate(3)),7,7);
                    dc.DrawRoundedRectangle(null,new Pen(ink,2.6),GraphPainter.R(mark.Inflate(4)),7,7);
                }
                if (Draft is { } draft)
                {
                    var (p,tip) = draft;
                    dc.DrawLine(new Pen(GraphPainter.ToolInk,1.5),GraphPainter.W(p),GraphPainter.W(tip));
                    dc.DrawEllipse(GraphPainter.ToolInk,null,GraphPainter.W(p),3,3);
                }
                if (RectangleDraft is { } preview)
                    dc.DrawRectangle(GraphPainter.ToolFill,new Pen(GraphPainter.ToolInk,1.4),GraphPainter.R(preview));
            }
            if (Page.Nodes.Count == 0)
            {
                dc.Pop();
                var text = GraphPainter.Text(UiStrings.T("空画布"),16,GraphPainter.Muted,dpi,160,true);
                dc.DrawText(text,new Point(CenterScreen.X - text.Width/2,CenterScreen.Y - text.Height/2));
            }
            else dc.Pop();
        }
        if (includeTools && _gesture == Gesture.Box)
        {
            var r = Box.Between(_origin,_mouse);
            dc.DrawRectangle(BoxFill,new Pen(GraphPainter.Accent,1),GraphPainter.R(r));
        }
        dc.Pop();
    }

    private DiagramNode? FindNode(Pt p) => Page?.Nodes.LastOrDefault(n => n.Kind!=NodeKind.Region &&
        (Mode!=Tool.Connect || !n.Kind.IsMarkup()) && n.Bounds.Inflate(1e-6).Contains(p)) ??
        (Mode!=Tool.Connect && Page is { } page ? page.Nodes.LastOrDefault(n=>n.Kind==NodeKind.Region &&
            GraphPainter.RegionHit(n.Bounds,p,Math.Clamp(5/_scale,2,9))) : null);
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

    internal bool InsertSelectedJunction()
    {
        if (Page is null || EdgeId is not Guid id) return false;
        foreach (var route in GraphPainter.Routes(Page))
            if (route.Edge.Id == id) return InsertOnEdge(route,route.Path.LabelPosition());
        return false;
    }

    private bool InsertOnEdge(EdgeDrawing route,Pt point)
    {
        if (Page is null || !Page.Edges.Contains(route.Edge)) return false;
        var closest=Routing.ClosestOnPath(route.Path,point);
        if ((closest-route.Path.Points[0]).Length<12 || (closest-route.Path.Points[^1]).Length<12)
            closest=Routing.ClosestOnPath(route.Path,route.Path.LabelPosition());
        try
        {
            var joint=Page.InsertJunction(route.Edge.Id,Guid.NewGuid(),Guid.NewGuid(),closest);
            SelectNodes([joint.Id]);
            Commit();
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        OpenCanvasMenu(P(e.GetPosition(this)));
        e.Handled = true;
    }

    private (DiagramNode? Node, Port Port) FindPort(Pt world, bool restricted)
    {
        if (Page is null) return (null,new(Side.Auto));
        var hit = ((DiagramNode?)null,new Port(Side.Auto));
        var best = double.PositiveInfinity;
        foreach (var n in Enumerable.Reverse(Page.Nodes))
        {
            // A fixed screen-space hit radius must not occupy the whole
            // node when zoomed out; otherwise normal drags start a link.
            var b=n.Bounds;
            var limit=Math.Min(Math.Max(9/_scale,GraphPainter.SocketRadius+.65),
                Math.Min(PortLayout.RowHeight*.42,Math.Min(b.Width,b.Height)*.25));
            foreach (var port in PortLayout.Rows(n,n.Bounds))
            {
                var distance = (Routing.Anchor(n.Bounds,port) - world).Length;
                if (distance < best && distance < limit) { best=distance; hit=(n,port); }
            }
        }
        if (hit.Item1 is not null) return hit;
        if (restricted && Mode!=Tool.Connect) return hit;
        best = double.PositiveInfinity;
        foreach (var n in Enumerable.Reverse(Page.Nodes))
        {
            if (restricted && !Nodes.Contains(n.Id) && _hover != n.Id) continue;
            var b=n.Bounds;
            var limit=Math.Min(Math.Max(8/_scale,GraphPainter.AnchorRadius+.65),Math.Min(b.Width,b.Height)*.25);
            foreach (var port in GraphPainter.BodyPorts(n.Kind))
            {
                var distance = (Routing.Anchor(n.Bounds,port) - world).Length;
                if (distance < best && distance < limit) { best=distance; hit=(n,port); }
            }
        }
        return hit;
    }

    public void AddAt(Pt world) => AddAt(world,PlaceKind,rename:true);

    private void AddAt(Pt world,NodeKind kind,bool rename = false)
    {
        if (Page is null || Page.Nodes.Count >= 5000) return;
        var n = MakeNode(world,kind);
        Page.Nodes.Add(n);
        Mode = Tool.Select;
        SelectNodes([n.Id]);
        Commit();
        if (rename && kind!=NodeKind.Junction) BeginInlineEdit(n,InlineField.Title);
    }

    private DiagramNode MakeNode(Pt world,NodeKind kind)
    {
        var n = new DiagramNode { Kind=kind, Title=kind == NodeKind.Junction ? UiStrings.T("分流点") : UiStrings.T("新")+GraphPainter.KindName(kind) };
        if (kind == NodeKind.InterfaceTable)
        {
            n.Width = 290;
            n.Title="";
            n.PlainTable=true;
            for (int i=0;i<3;i++) n.Interfaces.Add(new() { Name="",Direction=InterfaceDirection.None });
            n.Columns=[new() { Name="",Direction=InterfaceDirection.None }];
        }
        if (kind==NodeKind.TextBox) n.Title="";
        if (kind==NodeKind.Annotation) { n.Title=UiStrings.T("批注"); n.Width=280; n.Height=146; }
        n.X = GridPosition(world.X-n.Bounds.Width*.5);
        n.Y = GridPosition(world.Y-n.Bounds.Height*.5);
        return n;
    }

    private bool Link(DiagramNode to,Port toPort)
    {
        if (Page is null || _linkFrom is not Guid from || from == to.Id || Page.Edges.Count >= 12000 ||
            Page.Nodes.FirstOrDefault(n=>n.Id==from) is not { } fromNode || !Page.Nodes.Contains(to) ||
            fromNode.Kind.IsMarkup() || to.Kind.IsMarkup()) return false;
        var srcId = from;
        var dstId = to.Id;
        var src = _linkPort;
        var dst = toPort;
        var legacySrc=src.RowId.HasValue&&!fromNode.PlainTable;
        var legacyDst=dst.RowId.HasValue&&!to.PlainTable;
        if (legacySrc && src.Side==Side.Left || legacyDst && dst.Side==Side.Right)
            (srcId,dstId,src,dst,legacySrc,legacyDst)=(dstId,srcId,dst,src,legacyDst,legacySrc);
        if (legacySrc && src.Side!=Side.Right || legacyDst && dst.Side!=Side.Left) return false;
        var e = Page.Connect(srcId,dstId,src.Side,dst.Side);
        e.FromOffset = src.Offset;
        e.ToOffset = dst.Offset;
        e.FromRowId = src.RowId;
        e.ToRowId = dst.RowId;
        e.Direction = ConnectDirection;
        _linkFrom = null;
        _gesture = Gesture.Idle;
        if (_returnTool is Tool previous) { _returnTool=null; Mode=previous; }
        SelectEdge(e.Id);
        Commit();
        return true;
    }

    internal bool BeginPrimary(Pt screen, bool extended, int clicks = 1)
    {
        if (Page is null || _navigating) return false;
        _origin = _mouse = screen;
        _extended = extended;
        _moved = false;
        var world = ToWorld(screen);
        if (Mode == Tool.Pan) { BeginPan(screen); return true; }
        if (Mode == Tool.Place) { AddAt(world); return false; }
        if (Mode == Tool.Annotation) { if (Page.Nodes.Count<5000) { AddAt(world,NodeKind.Annotation); EditMarkupRequested?.Invoke(); } return false; }
        if (Mode is Tool.Rectangle or Tool.Region)
        {
            if (Page.Nodes.Count>=5000) return false;
            SelectNodes([]);
            _rectangle=null;
            _gesture=Gesture.Rectangle;
            return true;
        }

        var node = FindNode(world);
        if (Mode == Tool.Select && !extended && clicks > 1 && node is not null)
        {
            if (node.Kind.IsMarkup())
            {
                SelectNodes([node.Id]);
                EditMarkupRequested?.Invoke();
            }
            else if (InterfaceRowAt(node,world) is { } row && (node.PlainTable || world.X>=GraphPainter.RowNameX(node)-4 && world.X<node.Bounds.Right-13))
                BeginInlineEdit(node,InlineField.PortName,row,ColumnAt(node,world));
            else if (node.ChildPageId.HasValue) EnterChild?.Invoke(node);
            else if (node.Kind!=NodeKind.Junction)
                BeginInlineEdit(node,node.Kind!=NodeKind.TextBox && !node.PlainTable && world.X>=node.X+15 && world.Y-node.Y is >=47 and <=67 && node.Bounds.Height>=69
                    ? InlineField.Detail : InlineField.Title);
            return false;
        }
        if (Mode == Tool.Select && !extended && Nodes.Count == 1 &&
            Page.Nodes.FirstOrDefault(n => Nodes.Contains(n.Id)) is { } resize &&
            FindResizeGrip(resize,world) is var corner && corner>=0)
        {
            _sizeStart = resize.Bounds; _resizeStored=new(resize.Width,resize.Height);
            _sizeNode = resize.Id; _sizeCorner=corner; _gesture = Gesture.Resize;
            return true;
        }
        var port = FindPort(world,Mode == Tool.Select);
        if (Mode==Tool.Connect && _linkFrom is null && node is null && port.Node is null && FindEdge(world) is { } existing)
        { Mode=Tool.Select; SelectEdge(existing.Id); return false; }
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
                CancelDraft();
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
            if (extended)
            {
                if (!Nodes.Add(node.Id)) { Nodes.Remove(node.Id); NotifySelection(); return false; }
            }
            else if (!Nodes.Contains(node.Id)) { Nodes.Clear(); Nodes.Add(node.Id); }
            EdgeId = null;
            NotifySelection();
            _start.Clear();
            var frames=Page.Nodes.Where(n=>n.Kind==NodeKind.Region && Nodes.Contains(n.Id)).Select(n=>n.Bounds).ToArray();
            foreach (var n in Page.Nodes.Where(n => Nodes.Contains(n.Id) ||
                frames.Any(f=>f.Contains(new(n.Bounds.X,n.Bounds.Y)) && f.Contains(new(n.Bounds.Right,n.Bounds.Bottom)))))
                _start[n.Id] = new(n.X,n.Y);
            _moveAnchor = _start[node.Id];
            _moveMin = new(_start.Values.Min(n=>n.X),_start.Values.Min(n=>n.Y));
            _moveMax = new(_start.Values.Max(n=>n.X),_start.Values.Max(n=>n.Y));
            RememberAlignmentTargets();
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

    internal void MovePointer(Pt p,bool bypassSnap=false)
    {
        _mouse = p;
        if (Page is null) return;
        var delta = p - _origin;
        if (_gesture == Gesture.Pan) { _offset = _panStart + delta; UpdateView(); return; }
        if (_gesture == Gesture.Rectangle)
        {
            if (delta.Length>=4 || _rectangle.HasValue) PreviewRectangle(p,bypassSnap);
            Redraw();
            return;
        }
        var world = ToWorld(p);
        if (_gesture == Gesture.Move && (_moved || delta.Length >= 4) && _start.Count > 0)
        {
            _moved = true;
            var d = AlignDrag(delta*(1/_scale),bypassSnap);
            foreach (var n in Page.Nodes)
                if (_start.TryGetValue(n.Id,out var old))
                { n.X = old.X+d.X; n.Y = old.Y+d.Y; }
        }
        if (_gesture == Gesture.Resize && (_moved || delta.Length >= 4) && Page.Nodes.FirstOrDefault(n => n.Id == _sizeNode) is { } r)
        {
            _moved = true;
            ApplyResize(r,delta,bypassSnap);
        }
        var next = (FindPort(world,true).Node ?? FindNode(world))?.Id;
        if (_hover != next || _gesture != Gesture.Idle || _linkFrom is not null)
        {
            _hover = next;
            Redraw();
        }
    }

    internal void EndPointer(Pt screen,bool bypassSnap=false)
    {
        if (Page is null) return;
        MovePointer(screen,bypassSnap);
        var op = _gesture;
        _gesture = Gesture.Idle;
        ClearAlignmentGuides();
        if (op==Gesture.Rectangle) FinishRectangle(screen);
        if (_moved && (op==Gesture.Move&&Page.Nodes.Any(n=>_start.TryGetValue(n.Id,out var old)&&(n.X!=old.X||n.Y!=old.Y)) ||
            op==Gesture.Resize&&Page.Nodes.FirstOrDefault(n=>n.Id==_sizeNode) is { } resized&&
            (resized.Width!=_resizeStored.X||resized.Height!=_resizeStored.Y||resized.X!=_sizeStart.X||resized.Y!=_sizeStart.Y))) Commit();
        if (op == Gesture.Box && (screen - _origin).Length > 4)
        {
            var rect = Box.Between(ToWorld(_origin),ToWorld(screen));
            var found = Page.Nodes.Where(n => n.Kind==NodeKind.Region ?
                rect.Contains(new(n.Bounds.X,n.Bounds.Y)) && rect.Contains(new(n.Bounds.Right,n.Bounds.Bottom)) :
                rect.Intersects(n.Bounds)).Select(n => n.Id).ToArray();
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
            if (n is not null && n.Id != _linkFrom)
            {
                if (!Link(n,port.Port) && Mode!=Tool.Connect) CancelDraft();
            }
            else if (n is null && (screen-_origin).Length>=4 && _linkFrom is Guid source)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_linkFrom==source) OpenCanvasMenu(screen,dismissDraft:true);
                }));
            else if (Mode != Tool.Connect) CancelDraft();
        }
        Redraw();
    }

    internal void BeginPan(Pt screen) { _origin = screen; _panStart = _offset; _gesture = Gesture.Pan; }
    internal void EndHover() { if (_gesture == Gesture.Idle) { _hover = null; Redraw(); } }

    public void CancelGesture()
    {
        FinishInlineEdit(false);
        if (Page is not null && _gesture == Gesture.Move)
            foreach (var n in Page.Nodes)
                if (_start.TryGetValue(n.Id,out var p)) { n.X = p.X; n.Y = p.Y; }
        if (Page is not null && _gesture == Gesture.Resize && Page.Nodes.FirstOrDefault(n => n.Id == _sizeNode) is { } r)
        { (r.X,r.Y,r.Width,r.Height)=(_sizeStart.X,_sizeStart.Y,_resizeStored.X,_resizeStored.Y); }
        _rectangle=null;
        _gesture = Gesture.Idle;
        ClearAlignmentGuides();
        _linkFrom = null;
        _returnTool = null;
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

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); MovePointer(P(e.GetPosition(this)),BypassSnap); }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Middle) return;
        EndPointer(P(e.GetPosition(this)),BypassSnap);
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

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

internal readonly record struct EdgeDrawing(DiagramEdge Edge, EdgePath Path)
{
    public int ColorIndex { get; init; }
    public bool FromJunction { get; init; }
    public bool ToJunction { get; init; }
    public Pt? CommonStem { get; init; }
}

internal static partial class GraphPainter
{
    public static readonly Brush Paper = ColorOf("#F5F7FA");
    public static readonly Brush Ink = ColorOf("#213340");
    public static readonly Brush Muted = ColorOf("#506675");
    public static readonly Brush Grid = ColorOf("#D1DBE2");
    public static readonly Brush Accent = ColorOf("#087D70");
    internal static readonly Brush SharedInk = ColorOf("#42536A");
    private static readonly Brush Frame = ColorOf("#C7D4DD");
    private static readonly Brush Selection = ColorOf("#E4F4F0");
    internal static readonly Brush TableBand = ColorOf("#F7F9FC");
    internal static readonly Brush TableDivider = ColorOf("#E2E8EE");
    internal static readonly Brush InputInk = ColorOf("#315FA6");
    internal static readonly Brush OutputInk = ColorOf("#A45212");
    internal static readonly Brush AnchorInk = ColorOf("#196982");
    internal static readonly Brush GripInk = ColorOf("#536774");
    internal static readonly Brush ToolInk = ColorOf("#315FA6");
    internal static readonly Brush ToolFill = ColorOf("#18315FA6");
    internal const double SocketRadius = 5;
    internal const double AnchorRadius = 4.5, AnchorDotRadius = 1.55;
    internal static Brush SocketInk(Port port) => port.Side==Side.Left ? InputInk : OutputInk;
    internal static Brush TablePortInk(DiagramNode node,Port port) => !node.PlainTable ? SocketInk(port) :
        port.Side is Side.Top or Side.Bottom ? NodeColor(NodeKind.InterfaceTable) : InputInk;
    internal static bool OutputArrow(DiagramNode node,Port port) => !node.PlainTable && port.Side==Side.Right;
    internal static Brush RowInk(InterfaceDirection direction) => direction switch
    { InterfaceDirection.Input=>InputInk, InterfaceDirection.Output=>OutputInk, _=>NodeColor(NodeKind.InterfaceTable) };
    internal static (Pt Top,Pt Tip,Pt Bottom) OutputMark(Pt p) =>
        (p+new Pt(-1.25,-2.1),p+new Pt(1.2,0),p+new Pt(-1.25,2.1));
    internal static IReadOnlyList<Port> BodyPorts(NodeKind kind) => kind==NodeKind.InterfaceTable || kind.IsMarkup() ? [] : Routing.Ports;
    internal static double RowNameX(Box box) => box.X+62;
    internal static double RowNameX(DiagramNode node) => node.PlainTable ? node.X+10 : RowNameX(node.Bounds);
    internal static bool PlainNode(DiagramNode node) => node.PlainTable || node.Kind==NodeKind.TextBox;
    internal static double NodeRadius(DiagramNode node) => PlainNode(node) ? 2 : 7;
    internal static Pt TitlePosition(DiagramNode node,Box box) => PlainNode(node) ? new(box.X+10,box.Y+7) : new(box.X+19,box.Y+24);
    internal static string CellText(InterfaceRow row,int col) => col==0 ? row.Name :
        row.Cells is { } cells && cells.Count>=col ? cells[col-1] : "";
    internal static Box CellBox(DiagramNode node,Box bounds,int row,int column)
    {
        var width=bounds.Width/Math.Max(1,node.Columns?.Count??0);
        return new(bounds.X+column*width,bounds.Y+PortLayout.HeaderFor(node)+row*PortLayout.RowHeight,width,PortLayout.RowHeight);
    }
    internal static IEnumerable<double> ColumnDividers(DiagramNode node,Box bounds)
    {
        if (node.Columns is not { Count:>1 } columns) yield break;
        for (int i=1;i<columns.Count;i++) yield return bounds.X+i*bounds.Width/columns.Count;
    }
    internal static Box HeaderAccent(Box box,NodeKind kind) => new(box.X+8,box.Y+12,3,
        kind==NodeKind.InterfaceTable ? 31 : box.Height-24);
    internal static Box ResizeGrip(Box box,NodeKind kind,int corner=3)
    {
        var p=GraphCanvas.ResizePoint(box,kind,corner);
        return new(p.X-5,p.Y-5,10,10);
    }
    internal static (Pt A,Pt B,Pt C,Pt D) GripMark(Box g) =>
        (new(g.X+2.5,g.Bottom-3),new(g.Right-3,g.Y+2.5),new(g.X+5,g.Bottom-2.5),new(g.Right-2.5,g.Y+5));
    internal static string VisibleDetail(DiagramNode node,bool selected) =>
        string.IsNullOrWhiteSpace(node.Detail) && selected && node.Kind==NodeKind.InterfaceTable && !node.PlainTable
            ? UiStrings.T("拖动圆点接线 · 双击名称编辑") : node.Detail;
    private static readonly Dictionary<(string Face,bool Bold),Typeface> Fonts=new();
    private static Typeface Face(bool bold)
    {
        var key=(UiLanguage.FontName,bold);
        if(!Fonts.TryGetValue(key,out var result))
            Fonts.Add(key,result=new Typeface(new FontFamily(key.Item1),FontStyles.Normal,
                bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal));
        return result;
    }
    private static readonly Brush[] Colors = [ColorOf("#087D70"), ColorOf("#3265A4"), ColorOf("#8B572A"), ColorOf("#59518E"), ColorOf("#587133"), ColorOf("#884A91"), ColorOf("#496076"),ToolInk];
    private static readonly Brush[] Tints = [ColorOf("#E3F3EF"), ColorOf("#E8F0FA"), ColorOf("#F8EFE4"), ColorOf("#EFEDF8"), ColorOf("#EDF3E6"), ColorOf("#F7ECF9"), ColorOf("#E9EFF6"),ColorOf("#F3F7FE")];
    private static readonly Brush[] LineColors = [ColorOf("#176AA1"),ColorOf("#087E74"),ColorOf("#8652A4"),ColorOf("#A15C13"),
        ColorOf("#6A771B"),ColorOf("#B04762"),ColorOf("#555FB2"),ColorOf("#236D90")];
    internal static Brush EdgeInk(int index) => LineColors[Math.Clamp(index,0,LineColors.Length-1)];

    public static Brush ColorOf(string value)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        b.Freeze();
        return b;
    }

    public static Brush NodeColor(NodeKind k) => k.IsMarkup() ? MarkupInk(0) : Colors[(int)k];
    public static Brush NodeTint(NodeKind k) => k.IsMarkup() ? MarkupFill(0) : Tints[(int)k];
    public static string KindName(NodeKind k) => k switch
    {
        NodeKind.Resource => UiStrings.T("资源"), NodeKind.Storage => UiStrings.T("存储"), NodeKind.Device => UiStrings.T("设备"), NodeKind.Note => UiStrings.T("概念"),
        NodeKind.InterfaceTable => UiStrings.T("接口表"), NodeKind.Junction => UiStrings.T("分流点"), NodeKind.TextBox=>UiStrings.T("文本框"),
        NodeKind.Region=>UiStrings.T("分组框"), NodeKind.Annotation=>UiStrings.T("批注"), _ => UiStrings.T("模块")
    };
    internal static string InterfaceLabel(InterfaceDirection dir) => dir switch
    { InterfaceDirection.Input=>UiStrings.T("输入"), InterfaceDirection.Output=>UiStrings.T("输出"), InterfaceDirection.None=>UiStrings.T("无端口"), _=>UiStrings.T("双向") };
    public static string PageKindName(PageKind k) => k switch
    {
        PageKind.Physical => UiStrings.T("物理"), PageKind.MindMap => UiStrings.T("脑图"), PageKind.Free => UiStrings.T("通用"), _ => UiStrings.T("逻辑")
    };

    public static Point W(Pt p) => new(p.X, p.Y);
    public static Rect R(Box r) => new(r.X, r.Y, r.Width, r.Height);

    public static List<EdgeDrawing> Routes(DiagramPage page,(Guid Id,Box Bounds)? moving = null)
    {
        var nodes = page.Nodes.ToDictionary(n => n.Id);
        var nodeOrder = page.Nodes.Select((n,i)=>(n.Id,i)).ToDictionary(p=>p.Id,p=>p.i);
        var lanes = new Dictionary<(Guid, Guid), int>();
        var paths = new List<EdgeDrawing>(page.Edges.Count);
        var shared = page.Edges.Where(e=>e.ToRowId.HasValue)
            .GroupBy(e=>(e.To,e.ToRowId,e.ToSide)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var emitted = new HashSet<(Guid,Guid?,Side)>();
        var incoming = page.Edges.ToLookup(e=>e.To);
        var adaptive = page.Edges.Count <= 150 && page.Nodes.Count <= 100;
        Box CurrentBounds(DiagramNode n) => moving?.Id == n.Id ? moving.Value.Bounds : n.Bounds;
        var portChannels = PlanPortChannels();

        Dictionary<Guid,EdgePath> PlanPortChannels()
        {
            var reserved = new Dictionary<Guid,EdgePath>();
            foreach (var group in page.Edges
                .Where(e=>e.FromRowId.HasValue && e.ToRowId.HasValue && e.FromSide==Side.Right && e.ToSide==Side.Left)
                .GroupBy(e=>(e.From,e.To)))
            {
                var links = group.ToArray();
                if (links.Length < 2 || links.Select(e=>e.FromRowId).Distinct().Count()!=links.Length ||
                    links.Select(e=>e.ToRowId).Distinct().Count()!=links.Length ||
                    !nodes.TryGetValue(group.Key.From,out var from) || !nodes.TryGetValue(group.Key.To,out var to)) continue;
                var a = CurrentBounds(from);
                var b = CurrentBounds(to);
                var sign = a.Center.Y < b.Center.Y ? 1 : -1;
                var sockets = links.Select(e=>(Edge:e,Out:PortLayout.Resolve(from,a,e.FromRowId,e.FromSide,e.FromOffset),
                    In:PortLayout.Resolve(to,b,e.ToRowId,e.ToSide,e.ToOffset))).ToArray();
                var byDeparture = sockets.OrderByDescending(s=>sign*s.Out.Offset).ToArray();
                var byArrival = sockets.OrderBy(s=>sign*s.In.Offset).Select((socket,index)=>(socket.Edge.Id,index))
                    .ToDictionary(x=>x.Id,x=>x.index);
                var planned = new List<(Guid Id,EdgePath Path)>(links.Length);
                var blockers = page.Nodes.Where(n=>n.Id!=from.Id && n.Id!=to.Id).Select(n=>CurrentBounds(n).Inflate(5)).ToArray();
                for (var rank=0;rank<byDeparture.Length;rank++)
                {
                    var socket = byDeparture[rank];
                    var path = Routing.VerticalPortChannel(a,b,socket.Out,socket.In,rank,byArrival[socket.Edge.Id],links.Length);
                    if (path is null || Enumerable.Range(1,path.Points.Length-1).Any(i=>
                        blockers.Any(box=>Routing.Cuts(path.Points[i-1],path.Points[i],box)))) break;
                    planned.Add((socket.Edge.Id,path));
                }
                if (planned.Count==links.Length)
                    foreach (var path in planned) reserved.Add(path.Id,path.Path);
            }
            return reserved;
        }
        int Color(DiagramEdge e)
        {
            var trace = new HashSet<Guid>();
            while (e.ColorSlot is null && nodes.TryGetValue(e.From,out var n) && n.Kind == NodeKind.Junction && trace.Add(e.Id) &&
                   incoming[e.From].FirstOrDefault() is { } feeder) e = feeder;
            return e.ColorSlot ?? ((nodeOrder.GetValueOrDefault(e.From) + 2*(e.FromRowId is Guid port && nodes.TryGetValue(e.From,out var owner)
                ? Math.Max(0,owner.Interfaces.FindIndex(p=>p.Id == port)) : 0)) % LineColors.Length);
        }
        foreach (var edge in page.Edges)
        {
            if (!nodes.TryGetValue(edge.From, out var a) || !nodes.TryGetValue(edge.To, out var b)) continue;
            var key = edge.From.CompareTo(edge.To) < 0 ? (edge.From, edge.To) : (edge.To, edge.From);
            var index = lanes.GetValueOrDefault(key);
            lanes[key] = index + 1;
            var lane = index == 0 ? 0 : (index % 2 == 0 ? -1 : 1) * ((index + 1) / 2);
            var ab = CurrentBounds(a);
            var bb = CurrentBounds(b);
            var targetKey = (edge.To,edge.ToRowId,edge.ToSide);
            var nearby = ab.Union(bb).Inflate(190);
            var obstacles = adaptive ? page.Nodes.Where(n=>n.Id!=a.Id && n.Id!=b.Id && n.Kind!=NodeKind.Junction && !n.Kind.IsMarkup())
                .Select(n=>n.Bounds.Inflate(7)).Where(nearby.Intersects).ToArray() : [];
            var occupancy = new List<(Pt A,Pt B,bool Shared)>();
            if (adaptive)
                foreach (var previous in paths)
                {
                    if (previous.Path.Cubic) continue;
                    var plist = previous.Path.Points;
                    for (int i=1;i<plist.Length;i++)
                        if (Box.Between(plist[i-1],plist[i]).Inflate(5).Intersects(nearby))
                            occupancy.Add((plist[i-1],plist[i],i==plist.Length-1 &&
                                (previous.Edge.To,previous.Edge.ToRowId,previous.Edge.ToSide)==targetKey && shared.Contains(targetKey)));
                }
            double Extra(Pt u,Pt v)
            {
                var cost=0d;
                foreach (var box in obstacles) if (Routing.Cuts(u,v,box)) cost+=50000;
                foreach (var occupied in occupancy)
                {
                    if (occupied.Shared && (u-bb.Center).Length <= 56 && (v-bb.Center).Length <= 56) continue;
                    var overlap=Routing.AxisOverlap(u,v,occupied.A,occupied.B);
                    if (overlap>2) cost+=500 + overlap*24;
                }
                return cost;
            }
            var path = portChannels.GetValueOrDefault(edge.Id) ?? Routing.Path(ab,bb,edge,lane,
                PortLayout.Resolve(a,ab,edge.FromRowId,edge.FromSide,edge.FromOffset),
                PortLayout.Resolve(b,bb,edge.ToRowId,edge.ToSide,edge.ToOffset),adaptive ? Extra : null);
            Pt? stem = null;
            if (shared.Contains(targetKey) && emitted.Add(targetKey))
            {
                var end=path.Points[^1]; var prev=path.Points[^2];
                stem=end+(prev-end).Unit*Math.Min(22,(end-prev).Length);
            }
            paths.Add(new(edge,path) { ColorIndex=Color(edge),FromJunction=a.Kind==NodeKind.Junction,
                ToJunction=b.Kind==NodeKind.Junction,CommonStem=stem });
        }
        return paths;
    }

    public static Box Bounds(DiagramPage page)
    {
        Box? result = null;
        foreach (var n in page.Nodes) result = result?.Union(n.Bounds) ?? n.Bounds;
        foreach (var route in Routes(page))
        {
            foreach (var p in route.Path.Points)
            {
                var r = new Box(p.X, p.Y, 0, 0);
                result = result?.Union(r) ?? r;
            }
            if (EdgeText(route.Edge).Length > 0)
            {
                var p = route.Path.LabelPosition();
                var r = new Box(p.X-102, p.Y-16, 204, 32);
                result = result?.Union(r) ?? r;
            }
        }
        return result ?? new(0,0,640,420);
    }

    public static string EdgeText(DiagramEdge edge) =>
        string.IsNullOrWhiteSpace(edge.Medium) ? edge.Label :
        string.IsNullOrWhiteSpace(edge.Label) ? edge.Medium : edge.Label + " · " + edge.Medium;

    public static FormattedText Text(string value, double size, Brush brush, double dpi, double width, bool bold = false)
        => new(value.Replace('\r',' ').Replace('\n',' '), CultureInfo.GetCultureInfo(UiStrings.Language), FlowDirection.LeftToRight,
               Face(bold), size, brush, dpi)
        { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    public static void Node(DrawingContext dc, DiagramNode node, bool selected, bool hovered, bool ports, double dpi,bool resize=false)
    {
        if (node.Kind.IsMarkup()) { Markup(dc,node,selected,resize,dpi); return; }
        var r = node.Bounds;
        var accent = NodeColor(node.Kind);
        if (node.Kind == NodeKind.Junction)
        {
            dc.DrawEllipse(accent,new Pen(selected ? Accent : Brushes.White,2),W(r.Center),7,7);
            return;
        }
        var table=node.Kind==NodeKind.InterfaceTable;
        var plain=PlainNode(node);
        var radius=NodeRadius(node);
        dc.DrawRoundedRectangle(selected && !table && !plain ? Selection : Brushes.White, new Pen(selected ? plain?ToolInk:Accent : hovered ? accent : Frame, selected ? 1.6 : 1.1), R(r),radius,radius);
        if (!plain)
        {
            dc.DrawRoundedRectangle(accent,null,R(HeaderAccent(r,node.Kind)),1.5,1.5);
            dc.DrawText(Text(KindName(node.Kind),10,accent,dpi,r.Width-38,true),new(r.X+19,r.Y+8));
        }
        if (node.ChildPageId.HasValue)
            dc.DrawText(Text(UiStrings.T("子图 ›"),10,Accent,dpi,43,true),new(r.Right-46,r.Y+8));
        if (!string.IsNullOrWhiteSpace(node.Title))
            dc.DrawText(Text(node.Title,16,Ink,dpi,r.Width-32,!plain),W(TitlePosition(node,r)));
        var detail=VisibleDetail(node,selected);
        if (r.Height >= 69 && !node.PlainTable && !string.IsNullOrWhiteSpace(detail))
            dc.DrawText(Text(detail, 11.5, Muted, dpi, r.Width-35), new(r.X+19,r.Y+50));
        if (table)
        {
            for (var i=0;i<node.Interfaces.Count;i++)
            {
                var row = node.Interfaces[i];
                var y = r.Y + PortLayout.HeaderFor(node)+i*PortLayout.RowHeight;
                if (i%2==0) dc.DrawRectangle(TableBand,null,new Rect(r.X+1,y,r.Width-2,PortLayout.RowHeight));
                dc.DrawLine(new Pen(TableDivider,.8),new(r.X+1,y),new(r.Right-1,y));
                if (!node.PlainTable)
                {
                    dc.DrawText(Text(InterfaceLabel(row.Direction),10,RowInk(row.Direction),dpi,42,true),new(r.X+17,y+6));
                    dc.DrawText(Text(row.Name,12,Ink,dpi,r.Width-80),new(RowNameX(r),y+5));
                }
                else
                    for (int j=0;j<Math.Max(1,node.Columns?.Count??0);j++)
                    {
                        var cell=CellBox(node,r,i,j);
                        var value=CellText(row,j);
                        if(value.Length>0) dc.DrawText(Text(value,12,Ink,dpi,cell.Width-14),new(cell.X+8,y+5));
                    }
            }
            foreach(var x in ColumnDividers(node,r))
                dc.DrawLine(new Pen(TableDivider,1),new(x,r.Y+PortLayout.HeaderFor(node)),new(x,r.Bottom-1));
            foreach (var port in PortLayout.Rows(node,r))
            {
                var p=Routing.Anchor(r,port);
                var ink=TablePortInk(node,port);
                dc.DrawEllipse(OutputArrow(node,port)?ink:Brushes.White,new Pen(ink,1.3),W(p),SocketRadius,SocketRadius);
                if (OutputArrow(node,port))
                {
                    var (top,tip,bottom)=OutputMark(p);
                    var mark=new Pen(Brushes.White,1.05);
                    dc.DrawLine(mark,W(top),W(tip)); dc.DrawLine(mark,W(tip),W(bottom));
                }
            }
        }
        if (ports)
            foreach (var side in BodyPorts(node.Kind))
            {
                var p=W(Routing.Anchor(r,side));
                dc.DrawEllipse(Brushes.White,new Pen(AnchorInk,1.3),p,AnchorRadius,AnchorRadius);
                dc.DrawEllipse(AnchorInk,null,p,AnchorDotRadius,AnchorDotRadius);
            }
        if (resize)
        foreach(var corner in GraphCanvas.ResizeCorners(node.Kind))
        {
            var grip=ResizeGrip(r,node.Kind,corner);
            var ink=new Pen(GripInk,1.1);
            dc.DrawRoundedRectangle(Brushes.White,ink,R(grip),2,2);
            if (!table) continue;
            var (a,b,c,d)=GripMark(grip);
            dc.DrawLine(ink,W(a),W(b)); dc.DrawLine(ink,W(c),W(d));
        }
    }

    public static void Edge(DrawingContext dc, EdgeDrawing route, bool selected, double dpi)
    {
        var (e, path) = route;
        var brush = selected ? Accent : EdgeInk(route.ColorIndex);
        var pen = new Pen(brush, selected ? 2.65 : 1.65);
        if (e.Dashed) pen.DashStyle = DashStyles.Dash;
        Path(dc,path,pen);
        if (e.Direction != Direction.None && !route.ToJunction) Arrow(dc,path.Points[^1],path.Points[^2],brush);
        if (e.Direction == Direction.Both && !route.FromJunction) Arrow(dc,path.Points[0],path.Points[1],brush);
        var label = EdgeText(e);
        if (!string.IsNullOrWhiteSpace(label))
        {
            var p = path.LabelPosition();
            var txt = Text(label, 11, selected ? Accent : Muted, dpi, 190, selected);
            var w = txt.Width + 14;
            var h = txt.Height + 6;
            dc.DrawRoundedRectangle(selected ? Selection : Brushes.White, new Pen(selected ? Accent : Frame,.7),
                new Rect(p.X - w/2, p.Y - h/2,w,h), 4,4);
            dc.DrawText(txt, new Point(p.X - txt.Width/2,p.Y - txt.Height/2));
        }
    }

    public static void Path(DrawingContext dc, EdgePath path, Pen pen)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(W(path.Points[0]), false, false);
            if (path.Cubic) c.BezierTo(W(path.Points[1]),W(path.Points[2]),W(path.Points[3]),true,true);
            else c.PolyLineTo(path.Points.Skip(1).Select(W).ToArray(),true,true);
        }
        g.Freeze();
        dc.DrawGeometry(null,pen,g);
    }

    private static void Arrow(DrawingContext dc, Pt tip, Pt prior, Brush brush)
    {
        var d = (tip-prior).Unit;
        var back = tip - d * 10;
        var n = new Pt(-d.Y,d.X) * 4.4;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(W(tip), true, true);
            c.LineTo(W(back + n),true,true);
            c.LineTo(W(back - n),true,true);
        }
        dc.DrawGeometry(brush,null,g);
    }

    public static void DrawPage(DrawingContext dc, DiagramPage page, double dpi)
    {
        foreach(var frame in page.Nodes.Where(n=>n.Kind==NodeKind.Region)) Markup(dc,frame,false,false,dpi);
        var routes=Routes(page);
        foreach (var e in routes) Edge(dc,e,false,dpi);
        foreach (var route in routes)
            if (route.CommonStem is Pt join)
            {
                dc.DrawLine(new Pen(SharedInk,2.2),W(join),W(route.Path.Points[^1]));
                dc.DrawEllipse(SharedInk,new Pen(Brushes.White,1),W(join),3.4,3.4);
            }
        foreach (var n in page.Nodes.Where(n=>n.Kind!=NodeKind.Region)) Node(dc,n,false,false,false,dpi);
    }
}

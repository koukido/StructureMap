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

internal static class GraphPainter
{
    public static readonly Brush Paper = ColorOf("#F5F7FA");
    public static readonly Brush Ink = ColorOf("#213340");
    public static readonly Brush Muted = ColorOf("#506675");
    public static readonly Brush Grid = ColorOf("#D1DBE2");
    public static readonly Brush Accent = ColorOf("#087D70");
    internal static readonly Brush SharedInk = ColorOf("#42536A");
    private static readonly Brush Frame = ColorOf("#C7D4DD");
    private static readonly Brush Selection = ColorOf("#E4F4F0");
    private static readonly Dictionary<(string Face,bool Bold),Typeface> Fonts=new();
    private static Typeface Face(bool bold)
    {
        var key=(UiLanguage.FontName,bold);
        if(!Fonts.TryGetValue(key,out var result))
            Fonts.Add(key,result=new Typeface(new FontFamily(key.Item1),FontStyles.Normal,
                bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal));
        return result;
    }
    private static readonly Brush[] Colors = [ColorOf("#087D70"), ColorOf("#3265A4"), ColorOf("#8B572A"), ColorOf("#59518E"), ColorOf("#587133"), ColorOf("#884A91"), ColorOf("#496076")];
    private static readonly Brush[] Tints = [ColorOf("#E3F3EF"), ColorOf("#E8F0FA"), ColorOf("#F8EFE4"), ColorOf("#EFEDF8"), ColorOf("#EDF3E6"), ColorOf("#F7ECF9"), ColorOf("#E9EFF6")];
    private static readonly Brush[] LineColors = [ColorOf("#176AA1"),ColorOf("#087E74"),ColorOf("#8652A4"),ColorOf("#A15C13"),
        ColorOf("#6A771B"),ColorOf("#B04762"),ColorOf("#555FB2"),ColorOf("#236D90")];
    internal static Brush EdgeInk(int index) => LineColors[Math.Clamp(index,0,LineColors.Length-1)];

    public static Brush ColorOf(string value)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        b.Freeze();
        return b;
    }

    public static Brush NodeColor(NodeKind k) => Colors[(int)k];
    public static Brush NodeTint(NodeKind k) => Tints[(int)k];
    public static string KindName(NodeKind k) => k switch
    {
        NodeKind.Resource => UiStrings.T("资源"), NodeKind.Storage => UiStrings.T("存储"), NodeKind.Device => UiStrings.T("设备"), NodeKind.Note => UiStrings.T("概念"),
        NodeKind.InterfaceTable => UiStrings.T("接口表"), NodeKind.Junction => UiStrings.T("分流点"), _ => UiStrings.T("模块")
    };
    internal static string InterfaceLabel(InterfaceDirection dir) => dir switch
    { InterfaceDirection.Input=>UiStrings.T("输入"), InterfaceDirection.Output=>UiStrings.T("输出"), _=>UiStrings.T("双向") };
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
            var obstacles = adaptive ? page.Nodes.Where(n=>n.Id!=a.Id && n.Id!=b.Id && n.Kind!=NodeKind.Junction)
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

    public static void Node(DrawingContext dc, DiagramNode node, bool selected, bool hovered, bool ports, double dpi)
    {
        var r = node.Bounds;
        var accent = NodeColor(node.Kind);
        if (node.Kind == NodeKind.Junction)
        {
            dc.DrawEllipse(accent,new Pen(selected ? Accent : Brushes.White,2),W(r.Center),7,7);
            return;
        }
        dc.DrawRoundedRectangle(selected ? Selection : Brushes.White, new Pen(selected ? Accent : hovered ? accent : Frame, selected ? 2 : 1.1), R(r), 7, 7);
        dc.DrawRoundedRectangle(accent, null, new Rect(r.X+8,r.Y+12,3,r.Height-24), 1.5, 1.5);
        var kind = Text(KindName(node.Kind), 10, accent, dpi, r.Width-38, true);
        dc.DrawText(kind, new(r.X+19,r.Y+8));
        if (node.ChildPageId.HasValue)
            dc.DrawText(Text(UiStrings.T("子图 ›"),10,Accent,dpi,43,true),new(r.Right-46,r.Y+8));
        dc.DrawText(Text(node.Title, 16, Ink, dpi, r.Width-41, true), new(r.X+19,r.Y+24));
        if (node.Height >= 69 && !string.IsNullOrWhiteSpace(node.Detail))
            dc.DrawText(Text(node.Detail, 11.5, Muted, dpi, r.Width-35), new(r.X+19,r.Y+50));
        if (node.Kind == NodeKind.InterfaceTable)
        {
            for (var i=0;i<node.Interfaces.Count;i++)
            {
                var row = node.Interfaces[i];
                var y = r.Y + PortLayout.Header+i*PortLayout.RowHeight;
                dc.DrawRectangle(i%2==0 ? NodeTint(node.Kind) : Brushes.White,new Pen(Frame,.65),
                    new Rect(r.X+1,y,r.Width-2,PortLayout.RowHeight));
                dc.DrawText(Text(InterfaceLabel(row.Direction)+"   "+row.Name,12,Ink,dpi,r.Width-38),new(r.X+17,y+5));
            }
            foreach (var port in PortLayout.Rows(node,r))
                dc.DrawEllipse(Brushes.White,new Pen(accent,1.6),W(Routing.Anchor(r,port)),5,5);
        }
        if (ports)
            foreach (var side in Routing.Ports)
                dc.DrawEllipse(Brushes.White, new Pen(Accent, 1.4), W(Routing.Anchor(r,side)), 4.5,4.5);
        if (selected)
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent,1.2), new Rect(r.Right-17,r.Bottom-17,8,8), 2,2);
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
        var routes=Routes(page);
        foreach (var e in routes) Edge(dc,e,false,dpi);
        foreach (var route in routes)
            if (route.CommonStem is Pt join)
            {
                dc.DrawLine(new Pen(SharedInk,2.2),W(join),W(route.Path.Points[^1]));
                dc.DrawEllipse(SharedInk,new Pen(Brushes.White,1),W(join),3.4,3.4);
            }
        foreach (var n in page.Nodes) Node(dc,n,false,false,false,dpi);
    }
}

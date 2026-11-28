using System.Globalization;
using System.Windows;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

internal readonly record struct EdgeDrawing(DiagramEdge Edge, EdgePath Path);

internal static class GraphPainter
{
    public static readonly Brush Paper = ColorOf("#F5F7FA");
    public static readonly Brush Ink = ColorOf("#213340");
    public static readonly Brush Muted = ColorOf("#506675");
    public static readonly Brush Grid = ColorOf("#D1DBE2");
    public static readonly Brush Accent = ColorOf("#087D70");
    private static readonly Brush EdgeColor = ColorOf("#657D8D");
    private static readonly Brush Frame = ColorOf("#C7D4DD");
    private static readonly Brush Selection = ColorOf("#E4F4F0");
    private static readonly Typeface Font = new(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Strong = new(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Brush[] Colors = [ColorOf("#087D70"), ColorOf("#3265A4"), ColorOf("#8B572A"), ColorOf("#59518E"), ColorOf("#587133")];
    private static readonly Brush[] Tints = [ColorOf("#E3F3EF"), ColorOf("#E8F0FA"), ColorOf("#F8EFE4"), ColorOf("#EFEDF8"), ColorOf("#EDF3E6")];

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
        NodeKind.Resource => "资源", NodeKind.Storage => "存储", NodeKind.Device => "设备", NodeKind.Note => "概念", _ => "模块"
    };
    public static string PageKindName(PageKind k) => k switch
    {
        PageKind.Physical => "物理", PageKind.MindMap => "脑图", PageKind.Free => "通用", _ => "逻辑"
    };

    public static Point W(Pt p) => new(p.X, p.Y);
    public static Rect R(Box r) => new(r.X, r.Y, r.Width, r.Height);

    public static List<EdgeDrawing> Routes(DiagramPage page)
    {
        var nodes = page.Nodes.ToDictionary(n => n.Id);
        var lanes = new Dictionary<(Guid, Guid), int>();
        var paths = new List<EdgeDrawing>(page.Edges.Count);
        foreach (var edge in page.Edges)
        {
            if (!nodes.TryGetValue(edge.From, out var a) || !nodes.TryGetValue(edge.To, out var b)) continue;
            var key = edge.From.CompareTo(edge.To) < 0 ? (edge.From, edge.To) : (edge.To, edge.From);
            var index = lanes.GetValueOrDefault(key);
            lanes[key] = index + 1;
            var lane = index == 0 ? 0 : (index % 2 == 0 ? -1 : 1) * ((index + 1) / 2);
            paths.Add(new(edge, Routing.Path(a.Bounds, b.Bounds, edge, lane)));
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
        => new(value.Replace('\r',' ').Replace('\n',' '), CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
               bold ? Strong : Font, size, brush, dpi)
        { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    public static void Node(DrawingContext dc, DiagramNode node, bool selected, bool hovered, bool ports, double dpi)
    {
        var r = node.Bounds;
        var accent = NodeColor(node.Kind);
        dc.DrawRoundedRectangle(selected ? Selection : Brushes.White, new Pen(selected ? Accent : hovered ? accent : Frame, selected ? 2 : 1.1), R(r), 7, 7);
        dc.DrawRoundedRectangle(accent, null, new Rect(r.X+8,r.Y+12,3,r.Height-24), 1.5, 1.5);
        var kind = Text(KindName(node.Kind), 10, accent, dpi, r.Width-38, true);
        dc.DrawText(kind, new(r.X+19,r.Y+8));
        dc.DrawText(Text(node.Title, 16, Ink, dpi, r.Width-41, true), new(r.X+19,r.Y+24));
        if (node.Height >= 69 && !string.IsNullOrWhiteSpace(node.Detail))
            dc.DrawText(Text(node.Detail, 11.5, Muted, dpi, r.Width-35), new(r.X+19,r.Y+50));
        if (ports)
            foreach (var side in Routing.Ports)
                dc.DrawEllipse(Brushes.White, new Pen(Accent, 1.4), W(Routing.Anchor(r,side)), 4.5,4.5);
        if (selected)
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent,1.2), new Rect(r.Right-17,r.Bottom-17,8,8), 2,2);
    }

    public static void Edge(DrawingContext dc, EdgeDrawing route, bool selected, double dpi)
    {
        var (e, path) = route;
        var brush = selected ? Accent : EdgeColor;
        var pen = new Pen(brush, selected ? 2.65 : 1.65);
        if (e.Dashed) pen.DashStyle = DashStyles.Dash;
        Path(dc,path,pen);
        if (e.Direction != Direction.None) Arrow(dc,path.Points[^1],path.Points[^2],brush);
        if (e.Direction == Direction.Both) Arrow(dc,path.Points[0],path.Points[1],brush);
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
        foreach (var e in Routes(page)) Edge(dc,e,false,dpi);
        foreach (var n in page.Nodes) Node(dc,n,false,false,false,dpi);
    }
}

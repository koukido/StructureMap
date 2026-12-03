namespace StructureMap.Core;

public readonly record struct Pt(double X, double Y)
{
    public double Length => Math.Sqrt(X * X + Y * Y);
    public Pt Unit => Length < .00001 ? new(1, 0) : this * (1 / Length);
    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt a, double n) => new(a.X * n, a.Y * n);
}

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public Pt Center => new(X + Width / 2, Y + Height / 2);
    public bool Contains(Pt p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
    public bool Intersects(Box r) => X <= r.Right && Right >= r.X && Y <= r.Bottom && Bottom >= r.Y;
    public Box Inflate(double n) => new(X - n, Y - n, Width + 2 * n, Height + 2 * n);
    public static Box Between(Pt a, Pt b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    public Box Union(Box r)
    {
        var x = Math.Min(X, r.X);
        var y = Math.Min(Y, r.Y);
        return new(x, y, Math.Max(Right, r.Right) - x, Math.Max(Bottom, r.Bottom) - y);
    }
}

public sealed record EdgePath(Pt[] Points, bool Cubic)
{
    public Pt At(double t)
    {
        if (!Cubic) return Points[0] + (Points[^1] - Points[0]) * t;
        var s = 1 - t;
        return Points[0] * (s*s*s) + Points[1] * (3*s*s*t) + Points[2] * (3*s*t*t) + Points[3] * (t*t*t);
    }

    public double Distance(Pt p)
    {
        if (!Cubic)
            return Enumerable.Range(1, Points.Length - 1).Min(i => Routing.SegmentDistance(p, Points[i - 1], Points[i]));
        var best = double.PositiveInfinity;
        var a = Points[0];
        for (var i = 1; i <= 24; i++)
        {
            var b = At(i / 24d);
            best = Math.Min(best, Routing.SegmentDistance(p, a, b));
            a = b;
        }
        return best;
    }

    public Pt LabelPosition()
    {
        if (Cubic) return At(.5);
        var lengths = Enumerable.Range(1, Points.Length - 1)
            .Select(i => (Index: i, Length: (Points[i] - Points[i-1]).Length))
            .OrderByDescending(a => a.Length).ThenBy(a => Math.Abs(a.Index - (Points.Length / 2d))).First();
        return (Points[lengths.Index] + Points[lengths.Index - 1]) * .5;
    }
}

public readonly record struct Port(Side Side, double Offset = .5, Guid? RowId = null);

public static class PortLayout
{
    public const double Header = 72;
    public const double RowHeight = 27;
    public const int MaxRows = 24;
    public const int MaxColumns=16;
    public static double HeaderFor(DiagramNode node) => node.PlainTable ? 32 : Header;
    public static IEnumerable<Port> Rows(DiagramNode node,Box box)
    {
        if (node.Kind != NodeKind.InterfaceTable) yield break;
        for (int i=0;i<node.Interfaces.Count;i++)
        {
            var row = node.Interfaces[i];
            var offset = (HeaderFor(node)+(i+.5)*RowHeight)/box.Height;
            if (row.Direction is InterfaceDirection.Input or InterfaceDirection.Both) yield return new(Side.Left,offset,row.Id);
            if (row.Direction is InterfaceDirection.Output or InterfaceDirection.Both) yield return new(Side.Right,offset,row.Id);
        }
        if (node.Columns is { Count:>0 } columns)
            for (int i=0;i<columns.Count;i++)
            {
                var col=columns[i];
                var offset=(i+.5)/columns.Count;
                if (col.Direction is InterfaceDirection.Input or InterfaceDirection.Both) yield return new(Side.Top,offset,col.Id);
                if (col.Direction is InterfaceDirection.Output or InterfaceDirection.Both) yield return new(Side.Bottom,offset,col.Id);
            }
    }

    public static Port Resolve(DiagramNode node,Box box,Guid? row,Side side,double offset)
    {
        if (row is Guid rowId)
            foreach (var port in Rows(node,box))
                if (port.RowId == rowId && port.Side == side) return port;
        return new(side,offset);
    }
}

public static class Routing
{
    public const double PortChannelPitch = 14;
    public static IReadOnlyList<Port> Ports { get; } =
    [
        new(Side.Left), new(Side.Top), new(Side.Right), new(Side.Bottom),
        new(Side.Top,0), new(Side.Top,1), new(Side.Bottom,0), new(Side.Bottom,1)
    ];

    public static Pt Anchor(Box box, Side side, double offset = .5) => side switch
    {
        Side.Left => new(box.X, box.Y + box.Height*offset),
        Side.Right => new(box.Right, box.Y + box.Height*offset),
        Side.Top => new(box.X + box.Width*offset, box.Y),
        Side.Bottom => new(box.X + box.Width*offset, box.Bottom),
        _ => box.Center
    };
    public static Pt Anchor(Box box, Port port) => Anchor(box,port.Side,port.Offset);

    public static Side Facing(Box box, Pt toward)
    {
        var d = toward - box.Center;
        return Math.Abs(d.X) / box.Width >= Math.Abs(d.Y) / box.Height
            ? d.X >= 0 ? Side.Right : Side.Left
            : d.Y >= 0 ? Side.Bottom : Side.Top;
    }

    private static Pt Normal(Side side) => side switch
    {
        Side.Left => new(-1, 0), Side.Right => new(1, 0),
        Side.Top => new(0, -1), _ => new(0, 1)
    };

    // Reserve the departure rail, arrival rail and cross-gap track together.
    // Picking only a new horizontal turn leaves both vertical sections on the old rails.
    public static EdgePath? VerticalPortChannel(Box source,Box target,Port from,Port to,
        int fromRank,int toRank,int channelCount)
    {
        if (from.Side != Side.Right || to.Side != Side.Left || channelCount < 2 ||
            Math.Min(source.Right,target.Right) <= Math.Max(source.X,target.X)) return null;
        var downward = source.Bottom <= target.Y;
        if (!downward && target.Bottom > source.Y) return null;
        var gapStart = downward ? source.Bottom : target.Bottom;
        var gapEnd = downward ? target.Y : source.Y;
        if (gapEnd-gapStart < 16+(channelCount-1)*PortChannelPitch) return null;
        var gutterY = (gapStart+gapEnd)*.5 +
            (downward ? 1 : -1)*(fromRank-(channelCount-1)*.5)*PortChannelPitch;
        var right = Math.Max(source.Right,target.Right)+22+fromRank*PortChannelPitch;
        var left = Math.Min(source.X,target.X)-22-toRank*PortChannelPitch;
        var a = Anchor(source,from);
        var b = Anchor(target,to);
        return new([a,new(right,a.Y),new(right,gutterY),new(left,gutterY),new(left,b.Y),b],false);
    }

    public static EdgePath Path(Box source, Box target, DiagramEdge edge, int lane = 0, Port? sourcePort = null, Port? targetPort = null,
        Func<Pt,Pt,double>? extraCost = null)
    {
        var sideA = edge.FromSide == Side.Auto ? Facing(source, target.Center) : edge.FromSide;
        var sideB = edge.ToSide == Side.Auto ? Facing(target, source.Center) : edge.ToSide;
        if ((target.Center - source.Center).Length < .001)
        {
            if (edge.FromSide == Side.Auto) sideA = Side.Right;
            if (edge.ToSide == Side.Auto) sideB = Side.Top;
        }
        var a = Anchor(source, sideA, edge.FromSide == Side.Auto ? .5 : sourcePort?.Offset ?? edge.FromOffset);
        var b = Anchor(target, sideB, edge.ToSide == Side.Auto ? .5 : targetPort?.Offset ?? edge.ToOffset);
        var na = Normal(sideA);
        var nb = Normal(sideB);
        var route = edge.FromSide != Side.Auto || edge.ToSide != Side.Auto ? RouteKind.Elbow : edge.Route;
        if (route == RouteKind.Straight && lane == 0 && (b - a).Length > .01) return new([a, b], false);
        if (route != RouteKind.Elbow && (b - a).Length > .01)
        {
            var bend = Math.Clamp((b - a).Length * .45, 26, 220);
            var d = (b - a).Unit;
            var offset = new Pt(-d.Y, d.X) * (lane * 26);
            return new([a, a + na * bend + offset, b + nb * bend + offset, b], true);
        }
        var p = a + na * 22;
        var q = b + nb * 22;
        var m = (p + q) * .5;
        var midX = m.X + lane * 19;
        var midY = m.Y + lane * 19;
        var outer = 26 + Math.Abs(lane) * 14;
        List<Pt[]> routes =
        [
            [p, new(midX, p.Y), new(midX, q.Y), q],
            [p, new(p.X, midY), new(q.X, midY), q],
            ViaX(Math.Min(source.X, target.X) - outer),
            ViaX(Math.Max(source.Right, target.Right) + outer),
            ViaY(Math.Min(source.Y, target.Y) - outer),
            ViaY(Math.Max(source.Bottom, target.Bottom) + outer)
        ];
        if (extraCost is not null)
        {
            // Candidate corridors at progressively greater distances; ties retain the native route.
            foreach (var delta in new[] {-14,14,-30,30,-56,56,-94,94})
            {
                routes.Add(ViaX(midX+delta));
                routes.Add(ViaY(midY+delta));
            }
            foreach (var delta in new[] {24,58,106,168})
            {
                routes.Add(ViaX(Math.Min(source.X,target.X)-outer-delta));
                routes.Add(ViaX(Math.Max(source.Right,target.Right)+outer+delta));
                routes.Add(ViaY(Math.Min(source.Y,target.Y)-outer-delta));
                routes.Add(ViaY(Math.Max(source.Bottom,target.Bottom)+outer+delta));
            }
        }
        var best = routes.OrderBy(Score).First();
        var pts = new List<Pt> { a };
        foreach (var n in best.Append(b))
            if ((n - pts[^1]).Length > .01) pts.Add(n);
        return new(pts.Count > 1 ? pts.ToArray() : [a, p, q, b], false);

        Pt[] ViaX(double x) => [p, new(x, p.Y), new(x, q.Y), q];
        Pt[] ViaY(double y) => [p, new(p.X, y), new(q.X, y), q];
        double Score(Pt[] points)
        {
            var score = 0d;
            for (var i = 1; i < points.Length; i++)
            {
                var u = points[i - 1];
                var v = points[i];
                var length = (v-u).Length;
                if (length < .01) continue;
                score += length + 4;
                if (Cuts(u,v,source) || Cuts(u,v,target)) score += 100000;
                if (extraCost is not null) score += extraCost(u,v);
            }
            if (lane != 0 && Math.Abs(p.Y-q.Y) < .01 && points.All(t => Math.Abs(t.Y-p.Y) < .01)) score += 10000;
            if (lane != 0 && Math.Abs(p.X-q.X) < .01 && points.All(t => Math.Abs(t.X-p.X) < .01)) score += 10000;
            return score;
        }
    }

    public static bool Cuts(Pt a, Pt b, Box r)
    {
        if (Math.Abs(a.X-b.X) < .01)
            return a.X > r.X && a.X < r.Right && Math.Max(a.Y,b.Y) > r.Y && Math.Min(a.Y,b.Y) < r.Bottom;
        return a.Y > r.Y && a.Y < r.Bottom && Math.Max(a.X,b.X) > r.X && Math.Min(a.X,b.X) < r.Right;
    }

    public static double AxisOverlap(Pt a,Pt b,Pt c,Pt d,double tolerance=4)
    {
        const double flat=.05;
        if (Math.Abs(a.X-b.X)<flat && Math.Abs(c.X-d.X)<flat && Math.Abs(a.X-c.X)<tolerance)
            return Math.Max(0,Math.Min(Math.Max(a.Y,b.Y),Math.Max(c.Y,d.Y))-Math.Max(Math.Min(a.Y,b.Y),Math.Min(c.Y,d.Y)));
        if (Math.Abs(a.Y-b.Y)<flat && Math.Abs(c.Y-d.Y)<flat && Math.Abs(a.Y-c.Y)<tolerance)
            return Math.Max(0,Math.Min(Math.Max(a.X,b.X),Math.Max(c.X,d.X))-Math.Max(Math.Min(a.X,b.X),Math.Min(c.X,d.X)));
        return 0;
    }

    public static Pt ClosestOnPath(EdgePath path,Pt point)
    {
        var pts = path.Cubic ? Enumerable.Range(0,41).Select(i=>path.At(i/40d)).ToArray() : path.Points;
        var best = pts[0];
        var distance = (point-best).Length;
        for (int i=1;i<pts.Length;i++)
        {
            var a=pts[i-1]; var d=pts[i]-a; var offset=point-a;
            var t=Math.Clamp((offset.X*d.X+offset.Y*d.Y)/Math.Max(.000001,d.X*d.X+d.Y*d.Y),0,1);
            var p=a+d*t;
            if ((p-point).Length is var len && len<distance) { best=p; distance=len; }
        }
        return best;
    }

    public static double SegmentDistance(Pt p, Pt a, Pt b)
    {
        var v = b-a;
        var w = p-a;
        var square = v.X*v.X + v.Y*v.Y;
        var t = square < .00001 ? 0 : Math.Clamp((v.X*w.X + v.Y*w.Y) / square, 0, 1);
        return (p - (a + v*t)).Length;
    }
}

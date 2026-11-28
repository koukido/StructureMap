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

public readonly record struct Port(Side Side, double Offset = .5);

public static class Routing
{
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

    public static EdgePath Path(Box source, Box target, DiagramEdge edge, int lane = 0)
    {
        var sideA = edge.FromSide == Side.Auto ? Facing(source, target.Center) : edge.FromSide;
        var sideB = edge.ToSide == Side.Auto ? Facing(target, source.Center) : edge.ToSide;
        if ((target.Center - source.Center).Length < .001)
        {
            if (edge.FromSide == Side.Auto) sideA = Side.Right;
            if (edge.ToSide == Side.Auto) sideB = Side.Top;
        }
        var a = Anchor(source, sideA, edge.FromSide == Side.Auto ? .5 : edge.FromOffset);
        var b = Anchor(target, sideB, edge.ToSide == Side.Auto ? .5 : edge.ToOffset);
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
        Pt[][] routes =
        [
            [p, new(midX, p.Y), new(midX, q.Y), q],
            [p, new(p.X, midY), new(q.X, midY), q],
            ViaX(Math.Min(source.X, target.X) - outer),
            ViaX(Math.Max(source.Right, target.Right) + outer),
            ViaY(Math.Min(source.Y, target.Y) - outer),
            ViaY(Math.Max(source.Bottom, target.Bottom) + outer)
        ];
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
            }
            if (lane != 0 && Math.Abs(p.Y-q.Y) < .01 && points.All(t => Math.Abs(t.Y-p.Y) < .01)) score += 10000;
            if (lane != 0 && Math.Abs(p.X-q.X) < .01 && points.All(t => Math.Abs(t.X-p.X) < .01)) score += 10000;
            return score;
        }
    }

    private static bool Cuts(Pt a, Pt b, Box r)
    {
        if (Math.Abs(a.X-b.X) < .01)
            return a.X > r.X && a.X < r.Right && Math.Max(a.Y,b.Y) > r.Y && Math.Min(a.Y,b.Y) < r.Bottom;
        return a.Y > r.Y && a.Y < r.Bottom && Math.Max(a.X,b.X) > r.X && Math.Min(a.X,b.X) < r.Right;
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

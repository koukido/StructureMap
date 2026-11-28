namespace StructureMap.Core;

public enum PageKind { Logical, Physical, MindMap, Free }
public enum NodeKind { Process, Resource, Storage, Device, Note }
public enum Direction { Forward, Both, None }
public enum RouteKind { Straight, Elbow, Curve }
public enum Side { Auto, Left, Top, Right, Bottom }

public sealed class DiagramDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Title { get; set; } = "未命名项目";
    public List<DiagramPage> Pages { get; set; } = [];

    public static DiagramDocument Empty() => new() { Pages = [new() { Title = "逻辑构成", Kind = PageKind.Logical }] };
}

public sealed class DiagramPage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = "新图页";
    public string Notes { get; set; } = "";
    public PageKind Kind { get; set; }
    public List<DiagramNode> Nodes { get; set; } = [];
    public List<DiagramEdge> Edges { get; set; } = [];

    public DiagramEdge Connect(Guid from, Guid to, Side fromSide = Side.Auto, Side toSide = Side.Auto)
    {
        if (from == to || !Nodes.Any(n => n.Id == from) || !Nodes.Any(n => n.Id == to))
            throw new ArgumentException("连接需要两个不同且存在的节点。");
        var edge = new DiagramEdge { From = from, To = to, FromSide = fromSide, ToSide = toSide };
        Edges.Add(edge);
        return edge;
    }

    public void Remove(IReadOnlySet<Guid> nodes, IReadOnlySet<Guid> edges)
    {
        Nodes.RemoveAll(n => nodes.Contains(n.Id));
        Edges.RemoveAll(e => edges.Contains(e.Id) || nodes.Contains(e.From) || nodes.Contains(e.To));
    }
}

public sealed class DiagramNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = "新节点";
    public string Detail { get; set; } = "";
    public string Notes { get; set; } = "";
    public NodeKind Kind { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 190;
    public double Height { get; set; } = 82;
    [System.Text.Json.Serialization.JsonIgnore]
    public Box Bounds => new(X, Y, Width, Height);

    public DiagramNode CopyAt(double x, double y) => new()
    {
        Title = Title, Detail = Detail, Notes = Notes, Kind = Kind,
        X = x, Y = y, Width = Width, Height = Height
    };
}

public sealed class DiagramEdge
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid From { get; set; }
    public Guid To { get; set; }
    public string Label { get; set; } = "";
    public string Medium { get; set; } = "";
    public string Notes { get; set; } = "";
    public Direction Direction { get; set; } = Direction.Forward;
    public RouteKind Route { get; set; } = RouteKind.Elbow;
    public Side FromSide { get; set; }
    public Side ToSide { get; set; }
    public double FromOffset { get; set; } = .5;
    public double ToOffset { get; set; } = .5;
    public bool Dashed { get; set; }

    public void Reverse() =>
        (From, To, FromSide, ToSide, FromOffset, ToOffset) = (To, From, ToSide, FromSide, ToOffset, FromOffset);

    public DiagramEdge Remap(IReadOnlyDictionary<Guid, Guid> ids) => new()
    {
        From = ids[From], To = ids[To], Label = Label, Medium = Medium, Notes = Notes,
        Direction = Direction, Route = Route, FromSide = FromSide, ToSide = ToSide,
        FromOffset = FromOffset, ToOffset = ToOffset, Dashed = Dashed
    };
}

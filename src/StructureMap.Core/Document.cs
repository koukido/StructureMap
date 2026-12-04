namespace StructureMap.Core;

public enum PageKind { Logical, Physical, MindMap, Free }
public enum NodeKind { Process, Resource, Storage, Device, Note, InterfaceTable, Junction, TextBox, Region, Annotation }
public static class NodeKinds
{
    public static bool IsMarkup(this NodeKind kind) => kind is NodeKind.Region or NodeKind.Annotation;
}
public enum InterfaceDirection { Input, Output, Both, None }
public enum Direction { Forward, Both, None }
public enum RouteKind { Straight, Elbow, Curve }
public enum Side { Auto, Left, Top, Right, Bottom }

public sealed class DiagramDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Title { get; set; } = L10n.T("未命名项目");
    public List<DiagramPage> Pages { get; set; } = [];

    public static DiagramDocument Empty() => new() { Pages = [new() { Title = L10n.T("逻辑构成"), Kind = PageKind.Logical }] };

    public DiagramPage AddChild(DiagramPage parent,Guid nodeId,Guid childId,string title,string notes = "")
    {
        var node = Pages.Contains(parent) ? parent.Nodes.FirstOrDefault(n => n.Id == nodeId) : null;
        if (node is null || node.ChildPageId.HasValue || childId == Guid.Empty || Pages.Count >= 128 ||
            Pages.Any(p => p.Id == childId) || string.IsNullOrWhiteSpace(title) || title.Length > 120 || notes.Length > 4000)
            throw new ArgumentException(L10n.T("不能创建子图：图页或节点不存在、图页 ID 重复、已绑定子图或超出限制。"));
        var child = new DiagramPage { Id = childId, Title = title, Notes = notes, Kind = PageKind.Logical };
        Pages.Add(child);
        node.ChildPageId = child.Id;
        return child;
    }

    public (DiagramPage Page, DiagramNode Node)? ParentOf(Guid pageId)
    {
        foreach (var page in Pages)
            if (page.Nodes.FirstOrDefault(n => n.ChildPageId == pageId) is { } node)
                return (page,node);
        return null;
    }
}

public sealed class DiagramPage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = L10n.T("新图页");
    public string Notes { get; set; } = "";
    public PageKind Kind { get; set; }
    public List<DiagramNode> Nodes { get; set; } = [];
    public List<DiagramEdge> Edges { get; set; } = [];

    public DiagramEdge Connect(Guid from, Guid to, Side fromSide = Side.Auto, Side toSide = Side.Auto)
    {
        if (from == to || !Nodes.Any(n => n.Id == from) || !Nodes.Any(n => n.Id == to))
            throw new ArgumentException(L10n.T("连接需要两个不同且存在的节点。"));
        var edge = new DiagramEdge { From = from, To = to, FromSide = fromSide, ToSide = toSide };
        Edges.Add(edge);
        return edge;
    }

    public void Remove(IReadOnlySet<Guid> nodes, IReadOnlySet<Guid> edges)
    {
        Nodes.RemoveAll(n => nodes.Contains(n.Id));
        Edges.RemoveAll(e => edges.Contains(e.Id) || nodes.Contains(e.From) || nodes.Contains(e.To));
    }

    public void DetachRow(Guid nodeId,Guid rowId,InterfaceDirection? active = null)
    {
        bool incompatible(Side side) => active is null or InterfaceDirection.None ||
            (side is Side.Left or Side.Top) && active == InterfaceDirection.Output ||
            (side is Side.Right or Side.Bottom) && active == InterfaceDirection.Input;
        foreach (var edge in Edges)
        {
            if (edge.From == nodeId && edge.FromRowId == rowId && incompatible(edge.FromSide))
            { edge.FromRowId = null; edge.FromSide = Side.Auto; }
            if (edge.To == nodeId && edge.ToRowId == rowId && incompatible(edge.ToSide))
            { edge.ToRowId = null; edge.ToSide = Side.Auto; }
        }
    }

    public DiagramNode InsertJunction(Guid edgeId,Guid nodeId,Guid secondId,Pt at)
    {
        var original = Edges.FirstOrDefault(e=>e.Id == edgeId);
        if (original is null || nodeId == Guid.Empty || secondId == Guid.Empty || Nodes.Any(n=>n.Id == nodeId) ||
            Edges.Any(e=>e.Id == secondId) || Nodes.Count >= 5000 || Edges.Count >= 12000 ||
            !double.IsFinite(at.X) || !double.IsFinite(at.Y) || Math.Abs(at.X)>999980 || Math.Abs(at.Y)>999980)
            throw new ArgumentException(L10n.T("无法在线上创建分流点；请检查连线、坐标和 ID。"));
        var joint = new DiagramNode { Id=nodeId, Kind=NodeKind.Junction, Title=L10n.T("分流点"), X=at.X-9, Y=at.Y-9 };
        var tail = new DiagramEdge { Id=secondId, From=nodeId, To=original.To, ToSide=original.ToSide,
            ToOffset=original.ToOffset, ToRowId=original.ToRowId, Direction=original.Direction, Route=original.Route,
            Dashed=original.Dashed, ColorSlot=original.ColorSlot };
        original.To = nodeId;
        original.ToRowId = null;
        original.ToSide = Side.Auto;
        original.ToOffset = .5;
        Nodes.Add(joint);
        Edges.Insert(Edges.IndexOf(original)+1,tail);
        return joint;
    }
}

public sealed class DiagramNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Title { get; set; } = L10n.T("新节点");
    public string Detail { get; set; } = "";
    public string Notes { get; set; } = "";
    public NodeKind Kind { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MarkupColor { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlainTable { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ChildPageId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 190;
    public double Height { get; set; } = 82;
    public List<InterfaceRow> Interfaces { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<InterfaceRow>? Columns { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Box Bounds => Kind switch
    {
        NodeKind.Junction => new(X,Y,18,18),
        NodeKind.InterfaceTable => new(X,Y,Width,Math.Max(Height,PortLayout.HeaderFor(this)+Interfaces.Count*PortLayout.RowHeight+8)),
        _ => new(X,Y,Width,Height)
    };

    public DiagramNode CopyAt(double x, double y, bool keepId = false) => new()
    {
        Id = keepId ? Id : Guid.NewGuid(),
        Title = Title, Detail = Detail, Notes = Notes, Kind = Kind, PlainTable = PlainTable, MarkupColor = MarkupColor,
        X = x, Y = y, Width = Width, Height = Height,
        Interfaces = Interfaces.Select(p => p.Copy()).ToList(), Columns = Columns?.Select(p=>p.Copy()).ToList()
    };
}

public sealed class InterfaceRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = L10n.T("接口");
    public InterfaceDirection Direction { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Cells { get; set; }
    public InterfaceRow Copy() => new() { Id=Id,Name=Name,Direction=Direction,Cells=Cells?.ToList() };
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
    public Guid? FromRowId { get; set; }
    public Guid? ToRowId { get; set; }
    public int? ColorSlot { get; set; }
    public bool Dashed { get; set; }

    public void Reverse() =>
        (From, To, FromSide, ToSide, FromOffset, ToOffset, FromRowId, ToRowId) =
        (To, From, ToSide, FromSide, ToOffset, FromOffset, ToRowId, FromRowId);

    public DiagramEdge Remap(IReadOnlyDictionary<Guid, Guid> ids) => new()
    {
        From = ids[From], To = ids[To], Label = Label, Medium = Medium, Notes = Notes,
        Direction = Direction, Route = Route, FromSide = FromSide, ToSide = ToSide,
        FromOffset = FromOffset, ToOffset = ToOffset, FromRowId = FromRowId, ToRowId = ToRowId, Dashed = Dashed, ColorSlot=ColorSlot
    };
}

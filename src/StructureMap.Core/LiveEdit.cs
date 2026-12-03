namespace StructureMap.Core;

public sealed record LiveEdit(string Op, Guid DocumentId = default, Guid PageId = default, Guid Id = default,
    Guid From = default, Guid To = default, string? Title = null, string? Detail = null, string? Notes = null,
    NodeKind? Kind = null, double? X = null, double? Y = null, double? Width = null, double? Height = null,
    long? Revision = null, Guid ChildPageId = default, Guid? FromRowId = null, Guid? ToRowId = null,
    Guid RowId = default, InterfaceDirection? PortDirection = null, LiveEdit? Change = null,
    Guid JunctionId = default, Guid ContinuationId = default, int? ColorSlot = null);

public sealed record LiveMark(Guid PageId, Guid Id, string Action, string Subject, Box? Bounds,
    Box? Previous = null, Guid? EdgeId = null, Guid? RowId = null);

public static class LiveEdits
{
    // Only graph mutations. No file paths, shell commands, or document replacement.
    public static LiveMark Apply(DiagramDocument document, LiveEdit edit)
    {
        if (edit.Op == "addPage")
        {
            Require(edit.PageId != Guid.Empty && !document.Pages.Any(p => p.Id == edit.PageId) &&
                document.Pages.Count < 128, "图页 ID 重复、缺失或数量已达上限。");
            var created = new DiagramPage { Id = edit.PageId, Title = Value(edit.Title,120,"图页"), Notes = Value(edit.Notes,4000,"") };
            document.Pages.Add(created);
            return new(created.Id,created.Id,"新增图页",created.Title,null);
        }
        var page = document.Pages.FirstOrDefault(p => p.Id == edit.PageId) ??
            throw new ArgumentException("找不到指定图页；没有改动其它图页。");
        DiagramNode Node(Guid id) => page.Nodes.FirstOrDefault(n => n.Id == id) ??
            throw new ArgumentException("该节点不在指定图页。");
        var id = edit.Id;
        switch (edit.Op)
        {
            case "insertJunction":
                Require(edit.X.HasValue && edit.Y.HasValue,"请指定分流点坐标。");
                var joint = page.InsertJunction(id,edit.JunctionId,edit.ContinuationId,new(edit.X!.Value,edit.Y!.Value));
                return new(page.Id,joint.Id,"插入分流点",joint.Title,joint.Bounds);
            case "addChild":
                var owner = Node(id);
                var child = document.AddChild(page,id,edit.ChildPageId,Value(edit.Title,120,owner.Title),
                    Value(edit.Notes,4000,""));
                return new(page.Id,id,"创建子图",child.Title,owner.Bounds);
            case "setPage":
                var pageTitle = Value(edit.Title,120,page.Title);
                var pageNotes = Value(edit.Notes,4000,page.Notes);
                page.Title = pageTitle; page.Notes = pageNotes;
                return new(page.Id,page.Id,"修改图页",page.Title,null);
            case "addNode":
                Require(id != Guid.Empty && !page.Nodes.Any(n => n.Id == id) && page.Nodes.Count < 5000,
                    "节点 ID 重复、缺失或数量已达上限。");
                var node = new DiagramNode { Id = id };
                SetNode(node,edit);
                page.Nodes.Add(node);
                return new(page.Id,id,"新增节点",node.Title,node.Bounds);
            case "setNode":
            case "moveNode":
                var current = Node(id);
                var before = current.Bounds;
                if (edit.Op == "moveNode")
                {
                    Require(edit.X.HasValue && edit.Y.HasValue, "移动节点须指定 x、y。");
                    edit = edit with { Title = null, Detail = null, Notes = null, Kind = null, Width = null, Height = null };
                }
                SetNode(current,edit);
                return new(page.Id,id,edit.Op == "moveNode" ? "移动节点" : "修改节点",current.Title,current.Bounds,
                    before == current.Bounds ? null : before);
            case "removeNode":
                var removed = Node(id);
                page.Remove(new HashSet<Guid> { id },new HashSet<Guid>());
                return new(page.Id,id,"删除节点",removed.Title,removed.Bounds);
            case "addPort":
            case "setPort":
            case "removePort":
                var table = Node(id);
                Require(table.Kind == NodeKind.InterfaceTable && edit.RowId != Guid.Empty,"请指定接口表和接口 ID。");
                var row = table.Interfaces.FirstOrDefault(p=>p.Id == edit.RowId);
                var type = edit.PortDirection ?? row?.Direction ?? InterfaceDirection.Input;
                var name = Value(edit.Title,100,row?.Name ?? "接口");
                Require(Enum.IsDefined(type) && !string.IsNullOrWhiteSpace(name),"接口名称或方向不正确。");
                if (edit.Op == "addPort")
                {
                    Require(row is null && table.Interfaces.Count < PortLayout.MaxRows,"接口重复或已达到数量上限。");
                    row = new InterfaceRow { Id = edit.RowId, Name = name, Direction = type };
                    table.Interfaces.Add(row);
                }
                else
                {
                    if (row is null) throw new ArgumentException("找不到这个接口。");
                    if (edit.Op == "removePort")
                    {
                        table.Interfaces.Remove(row);
                        page.DetachRow(table.Id,row.Id);
                    }
                    else
                    {
                        row.Name = name; row.Direction = type;
                        page.DetachRow(table.Id,row.Id,type);
                    }
                }
                var rowBounds = table.Bounds;
                if (table.Interfaces.IndexOf(row) is var index && index >= 0)
                    rowBounds = new(rowBounds.X,rowBounds.Y+PortLayout.Header+index*PortLayout.RowHeight,rowBounds.Width,PortLayout.RowHeight);
                return new(page.Id,table.Id,edit.Op switch { "addPort"=>"添加接口","setPort"=>"修改接口",_=>"删除接口" },
                    name,rowBounds,RowId:row.Id);
            case "connect":
                Require(id != Guid.Empty && !page.Edges.Any(e => e.Id == id) && page.Edges.Count < 12000 &&
                    edit.From != edit.To,"连线 ID 重复、端点相同或数量已达上限。");
                var from = Node(edit.From);
                var to = Node(edit.To);
                var edge = new DiagramEdge { Id = id, From = from.Id, To = to.Id,
                    Label = Value(edit.Title,120,""), Notes = Value(edit.Notes,4000,""),
                    FromRowId = edit.FromRowId, ToRowId = edit.ToRowId, ColorSlot=edit.ColorSlot };
                Require(edit.ColorSlot is null or (>=0 and <=7),"连线颜色编号不合法。");
                if (edit.FromRowId is Guid fromRow) edge.FromSide = ResolveRow(from,fromRow,Side.Right);
                if (edit.ToRowId is Guid toRow) edge.ToSide = ResolveRow(to,toRow,Side.Left);
                page.Edges.Add(edge);
                return new(page.Id,id,"连接节点",from.Title + " → " + to.Title,null,EdgeId:id);
            default:
                throw new ArgumentException("未知协作操作。");
        }
    }

    private static Side ResolveRow(DiagramNode node,Guid id,Side side)
    {
        Require(PortLayout.Rows(node,node.Bounds).Any(p=>p.RowId == id && p.Side == side),
            "连接需要输出端和输入端，两端必须属于指定节点。");
        return side;
    }

    private static void SetNode(DiagramNode node, LiveEdit edit)
    {
        var title = Value(edit.Title,120,node.Title);
        Require(!string.IsNullOrWhiteSpace(title),"节点名称不能为空。");
        var detail = Value(edit.Detail,240,node.Detail);
        var notes = Value(edit.Notes,4000,node.Notes);
        var kind = edit.Kind ?? node.Kind;
        Require(Enum.IsDefined(kind) && (kind == NodeKind.InterfaceTable || node.Interfaces.Count == 0 && !node.PlainTable && node.Columns is null),
            "不支持该节点类型，或表格仍有接口。");
        var x = Number(edit.X ?? node.X,-999999,999999);
        var y = Number(edit.Y ?? node.Y,-999999,999999);
        var w = Number(edit.Width ?? node.Width,92,1000);
        var h = Number(edit.Height ?? node.Height,60,800);
        node.Title = title; node.Detail = detail; node.Notes = notes; node.Kind = kind;
        node.X = x; node.Y = y; node.Width = w; node.Height = h;
    }

    private static string Value(string? value,int limit,string otherwise)
    {
        var result = value ?? otherwise;
        Require(result.Length <= limit,"文字超过允许长度。");
        return result;
    }
    private static double Number(double value,double min,double max)
    {
        Require(double.IsFinite(value) && value >= min && value <= max,"坐标或尺寸超出范围。");
        return value;
    }
    private static void Require(bool condition,string error)
    {
        if (!condition) throw new ArgumentException(error);
    }
}

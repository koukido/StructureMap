using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StructureMap.Core;

public static class DocumentFile
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static string Encode(DiagramDocument doc) => JsonSerializer.Serialize(doc, Options);
    public static DiagramDocument Decode(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException(L10n.T("项目文件超过 16 MiB。"));
        using var parsed = JsonDocument.Parse(json);
        if (parsed.RootElement.ValueKind != JsonValueKind.Object ||
            !parsed.RootElement.TryGetProperty("schemaVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1)
            throw new InvalidDataException(L10n.T("不是受支持的项目格式。"));
        var doc = parsed.RootElement.Deserialize<DiagramDocument>(Options) ?? throw new InvalidDataException(L10n.T("没有项目内容。"));
        Validate(doc);
        return doc;
    }

    public static DiagramDocument Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException(L10n.T("项目文件超过 16 MiB。"));
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return Decode(reader.ReadToEnd());
    }

    public static void Write(string path, DiagramDocument doc)
    {
        Validate(doc);
        var json = Encode(doc);
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException(L10n.T("项目文件超过 16 MiB。"));
        var full = Path.GetFullPath(path);
        var tmp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public static void Validate(DiagramDocument doc)
    {
        if (doc.SchemaVersion != 1 || !Valid(doc.Title, 120) || doc.Pages is null || doc.Pages.Count is < 1 or > 128)
            throw new InvalidDataException(L10n.T("项目标题、版本或图页数量有误。"));
        var pages = new HashSet<Guid>();
        var owners = new Dictionary<Guid,Guid>();
        foreach (var p in doc.Pages)
        {
            if (p is null || p.Id == Guid.Empty || !pages.Add(p.Id) || !Enum.IsDefined(p.Kind) ||
                !Valid(p.Title, 120) || !Valid(p.Notes, 8000) || p.Nodes is null || p.Edges is null ||
                p.Nodes.Count > 5000 || p.Edges.Count > 12000)
                throw new InvalidDataException(L10n.T("图页信息或图元数量有误。"));
            var nodes = new HashSet<Guid>();
            var markup = new HashSet<Guid>();
            var ports = new Dictionary<Guid,HashSet<(Guid,Side)>>();
            foreach (var n in p.Nodes)
            {
                if (n is null || n.Id == Guid.Empty || !nodes.Add(n.Id) || !Enum.IsDefined(n.Kind) ||
                    !Valid(n.Title, 120) || !Valid(n.Detail, 240) || !Valid(n.Notes, 8000) ||
                    !At(n.X) || !At(n.Y) || !Size(n.Width, 92) || !Size(n.Height, 60))
                    throw new InvalidDataException(L10n.T("节点数据有误。"));
                if (n.MarkupColor is <0 or >3 || n.Kind.IsMarkup() && n.ChildPageId.HasValue)
                    throw new InvalidDataException(L10n.T("节点数据有误。"));
                if (n.Kind.IsMarkup()) markup.Add(n.Id);
                if (n.ChildPageId is Guid child && (child == Guid.Empty || !owners.TryAdd(child,p.Id)))
                    throw new InvalidDataException(L10n.T("子图 ID 无效或被多个节点引用。"));
                if (n.Interfaces is null || n.Interfaces.Count > PortLayout.MaxRows || (n.Interfaces.Count > 0 && n.Kind != NodeKind.InterfaceTable))
                    throw new InvalidDataException(L10n.T("接口列表不合法。"));
                if ((n.Columns is not null || n.PlainTable) && n.Kind!=NodeKind.InterfaceTable ||
                    n.Columns is { Count:>PortLayout.MaxColumns } || n.Columns is { Count:>0 } && !n.PlainTable)
                    throw new InvalidDataException(L10n.T("接口列表不合法。"));
                if (n.Interfaces.Count > 0 || n.Columns is { Count:>0 })
                {
                    var ids = new HashSet<Guid>();
                    foreach (var row in n.Interfaces.Concat(n.Columns ?? []))
                        if (row is null || row.Id == Guid.Empty || !Valid(row.Name,100) || !Enum.IsDefined(row.Direction) ||
                            !ids.Add(row.Id) || row.Cells is { } cells &&
                            (cells.Count>PortLayout.MaxColumns-1 || cells.Any(cell=>!Valid(cell,100))))
                            throw new InvalidDataException(L10n.T("接口数据不合法。"));
                    ports.Add(n.Id,PortLayout.Rows(n,n.Bounds).Select(port=>(port.RowId!.Value,port.Side)).ToHashSet());
                }
            }
            var edges = new HashSet<Guid>();
            foreach (var e in p.Edges)
            {
                if (e is null || e.Id == Guid.Empty || !edges.Add(e.Id) || e.From == e.To || !nodes.Contains(e.From) ||
                    !nodes.Contains(e.To) || markup.Contains(e.From) || markup.Contains(e.To) || !Enum.IsDefined(e.Direction) || !Enum.IsDefined(e.Route) ||
                    !Enum.IsDefined(e.FromSide) || !Enum.IsDefined(e.ToSide) ||
                    e.ColorSlot is < 0 or > 7 ||
                    e.FromOffset is not (>= 0 and <= 1) || e.ToOffset is not (>= 0 and <= 1) ||
                    !Valid(e.Label, 120) || !Valid(e.Medium, 120) || !Valid(e.Notes, 8000) ||
                    !ValidPort(e.From,e.FromRowId,e.FromSide) || !ValidPort(e.To,e.ToRowId,e.ToSide))
                    throw new InvalidDataException(L10n.T("连接数据有误：关系必须指向同一图页中的两个节点。"));
            }
            bool ValidPort(Guid node,Guid? row,Side side) => row is null ||
                (ports.TryGetValue(node,out var rows) && rows.Contains((row.Value,side)));
        }
        foreach (var child in owners.Keys)
        {
            if (!pages.Contains(child)) throw new InvalidDataException(L10n.T("节点引用了不存在的子图。"));
            var path = new HashSet<Guid> { child };
            var page = child;
            while (owners.TryGetValue(page,out var parent))
            {
                if (!path.Add(parent)) throw new InvalidDataException(L10n.T("子图不能循环引用。"));
                page = parent;
            }
        }
    }

    private static bool Valid(string? text, int max) => text is not null && text.Length <= max;
    private static bool At(double x) => double.IsFinite(x) && Math.Abs(x) <= 1_000_000;
    private static bool Size(double d, double min) => double.IsFinite(d) && d >= min && d <= 2000;
}

public sealed class EditSession
{
    private readonly List<string> _past = [];
    private readonly List<string> _future = [];
    private string _current;
    private string _saved;
    public DiagramDocument Document { get; private set; }
    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public bool Dirty => _current != _saved;

    public EditSession(DiagramDocument document)
    {
        Document = document;
        _current = _saved = DocumentFile.Encode(document);
    }

    public bool Commit()
    {
        var next = DocumentFile.Encode(Document);
        if (_current == next) return false;
        _past.Add(_current);
        if (_past.Count > 60) _past.RemoveAt(0);
        _future.Clear();
        _current = next;
        return true;
    }
    public void MarkSaved() { Commit(); _saved = _current; }
    public bool Undo() => Restore(_past, _future);
    public bool Redo() => Restore(_future, _past);

    private bool Restore(List<string> source, List<string> destination)
    {
        if (source.Count == 0) return false;
        destination.Add(_current);
        _current = source[^1];
        source.RemoveAt(source.Count - 1);
        Document = DocumentFile.Decode(_current);
        return true;
    }
}

namespace StructureMap.Core;

public static class Sample
{
    public static DiagramDocument Create()
    {
        var doc = new DiagramDocument { Title = "资源加载与渲染" };
        var logic = Page("逻辑构成", PageKind.Logical, "从资源请求到绘制提交。");
        var disk = Node(logic, "源文件", "SMFX / OBJ / FBX", NodeKind.Resource, 20, 46);
        var reader = Node(logic, "格式读取器", "识别格式 · 解码网格", NodeKind.Process, 310, 46);
        var mesh = Node(logic, "网格资源库", "网格句柄 · 引用计数", NodeKind.Storage, 600, 46);
        var tools = Node(logic, "场景编辑器", "资源选择 · 对象创建", NodeKind.Process, 20, 266);
        var objects = Node(logic, "场景对象", "坐标 · 网格 · 材质", NodeKind.Process, 310, 266);
        var renderer = Node(logic, "渲染提交", "队列 · 着色器 · 绘制", NodeKind.Device, 600, 266);

        Edge(logic, disk, reader, "文件字节");
        Edge(logic, reader, mesh, "网格数据");
        Edge(logic, tools, objects, "编辑状态", Direction.Both);
        Edge(logic, objects, renderer, "提交对象");
        Edge(logic, mesh, renderer, "查询缓冲");
        Edge(logic, disk, tools, "同工程", Direction.None, true);

        var physical = Page("物理构成", PageKind.Physical, "同一项目在磁盘、CPU 内存与 GPU 显存上的位置。");
        var ssd = Node(physical, "本地磁盘", "模型、贴图和材质文件", NodeKind.Storage, 20, 56);
        var cpu = Node(physical, "CPU 内存", "解析后的顶点和索引", NodeKind.Device, 310, 56);
        var gpu = Node(physical, "GPU 显存", "顶点缓冲、索引缓冲", NodeKind.Device, 600, 56);
        var display = Node(physical, "屏幕", "呈现结果", NodeKind.Device, 600, 286);
        Edge(physical, ssd, cpu, "读取");
        Edge(physical, cpu, gpu, "上传");
        Edge(physical, gpu, display, "呈现");

        var notes = Page("方案笔记", PageKind.MindMap, "工作拆解示例。");
        var plan = Node(notes, "前期设计", "先定义对象和关系", NodeKind.Note, 310, 40);
        var io = Node(notes, "资源管理", "导入、转换、缓存", NodeKind.Resource, 20, 248);
        var runtime = Node(notes, "运行时", "生命周期、接口", NodeKind.Process, 310, 248);
        var qa = Node(notes, "验证", "样本、异常、性能", NodeKind.Note, 600, 248);
        Edge(notes, plan, io, "", Direction.None);
        Edge(notes, plan, runtime, "", Direction.None);
        Edge(notes, plan, qa, "", Direction.None);
        doc.Pages.AddRange([logic, physical, notes]);
        return doc;
    }

    private static DiagramPage Page(string title, PageKind kind, string notes) => new() { Title = title, Kind = kind, Notes = notes };
    private static DiagramNode Node(DiagramPage page, string title, string detail, NodeKind kind, double x, double y)
    {
        var n = new DiagramNode { Title = title, Detail = detail, Kind = kind, X = x, Y = y };
        page.Nodes.Add(n);
        return n;
    }
    private static void Edge(DiagramPage page, DiagramNode from, DiagramNode to, string label, Direction direction = Direction.Forward, bool dashed = false)
    {
        var e = page.Connect(from.Id, to.Id);
        e.Label = label; e.Direction = direction; e.Dashed = dashed;
    }
}

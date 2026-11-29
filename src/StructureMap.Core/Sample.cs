namespace StructureMap.Core;

public static class Sample
{
    public static DiagramDocument Create()
    {
        var doc = new DiagramDocument { Title = L10n.T("资源加载与渲染") };
        var logic = Page(L10n.T("逻辑构成"), PageKind.Logical, L10n.T("从资源请求到绘制提交。"));
        var disk = Node(logic, L10n.T("源文件"), "SMFX / OBJ / FBX", NodeKind.Resource, 20, 46);
        var reader = Node(logic, L10n.T("格式读取器"), L10n.T("识别格式 · 解码网格"), NodeKind.Process, 310, 46);
        var mesh = Node(logic, L10n.T("网格资源库"), L10n.T("网格句柄 · 引用计数"), NodeKind.Storage, 600, 46);
        var tools = Node(logic, L10n.T("场景编辑器"), L10n.T("资源选择 · 对象创建"), NodeKind.Process, 20, 266);
        var objects = Node(logic, L10n.T("场景对象"), L10n.T("坐标 · 网格 · 材质"), NodeKind.Process, 310, 266);
        var renderer = Node(logic, L10n.T("渲染提交"), L10n.T("队列 · 着色器 · 绘制"), NodeKind.Device, 600, 266);

        Edge(logic, disk, reader, L10n.T("文件字节"));
        Edge(logic, reader, mesh, L10n.T("网格数据"));
        Edge(logic, tools, objects, L10n.T("编辑状态"), Direction.Both);
        Edge(logic, objects, renderer, L10n.T("提交对象"));
        Edge(logic, mesh, renderer, L10n.T("查询缓冲"));
        Edge(logic, disk, tools, L10n.T("同工程"), Direction.None, true);

        var physical = Page(L10n.T("物理构成"), PageKind.Physical, L10n.T("同一项目在磁盘、CPU 内存与 GPU 显存上的位置。"));
        var ssd = Node(physical, L10n.T("本地磁盘"), L10n.T("模型、贴图和材质文件"), NodeKind.Storage, 20, 56);
        var cpu = Node(physical, L10n.T("CPU 内存"), L10n.T("解析后的顶点和索引"), NodeKind.Device, 310, 56);
        var gpu = Node(physical, L10n.T("GPU 显存"), L10n.T("顶点缓冲、索引缓冲"), NodeKind.Device, 600, 56);
        var display = Node(physical, L10n.T("屏幕"), L10n.T("呈现结果"), NodeKind.Device, 600, 286);
        Edge(physical, ssd, cpu, L10n.T("读取"));
        Edge(physical, cpu, gpu, L10n.T("上传"));
        Edge(physical, gpu, display, L10n.T("呈现"));

        var notes = Page(L10n.T("方案笔记"), PageKind.MindMap, L10n.T("工作拆解示例。"));
        var plan = Node(notes, L10n.T("前期设计"), L10n.T("先定义对象和关系"), NodeKind.Note, 310, 40);
        var io = Node(notes, L10n.T("资源管理"), L10n.T("导入、转换、缓存"), NodeKind.Resource, 20, 248);
        var runtime = Node(notes, L10n.T("运行时"), L10n.T("生命周期、接口"), NodeKind.Process, 310, 248);
        var qa = Node(notes, L10n.T("验证"), L10n.T("样本、异常、性能"), NodeKind.Note, 600, 248);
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

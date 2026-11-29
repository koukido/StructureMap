using System.Text.Json;
using StructureMap.Core;

namespace StructureMap;

internal sealed record PipelineStage(string Title,string Detail,string Notes,NodeKind Kind = NodeKind.Process,
    PipelineSheet? Child = null);
internal sealed record PipelineSheet(string Title,string Notes,PipelineStage[] Nodes);

internal static class BlenderDemo
{
    internal static readonly string[] Engines = ["Cycles","EEVEE"];
    internal sealed record Step(int Side,LiveEdit Edit,Box? PageLayout = null);
    internal sealed record Plan(IReadOnlyList<Step> Steps,IReadOnlyList<IReadOnlyDictionary<Guid,Box>> Layouts);
    internal static DiagramDocument Blank(string engine)
    {
        var sheet = engine == "Cycles" ? BlenderPipelines.Cycles : BlenderPipelines.Eevee;
        return new() { Title = UiStrings.F("Blender · {0} 技术管线", engine), Pages = [new() { Title = sheet.Title, Notes = sheet.Notes }] };
    }

    internal static Plan Build(IReadOnlyList<Guid> pages)
    {
        var steps = new List<Step>();
        var layouts = new Dictionary<Guid,Box>[] { new(),new() };
        var nested = new List<(int Side,Guid Page,Guid Node,PipelineSheet Child)>();
        PipelineSheet[] roots = [BlenderPipelines.Cycles,BlenderPipelines.Eevee];
        // First complete the two overviews in parallel; then open the detail sheets.
        var rootsEdits = roots.Select((sheet,side)=>AddPage(side,pages[side],sheet,nested)).ToArray();
        for (int i=0;i<rootsEdits.Max(e=>e.Count);i++)
            for (int side=0;side<rootsEdits.Length;side++)
                if (i < rootsEdits[side].Count) steps.Add(rootsEdits[side][i]);
        foreach (var entry in nested) Expand(entry);
        return new(steps,layouts);

        List<Step> AddPage(int side,Guid page,PipelineSheet sheet,List<(int,Guid,Guid,PipelineSheet)> children)
        {
            var edits = new List<Step>();
            var ids = sheet.Nodes.Select(_=>Guid.NewGuid()).ToArray();
            var rows = sheet.Nodes.Select(n=>Ports(side,n.Title)
                .Select(p=>(Id:Guid.NewGuid(),p.Name,p.Direction)).ToArray()).ToArray();
            var heights = rows.Select(r=>r.Length==0 ? 76 : PortLayout.Header+r.Length*PortLayout.RowHeight+8).ToArray();
            var layout = new Box(0,0,524,heights.Sum()+34*(ids.Length-1));
            layouts[side].Add(page,layout);
            var y = 0d;
            var forkExample = side==0 && sheet.Title == "Cycles｜一次像素样本如何产生";
            var sharedEdge = Guid.NewGuid();
            var fork = Guid.NewGuid();
            var forkY = heights[0]+34+heights[1]+34-17;
            for (int i=0;i<ids.Length;i++)
            {
                var n = sheet.Nodes[i];
                edits.Add(new(side,new("addNode",PageId:page,Id:ids[i],Title:n.Title,Detail:n.Detail,Notes:n.Notes,
                    Kind:rows[i].Length==0 ? n.Kind : NodeKind.InterfaceTable,
                    X:i == 3 && page == pages[side] ? 26 : 0,Y:y,Width:498,Height:76),layout));
                foreach (var r in rows[i])
                    edits.Add(new(side,new("addPort",PageId:page,Id:ids[i],Title:r.Name,RowId:r.Id,PortDirection:r.Direction),layout));
                if (i == 3 && page == pages[side])
                    edits.Add(new(side,new("moveNode",PageId:page,Id:ids[i],X:0,Y:y),layout));
                if (forkExample && i==3)
                {
                    // A real split: the intersection data feeds both direct-light sampling
                    // and continuation rays; contributions can then use a common input.
                    edits.Add(new(side,new("insertJunction",PageId:page,Id:sharedEdge,JunctionId:fork,ContinuationId:Guid.NewGuid(),
                        X:249,Y:forkY),layout));
                    edits.Add(new(side,new("connect",PageId:page,Id:Guid.NewGuid(),From:fork,To:ids[i]),layout));
                }
                else if (i > 0)
                {
                    var outputs = rows[i-1].Where(r=>r.Direction == InterfaceDirection.Output).ToArray();
                    var inputs = rows[i].Where(r=>r.Direction == InterfaceDirection.Input).ToArray();
                    var links = Math.Max(1,Math.Min(outputs.Length,inputs.Length));
                    for (int port=0;port<links;port++)
                        edits.Add(new(side,new("connect",PageId:page,Id:forkExample && i==2 ? sharedEdge : Guid.NewGuid(),From:ids[i-1],To:ids[i],
                            FromRowId:port<outputs.Length ? outputs[port].Id : null,
                            ToRowId:port<inputs.Length ? inputs[port].Id : null),layout));
                    if (forkExample && i==4)
                        edits.Add(new(side,new("connect",PageId:page,Id:Guid.NewGuid(),From:ids[2],To:ids[4],
                            ToRowId:inputs[0].Id),layout));
                }
                if (n.Child is { } child) children.Add((side,page,ids[i],child));
                y += heights[i]+34;
            }
            return edits;
        }
        void Expand((int Side,Guid Page,Guid Node,PipelineSheet Child) link)
        {
            var page = Guid.NewGuid();
            steps.Add(new(link.Side,new("addChild",PageId:link.Page,Id:link.Node,Title:link.Child.Title,
                Notes:link.Child.Notes,ChildPageId:page),layouts[link.Side][link.Page]));
            var children = new List<(int,Guid,Guid,PipelineSheet)>();
            steps.AddRange(AddPage(link.Side,page,link.Child,children));
            foreach (var child in children) Expand(child);
        }
    }

    private static (string Name,InterfaceDirection Direction)[] Ports(int side,string title)
    {
        const InterfaceDirection I=InterfaceDirection.Input, O=InterfaceDirection.Output;
        return (side,title) switch
        {
            (0,"准备场景与加速结构") => [("求值后的场景",I),("BVH 与场景几何",O),("材质与光源采样数据",O)],
            (0,"积分器追踪光路") => [("BVH 与场景几何",I),("材质与光源采样数据",I),("加权像素样本",O)],
            (0,"合计本条路径贡献") => [("光照贡献（直接采样及后续路径）",I),("加权像素样本",O)],
            (1,"不透明可见性与材质") => [("待绘制几何与材质",I),("闭包与法线（G-buffer）",O),("相机空间深度",O)],
            (1,"解算直接光与间接光") => [("闭包与法线（G-buffer）",I),("相机空间深度",I),("已照明的场景颜色",O)],
            _ => []
        };
    }

    internal static async Task Run(int pid,bool queued=false)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var token = deadline.Token;
        async Task<JsonElement> Send(LiveEdit request)
        {
            for (var retry = 0;;retry++)
            {
                var answer = await LivePipe.Send(pid,request,token);
                if (answer.Ok) return (JsonElement)answer.Result!;
                if (retry >= 60 || answer.Error?.StartsWith("用户正在",StringComparison.Ordinal) != true)
                    throw new InvalidOperationException(answer.Error ?? UiStrings.T("本机协作连接失败。"));
                await Task.Delay(700,token);
            }
        }
        var windows = await Send(new("list"));
        var targets = Engines.Select(engine =>
        {
            var matching = windows.EnumerateArray().SingleOrDefault(w =>
                w.GetProperty("title").GetString() == Blank(engine).Title &&
                w.GetProperty("pages")[0].GetProperty("nodes").GetInt32() == 0);
            if (matching.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException(UiStrings.T("请打开新的两张空白演示图；现有图页未被覆盖。"));
            return (Document:matching.GetProperty("documentId").GetGuid(),Page:matching.GetProperty("pageId").GetGuid(),
                Revision:matching.GetProperty("revision").GetInt64());
        }).ToArray();
        var plan = Build(targets.Select(t=>t.Page).ToArray());
        foreach (var step in plan.Steps)
        {
            var t = targets[step.Side];
            var edit = step.Edit with { DocumentId=t.Document,Revision=t.Revision };
            if (queued)
            {
                await Send(new("enqueue",Id:Guid.NewGuid(),Change:edit));
                targets[step.Side] = (t.Document,t.Page,t.Revision+1);
            }
            else
            {
                var result = await Send(edit);
                targets[step.Side] = (t.Document,t.Page,result.GetProperty("revision").GetInt64());
                if (result.TryGetProperty("presented",out var shown) && shown.ValueKind == JsonValueKind.False)
                    throw new InvalidOperationException(UiStrings.T("上一笔尚未完整显示，已停住；不会跳到最后。"));
            }
        }
    }
}

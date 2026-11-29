using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using StructureMap.Core;

namespace StructureMap;

public sealed partial class GraphCanvas
{
    private bool _contextMenuOpen;
    private Tool? _returnTool;
    internal event Action? EditPropertiesRequested;
    internal event Action? DeleteRequested;
    internal event Action<Pt>? PasteRequested;
    internal event Action? AddPageRequested;
    internal event Action<DiagramNode>? AddInterfaceRequested;
    internal event Action<DiagramNode>? CreateChildRequested;
    internal event Action? FitRequested;

    internal void OpenCanvasMenu(Pt screen,bool dismissDraft = false)
    {
        if (_contextMenuOpen || BuildCanvasMenu(screen) is not { } menu) return;
        var source = _linkFrom;
        _contextMenuOpen = true;
        menu.Closed += (_,_) =>
        {
            _contextMenuOpen = false;
            if (dismissDraft && source.HasValue)
                Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(() =>
                {
                    if (!_contextMenuOpen && _linkFrom == source && _gesture == Gesture.Idle) CancelDraft();
                }));
        };
        menu.IsOpen = true;
    }

    // Both WPF and the Direct2D child window call this exact menu builder.
    internal ContextMenu? BuildCanvasMenu(Pt screen)
    {
        if (Page is not { } page || IsNavigating || _gesture != Gesture.Idle) return null;
        var world = ToWorld(screen);
        var hit = FindPort(world,true);
        var node = hit.Node ?? FindNode(world);
        var menu = new ContextMenu { Placement=PlacementMode.MousePoint,PlacementTarget=this };

        void Add(string header,Action action,bool enabled=true)
        {
            var item = new MenuItem { Header=header,IsEnabled=enabled };
            item.Click += (_,_) => { if (ReferenceEquals(Page,page)) action(); };
            menu.Items.Add(item);
        }
        void Separate() => menu.Items.Add(new Separator());

        if (node is not null)
        {
            if (!Nodes.Contains(node.Id)) SelectNodes([node.Id]);
            if (_linkFrom is Guid pending && pending != node.Id)
                Add(UiStrings.T("接到这里"),()=>Link(node,hit.Port),page.Edges.Count<12000);
            Add(hit.Port.RowId.HasValue ? UiStrings.T("从这个接口连线") : UiStrings.T("从这里连线"),()=>StartDraft(node,hit.Port,screen),page.Edges.Count<12000);
            if (node.Kind == NodeKind.InterfaceTable)
                Add(UiStrings.T("添加接口行"),()=> { SelectNodes([node.Id]); AddInterfaceRequested?.Invoke(node); },node.Interfaces.Count<PortLayout.MaxRows);
            if (node.ChildPageId.HasValue)
                Add(UiStrings.T("进入子图"),()=>EnterChild?.Invoke(node));
            else if (node.Kind != NodeKind.Junction)
                Add(UiStrings.T("创建子图"),()=>CreateChildRequested?.Invoke(node));
            Separate();
            Add(UiStrings.T("编辑属性"),()=> { SelectNodes([node.Id]); EditPropertiesRequested?.Invoke(); });
            Add(UiStrings.T("重命名"),()=> { SelectNodes([node.Id]); EditName?.Invoke(); });
            Add(Nodes.Count>1 ? UiStrings.F("删除选中的 {0} 个节点", Nodes.Count) : UiStrings.T("删除节点"),()=>DeleteRequested?.Invoke());
            return menu;
        }

        if (_linkFrom is null && FindEdge(world) is { } edge)
        {
            SelectEdge(edge.Id);
            Add(UiStrings.T("在线上插入分流点"),() =>
            {
                var route=GraphPainter.Routes(page).FirstOrDefault(r=>r.Edge.Id==edge.Id);
                if (route.Edge is not null) InsertOnEdge(route,world);
            },page.Nodes.Count<5000 && page.Edges.Count<12000);
            Add(UiStrings.T("编辑连线"),()=>EditPropertiesRequested?.Invoke());
            Add(UiStrings.T("删除连线"),()=>DeleteRequested?.Invoke());
            return menu;
        }

        var connect = _linkFrom.HasValue;
        if (connect) menu.Items.Add(new MenuItem { Header=UiStrings.T("在此创建并接线"),IsEnabled=false,FontWeight=FontWeights.SemiBold });
        NodeKind[] choices = [NodeKind.Process,NodeKind.InterfaceTable,NodeKind.Resource,NodeKind.Storage,
            NodeKind.Device,NodeKind.Note,NodeKind.Junction];
        foreach (var kind in choices)
        {
            var title = kind==NodeKind.Process ? UiStrings.T("节点") : kind==NodeKind.Note ? UiStrings.T("备注") : GraphPainter.KindName(kind);
            Add(UiStrings.F(connect ? "接入{0}" : "新建{0}",title),() =>
            {
                if (connect) AddAndConnect(world,kind);
                else AddAt(world,kind);
            },page.Nodes.Count<5000 && (!connect || page.Edges.Count<12000));
        }
        Separate();
        if (connect) Add(UiStrings.T("取消连线"),CancelDraft);
        else
        {
            Add(UiStrings.T("在此粘贴"),()=>PasteRequested?.Invoke(world));
            Add(UiStrings.T("新建图页"),()=>AddPageRequested?.Invoke());
            Add(UiStrings.T("适合画布"),()=>FitRequested?.Invoke());
        }
        return menu;
    }

    private void StartDraft(DiagramNode source,Port port,Pt screen)
    {
        if (Page is null || !Page.Nodes.Contains(source)) return;
        var previous = Mode==Tool.Connect ? _returnTool : Tool.Select;
        Mode = Tool.Connect;
        _returnTool = previous;
        _mouse = screen;
        _linkFrom = source.Id;
        _linkPort = port;
        SelectNodes([source.Id]);
    }

    private void AddAndConnect(Pt world,NodeKind kind)
    {
        if (Page is not { } page || !_linkFrom.HasValue || page.Nodes.Count>=5000 || page.Edges.Count>=12000) return;
        var node = MakeNode(world,kind);
        var side = _linkPort.RowId.HasValue && _linkPort.Side==Side.Left ? Side.Right : Side.Left;
        var port = node.Kind==NodeKind.InterfaceTable ? PortLayout.Rows(node,node.Bounds).First(p=>p.Side==side) : new Port(Side.Auto);
        page.Nodes.Add(node);
        if (Link(node,port)) return; // Commit once, so undo removes both node and wire.
        page.Nodes.Remove(node);
        Redraw();
    }

    private void CancelDraft()
    {
        _linkFrom = null;
        if (_returnTool is Tool previous) { _returnTool=null; Mode=previous; }
        Redraw();
    }
}

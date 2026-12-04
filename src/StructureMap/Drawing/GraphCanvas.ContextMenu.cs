using System.Windows;
using System.Windows.Automation;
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
    internal event Action? EditMarkupRequested;
    internal event Action? DeleteRequested;
    internal event Action<Guid>? DisconnectRequested;
    internal event Action<Pt>? PasteRequested;
    internal event Action? AddPageRequested;
    internal event Action<DiagramNode,InterfaceDirection>? AddInterfaceRequested;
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
        var menu = new ContextMenu { Placement=PlacementMode.MousePoint,PlacementTarget=this,FontFamily=UiLanguage.Font };
        if (!SystemParameters.HighContrast && Application.Current is { } app)
        {
            menu.Style=(Style)app.FindResource("CanvasContextMenu");
            menu.Resources.Add(typeof(MenuItem),app.FindResource("CanvasMenuAction"));
            menu.Resources.Add(typeof(Separator),app.FindResource("CanvasMenuSeparator"));
        }

        void Add(string header,Action action,bool enabled=true,ItemCollection? list=null,string? hint=null)
        {
            var item = new MenuItem { Header=header,IsEnabled=enabled,ToolTip=hint };
            if (hint is not null) AutomationProperties.SetHelpText(item,hint);
            item.Click += (_,_) => { if (ReferenceEquals(Page,page)) action(); };
            (list??menu.Items).Add(item);
        }
        void Separate() => menu.Items.Add(new Separator());
        ItemCollection Group(string title)
        {
            var group=new MenuItem { Header=UiStrings.T(title) };
            menu.Items.Add(group);
            return group.Items;
        }

        if (node is not null)
        {
            if (!Nodes.Contains(node.Id)) SelectNodes([node.Id]);
            if (node.Kind.IsMarkup())
            {
                Add(UiStrings.T("编辑属性"),()=>{ SelectNodes([node.Id]); EditMarkupRequested?.Invoke(); });
                Add(UiStrings.T("删除所选标记"),()=>DeleteRequested?.Invoke());
                return menu;
            }
            if (_linkFrom is Guid pending && pending != node.Id)
                Add(UiStrings.T("接到这里"),()=>Link(node,hit.Port),page.Edges.Count<12000);
            if (hit.Port.RowId.HasValue || node.Kind != NodeKind.InterfaceTable)
                Add(hit.Port.RowId.HasValue ? UiStrings.T("从这个接口连线") : UiStrings.T("连接到另一个节点"),()=>StartDraft(node,hit.Port,screen),page.Edges.Count<12000);
            if (node.Kind == NodeKind.InterfaceTable)
            {
                var row=hit.Port.RowId is Guid id ? node.Interfaces.FirstOrDefault(x=>x.Id==id) : InterfaceRowAt(node,world);
                var col=node.Columns is { Count:>0 } cols ? cols[ColumnAt(node,world)] : null;
                if (row is not null)
                {
                    Add(UiStrings.T(node.PlainTable?"编辑单元格":"编辑接口名称"),()=>BeginInlineEdit(node,InlineField.PortName,row,ColumnAt(node,world)));
                    ConfigurePort("本行端口",row,false);
                }
                if (col is not null) ConfigurePort("本列端口",col,true);
                if (node.PlainTable)
                {
                    var layout=Group("表格结构");
                    Add(UiStrings.T("末尾添加一行"),()=>Append(false),node.Interfaces.Count<PortLayout.MaxRows,list:layout);
                    Add(UiStrings.T("右侧添加一列"),()=>Append(true),(node.Columns?.Count??0)<PortLayout.MaxColumns,list:layout);
                }
                else
                {
                    var add=Group("添加一行");
                    foreach (var (title,direction) in PortChoices(false))
                        Add(UiStrings.T(title),()=> { SelectNodes([node.Id]); AddInterfaceRequested?.Invoke(node,direction); },node.Interfaces.Count<PortLayout.MaxRows,list:add);
                }

                void ConfigurePort(string label,InterfaceRow track,bool vertical)
                {
                    var choices=Group(label);
                    foreach (var (title,direction) in PortChoices(vertical))
                    {
                        Add(UiStrings.T(title),()=> {
                            if (!(vertical?node.Columns!:node.Interfaces).Contains(track) || track.Direction==direction) return;
                            track.Direction=direction;
                            page.DetachRow(node.Id,track.Id,direction);
                            Commit();
                        },list:choices);
                        var option=(MenuItem)choices[choices.Count-1];
                        option.IsCheckable=true;
                        option.IsChecked=track.Direction==direction;
                    }
                }
                void Append(bool column)
                {
                    var tracks=column ? (node.Columns??=[]) : node.Interfaces;
                    if (tracks.Count >= (column ? PortLayout.MaxColumns : PortLayout.MaxRows)) return;
                    tracks.Add(new(){Name="",Direction=InterfaceDirection.None});
                    if (column) node.Width=Math.Min(2000,Math.Max(node.Width,tracks.Count*64));
                    SelectNodes([node.Id]);
                    Commit();
                }
            }
            else if (node.Kind!=NodeKind.Junction) Add(UiStrings.T("表格"),()=>ConvertToTable(node),list:Group("转换"));
            if (node.ChildPageId.HasValue)
                Add(UiStrings.T("进入子图"),()=>EnterChild?.Invoke(node));
            else if (node.Kind != NodeKind.Junction)
                Add(UiStrings.T("创建子图"),()=>CreateChildRequested?.Invoke(node));
            Separate();
            var align=new MenuItem { Header=UiStrings.T("对齐与分布") };
            AddAlignmentItems(align.Items);
            menu.Items.Add(align);
            Add(UiStrings.T("重命名"),()=>BeginInlineEdit(node,InlineField.Title));
            if (node.Kind != NodeKind.Junction) Add(UiStrings.T("编辑摘要"),()=>BeginInlineEdit(node,InlineField.Detail));
            Add(UiStrings.T("编辑属性"),()=> { SelectNodes([node.Id]); EditPropertiesRequested?.Invoke(); });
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
            Add(UiStrings.T("断开这条连线"),()=>DisconnectRequested?.Invoke(edge.Id));
            return menu;
        }

        var connect = _linkFrom.HasValue;
        if (connect) menu.Items.Add(new MenuItem { Header=UiStrings.T("在此创建并接线"),IsEnabled=false,FontWeight=FontWeights.SemiBold });
        AddKind(NodeKind.TextBox,menu.Items,"记录一个步骤或概念");
        AddKind(NodeKind.InterfaceTable,menu.Items,"列出模块的输入和输出");
        if (!connect) AddKind(NodeKind.Note,menu.Items,"在图上补充说明");
        var more=Group("更多节点类型");
        foreach (var kind in new[] { NodeKind.Process,NodeKind.Resource,NodeKind.Storage,NodeKind.Device,NodeKind.Junction }) AddKind(kind,more);
        if (connect) AddKind(NodeKind.Note,more);
        else
        {
            var markup=Group("画布标记");
            Add(UiStrings.T("＋ 分组框"),()=>Mode=Tool.Region,page.Nodes.Count<5000,markup);
            Add(UiStrings.T("＋ 批注"),()=>{ AddAt(world,NodeKind.Annotation); EditMarkupRequested?.Invoke(); },page.Nodes.Count<5000,markup);
        }
        Separate();
        if (connect) Add(UiStrings.T("取消连线"),CancelDraft);
        else
        {
            Add(UiStrings.T("在此粘贴"),()=>PasteRequested?.Invoke(world));
            var pageTools=Group("图页与视图");
            Add(UiStrings.T("新建图页"),()=>AddPageRequested?.Invoke(),list:pageTools);
            Add(UiStrings.T("适合画布"),()=>FitRequested?.Invoke(),list:pageTools);
        }
        return menu;

        void AddKind(NodeKind kind,ItemCollection list,string? hint=null)
        {
            var title = kind==NodeKind.Process ? UiStrings.T("节点") : kind==NodeKind.Note ? UiStrings.T("备注") : GraphPainter.KindName(kind);
            Add(UiStrings.F(connect ? "接入{0}" : "新建{0}",title),() =>
            {
                if (connect) AddAndConnect(world,kind);
                else AddAt(world,kind);
            },page.Nodes.Count<5000 && (!connect || page.Edges.Count<12000),list,hint is null ? null : UiStrings.T(hint));
        }
    }

    private static (string Label,InterfaceDirection Direction)[] PortChoices(bool vertical) =>
        [("无端口",InterfaceDirection.None),(vertical?"上端口":"左端口",InterfaceDirection.Input),
         (vertical?"下端口":"右端口",InterfaceDirection.Output),(vertical?"上下端口":"左右端口",InterfaceDirection.Both)];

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
        if (node.Kind==NodeKind.InterfaceTable)
            node.Interfaces[0].Direction=side==Side.Left ? InterfaceDirection.Input : InterfaceDirection.Output;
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

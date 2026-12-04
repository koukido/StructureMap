using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow
{
    private TextBox? _annotationEditor;
    private void RefreshInspector()
    {
        if (!_ready || CanvasView.Page is null) return;
        _nameEditor = null;
        _annotationEditor = null;
        Inspector.Children.Clear();

        if (CanvasView.EdgeId is Guid e && Current.Edges.FirstOrDefault(x => x.Id == e) is { } edge)
        {
            InspectorType.Text = UiStrings.T("关系");
            _nameEditor = TextField(UiStrings.T("关系名称"), edge.Label, 120, s => edge.Label = s);
            TextField(UiStrings.T("传递方式"), edge.Medium, 120, s => edge.Medium = s);
            ChoiceField(UiStrings.T("方向"), Enum.GetValues<Direction>(), DirectionName, edge.Direction, x => edge.Direction = x);
            string[] colors=[UiStrings.T("蓝"),UiStrings.T("青"),UiStrings.T("紫"),UiStrings.T("赭"),UiStrings.T("橄榄"),UiStrings.T("玫红"),UiStrings.T("靛"),UiStrings.T("深青")];
            ChoiceField(UiStrings.T("线条颜色"),Enumerable.Range(0,8).Select(i=>(int?)i).Prepend(null),
                x=>x is int i ? colors[i] : UiStrings.T("自动（按流向）"),edge.ColorSlot,x=>edge.ColorSlot=x);
            if (edge.FromSide == Side.Auto && edge.ToSide == Side.Auto)
                ChoiceField(UiStrings.T("走线"), Enum.GetValues<RouteKind>(), RouteName, edge.Route, x => edge.Route = x);
            else Inspector.Children.Add(new TextBlock { Text = UiStrings.T("走线  ·  直角折线"), Foreground = GraphPainter.Muted, Margin = new(0,10,0,0) });
            ChoiceField(UiStrings.T("起点"), Current.Nodes.Where(n => n.Id != edge.To && !n.Kind.IsMarkup()).Select(n => n.Id), NodeName, edge.From,
                x => { edge.From = x; edge.FromRowId = null; edge.FromSide = Side.Auto; }, rebuild:true);
            PortFields(edge,true);
            ChoiceField(UiStrings.T("终点"), Current.Nodes.Where(n => n.Id != edge.From && !n.Kind.IsMarkup()).Select(n => n.Id), NodeName, edge.To,
                x => { edge.To = x; edge.ToRowId = null; edge.ToSide = Side.Auto; }, rebuild:true);
            PortFields(edge,false);
            var dashed = new CheckBox { Content = UiStrings.T("虚线"), IsChecked = edge.Dashed, Margin = new(0,10,0,0) };
            dashed.Checked += (_,_) => { edge.Dashed = true; Changed(); };
            dashed.Unchecked += (_,_) => { edge.Dashed = false; Changed(); };
            Inspector.Children.Add(dashed);
            TextField(UiStrings.T("备注"), edge.Notes, 4000, s => edge.Notes = s, multiline:true);
            AddInspectorButton(UiStrings.T("交换起点和终点"), () => { edge.Reverse(); Changed(recreateInspector: true); });
            AddInspectorButton(UiStrings.T("删除关系"), DeleteSelection);
            return;
        }

        if (CanvasView.Nodes.Count > 1)
        {
            InspectorType.Text = UiStrings.T("多选");
            LabelField(UiStrings.F("已选 {0} 个节点", CanvasView.Nodes.Count));
            AddInspectorButton(UiStrings.T("删除所选节点"), DeleteSelection);
            return;
        }

        if (Current.Nodes.FirstOrDefault(n => CanvasView.Nodes.Contains(n.Id)) is { } node)
        {
            if (node.Kind.IsMarkup())
            {
                InspectorType.Text=GraphPainter.KindName(node.Kind);
                _nameEditor=TextField(UiStrings.T("标题"),node.Title,120,s=>node.Title=s);
                if (node.Kind==NodeKind.Annotation)
                    _annotationEditor=TextField(UiStrings.T("批注正文"),node.Notes,4000,s=>node.Notes=s,multiline:true);
                string[] choices=["红","蓝","青","紫"];
                ChoiceField(UiStrings.T("标记颜色"),Enumerable.Range(0,4),x=>UiStrings.T(choices[x]),node.MarkupColor,x=>node.MarkupColor=x);
                NumberField(UiStrings.T("宽度"),()=>node.Width,x=>node.Width=x,92,2000);
                NumberField(UiStrings.T("高度"),()=>node.Height,x=>node.Height=x,60,2000);
                AddInspectorButton(UiStrings.T("删除所选标记"),DeleteSelection);
                return;
            }
            InspectorType.Text = UiStrings.T("节点");
            _nameEditor = TextField(UiStrings.T("节点名称"), node.Title, 120, s => node.Title = s, fallback:GraphPainter.PlainNode(node)?null:UiStrings.T("未命名节点"));
            ChoiceField(UiStrings.T("类型"), node.Interfaces.Count > 0 || node.PlainTable ? [NodeKind.InterfaceTable] : Enum.GetValues<NodeKind>().Where(k=>!k.IsMarkup()),
                GraphPainter.KindName,node.Kind,x => node.Kind = x,rebuild:true);
            TextField(UiStrings.T("摘要"), node.Detail, 240, s => node.Detail = s);
            TextField(UiStrings.T("备注"), node.Notes, 4000, s => node.Notes = s, multiline:true);
            NumberField(UiStrings.T("宽度"), () => node.Width, x => node.Width = x, 92, 1000);
            NumberField(UiStrings.T("高度"), () => node.Height, x => node.Height = x, 60, 800);
            if (node.Kind == NodeKind.InterfaceTable) InterfaceFields(node);
            if (node.ChildPageId.HasValue)
                AddInspectorButton(UiStrings.T("进入子图"),async () => await EnterChildPage(node));
            else
                AddInspectorButton(UiStrings.T("创建子图"),() => CreateChildPage(node));
            AddInspectorButton(UiStrings.T("删除节点"), DeleteSelection);
            return;
        }

        var page = Current;
        InspectorType.Text = UiStrings.T("图页");
        TextField(UiStrings.T("项目名称"), _session.Document.Title, 120, s => _session.Document.Title = s, fallback:UiStrings.T("未命名项目"));
        _nameEditor = TextField(UiStrings.T("图页名称"), page.Title, 120, s => page.Title = s, fallback:UiStrings.T("未命名图页"));
        ChoiceField(UiStrings.T("图页分类"), Enum.GetValues<PageKind>(), GraphPainter.PageKindName, page.Kind, x => page.Kind = x);
        TextField(UiStrings.T("图页备注"), page.Notes, 4000, s => page.Notes = s, multiline:true);
    }

    private string NodeName(Guid id) => Current.Nodes.First(x => x.Id == id).Title;

    private void PortFields(DiagramEdge edge, bool start)
    {
        var name = start ? UiStrings.T("起点") : UiStrings.T("终点");
        var side = start ? edge.FromSide : edge.ToSide;
        var rowId = start ? edge.FromRowId : edge.ToRowId;
        if (rowId is Guid id)
        {
            var n = Current.Nodes.First(x=>x.Id == (start ? edge.From : edge.To));
            LabelField(UiStrings.F("{0}接口 · {1}", name, n.Interfaces.Concat(n.Columns??[]).FirstOrDefault(p=>p.Id==id)?.Name ?? ""));
            return;
        }
        var toggle = new CheckBox
        {
            Content = UiStrings.T("锁定") + name,
            ToolTip = UiStrings.T("锁定后，不会因节点交换位置而换边。"),
            IsChecked = side != Side.Auto,
            Margin = new(0,9,0,0)
        };
        Inspector.Children.Add(toggle);
        toggle.Checked += (_,_) =>
        {
            var n = Current.Nodes.First(n => n.Id == (start ? edge.From : edge.To));
            var other = Current.Nodes.First(n => n.Id == (start ? edge.To : edge.From));
            Set(new(Routing.Facing(n.Bounds,other.Bounds.Center)));
            Changed(recreateInspector:true);
        };
        toggle.Unchecked += (_,_) => { Set(new(Side.Auto)); Changed(recreateInspector:true); };
        if (side == Side.Auto) return;
        double Offset() => start ? edge.FromOffset : edge.ToOffset;
        ChoiceField(name+UiStrings.T("边"), Enum.GetValues<Side>().Where(s=>s!=Side.Auto), SideName,side, x => Set(new(x,Offset())));
        NumberField(name+UiStrings.T("边上位置 (%)"), () => Offset()*100,
            percent => Set(new(start ? edge.FromSide : edge.ToSide,percent/100)),0,100,
            UiStrings.T("水平边从左到右，垂直边从上到下。"));
        void Set(Port p)
        {
            if (start) { edge.FromSide=p.Side; edge.FromOffset=p.Offset; }
            else { edge.ToSide=p.Side; edge.ToOffset=p.Offset; }
        }
    }

    private void LabelField(string label) => Inspector.Children.Add(new TextBlock
    {
        Text = label, Foreground = GraphPainter.Muted, FontSize = 12,
        Margin = new(0,10,0,5), TextWrapping = TextWrapping.Wrap
    });

    private TextBox TextField(string label, string value, int maxLength, Action<string> set,
        bool multiline = false, string? fallback = null)
    {
        LabelField(label);
        var box = new TextBox { Text = value, MaxLength = maxLength, AcceptsReturn = multiline,
            MinHeight = multiline ? 70 : 29, MaxHeight = multiline ? 180 : double.PositiveInfinity,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden };
        AutomationProperties.SetName(box,label);
        Inspector.Children.Add(box);
        var previous = value;
        void Commit()
        {
            var next = box.Text.Trim();
            if (next.Length == 0 && fallback is not null) next = fallback;
            if (box.Text != next) box.Text = next;
            if (previous == next) return;
            previous = next;
            set(next);
            Changed();
        }
        box.LostKeyboardFocus += (_,_) => Commit();
        box.PreviewKeyDown += (_,args) =>
        {
            if (args.Key != Key.Enter || (multiline && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))) return;
            Commit();
            CanvasView.Focus();
            args.Handled = true;
        };
        return box;
    }

    private void NumberField(string label, Func<double> get, Action<double> set, double min, double max, string? tooltip = null)
    {
        string Display() => get().ToString("0.##", CultureInfo.CurrentCulture);
        var box = TextField(label,Display(),18,s =>
        {
            if (double.TryParse(s,NumberStyles.Float,CultureInfo.CurrentCulture,out var amount) && double.IsFinite(amount))
                set(Math.Clamp(amount,min,max));
        });
        box.ToolTip = tooltip;
        box.LostKeyboardFocus += (_,_) => box.Text = Display();
    }

    private void ChoiceField<T>(string label, IEnumerable<T> values, Func<T,string> name, T current, Action<T> set, bool rebuild = false)
    {
        LabelField(label);
        var box = new ComboBox { MinHeight = 29, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box,label);
        FillChoices(box,values,name,current);
        box.SelectionChanged += (_,_) =>
        {
            if (box.SelectedItem is Choice<T> choice)
            {
                set(choice.Value);
                Changed(recreateInspector:rebuild);
            }
        };
        Inspector.Children.Add(box);
    }

    private void AddInspectorButton(string text, Action action)
    {
        var b = new Button { Content = text, Margin = new(0,11,0,0), HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_,_) => action();
        Inspector.Children.Add(b);
    }
}

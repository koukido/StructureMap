using System.Windows;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow
{
    private DiagramNode? SelectedTable => CanvasView.Nodes.Count == 1
        ? Current.Nodes.FirstOrDefault(n=>n.Kind == NodeKind.InterfaceTable && CanvasView.Nodes.Contains(n.Id)) : null;

    private void SelectPlacement(NodeKind kind)
    {
        NodeKindPicker.SelectedItem = NodeKindPicker.Items.OfType<Choice<NodeKind>>().First(c=>c.Value == kind);
        SetTool(Tool.Place);
        RefreshStatus();
    }

    private void SimpleNodeClick(object sender,RoutedEventArgs e) => SelectPlacement(NodeKind.Process);
    private void InterfaceTableClick(object sender,RoutedEventArgs e) => SelectPlacement(NodeKind.InterfaceTable);
    private void EditVisibleClick(object sender,RoutedEventArgs e) => OpenInspector();
    private void SplitLineClick(object sender,RoutedEventArgs e) => CanvasView.InsertSelectedJunction();
    private void OpenInspector()
    {
        if (!_compact || _showCompactPanels) return;
        _showCompactPanels = true;
        ApplyCompactLayout();
    }

    private void AddPortClick(object sender,RoutedEventArgs e)
    {
        if (SelectedTable is { } table) AddPort(table,table.PlainTable?InterfaceDirection.None:InterfaceDirection.Input);
    }

    private void AddPort(DiagramNode table,InterfaceDirection direction=InterfaceDirection.Input)
    {
        if (table.Interfaces.Count >= PortLayout.MaxRows) return;
        var label=direction switch { InterfaceDirection.Output=>"输出 {0}",InterfaceDirection.Input=>"输入 {0}",_=>"接口 {0}" };
        var index=1;
        while (table.Interfaces.Any(row=>row.Name==UiStrings.F(label,index))) index++;
        table.Interfaces.Add(new() { Name = table.PlainTable?"":UiStrings.F(label,index), Direction = direction });
        Changed(recreateInspector:true);
    }

    private void InterfaceFields(DiagramNode table)
    {
        if(table.PlainTable)
        {
            AddInspectorButton(UiStrings.T("末尾添加一行"),()=>AddPort(table,InterfaceDirection.None));
            LabelField(UiStrings.T("右键单元格设置行列和端口"));
            return;
        }
        AddInspectorButton(UiStrings.T("＋ 新接口行"),()=>AddPort(table));
        foreach (var row in table.Interfaces)
        {
            TextField(UiStrings.T("接口名称"),row.Name,100,s=>row.Name=s,fallback:UiStrings.T("接口"));
            ChoiceField(UiStrings.T("接口方向"),Enum.GetValues<InterfaceDirection>(),GraphPainter.InterfaceLabel,row.Direction,dir =>
            {
                row.Direction = dir;
                Current.DetachRow(table.Id,row.Id,dir);
            });
            AddInspectorButton(UiStrings.F("删除接口 · {0}", row.Name),() =>
            {
                Current.DetachRow(table.Id,row.Id);
                table.Interfaces.Remove(row);
                Changed(recreateInspector:true);
            });
        }
    }

    private void EditQueueClick(object sender,RoutedEventArgs e)
    {
        if (Application.Current is App { Edits: { } queue })
            queue.SetPaused(!queue.IsPaused);
    }

    private void CancelQueueClick(object sender,RoutedEventArgs e)
    {
        if (Application.Current is App { Edits: { } queue }) queue.CancelFuture();
    }
}

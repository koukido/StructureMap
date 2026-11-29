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
        if (SelectedTable is { } table) AddPort(table);
    }

    private void AddPort(DiagramNode table)
    {
        if (table.Interfaces.Count >= PortLayout.MaxRows) return;
        table.Interfaces.Add(new() { Name = UiStrings.F("接口 {0}", table.Interfaces.Count+1), Direction = InterfaceDirection.Input });
        Changed(recreateInspector:true);
        OpenInspector();
    }

    private void InterfaceFields(DiagramNode table)
    {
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

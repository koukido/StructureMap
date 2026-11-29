using System.Windows;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow
{
    private void CreateChildPage(DiagramNode node)
    {
        try
        {
            _session.Document.AddChild(Current,node.Id,Guid.NewGuid(),node.Title);
            Changed(recreateInspector:true);
        }
        catch (ArgumentException e) { ShowError(e.Message); }
    }

    internal async Task EnterChildPage(DiagramNode node)
    {
        if (CanvasView.IsNavigating || node.ChildPageId is not Guid child || !Current.Nodes.Contains(node)) return;
        var source = Current.Id;
        var document = _liveDocument;
        CanvasView.CancelLiveMotion();
        await CanvasView.ZoomInto(node.Bounds,CancellationToken.None);
        if (IsLoaded && _liveDocument == document && Current.Id == source &&
            _session.Document.Pages.Any(p=>p.Id == child)) ShowPage(child,fit:true);
    }

    private void RefreshParentPage()
    {
        var parent = _session.Document.ParentOf(Current.Id);
        ParentPageButton.Visibility = parent.HasValue ? Visibility.Visible : Visibility.Collapsed;
        if (!parent.HasValue) { PageTitle.ToolTip = null; return; }
        var path = new List<string> { Current.Title };
        for (var p = parent; p.HasValue && path.Count < 128; p = _session.Document.ParentOf(p.Value.Page.Id))
            path.Add(p.Value.Page.Title);
        path.Reverse();
        PageTitle.ToolTip = string.Join(" › ",path);
        ParentPageButton.ToolTip = UiStrings.F("返回 {0}", parent.Value.Page.Title);
    }

    private void ParentPageClick(object sender,RoutedEventArgs e)
    {
        if (!CanvasView.IsNavigating && _session.Document.ParentOf(Current.Id) is { } parent)
            ShowPage(parent.Page.Id,fit:true);
    }
}

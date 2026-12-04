using StructureMap.Core;

namespace StructureMap;

public sealed partial class GraphCanvas
{
    private Box? _rectangle;
    private int _sizeCorner;
    internal Box? RectangleDraft => _gesture==Gesture.Rectangle ? _rectangle : null;
    internal bool ShowsResize(Guid nodeId) => Mode==Tool.Select && !_linkFrom.HasValue && Nodes.Count==1 && Nodes.Contains(nodeId);
    internal bool ShowsBodyPorts(Guid nodeId) => Mode==Tool.Connect && (_hover==nodeId || Nodes.Contains(nodeId));

    private void PreviewRectangle(Pt screen,bool bypassSnap)
    {
        Pt Point(Pt p)
        {
            p=ToWorld(p);
            return new(Math.Clamp(Snap&&!bypassSnap?RoundGrid(p.X):p.X,-1_000_000,1_000_000),
                Math.Clamp(Snap&&!bypassSnap?RoundGrid(p.Y):p.Y,-1_000_000,1_000_000));
        }
        var a=Point(_origin);
        var b=Point(screen);
        static double Dimension(double d,double min) => Math.CopySign(Math.Clamp(Math.Abs(d),min,2000),d);
        _rectangle=Box.Between(a,a+new Pt(Dimension(b.X-a.X,92),Dimension(b.Y-a.Y,60)));
    }

    private void FinishRectangle(Pt screen)
    {
        var bounds=_rectangle;
        _rectangle=null;
        if (bounds is not { } box || Page is not { Nodes.Count:<5000 } page || (screen-_origin).Length<4) return;
        var n=new DiagramNode { Kind=Mode==Tool.Region ? NodeKind.Region : NodeKind.TextBox,Title=Mode==Tool.Region ? UiStrings.T("分组框") : "" };
        (n.X,n.Y,n.Width,n.Height)=(box.X,box.Y,box.Width,box.Height);
        page.Nodes.Add(n);
        Mode=Tool.Select;
        SelectNodes([n.Id]);
        Commit();
    }

    private void ConvertToTable(DiagramNode node)
    {
        if (Page is null || !Page.Nodes.Contains(node) || node.Kind==NodeKind.InterfaceTable || node.Kind==NodeKind.Junction || node.Kind.IsMarkup()) return;
        node.Kind=NodeKind.InterfaceTable;
        node.PlainTable=true;
        node.Interfaces=[new() { Name="",Direction=InterfaceDirection.None },new() { Name="",Direction=InterfaceDirection.None },
            new() { Name="",Direction=InterfaceDirection.None }];
        node.Columns=[new() { Name="",Direction=InterfaceDirection.None }];
        SelectNodes([node.Id]);
        Commit();
    }

    internal static int ColumnAt(DiagramNode node,Pt p)
    {
        if (node.Columns is not { Count:>0 } columns) return 0;
        return Math.Clamp((int)((p.X-node.X)/node.Bounds.Width*columns.Count),0,columns.Count-1);
    }

    internal static Pt ResizePoint(Box b,NodeKind kind=NodeKind.Process,int corner=3) =>
        kind==NodeKind.InterfaceTable ? new(b.Right-18,b.Bottom-13) :
        new((corner&1)==0 ? b.X : b.Right, (corner&2)==0 ? b.Y : b.Bottom);

    private static readonly int[] Corners=[0,1,2,3], TableCorner=[3];
    internal static IReadOnlyList<int> ResizeCorners(NodeKind kind) => kind switch
    {
        NodeKind.Junction=>[], NodeKind.InterfaceTable=>TableCorner, _=>Corners
    };

    private int FindResizeGrip(DiagramNode node,Pt world)
    {
        var pad=Math.Clamp(7/_scale-5,.55,2);
        foreach(var corner in ResizeCorners(node.Kind))
            if (GraphPainter.ResizeGrip(node.Bounds,node.Kind,corner).Inflate(pad).Contains(world)) return corner;
        return -1;
    }

    private void ApplyResize(DiagramNode node,Pt delta,bool bypassSnap)
    {
        bool left=(_sizeCorner&1)==0, top=(_sizeCorner&2)==0;
        var b=_sizeStart;
        double x=(left ? b.X : b.Right)+delta.X/_scale, y=(top ? b.Y : b.Bottom)+delta.Y/_scale;
        if (Snap&&!bypassSnap) { x=RoundGrid(x); y=RoundGrid(y); }
        var fixedX=left ? b.Right : b.X;
        var fixedY=top ? b.Bottom : b.Y;
        node.Width=Math.Clamp(left ? fixedX-x : x-fixedX,92,2000);
        node.Height=Math.Clamp(top ? fixedY-y : y-fixedY,60,2000);
        node.X=left ? fixedX-node.Width : fixedX;
        node.Y=top ? fixedY-node.Height : fixedY;
    }
}

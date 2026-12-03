using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

internal enum NodeLayout { Left, CenterX, Right, Top, CenterY, Bottom, SpaceX, SpaceY, Grid }

public sealed partial class GraphCanvas
{
    private const double GuideRadius = 8;
    private Box _dragBounds;
    private double[] _guideTargetsX = [], _guideTargetsY = [];
    internal static readonly Brush GuideInk = GraphPainter.ColorOf("#008675");
    internal static readonly Brush SnapGridInk = GraphPainter.ColorOf("#C6DBD7");
    internal static bool BypassSnap => (Keyboard.Modifiers & ModifierKeys.Alt)!=0;
    public bool SmartAlign { get; set; }
    internal double? GuideX { get; private set; }
    internal double? GuideY { get; private set; }

    // Keep the snap interval and the visible grid congruent even at low zoom.
    internal double VisibleGridStep
    {
        get
        {
            double step=GridStep;
            while (step*Zoom < 8) step*=2;
            return step;
        }
    }

    private double RoundGrid(double x) => Math.Round(x/VisibleGridStep,MidpointRounding.AwayFromZero)*VisibleGridStep;

    private void RememberAlignmentTargets()
    {
        _dragBounds=Page!.Nodes.Where(n=>_start.ContainsKey(n.Id)).Select(n=>n.Bounds).Aggregate((a,b)=>a.Union(b));
        var viewport=VisibleWorldBounds.Inflate(GuideRadius/Zoom);
        var others=Page.Nodes
            .Where(n=>!_start.ContainsKey(n.Id) && (ActualWidth<10||ActualHeight<10||viewport.Intersects(n.Bounds)))
            .Select(n=>n.Bounds).ToArray();
        _guideTargetsX=others.SelectMany(b=>new[]{b.X,b.Center.X,b.Right}).Distinct().Order().ToArray();
        _guideTargetsY=others.SelectMany(b=>new[]{b.Y,b.Center.Y,b.Bottom}).Distinct().Order().ToArray();
        ClearAlignmentGuides();
    }

    private void ClearAlignmentGuides() => (GuideX,GuideY)=(null,null);

    private static (double Delta,double Target)? ClosestGuide(double[] targets,double lead,double center,double trail,double max)
    {
        (double Delta,double Target)? result=null;
        foreach (double value in new[]{lead,center,trail})
        {
            int i=Array.BinarySearch(targets,value);
            if (i>=0) return (0,targets[i]);
            i=~i;
            for(int j=Math.Max(0,i-1);j<Math.Min(targets.Length,i+1);j++)
            {
                double d=targets[j]-value;
                if(Math.Abs(d)<=max && (result is null || Math.Abs(d)<Math.Abs(result.Value.Delta)))
                    result=(d,targets[j]);
            }
        }
        return result;
    }

    private Pt AlignDrag(Pt delta,bool bypass)
    {
        ClearAlignmentGuides();
        var gX=!bypass&&SmartAlign ? ClosestGuide(_guideTargetsX,_dragBounds.X+delta.X,
            _dragBounds.Center.X+delta.X,_dragBounds.Right+delta.X,GuideRadius/Zoom) : null;
        var gY=!bypass&&SmartAlign ? ClosestGuide(_guideTargetsY,_dragBounds.Y+delta.Y,
            _dragBounds.Center.Y+delta.Y,_dragBounds.Bottom+delta.Y,GuideRadius/Zoom) : null;
        double dx=delta.X+(gX?.Delta ?? (!bypass&&Snap ? RoundGrid(_moveAnchor.X+delta.X)-_moveAnchor.X-delta.X : 0));
        double dy=delta.Y+(gY?.Delta ?? (!bypass&&Snap ? RoundGrid(_moveAnchor.Y+delta.Y)-_moveAnchor.Y-delta.Y : 0));
        double x=Math.Clamp(dx,-1000000-_moveMin.X,1000000-_moveMax.X);
        double y=Math.Clamp(dy,-1000000-_moveMin.Y,1000000-_moveMax.Y);
        if(x==dx) GuideX=gX?.Target;
        if(y==dy) GuideY=gY?.Target;
        return new(x,y);
    }

    internal bool CanArrange(NodeLayout action)
    {
        var count=Nodes.Count;
        return Page is not null && !IsNavigating && _gesture==Gesture.Idle && _linkFrom is null &&
            count >= (action==NodeLayout.Grid ? 1 : action is NodeLayout.SpaceX or NodeLayout.SpaceY ? 3 : 2);
    }

    internal bool Arrange(NodeLayout action)
    {
        if(!CanArrange(action)) return false;
        var selected=Page!.Nodes.Where(n=>Nodes.Contains(n.Id)).ToArray();
        if(selected.Length==0) return false;
        var bounds=selected.Select(n=>n.Bounds).Aggregate((a,b)=>a.Union(b));
        bool changed=false;
        void Move(DiagramNode n,double x,double y)
        {
            x=Math.Clamp(x,-1000000,1000000);
            y=Math.Clamp(y,-1000000,1000000);
            if(n.X==x && n.Y==y) return;
            (n.X,n.Y)=(x,y);
            changed=true;
        }
        if(action is NodeLayout.SpaceX or NodeLayout.SpaceY)
        {
            bool horizontal=action==NodeLayout.SpaceX;
            double Start(DiagramNode n)=>horizontal?n.X:n.Y;
            double Size(DiagramNode n)=>horizontal?n.Bounds.Width:n.Bounds.Height;
            // Equal edge gaps. If the current span cannot fit the objects,
            // expand it to avoid overlapping after arranging.
            var ordered=selected.OrderBy(Start).ThenBy(n=>n.Id).ToArray();
            var position=horizontal?bounds.X:bounds.Y;
            double gap=Math.Max(0,((horizontal?bounds.Width:bounds.Height)-ordered.Sum(Size))/(ordered.Length-1));
            foreach(var n in ordered)
            {
                if(horizontal) Move(n,position,n.Y); else Move(n,n.X,position);
                position+=Size(n)+gap;
            }
        }
        else
        {
            var gridX=Math.Clamp(RoundGrid(bounds.X)-bounds.X,-1000000-selected.Min(n=>n.X),1000000-selected.Max(n=>n.X));
            var gridY=Math.Clamp(RoundGrid(bounds.Y)-bounds.Y,-1000000-selected.Min(n=>n.Y),1000000-selected.Max(n=>n.Y));
            foreach(var n in selected)
            {
                var b=n.Bounds;
                var position=action switch
                {
                    NodeLayout.Left=>new Pt(bounds.X,n.Y),
                    NodeLayout.CenterX=>new Pt(bounds.Center.X-b.Width/2,n.Y),
                    NodeLayout.Right=>new Pt(bounds.Right-b.Width,n.Y),
                    NodeLayout.Top=>new Pt(n.X,bounds.Y),
                    NodeLayout.CenterY=>new Pt(n.X,bounds.Center.Y-b.Height/2),
                    NodeLayout.Bottom=>new Pt(n.X,bounds.Bottom-b.Height),
                    NodeLayout.Grid=>new Pt(n.X+gridX,n.Y+gridY),
                    _=>new Pt(n.X,n.Y)
                };
                Move(n,position.X,position.Y);
            }
        }
        if(changed) Commit();
        return changed;
    }

    internal void AddAlignmentItems(ItemCollection list)
    {
        (NodeLayout Action,string Title)[] commands=[
            (NodeLayout.Left,"左对齐"),(NodeLayout.CenterX,"水平居中"),(NodeLayout.Right,"右对齐"),
            (NodeLayout.Top,"顶端对齐"),(NodeLayout.CenterY,"垂直居中"),(NodeLayout.Bottom,"底端对齐"),
            (NodeLayout.SpaceX,"水平等距分布"),(NodeLayout.SpaceY,"垂直等距分布"),(NodeLayout.Grid,"整组对齐到网格")
        ];
        var current=Page;
        foreach(var (action,title) in commands)
        {
            if(action is NodeLayout.Top or NodeLayout.SpaceX or NodeLayout.Grid) list.Add(new Separator());
            var item=new MenuItem { Header=UiStrings.T(title),IsEnabled=CanArrange(action) };
            item.Click+=(_,_)=>{if(ReferenceEquals(Page,current)) Arrange(action);};
            list.Add(item);
        }
    }
}

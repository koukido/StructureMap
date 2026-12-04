using System.Globalization;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

internal static partial class GraphPainter
{
    private static readonly Brush[] MarkupInks=[ColorOf("#AB3044"),ColorOf("#315FA6"),ColorOf("#087D70"),ColorOf("#76519B")];
    private static readonly Brush[] MarkupFills=[ColorOf("#FFF1F3"),ColorOf("#EDF4FF"),ColorOf("#E9F8F4"),ColorOf("#F5EEFC")];
    private static readonly Dictionary<(string Body,int Width,int Lines,string Locale),string[]> BodyCache=[];
    internal static Brush MarkupInk(int n) => MarkupInks[Math.Clamp(n,0,3)];
    internal static Brush MarkupFill(int n) => MarkupFills[Math.Clamp(n,0,3)];
    internal const double MarkupTitleSize=14, MarkupBodySize=13, MarkupLineHeight=17;
    internal static Box MarkupHeading(Box box) => new(box.X+1,box.Y+1,box.Width-2,28);
    internal static bool RegionHit(Box box,Pt p,double margin) =>
        box.Inflate(margin).Contains(p) && (p.Y<=box.Y+29 || p.Y>=box.Bottom-margin ||
            p.X<=box.X+margin || p.X>=box.Right-margin);

    internal static string[] MarkupLines(DiagramNode node,Box box)
    {
        var key=(node.Notes,Math.Max(1,(int)box.Width-28),Math.Max(1,(int)((box.Height-38)/MarkupLineHeight)),UiStrings.Language);
        if (BodyCache.TryGetValue(key,out var cached)) return cached;
        if (BodyCache.Count>=192) BodyCache.Clear();
        var lines=new List<string>();
        var paragraphs=key.Item1.ReplaceLineEndings("\n").Split('\n');
        bool overflow=false;
        foreach(var paragraph in paragraphs)
        {
            if(lines.Count>=key.Item3) { overflow=true; break; }
            if(paragraph.Length==0) { lines.Add(""); continue; }
            var indexes=StringInfo.ParseCombiningCharacters(paragraph);
            for(int start=0;start<indexes.Length;)
            {
                if(lines.Count>=key.Item3) { overflow=true; break; }
                string Slice(int end) => paragraph[indexes[start]..(end==indexes.Length?paragraph.Length:indexes[end])];
                int low=start+1, high=indexes.Length;
                while(low<high)
                {
                    var mid=(low+high+1)/2;
                    if(Text(Slice(mid),MarkupBodySize,Ink,1,100_000).WidthIncludingTrailingWhitespace<=key.Item2) low=mid;
                    else high=mid-1;
                }
                int end=low;
                if (end<indexes.Length)
                    for(int p=end-1;p>start+2;p--)
                        if (char.IsWhiteSpace(paragraph[indexes[p]])) { end=p+1; break; }
                lines.Add(Slice(end).TrimEnd());
                start=end;
                while(start<indexes.Length && char.IsWhiteSpace(paragraph[indexes[start]])) start++;
            }
            if(overflow) break;
        }
        if(overflow && lines.Count>0) lines[^1]+="…";
        return BodyCache[key]=lines.ToArray();
    }

    internal static void Markup(DrawingContext dc,DiagramNode node,bool selected,bool resize,double dpi)
    {
        var r=node.Bounds;
        var ink=MarkupInk(node.MarkupColor);
        var fill=MarkupFill(node.MarkupColor);
        bool frame=node.Kind==NodeKind.Region;
        dc.DrawRoundedRectangle(frame?null:fill,new Pen(ink,selected?2.75:1.7),R(r),5,5);
        if(frame) dc.DrawRectangle(fill,null,R(MarkupHeading(r)));
        dc.DrawText(Text(node.Title,MarkupTitleSize,ink,dpi,r.Width-26,true),W(new(r.X+12,r.Y+5)));
        if(!frame)
        {
            int i=0;
            foreach(var line in MarkupLines(node,r))
                dc.DrawText(Text(line,MarkupBodySize,Ink,dpi,r.Width-26),W(new(r.X+12,r.Y+32+i++*MarkupLineHeight)));
        }
        if(resize)
            foreach(var corner in GraphCanvas.ResizeCorners(node.Kind))
                dc.DrawRoundedRectangle(Brushes.White,new Pen(ink,1.25),R(ResizeGrip(r,node.Kind,corner)),2,2);
    }
}

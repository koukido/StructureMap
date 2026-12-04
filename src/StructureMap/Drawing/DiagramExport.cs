using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using StructureMap.Core;

namespace StructureMap;

[Flags]
internal enum ExportFormats { Png = 1, Svg = 2, Json = 4, Discussion = 8, ViewPng = 16, ViewSvg = 32 }

internal static class DiagramExport
{
    private const string Svg = "http://www.w3.org/2000/svg";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static string N(double value) => value.ToString("0.###", Invariant);
    private static string Point(Pt p) => $"{N(p.X)} {N(p.Y)}";
    private static string Color(Brush brush) => ((SolidColorBrush)brush).Color.ToString()[3..].Insert(0,"#");

    internal static (string Folder, int Count) WriteBatch(ProjectLibrary library, DiagramDocument project,
        IReadOnlyCollection<Guid> selected,ExportFormats formats,GraphCanvas? canvas=null)
    {
        var pages = project.Pages.Where(p=>selected.Contains(p.Id)).ToList();
        var wantsView = (formats & (ExportFormats.ViewPng|ExportFormats.ViewSvg))!=0;
        if (wantsView && (canvas?.Page is null || canvas.ActualWidth<10 || canvas.ActualHeight<10))
            throw new InvalidOperationException("当前没有可导出的画布。");
        if ((pages.Count==0 || (formats & (ExportFormats.Png|ExportFormats.Svg|ExportFormats.Json))==0) &&
            !wantsView && !formats.HasFlag(ExportFormats.Discussion))
            throw new InvalidOperationException("请选择图页和导出格式。");
        var folder = library.NewExportFolder(project.Title);
        var count = 0;
        if (formats.HasFlag(ExportFormats.Discussion))
        {
            DiscussionExport.Write(folder,project);
            count++;
        }
        if (wantsView && canvas?.Page is { } visible)
        {
            var basename = Path.Combine(folder,"当前画面-"+ProjectLibrary.SafeSegment(visible.Title));
            if (formats.HasFlag(ExportFormats.ViewPng)) { WriteViewportPng(basename+".png",canvas); count++; }
            if (formats.HasFlag(ExportFormats.ViewSvg))
            {
                WriteSvg(basename+".svg",visible,canvas.VisibleWorldBounds,viewport:true);
                count++;
            }
        }
        if (formats.HasFlag(ExportFormats.Json) && pages.Count>0)
        {
            var included = pages.Select(p => p.Id).ToHashSet();
            var pending = new Queue<DiagramPage>(pages);
            var all = project.Pages.ToDictionary(p => p.Id);
            while (pending.TryDequeue(out var page))
                foreach (var node in page.Nodes)
                    if (node.ChildPageId is Guid child && included.Add(child)) pending.Enqueue(all[child]);
            DocumentFile.Write(Path.Combine(folder,"项目数据.json"),new DiagramDocument
                { Title=project.Title,Pages=project.Pages.Where(p=>included.Contains(p.Id)).ToList() });
            count++;
        }
        for (var i=0;i<pages.Count;i++)
        {
            var basename = Path.Combine(folder,$"{i+1:D2}-{ProjectLibrary.SafeSegment(pages[i].Title)}");
            if (formats.HasFlag(ExportFormats.Png)) { Write(basename+".png",pages[i],false); count++; }
            if (formats.HasFlag(ExportFormats.Svg)) { Write(basename+".svg",pages[i],true); count++; }
        }
        return (folder,count);
    }

    private static void WriteViewportPng(string filename,GraphCanvas canvas)
    {
        var factor=Math.Min(2,8192/Math.Max(canvas.ActualWidth,canvas.ActualHeight));
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(canvas.ActualWidth*factor),
            (int)Math.Ceiling(canvas.ActualHeight*factor),96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using (var dc=visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(factor,factor));
            canvas.DrawSurface(dc,includeTools:false);
            dc.Pop();
        }
        bitmap.Render(visual);
        SavePng(filename,bitmap);
    }

    public static void Write(string filename, DiagramPage page, bool svg)
    {
        var bounds = GraphPainter.Bounds(page).Inflate(36);
        if (svg)
        {
            WriteSvg(filename,page,bounds);
            return;
        }

        var scale = Math.Min(2,8192 / Math.Max(bounds.Width,bounds.Height));
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width*scale),
            (int)Math.Ceiling(bounds.Height*scale),96,96,PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight));
            dc.PushTransform(new MatrixTransform(scale,0,0,scale,-bounds.X*scale,-bounds.Y*scale));
            GraphPainter.DrawPage(dc,page,1);
            dc.Pop();
        }
        bitmap.Render(visual);
        SavePng(filename,bitmap);
    }

    internal static void SavePng(string filename, BitmapSource bitmap)
    {
        using var stream = File.Create(filename);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    private static void WriteSvg(string filename,DiagramPage page,Box bounds,bool viewport=false)
    {
        using var writer = XmlWriter.Create(filename,new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
        writer.WriteStartElement("svg",Svg);
        writer.WriteAttributeString("viewBox",$"{N(bounds.X)} {N(bounds.Y)} {N(bounds.Width)} {N(bounds.Height)}");
        if (viewport) writer.WriteAttributeString("overflow","hidden");
        writer.WriteAttributeString("font-family",$"{UiLanguage.FontName}, Microsoft YaHei UI, Yu Gothic UI, sans-serif");
        writer.WriteElementString("title",Svg,page.Title);
        RectElement(bounds,"white",null,0);
        foreach(var frame in page.Nodes.Where(n=>n.Kind==NodeKind.Region && (!viewport || n.Bounds.Intersects(bounds))))
            DrawMarkup(frame);

        var routes=GraphPainter.Routes(page).Where(r=>!viewport ||
            Box.Between(new(r.Path.Points.Min(p=>p.X),r.Path.Points.Min(p=>p.Y)),
                new(r.Path.Points.Max(p=>p.X),r.Path.Points.Max(p=>p.Y))).Inflate(12).Intersects(bounds)).ToArray();
        foreach (var route in routes)
        {
            var (edge,path)=route;
            var ink=Color(GraphPainter.EdgeInk(route.ColorIndex));
            var p = path.Points;
            var data = path.Cubic ? $"M {Point(p[0])} C {Point(p[1])} {Point(p[2])} {Point(p[3])}"
                : "M " + Point(p[0]) + " L " + string.Join(" ",p.Skip(1).Select(Point));
            Element("path",("d",data),("fill","none"),("stroke",ink),
                ("stroke-width","1.65"),("stroke-linejoin","round"),("stroke-dasharray",edge.Dashed ? "5 4" : null));
            if (edge.Direction != Direction.None && !route.ToJunction) Arrow(p[^1],p[^2],ink);
            if (edge.Direction == Direction.Both && !route.FromJunction) Arrow(p[0],p[1],ink);
            var text = GraphPainter.EdgeText(edge);
            if (!string.IsNullOrWhiteSpace(text))
            {
                var center = path.LabelPosition();
                var label = FitText(text,11,190,false);
                var width = GraphPainter.Text(label,11,GraphPainter.Muted,1,190).Width + 14;
                RectElement(new(center.X-width/2,center.Y-10,width,20),"white","#C7D4DD",4);
                Text(label,center.X,center.Y+4,11,Color(GraphPainter.Muted),centered:true);
            }
        }
        foreach (var route in routes)
            if (route.CommonStem is Pt join)
            {
                var stem=Color(GraphPainter.SharedInk);
                Element("path",("d",$"M {Point(join)} L {Point(route.Path.Points[^1])}"),("fill","none"),("stroke",stem),("stroke-width","2.2"));
                Element("circle",("cx",N(join.X)),("cy",N(join.Y)),("r","3.4"),("fill",stem),("stroke","white"));
            }

        foreach (var node in page.Nodes)
        {
            var r = node.Bounds;
            if (node.Kind==NodeKind.Region || viewport && !r.Intersects(bounds)) continue;
            if (node.Kind==NodeKind.Annotation) { DrawMarkup(node); continue; }
            var accent = Color(GraphPainter.NodeColor(node.Kind));
            if (node.Kind == NodeKind.Junction)
            {
                Element("circle",("cx",N(r.Center.X)),("cy",N(r.Center.Y)),("r","7"),("fill",accent),("stroke","white"));
                continue;
            }
            var plain=GraphPainter.PlainNode(node);
            RectElement(r,"white","#C7D4DD",GraphPainter.NodeRadius(node));
            if (!plain)
            {
                RectElement(GraphPainter.HeaderAccent(r,node.Kind),accent,null,1.5);
                Text(GraphPainter.KindName(node.Kind),r.X+19,r.Y+18,10,accent,bold:true);
            }
            var title=GraphPainter.TitlePosition(node,r);
            if(node.Title.Length>0) Text(FitText(node.Title,16,r.Width-32,!plain),title.X,title.Y+15,16,Color(GraphPainter.Ink),bold:!plain);
            if (r.Height >= 69 && !node.PlainTable && !string.IsNullOrWhiteSpace(node.Detail))
                Text(FitText(node.Detail,11.5,r.Width-35,false),r.X+19,r.Y+62,11.5,Color(GraphPainter.Muted));
            if (node.Kind == NodeKind.InterfaceTable)
            {
                for (var i=0;i<node.Interfaces.Count;i++)
                {
                    var row = node.Interfaces[i];
                    var y = r.Y+PortLayout.HeaderFor(node)+i*PortLayout.RowHeight;
                    if (i%2==0) RectElement(new(r.X+1,y,r.Width-2,PortLayout.RowHeight),Color(GraphPainter.TableBand),null,0);
                    Element("line",("x1",N(r.X+1)),("x2",N(r.Right-1)),("y1",N(y)),("y2",N(y)),("stroke",Color(GraphPainter.TableDivider)));
                    if (!node.PlainTable)
                    {
                        Text(GraphPainter.InterfaceLabel(row.Direction),r.X+17,y+16,10,Color(GraphPainter.RowInk(row.Direction)),bold:true);
                        Text(FitText(row.Name,12,r.Width-80,false),GraphPainter.RowNameX(r),y+18,12,Color(GraphPainter.Ink));
                    }
                    else
                        for (int j=0;j<Math.Max(1,node.Columns?.Count??0);j++)
                        {
                            var cell=GraphPainter.CellBox(node,r,i,j);
                            var value=GraphPainter.CellText(row,j);
                            if (value.Length>0) Text(FitText(value,12,cell.Width-14,false),cell.X+8,y+18,12,Color(GraphPainter.Ink));
                        }
                }
                foreach(var x in GraphPainter.ColumnDividers(node,r))
                    Element("line",("x1",N(x)),("x2",N(x)),("y1",N(r.Y+PortLayout.HeaderFor(node))),("y2",N(r.Bottom-1)),("stroke",Color(GraphPainter.TableDivider)));
                foreach (var port in PortLayout.Rows(node,r))
                {
                    var pt = Routing.Anchor(r,port);
                    var ink=Color(GraphPainter.TablePortInk(node,port));
                    Element("circle",("cx",N(pt.X)),("cy",N(pt.Y)),("r",N(GraphPainter.SocketRadius)),
                        ("fill",GraphPainter.OutputArrow(node,port)?ink:"white"),("stroke",ink),("stroke-width","1.3"));
                    if (GraphPainter.OutputArrow(node,port))
                    {
                        var (top,tip,bottom)=GraphPainter.OutputMark(pt);
                        Element("polyline",("points",$"{Point(top)} {Point(tip)} {Point(bottom)}"),("fill","none"),
                            ("stroke","white"),("stroke-width","1.05"));
                    }
                }
            }
        }
        writer.WriteEndElement();

        void DrawMarkup(DiagramNode n)
        {
            var r=n.Bounds;
            var ink=Color(GraphPainter.MarkupInk(n.MarkupColor));
            var fill=Color(GraphPainter.MarkupFill(n.MarkupColor));
            bool frame=n.Kind==NodeKind.Region;
            if(frame) RectElement(GraphPainter.MarkupHeading(r),fill,null,0);
            RectElement(r,frame?"none":fill,ink,5);
            Text(FitText(n.Title,GraphPainter.MarkupTitleSize,r.Width-26,true),r.X+12,r.Y+19,GraphPainter.MarkupTitleSize,ink,bold:true);
            if(!frame)
            {
                int i=0;
                foreach(var line in GraphPainter.MarkupLines(n,r))
                    Text(FitText(line,GraphPainter.MarkupBodySize,r.Width-26,false),r.X+12,r.Y+45+i++*GraphPainter.MarkupLineHeight,GraphPainter.MarkupBodySize,Color(GraphPainter.Ink));
            }
        }

        void Element(string name, params (string Key, string? Value)[] attributes)
        {
            writer.WriteStartElement(name,Svg);
            foreach (var (key,value) in attributes)
                if (value is not null) writer.WriteAttributeString(key,value);
            writer.WriteEndElement();
        }

        void RectElement(Box r, string fill, string? stroke, double radius) =>
            Element("rect",("x",N(r.X)),("y",N(r.Y)),("width",N(r.Width)),("height",N(r.Height)),
                ("rx",N(radius)),("fill",fill),("stroke",stroke));

        void Text(string value, double x, double y, double size, string color, bool bold = false, bool centered = false)
        {
            writer.WriteStartElement("text",Svg);
            writer.WriteAttributeString("x",N(x));
            writer.WriteAttributeString("y",N(y));
            writer.WriteAttributeString("fill",color);
            writer.WriteAttributeString("font-size",N(size));
            if (bold) writer.WriteAttributeString("font-weight","600");
            if (centered) writer.WriteAttributeString("text-anchor","middle");
            writer.WriteString(value);
            writer.WriteEndElement();
        }

        void Arrow(Pt tip, Pt near,string ink)
        {
            var d = (tip-near).Unit;
            var back = tip - d * 10;
            var normal = new Pt(-d.Y,d.X) * 4.4;
            Element("polygon",("points",$"{Point(tip)} {Point(back+normal)} {Point(back-normal)}"),("fill",ink));
        }
    }

    private static string FitText(string value, double size, double width, bool bold)
    {
        var text = value.Replace('\n',' ').Replace('\r',' ');
        double Measure(string s) => GraphPainter.Text(s,size,GraphPainter.Ink,1,100000,bold).Width;
        if (Measure(text) <= width) return text;
        var elements = StringInfo.ParseCombiningCharacters(text);
        var low = 0;
        var high = elements.Length - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (Measure(text[..elements[mid]] + "\u2026") <= width) low = mid;
            else high = mid - 1;
        }
        return text[..elements[low]] + "\u2026";
    }
}

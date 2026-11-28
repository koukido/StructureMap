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
internal enum ExportFormats { Png = 1, Svg = 2, Json = 4 }

internal static class DiagramExport
{
    private const string Svg = "http://www.w3.org/2000/svg";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static string N(double value) => value.ToString("0.###", Invariant);
    private static string Point(Pt p) => $"{N(p.X)} {N(p.Y)}";
    private static string Color(Brush brush) => ((SolidColorBrush)brush).Color.ToString()[3..].Insert(0,"#");

    internal static (string Folder, int Count) WriteBatch(ProjectLibrary library, DiagramDocument project,
        IReadOnlyCollection<Guid> selected, ExportFormats formats)
    {
        var pages = project.Pages.Where(p=>selected.Contains(p.Id)).ToList();
        if (pages.Count == 0 || formats == 0) throw new InvalidOperationException("请选择图页和导出格式。");
        var folder = library.NewExportFolder(project.Title);
        var count = 0;
        if (formats.HasFlag(ExportFormats.Json))
        {
            DocumentFile.Write(Path.Combine(folder,"项目数据.json"),new DiagramDocument { Title=project.Title,Pages=pages });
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

    private static void WriteSvg(string filename, DiagramPage page, Box bounds)
    {
        using var writer = XmlWriter.Create(filename,new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
        writer.WriteStartElement("svg",Svg);
        writer.WriteAttributeString("viewBox",$"{N(bounds.X)} {N(bounds.Y)} {N(bounds.Width)} {N(bounds.Height)}");
        writer.WriteAttributeString("font-family","Microsoft YaHei UI, Microsoft YaHei, sans-serif");
        writer.WriteElementString("title",Svg,page.Title);
        RectElement(bounds,"white",null,0);

        foreach (var (edge,path) in GraphPainter.Routes(page))
        {
            var p = path.Points;
            var data = path.Cubic ? $"M {Point(p[0])} C {Point(p[1])} {Point(p[2])} {Point(p[3])}"
                : "M " + Point(p[0]) + " L " + string.Join(" ",p.Skip(1).Select(Point));
            Element("path",("d",data),("fill","none"),("stroke","#657D8D"),
                ("stroke-width","1.65"),("stroke-linejoin","round"),("stroke-dasharray",edge.Dashed ? "5 4" : null));
            if (edge.Direction != Direction.None) Arrow(p[^1],p[^2]);
            if (edge.Direction == Direction.Both) Arrow(p[0],p[1]);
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

        foreach (var node in page.Nodes)
        {
            var r = node.Bounds;
            var accent = Color(GraphPainter.NodeColor(node.Kind));
            RectElement(r,"white","#C7D4DD",7);
            RectElement(new(r.X+8,r.Y+12,3,r.Height-24),accent,null,1.5);
            Text(GraphPainter.KindName(node.Kind),r.X+19,r.Y+18,10,accent,bold:true);
            Text(FitText(node.Title,16,r.Width-41,true),r.X+19,r.Y+39,16,Color(GraphPainter.Ink),bold:true);
            if (node.Height >= 69 && !string.IsNullOrWhiteSpace(node.Detail))
                Text(FitText(node.Detail,11.5,r.Width-35,false),r.X+19,r.Y+62,11.5,Color(GraphPainter.Muted));
        }
        writer.WriteEndElement();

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

        void Arrow(Pt tip, Pt near)
        {
            var d = (tip-near).Unit;
            var back = tip - d * 10;
            var normal = new Pt(-d.Y,d.X) * 4.4;
            Element("polygon",("points",$"{Point(tip)} {Point(back+normal)} {Point(back-normal)}"),("fill","#657D8D"));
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

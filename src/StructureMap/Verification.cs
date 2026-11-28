using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using StructureMap.Core;

namespace StructureMap;

internal static class Verification
{
    public static void Run(string output)
    {
        Directory.CreateDirectory(output);
        var window = new MainWindow(confirmClose:false);
        Layout(window);
        var canvas = window.CanvasView;
        var page = canvas.Page!;
        var node = page.Nodes[0];
        var edge = page.Edges[0];
        var start = new Pt(node.X,node.Y);
        var before = GraphPainter.Routes(page)[0].Path.Points[0];
        var p = canvas.ToScreen(node.Bounds.Center);
        var stop = p + new Pt(-28,54);
        Require(canvas.BeginPrimary(p,false),"The canvas did not grab the node.");
        canvas.MovePointer(stop);
        var during = GraphPainter.Routes(page)[0].Path.Points[0];
        canvas.EndPointer(stop);
        Require(during != before && during == GraphPainter.Routes(page)[0].Path.Points[0] &&
            edge.From == node.Id && edge.To == page.Nodes[1].Id,"Dragging did not preserve the connection.");
        window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(canvas.Page!.Nodes[0].X == start.X && canvas.Page.Nodes[0].Y == start.Y,"Undo did not restore the node.");
        window.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        page = canvas.Page!;
        node = page.Nodes[0];
        Require(GraphPainter.Routes(page)[0].Path.Points[0] == during,"Redo restored the wrong route.");

        canvas.ConnectDirection = Direction.Both;
        canvas.Mode = Tool.Connect;
        p = canvas.ToScreen(Routing.Anchor(node.Bounds,Side.Bottom,0));
        var to = page.Nodes[3];
        var destination = canvas.ToScreen(Routing.Anchor(to.Bounds,Side.Top));
        Require(canvas.BeginPrimary(p,false),"Could not start a connection at a port.");
        canvas.MovePointer(destination);
        canvas.EndPointer(destination);
        var link = page.Edges[^1];
        Require(link.From == node.Id && link.To == to.Id && link.FromSide == Side.Bottom && link.FromOffset == 0 &&
            link.ToSide == Side.Top && link.Direction == Direction.Both && canvas.EdgeId == link.Id,
            "The new connection did not bind to its declared ports.");
        link.Label = "传递 <网格> & 状态";
        link.Medium = "DLL 接口";
        link.FromOffset = .27;
        VerifyPorts();
        VerifySnap();

        var moved = new DiagramDocument { Title = "验证", Pages = [page] };
        var roundTripPath = Path.Combine(output,"重开验证.structmap");
        DocumentFile.Write(roundTripPath,moved);
        var loaded = DocumentFile.Read(roundTripPath).Pages[0];
        Require(loaded.Nodes[0].X == node.X && loaded.Edges[^1].From == node.Id &&
            loaded.Edges[^1].To == to.Id && loaded.Edges[^1].Label == link.Label &&
            loaded.Edges[^1].Direction == Direction.Both && loaded.Edges[^1].FromOffset == .27,
            "Saving did not preserve the connection data.");

        var png = Path.Combine(output,"连线验证.png");
        var svg = Path.Combine(output,"连线验证.svg");
        DiagramExport.Write(png,page,false);
        DiagramExport.Write(svg,page,true);
        var xml = XDocument.Load(svg);
        XNamespace ns = "http://www.w3.org/2000/svg";
        Require(xml.Descendants(ns+"path").Count() == page.Edges.Count &&
            xml.Descendants(ns+"polygon").Count() == page.Edges.Sum(e => e.Direction switch
            { Direction.Both => 2, Direction.Forward => 1, _ => 0 }) &&
            xml.Descendants(ns+"text").Any(e => e.Value.Contains(link.Label)),"SVG lost a link, an arrowhead or a label.");
        using (var file = File.OpenRead(png))
        {
            var image = BitmapFrame.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            Require(image.PixelWidth > 600 && image.PixelHeight > 300,"PNG export is too small.");
            CheckPixels(image);
        }

        loaded.Remove(new HashSet<Guid> { node.Id },new HashSet<Guid>());
        DocumentFile.Validate(new DiagramDocument { Pages = [loaded] });
        Require(!loaded.Edges.Any(e => e.From == node.Id || e.To == node.Id),"Removing a node left dangling connections.");

        var clean = new MainWindow(confirmClose:false);
        Layout(clean);
        GpuCanvasHost.Verify(clean.CanvasView);
        VerifyLibrary(output);
        var view = new RenderTargetBitmap(1440,840,96,96,PixelFormats.Pbgra32);
        view.Render(clean.Surface);
        CheckPixels(view);
        DiagramExport.SavePng(Path.Combine(output,"编辑器预览.png"),view);
        DocumentFile.Write(Path.Combine(output,"资源加载与渲染.structmap"),Sample.Create());
        File.WriteAllLines(Path.Combine(output,"verification.txt"),[
            "PASS: node drag and live connector update",
            "PASS: undo and redo in the editor",
            "PASS: unlocked ports flip when crossing, locked ports preserve side and offset",
            "PASS: eight-point port dragging, orthogonal locked routes and optional grid snap",
            "PASS: UTF-8 document round trip and cascade deletion",
            "PASS: SVG connectors, arrowheads and labels",
            "PASS: nonblank PNG and editor preview",
            "PASS: Direct2D hardware-only render target draws and resizes",
            "PASS: portable library, unsaved session, reopen and batch export"
        ]);
    }

    private static void VerifyPorts()
    {
        var left=new Box(35,65,190,82);
        var right=new Box(600,65,190,82);
        var e=new DiagramEdge();
        var path=Routing.Path(left,right,e);
        Require(path.Points[0]==Routing.Anchor(left,Side.Right) && path.Points[^1]==Routing.Anchor(right,Side.Left),"Automatic initial ports are wrong.");
        path=Routing.Path(right,left,e);
        Require(path.Points[0]==Routing.Anchor(right,Side.Left) && path.Points[^1]==Routing.Anchor(left,Side.Right),"Automatic ports did not follow the crossing.");
        e.FromSide=Side.Right; e.FromOffset=.27; e.ToSide=Side.Left; e.ToOffset=.81; e.Route=RouteKind.Curve;
        var resized=right with { Height=210 };
        path=Routing.Path(resized,left,e);
        Require(path.Points[0]==Routing.Anchor(resized,Side.Right,.27) &&
            path.Points[^1]==Routing.Anchor(left,Side.Left,.81) && !path.Cubic &&
            Enumerable.Range(1,path.Points.Length-1).All(i =>
                path.Points[i].X==path.Points[i-1].X || path.Points[i].Y==path.Points[i-1].Y),
            "Locked ports changed after crossing, or the route was not orthogonal.");
        e.Reverse();
        Require(e.FromSide==Side.Left && e.FromOffset==.81 && e.ToSide==Side.Right && e.ToOffset==.27,
            "Reversing a connection lost a custom port.");
    }

    private static void VerifySnap()
    {
        var canvas = new GraphCanvas();
        var n = new DiagramNode { X=32,Y=48 };
        canvas.SetPage(new DiagramPage { Nodes=[n] });
        var p = canvas.ToScreen(n.Bounds.Center);
        var d = new Pt(11,23);
        canvas.Snap=true;
        canvas.BeginPrimary(p,false);
        canvas.EndPointer(p+d);
        Require(n.X==48 && n.Y==64,"Snapping is not aligned to the drawn grid.");
        canvas.Snap=false;
        p=canvas.ToScreen(n.Bounds.Center);
        canvas.BeginPrimary(p,false);
        canvas.EndPointer(p+d);
        Require(n.X==59 && n.Y==87,"Free dragging still snapped to the grid.");
    }

    private static void VerifyLibrary(string output)
    {
        var test = Path.Combine(output,"项目库测试_"+Guid.NewGuid().ToString("N")[..8]);
        var moved = Path.Combine(test,"复制后的程序");
        var library = new ProjectLibrary(Path.Combine(test,"原始程序"));
        var project = Sample.Create();
        Require(library.List().Count==0 && !Directory.Exists(library.Root),"An unsaved project created a history entry.");
        var file=library.Save(project);
        Require(library.List().Single().Title==project.Title,"The saved project did not appear in history.");
        var second = new ProjectLibrary(moved);
        Directory.CreateDirectory(second.Root);
        var copied = Path.Combine(second.Root,Path.GetFileName(file));
        File.Copy(file,copied);
        Require(second.List().Count==1 && DocumentFile.Read(copied).Pages.Count==3,"The copied library was not portable.");
        var subset = project.Pages.Take(2).Select(p=>p.Id).ToArray();
        var (folder,count)=DiagramExport.WriteBatch(second,project,subset,ExportFormats.Png | ExportFormats.Svg | ExportFormats.Json);
        Require(count==5 && Directory.GetFiles(folder).Length==5 &&
            DocumentFile.Read(Path.Combine(folder,"项目数据.json")).Pages.Select(p=>p.Id).SequenceEqual(subset),
            "The batch selection did not produce two PNGs, two SVGs and an editable JSON file with the selected pages.");
        bool rejected=false;
        try { second.Delete(file); }
        catch (InvalidOperationException) { rejected=true; }
        Require(rejected && File.Exists(file),"Deletion was not restricted to the project library.");
        second.Delete(copied);
        Require(second.List().Count==0 && library.List().Count==1,"Deleting the copy affected the original project.");
    }

    private static void Layout(MainWindow w)
    {
        w.Surface.Measure(new Size(1440,840));
        w.Surface.Arrange(new Rect(0,0,1440,840));
        w.Surface.UpdateLayout();
        w.CanvasView.Fit();
        w.Surface.UpdateLayout();
    }

    private static void CheckPixels(BitmapSource source)
    {
        var image = new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        var stride = image.PixelWidth*4;
        var pixels = new byte[stride*image.PixelHeight];
        image.CopyPixels(pixels,stride,0);
        var colors = new HashSet<uint>();
        for (var y=0;y<image.PixelHeight;y+=3)
            for (var x=0;x<image.PixelWidth;x+=3)
                colors.Add(BitConverter.ToUInt32(pixels,y*stride+x*4));
        Require(colors.Count > 24,"Image was blank or nearly uniform.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}

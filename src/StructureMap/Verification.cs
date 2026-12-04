using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using StructureMap.Core;

namespace StructureMap;

internal static partial class Verification
{
    public static void VerifyLanguage(string locale,string output)
    {
        Require(UiStrings.Language==locale,$"Expected {locale}, got {UiStrings.Language}.");
        var expected=locale switch
        {
            "en-US"=>("Project library","Language","Asset loading and rendering","New Port table","### Connections"),
            "ja-JP"=>("プロジェクトライブラリ","言語","リソースの読み込みと描画","ポート表を新規作成","### 接続一覧"),
            "zh-CN"=>("项目库","语言","资源加载与渲染","新建接口表","### 连线清单"),
            _=>throw new ArgumentException(locale)
        };
        Directory.CreateDirectory(output);
        var picker=new ProjectPicker(new ProjectLibrary(output),reloadLanguage:true);
        Require(picker.Title==expected.Item1,"Project picker is not localized.");
        var window=new MainWindow(confirmClose:false);
        Layout(window);
        var canvas=window.CanvasView;
        Require(window.LanguageButton.ToolTip as string==expected.Item2,"XAML language control is not localized.");
        Require(Equals(window.SnapCheck.Content,UiStrings.T("网格吸附")) &&
                Equals(window.AutoAlignCheck.Content,UiStrings.T("自动对齐")) &&
                Equals(window.AlignButton.Content,UiStrings.T("对齐与分布")),"Missing localized layout controls.");
        window.Surface.Measure(new Size(470,740));
        window.Surface.Arrange(new Rect(0,0,470,740));
        window.Surface.UpdateLayout();
        foreach(var button in new FrameworkElement[]{window.SnapCheck,window.AutoAlignCheck,window.AlignButton})
        {
            var left=button.TranslatePoint(new Point(0,0),window.Surface).X;
            Require(left>=0 && button.ActualWidth>10 && left+button.ActualWidth<=470,
                "Layout toolbar is clipped at a split-window width.");
        }
        Layout(window);
        var sample=Sample.Create();
        Require(sample.Title==expected.Item3,"The built-in sample is not localized.");
        var menu=canvas.BuildCanvasMenu(canvas.ToScreen(new(1920,950)));
        Require(menu?.Items.OfType<MenuItem>().Any(item=>Equals(item.Header,expected.Item4))==true,"The canvas creation menu is not localized.");
        var fixedTitle="既存の名前 · 中文 · user's title";
        sample.Title=fixedTitle;
        sample.Pages[0].Nodes[0].Notes="User text is unchanged: 用户内容 / 日本語";
        var saved=Path.Combine(output,"roundtrip.structmap");
        DocumentFile.Write(saved,sample);
        var roundtrip=DocumentFile.Read(saved);
        Require(roundtrip.Title==fixedTitle && roundtrip.Pages[0].Nodes[0].Notes==sample.Pages[0].Nodes[0].Notes,
            "Changing UI language altered authored text.");
        string export=DiscussionExport.Build(roundtrip);
        Require(export.Contains(expected.Item5,StringComparison.Ordinal) && export.Contains("flowchart TD",StringComparison.Ordinal),
            "Discussion export headings or diagram are missing.");
        File.WriteAllText(Path.Combine(output,"Discussion.md"),export);
        var view=new RenderTargetBitmap(1440,840,96,96,PixelFormats.Pbgra32);
        view.Render(window.Surface);
        DiagramExport.SavePng(Path.Combine(output,"localized.png"),view);
        File.WriteAllText(Path.Combine(output,"language.txt"),$"PASS {locale}: picker, XAML, context menu, sample, Markdown, document round trip; StructureMap {MainWindow.BuildVersion}");
    }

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
        VerifyAlignment();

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
        VerifyLiveEditing(output);
        VerifyNestedDemo(output);
        VerifyInterfaceRows(output);
        VerifyJunctions(output);
        VerifyPortPair(Path.Combine(output,"Cycles.structmap"),Path.Combine(output,"EEVEE.structmap"),output);
        VerifyContextTools(output);
        VerifyRectangleTableFlow(output);
        VerifyDiscussionAndViewport(output);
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
            "PASS: two-axis guides, Alt bypass, visible-grid resize, manual alignment and equal edge gaps",
            "PASS: UTF-8 document round trip and cascade deletion",
            "PASS: SVG connectors, arrowheads and labels",
            "PASS: nonblank PNG and editor preview",
            "PASS: Direct2D hardware-only render target draws and resizes",
            "PASS: portable library, unsaved session, reopen and batch export",
            "PASS: scoped live routing, rejection of stale writes, undo/redo, close and reopen of independent diagrams",
            "PASS: both documented Blender plans apply one change per edit; descendant graph links persist and survive selective JSON export",
            "PASS: table rows receive independent edges; row direction, anchors and round-trip geometry are correct",
            "PASS: split preserves both endpoint bindings, shares color, and only matched interface inputs are marked as mergers",
            "PASS: the two Blender table pairs reserve separate departure, cross-gap and arrival rails",
            "PASS: context creation at pointer, typed interface-to-new-node wiring and undo, one-shot linking, snap-preserved group movement and version surfaces",
            "PASS: AI text retains every descendant and explicit edge endpoint; image export is a clipped snapshot of the active canvas"
        ]);
    }

    private static void VerifyDiscussionAndViewport(string output)
    {
        var project=DocumentFile.Read(Path.Combine(output,"Cycles.structmap"));
        var library=new ProjectLibrary(output);
        var root=project.Pages[0];
        var (aiFolder,count)=DiagramExport.WriteBatch(library,project,[],ExportFormats.Discussion);
        var exported=Directory.GetFiles(aiFolder,"*.md").Single();
        var text=File.ReadAllText(exported);
        int NumberOf(string pattern) => System.Text.RegularExpressions.Regex.Matches(text,pattern,
            System.Text.RegularExpressions.RegexOptions.Multiline).Count;
        Require(count==1 && NumberOf("^## P[0-9]+ ·")==project.Pages.Count &&
            NumberOf("^#### P[0-9]+\\.N[0-9]+ ·")==project.Pages.Sum(p=>p.Nodes.Count) &&
            NumberOf("^- P[0-9]+\\.E[0-9]+：")==project.Pages.Sum(p=>p.Edges.Count) &&
            text.Contains(".I02 → ") && text.Contains("由 P") &&
            File.ReadAllBytes(exported)[0]!=0xef,"AI export lost page, node, edge, port, or child information.");

        var frame=DiagramDocument.Empty();
        var page=frame.Pages[0];
        var visible=new DiagramNode { Title="画面内节点",X=0,Y=0 };
        page.Nodes.Add(visible);
        page.Nodes.Add(new() { Title="视野外节点",X=2800,Y=600 });
        var child=frame.AddChild(page,visible.Id,Guid.NewGuid(),"藏在子图内");
        child.Nodes.Add(new() { Title="未展开节点",X=0,Y=0 });
        var host=new MainWindow(confirmClose:false);
        host.SetDocument(frame,null);
        Layout(host);
        var canvas=host.CanvasView;
        canvas.ZoomAt(1/canvas.Zoom,canvas.CenterScreen);
        canvas.FocusNode(visible.Id);
        var (viewFolder,views)=DiagramExport.WriteBatch(library,frame,frame.Pages.Select(x=>x.Id).ToArray(),
            ExportFormats.ViewPng|ExportFormats.ViewSvg,canvas);
        var svg=File.ReadAllText(Directory.GetFiles(viewFolder,"*.svg").Single());
        Require(views==2 && svg.Contains("画面内节点") && !svg.Contains("视野外节点") &&
            !svg.Contains("未展开节点") && svg.Contains("overflow=\"hidden\""),"Viewport image exposed an offscreen or nested node.");
        using var stream=File.OpenRead(Directory.GetFiles(viewFolder,"*.png").Single());
        var png=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Require(Math.Abs((double)png.PixelWidth/png.PixelHeight-canvas.ActualWidth/canvas.ActualHeight)<.01,
            "PNG did not preserve the current viewport aspect ratio.");
    }

    private static void VerifyContextTools(string output)
    {
        var w=new MainWindow(confirmClose:false);
        var doc=DiagramDocument.Empty();
        w.SetDocument(doc,null);
        Layout(w);
        var c=w.CanvasView;
        var p=doc.Pages[0];
        Require(w.Title.Contains($"StructureMap v{MainWindow.BuildVersion}") &&
            Equals(w.BuildVersionButton.Content,$"v{MainWindow.BuildVersion}") &&
            typeof(MainWindow).Assembly.GetManifestResourceNames().Contains("StructureMap.ChangeLog.md"),
            "Version missing on the status bar, title or history.");

        static void Pick(System.Windows.Controls.ItemsControl? menu,string title)
        {
            var item=menu?.Items.OfType<MenuItem>().SingleOrDefault(i=>Equals(i.Header,title));
            Require(item is { IsEnabled:true },"Missing or disabled menu command: "+title);
            item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        var empty=c.BuildCanvasMenu(c.ToScreen(new(333,120)))!;
        var direct=empty.Items.OfType<MenuItem>().ToArray();
        Require(direct.Length==7 && direct.Take(3).Select(x=>x.Header).SequenceEqual(new object[]{"新建文本框","新建接口表","新建备注"}) &&
            direct.Single(x=>Equals(x.Header,"更多节点类型")).Items.Count==5 &&
            direct.Single(x=>Equals(x.Header,"画布标记")).Items.Count==2 &&
            direct.Single(x=>Equals(x.Header,"图页与视图")).Items.Count==2,
            "The empty menu must prioritize three common choices and keep specialized and page commands grouped.");
        empty.Measure(new Size(360,600));
        empty.Arrange(new Rect(empty.DesiredSize));
        empty.UpdateLayout();
        int menuWidth=(int)Math.Ceiling(empty.ActualWidth),menuHeight=(int)Math.Ceiling(empty.ActualHeight);
        Require(menuWidth>120 && menuHeight>130 && menuHeight<300,"The creation menu did not lay out at compact size.");
        var menuView=new RenderTargetBitmap(menuWidth,menuHeight,96,96,PixelFormats.Pbgra32);
        menuView.Render(empty);
        DiagramExport.SavePng(Path.Combine(output,"画布创建菜单.png"),menuView);
        Pick(empty,"新建接口表");
        var table=p.Nodes.Single();
        Require(table.Kind==NodeKind.InterfaceTable && (table.Bounds.Center-new Pt(333,120)).Length<.001 && table.Interfaces.Count==3 &&
            !PortLayout.Rows(table,table.Bounds).Any(),"A new table needs three unassigned rows and no imposed ports.");
        MenuItem RowMenu(int i) => c.BuildCanvasMenu(c.ToScreen(new(table.X+45,table.Y+PortLayout.HeaderFor(table)+(i+.5)*PortLayout.RowHeight)))!
            .Items.OfType<MenuItem>().Single(item=>Equals(item.Header,"本行端口"));
        Pick(RowMenu(0),"左端口");
        Pick(RowMenu(1),"右端口");
        Pick(RowMenu(2),"左右端口");
        Require(table.Interfaces[0].Direction==InterfaceDirection.Input && table.Interfaces[1].Direction==InterfaceDirection.Output &&
            table.Interfaces[2].Direction==InterfaceDirection.Both,"Node menu did not configure row sides explicitly.");
        var rows=PortLayout.Rows(table,table.Bounds).ToArray();
        var outPort=rows.First(port=>port.Side==Side.Right);
        Require(GraphPainter.BodyPorts(table.Kind).Count==0 && rows.Length==4 &&
            GraphPainter.BodyPorts(NodeKind.Process).Count==8,"Tables should expose only their row sockets.");
        var resizeAt=GraphCanvas.ResizePoint(table.Bounds,table.Kind);
        Require(GraphPainter.SocketInk(rows.First(port=>port.Side==Side.Left))!=GraphPainter.SocketInk(outPort) &&
            rows.All(port=>(Routing.Anchor(table.Bounds,port)-resizeAt).Length>18),
            "Colored input/output sockets must be visibly separate from the resize grip.");
        Require(c.BeginPrimary(c.ToScreen(Routing.Anchor(table.Bounds,Side.Top)),false) && c.Draft is null,
            "The old invisible top socket still intercepts table dragging.");
        c.CancelGesture();
        var oldWidth=table.Width;
        var grip=c.ToScreen(GraphCanvas.ResizePoint(table.Bounds,table.Kind));
        Require(c.BeginPrimary(grip,false),"Table resize grip was not available.");
        c.EndPointer(grip+new Pt(16,0));
        Require(table.Width>oldWidth && c.Draft is null,"The resize grip did not resize independently of ports.");
        var originalZoom=c.Zoom;
        var zoomPivot=c.ToScreen(GraphCanvas.ResizePoint(table.Bounds,table.Kind));
        c.ZoomAt(4/c.Zoom,zoomPivot);
        var gripCorner=c.ToScreen(GraphCanvas.ResizePoint(table.Bounds,table.Kind)+new Pt(4,4));
        var widthBeforeZoomDrag=table.Width;
        Require(c.BeginPrimary(gripCorner,false) && c.Draft is null,"The visible grip corner stopped working at high zoom.");
        c.EndPointer(gripCorner+new Pt(48,0));
        Require(table.Width>widthBeforeZoomDrag,"Dragging the visible grip corner did not resize the table.");
        var socketRim=c.ToScreen(Routing.Anchor(table.Bounds,outPort)+new Pt(GraphPainter.SocketRadius-.3,0));
        Require(c.BeginPrimary(socketRim,false) && c.Draft is not null,"The visible socket rim stopped working at high zoom.");
        c.CancelGesture();
        c.ZoomAt(originalZoom/c.Zoom,zoomPivot);
        Require(!c.BeginPrimary(c.ToScreen(new(table.X+25,table.Y+31)),false,2) && c.InlineInput?.Text==table.Title,
            "Double clicking a title did not open an inline editor.");
        c.InlineInput!.Text="画布内标题";
        c.FinishInlineEdit(true);
        var row=table.Interfaces[1];
        var rowId=row.Id;
        Require(!c.BeginPrimary(c.ToScreen(new(GraphPainter.RowNameX(table)+10,table.Y+PortLayout.HeaderFor(table)+1.5*PortLayout.RowHeight)),false,2) &&
            c.InlineInput?.Text==row.Name,"Double clicking an interface name did not edit its row.");
        c.InlineInput!.Text="改名后的输出";
        c.FinishInlineEdit(true);
        Pick(c.BuildCanvasMenu(c.ToScreen(new(table.X+20,table.Y+38))),"编辑摘要");
        c.InlineInput!.Text="不应保存";
        c.FinishInlineEdit(false);
        Require(table.Detail.Length==0 && table.Title=="画布内标题" && row.Name=="改名后的输出" && row.Id==rowId,
            "Inline edits or cancellation touched the wrong field.");
        var layer=new DrawingVisual();
        using (var graphics=layer.RenderOpen()) c.DrawSurface(graphics,includeTools:true);
        var preview=new RenderTargetBitmap((int)Math.Ceiling(c.ActualWidth),(int)Math.Ceiling(c.ActualHeight),96,96,PixelFormats.Pbgra32);
        preview.Render(layer);
        DiagramExport.SavePng(Path.Combine(output,"接口表画布.png"),preview);
        Pick(c.BuildCanvasMenu(c.ToScreen(Routing.Anchor(table.Bounds,outPort))),"从这个接口连线");
        Pick(c.BuildCanvasMenu(c.ToScreen(new(900,120))),"接入接口表");
        var wire=p.Edges.Single();
        var target=p.Nodes.Single(n=>n.Id!=table.Id);
        Require(wire.FromRowId==outPort.RowId && wire.ToRowId==target.Interfaces[0].Id &&
            (target.Bounds.Center-new Pt(900,120)).Length<.001 && c.Mode==Tool.Select,"Quick wire did not preserve actual sockets or return to selection.");
        w.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(c.Page!.Nodes.Count==1 && c.Page.Edges.Count==0,"Create and wire were not undone together.");
        w.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(c.Page.Nodes.Count==2 && c.Page.Edges.Count==1,"Could not restore create and wire together.");
        var route=GraphPainter.Routes(c.Page).Single();
        Pick(c.BuildCanvasMenu(c.ToScreen(route.Path.LabelPosition())),"在线上插入分流点");
        Require(c.Page.Nodes.Any(n=>n.Kind==NodeKind.Junction) && c.Page.Edges.Count==2,"Right-clicking a line did not split it.");

        var group=DiagramDocument.Empty();
        var left=new DiagramNode { X=3,Y=5 };
        var right=new DiagramNode { X=257,Y=9 };
        group.Pages[0].Nodes.AddRange([left,right]);
        w.SetDocument(group,null);
        c.Snap=true;
        c.SelectNodes([left.Id,right.Id]);
        var start=c.ToScreen(left.Bounds.Center);
        Require(c.BeginPrimary(start,false),"Could not select drag group.");
        c.EndPointer(start+new Pt(2,1));
        Require(left.X==3 && left.Y==5,"A tiny click dragged the node.");
        Require(c.BeginPrimary(start,false),"Could not drag retained selection.");
        c.EndPointer(start+new Pt(22,19));
        Require(left.X!=3 && right.X-left.X==254 && right.Y-left.Y==4 &&
            left.X%GraphCanvas.GridStep==0 && left.Y%GraphCanvas.GridStep==0,
            "Snapping broke the relative offsets of the selected nodes.");
        double movedRightY=right.Y;
        Require(c.Arrange(NodeLayout.Top)&&right.Y==left.Y,"Manual alignment did not apply in the editor.");
        w.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(c.Page!.Nodes.Single(n=>n.Id==right.Id).Y==movedRightY,"Undo did not restore manual alignment.");
    }

    private static void VerifyRectangleTableFlow(string output)
    {
        var w=new MainWindow(confirmClose:false);
        w.SetDocument(DiagramDocument.Empty(),null);
        Layout(w);
        var c=w.CanvasView;
        var page=c.Page!;
        c.Snap=false;
        c.ZoomAt(1/c.Zoom,c.CenterScreen);
        DiagramNode Draw(Pt a,Pt b)
        {
            w.RectangleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(c.Mode==Tool.Rectangle && c.BeginPrimary(a,false),"The left rectangle tool did not start a drag.");
            var count=page.Nodes.Count;
            c.MovePointer(b);
            Require(c.RectangleDraft is not null && page.Nodes.Count==count,"The rectangle did not preview before commit.");
            c.EndPointer(b);
            var n=page.Nodes[^1];
            var expected=Box.Between(c.ToWorld(a),c.ToWorld(b));
            Require(c.Mode==Tool.Select && n.Kind==NodeKind.TextBox && n.Title=="" &&
                (n.Bounds.Center-expected.Center).Length<.001 && n.Width==expected.Width &&
                c.ShowsResize(n.Id) && !c.ShowsBodyPorts(n.Id),"Drag should create a blank, sized text box with true resize handles.");
            return n;
        }
        MenuItem Pick(ItemsControl menu,string label)
        {
            var item=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,label));
            if (!item.HasItems) item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            return item;
        }
        var a=Draw(new(105,105),new(305,212));
        var b=Draw(new(645,259),new(457,160));
        c.SelectNodes([a.Id]);
        var anchor=new Pt(a.Bounds.Right,a.Bounds.Bottom);
        var topLeft=c.ToScreen(new(a.X,a.Y));
        Require(c.BeginPrimary(topLeft,false),"Top-left grip did not start.");
        c.EndPointer(topLeft-new Pt(21,18));
        Require(new Pt(a.Bounds.Right,a.Bounds.Bottom)==anchor && a.Width>200,"Corner resize must preserve the opposite corner.");
        var from=c.ToScreen(a.Bounds.Center);
        Pick(c.BuildCanvasMenu(from)!,"连接到另一个节点");
        var to=c.ToScreen(b.Bounds.Center);
        c.MovePointer(to);
        Require(c.Draft is { } guide && (guide.Start-a.Bounds.Center).Length<.001 &&
            (guide.End-b.Bounds.Center).Length<.001,"Connection preview did not follow the pointer as a single line.");
        c.BeginPrimary(to,false);
        var existing=page.Edges.Single();
        Require(existing.From==a.Id && existing.To==b.Id && c.Mode==Tool.Select,"Clicking the target did not finish the link.");

        Pick(Pick(c.BuildCanvasMenu(from)!,"转换"),"表格");
        Require(a.Kind==NodeKind.InterfaceTable && a.PlainTable && page.Edges.Single().Id==existing.Id &&
            !PortLayout.Rows(a,a.Bounds).Any(),"Conversion must keep the original link and start without imposed ports.");
        Pt Cell(int row,int col) => c.ToScreen(GraphPainter.CellBox(a,a.Bounds,row,col).Center);
        Pick(Pick(c.BuildCanvasMenu(Cell(0,0))!,"表格结构"),"右侧添加一列");
        Pick(Pick(c.BuildCanvasMenu(Cell(0,0))!,"表格结构"),"末尾添加一行");
        Pick(Pick(c.BuildCanvasMenu(Cell(1,1))!,"本行端口"),"左右端口");
        Pick(Pick(c.BuildCanvasMenu(Cell(1,1))!,"本列端口"),"上下端口");
        Require(a.Interfaces.Count==4 && a.Columns?.Count==2 && PortLayout.Rows(a,a.Bounds).Count()==4,
            "Only the chosen row and column should have sockets.");
        c.BeginPrimary(Cell(1,1),false,2);
        Require(c.InlineInput?.Text=="","Cell is not editable in place.");
        c.InlineInput!.Text="第二列";
        c.FinishInlineEdit(true);
        var top=PortLayout.Rows(a,a.Bounds).Single(p=>p.Side==Side.Top);
        var topAt=c.ToScreen(Routing.Anchor(a.Bounds,top));
        Require(c.BeginPrimary(topAt,false),"Could not start from a column port.");
        c.EndPointer(to);
        var extra=page.Edges[^1];
        Require(extra.From==a.Id && extra.FromSide==Side.Top && extra.FromRowId==a.Columns![1].Id,
            "Column port position incorrectly changed the connection direction.");
        var saved=Path.Combine(output,"画布流程验证.structmap");
        DocumentFile.Write(saved,new DiagramDocument { Pages=[page] });
        var loaded=DocumentFile.Read(saved);
        Require(loaded.Pages[0].Edges[^1].FromRowId==extra.FromRowId &&
            loaded.Pages[0].Nodes[0].Interfaces[1].Cells?[0]=="第二列" &&
            DiscussionExport.Build(loaded).Contains(".C02.Top"),"Column connections and cells did not survive saving and AI export.");
        var link=GraphPainter.Routes(page).Single(r=>r.Edge.Id==extra.Id);
        Pick(c.BuildCanvasMenu(c.ToScreen(link.Path.LabelPosition()))!,"断开这条连线");
        Require(page.Nodes.Count==2 && page.Edges.Single().Id==existing.Id,"Disconnect must leave other links and both nodes intact.");
        w.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(c.Page!.Edges.Any(e=>e.Id==extra.Id),"Undo did not restore the disconnected line.");
        c.SelectNodes([a.Id]);
        var capture=new RenderTargetBitmap((int)w.Surface.ActualWidth,(int)w.Surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        capture.Render(w.Surface);
        DiagramExport.SavePng(Path.Combine(output,"左侧工具与表格.png"),capture);
        File.WriteAllText(Path.Combine(output,"rectangle-table.txt"),"PASS: left drag tool, blank text box, corner resize, click-to-connect, per-edge disconnect and undo, conversion preserving links, cell edit, row/column ports, saved and AI exports.");
    }

    internal static void VerifyPortPair(string left,string right,string output)
    {
        var report = new List<string>();
        Verify(left,"准备场景与加速结构","积分器追踪光路","Cycles");
        Verify(right,"不透明可见性与材质","解算直接光与间接光","EEVEE");
        File.WriteAllLines(Path.Combine(output,"port-pair.txt"),report);

        void Verify(string path,string from,string to,string engine)
        {
            var page = DocumentFile.Read(path).Pages[0];
            var source = page.Nodes.Single(n=>n.Title==from);
            var target = page.Nodes.Single(n=>n.Title==to);
            var links = GraphPainter.Routes(page).Where(r=>r.Edge.From==source.Id && r.Edge.To==target.Id).ToArray();
            Require(links.Length==2 && links.All(r=>r.CommonStem is null && r.Path.Points.Length==6),
                engine+" did not allocate independent tracks.");
            var a=links[0].Path.Points;
            var b=links[1].Path.Points;
            var outgoing=Math.Abs(a[1].X-b[1].X);
            var transit=Math.Abs(a[2].Y-b[2].Y);
            var incoming=Math.Abs(a[^2].X-b[^2].X);
            Require(new[]{outgoing,transit,incoming}.All(v=>v>=Routing.PortChannelPitch-.02),
                engine+" has insufficient separation at an endpoint rail or intermediate track.");
            Require(!Enumerable.Range(1,5).Any(i=>Enumerable.Range(1,5).Any(j=>
                Routing.AxisOverlap(a[i-1],a[i],b[j-1],b[j],.25)>.1 || Crosses(a[i-1],a[i],b[j-1],b[j]))),
                engine+" contains overlapping or crossing independent signals.");
            foreach (var link in links)
            {
                var e=link.Edge;
                Require(link.Path.Points[0]==Routing.Anchor(source.Bounds,PortLayout.Resolve(source,source.Bounds,e.FromRowId,e.FromSide,e.FromOffset)) &&
                    link.Path.Points[^1]==Routing.Anchor(target.Bounds,PortLayout.Resolve(target,target.Bounds,e.ToRowId,e.ToSide,e.ToOffset)),
                    engine+" no longer reaches the original sockets.");
            }
            report.Add($"{engine}: separate rails at departure {outgoing:0.##}, between cards {transit:0.##}, at arrival {incoming:0.##}; exact ports unchanged.");
        }

        static bool Crosses(Pt a,Pt b,Pt c,Pt d)
        {
            if (Math.Abs(a.X-b.X)<.05 && Math.Abs(c.Y-d.Y)<.05)
                return a.X>=Math.Min(c.X,d.X) && a.X<=Math.Max(c.X,d.X) &&
                    c.Y>=Math.Min(a.Y,b.Y) && c.Y<=Math.Max(a.Y,b.Y);
            if (Math.Abs(a.Y-b.Y)<.05 && Math.Abs(c.X-d.X)<.05)
                return c.X>=Math.Min(a.X,b.X) && c.X<=Math.Max(a.X,b.X) &&
                    a.Y>=Math.Min(c.Y,d.Y) && a.Y<=Math.Max(c.Y,d.Y);
            return false;
        }
    }

    private static void VerifyJunctions(string output)
    {
        var doc=DiagramDocument.Empty();
        var page=doc.Pages[0];
        var a=new DiagramNode { X=0,Y=0 };
        var b=new DiagramNode { X=512,Y=220 };
        var c=new DiagramNode { X=0,Y=100 };
        var d=new DiagramNode { X=512,Y=320 };
        page.Nodes.AddRange([a,b,c,d]);
        var main=page.Connect(a.Id,b.Id,Side.Right,Side.Left);
        var independent=page.Connect(c.Id,d.Id,Side.Right,Side.Left);
        var paths=GraphPainter.Routes(page);
        Require(paths.All(p=>p.CommonStem is null) && paths[0].ColorIndex!=paths[1].ColorIndex,"Independent lines share a color or merge marker.");
        var p1=paths[0].Path.Points; var p2=paths[1].Path.Points;
        Require(!Enumerable.Range(1,p1.Length-1).Any(i=>Enumerable.Range(1,p2.Length-1)
            .Any(j=>Routing.AxisOverlap(p1[i-1],p1[i],p2[j-1],p2[j])>5)),"Independent lines occupy the same track.");
        b.Kind=NodeKind.InterfaceTable;
        var target=new InterfaceRow { Name="共同输入",Direction=InterfaceDirection.Input };
        b.Interfaces.Add(target);
        main.ToRowId=target.Id;
        var rootColor=GraphPainter.Routes(page)[0].ColorIndex;
        var initial=GraphPainter.Routes(page).First(p=>p.Edge.Id==main.Id);
        var at=Routing.ClosestOnPath(initial.Path,initial.Path.LabelPosition());
        var child=page.InsertJunction(main.Id,Guid.NewGuid(),Guid.NewGuid(),at);
        var branch=page.Connect(child.Id,d.Id);
        var same=page.Connect(c.Id,b.Id,Side.Right,Side.Left);
        same.ToRowId=target.Id;
        var result=GraphPainter.Routes(page);
        Require(result.Count(x=>x.Edge.From==child.Id)==2 && result.First(x=>x.Edge==branch).ColorIndex==rootColor,
            "Split did not preserve both branches and their common source color.");
        Require(result.Count(x=>x.CommonStem is not null)==1 &&
            result.Any(x=>x.Edge.From==child.Id && x.Edge.ToRowId==target.Id) &&
            result.All(x=>x.CommonStem is null || x.Edge.ToRowId==target.Id),
            "Shared tail was marked on an unrelated port or the split lost the original endpoint.");
        DocumentFile.Validate(DocumentFile.Decode(DocumentFile.Encode(doc)));
        DiagramExport.Write(Path.Combine(output,"分流_汇流与双色走线.svg"),page,true);
    }

    private static void VerifyInterfaceRows(string output)
    {
        var doc = DiagramDocument.Empty();
        var page = doc.Pages[0];
        var a = new DiagramNode { Kind=NodeKind.InterfaceTable, Width=240 };
        var b = new DiagramNode { Kind=NodeKind.InterfaceTable, X=440, Width=240 };
        page.Nodes.Add(a); page.Nodes.Add(b);
        var from = Guid.NewGuid();
        var to = Guid.NewGuid();
        LiveEdits.Apply(doc,new("addPort",PageId:page.Id,Id:a.Id,Title:"G-buffer",RowId:from,PortDirection:InterfaceDirection.Output));
        LiveEdits.Apply(doc,new("addPort",PageId:page.Id,Id:b.Id,Title:"先放一个普通输入",RowId:Guid.NewGuid()));
        LiveEdits.Apply(doc,new("addPort",PageId:page.Id,Id:b.Id,Title:"G-buffer",RowId:to,PortDirection:InterfaceDirection.Input));
        var w = new MainWindow(confirmClose:false);
        w.SetDocument(doc,null);
        Layout(w);
        var ca = w.CanvasView;
        var fromPoint = Routing.Anchor(a.Bounds,PortLayout.Resolve(a,a.Bounds,from,Side.Right,.5));
        var toPoint = Routing.Anchor(b.Bounds,PortLayout.Resolve(b,b.Bounds,to,Side.Left,.5));
        Require(ca.BeginPrimary(ca.ToScreen(fromPoint),false),"Could not start on the row-level output anchor.");
        ca.EndPointer(ca.ToScreen(toPoint));
        var e = page.Edges.Single();
        var routed = GraphPainter.Routes(page).Single().Path.Points;
        Require(e.FromRowId == from && e.ToRowId == to && routed[0] == fromPoint && routed[^1] == toPoint,
            "Mouse-free canvas simulation did not pair or route the exact table rows.");
        LiveEdits.Apply(doc,new("setPort",PageId:page.Id,Id:b.Id,RowId:to,Title:"材质和法线"));
        var again = DocumentFile.Decode(DocumentFile.Encode(doc)).Pages[0];
        Require(again.Edges[0].ToRowId == to && GraphPainter.Routes(again)[0].Path.Points[^1] == toPoint,
            "Renaming the row or saving changed the edge's endpoint.");
        DiagramExport.Write(Path.Combine(output,"接口行与连线.svg"),page,true);
        LiveEdits.Apply(doc,new("removePort",PageId:page.Id,Id:a.Id,RowId:from));
        Require(page.Edges.Count == 1 && page.Edges[0].FromRowId is null,"Removing a row silently deleted its edge.");
        DocumentFile.Validate(doc);
    }

    private static void VerifyNestedDemo(string output)
    {
        var docs = BlenderDemo.Engines.Select(BlenderDemo.Blank).ToArray();
        var plan = BlenderDemo.Build(docs.Select(d=>d.Pages[0].Id).ToArray());
        foreach (var step in plan.Steps) LiveEdits.Apply(docs[step.Side],step.Edit);
        for (var side=0;side<docs.Length;side++)
        {
            var doc = docs[side];
            DocumentFile.Validate(doc);
            var parent = doc.Pages.First(p=>doc.ParentOf(p.Id) is not null && p.Nodes.Any(n=>n.ChildPageId.HasValue));
            Require(doc.ParentOf(parent.Nodes.First(n=>n.ChildPageId.HasValue).ChildPageId!.Value)?.Page == parent,
                "Grandchild is not attached to the intermediate page.");
            var root = doc.Pages[0];
            var library = new ProjectLibrary(output);
            var (folder,_) = DiagramExport.WriteBatch(library,doc,[root.Id],ExportFormats.Json);
            Require(DocumentFile.Read(Path.Combine(folder,"项目数据.json")).Pages.Count == doc.Pages.Count,
                "Export excluded a required descendant.");
            DocumentFile.Write(Path.Combine(output,BlenderDemo.Engines[side]+".structmap"),doc);
            var childNode = parent.Nodes.First(n=>n.ChildPageId.HasValue);
            var savedChild = childNode.ChildPageId;
            childNode.ChildPageId = root.Id;
            try { DocumentFile.Validate(doc); throw new Exception("Cycle was accepted."); }
            catch (InvalidDataException) { }
            finally { childNode.ChildPageId = savedChild; }
        }
    }

    internal static async Task VerifyPacing(string output)
    {
        Directory.CreateDirectory(output);
        var left = new MainWindow(confirmClose:false,hardwareCanvas:true);
        var right = new MainWindow(confirmClose:false,hardwareCanvas:true);
        left.SetDocument(BlenderDemo.Blank("Cycles"),null);
        right.SetDocument(BlenderDemo.Blank("EEVEE"),null);
        left.EnableLive(true); right.EnableLive(true);
        var session = new BlenderDemoSession(left,right);
        MainWindow.Tile(left,right);
        left.Show(); right.Show();
        try
        {
            await Task.Delay(350);
            Require(session.Completed == 0 && left.CanvasView.Page!.Nodes.Count == 0 &&
                right.CanvasView.Page!.Nodes.Count == 0,"The demo started without being asked.");
            var shown = new List<double>();
            left.CanvasView.MotionFrameSeen += shown.Add;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var first = session.Next();
            await session.Next();
            await first;
            Require(shown.Count(t=>t > 0 && t < 1) >= 3 && shown.Contains(1) && watch.ElapsedMilliseconds >= 1750,
                "A motion did not reach intermediate and final Direct2D frames or the final frame was not held.");
            await Task.Delay(350);
            Require(session.Completed == 1 && left.CanvasView.Page!.Nodes.Count == 1 &&
                right.CanvasView.Page!.Nodes.Count == 0,"A single advance unintentionally applied multiple changes.");
            await session.Next();
            Require(session.Completed == 2 && right.CanvasView.Page!.Nodes.Count == 1,"The next click did not advance the other window.");
            var target = left.DemoTarget;
            var root = left.CanvasView.Page!;
            var owner = root.Nodes[0];
            var second = Guid.NewGuid();
            Require(MainWindow.DispatchLive(new("addNode",target.Document,target.Page,second,Title:"下游",X:0,Y:104)).Ok,
                "Could not create the downstream test node.");
            var arrow = Guid.NewGuid();
            var partialEdge = false;
            left.CanvasView.MotionFrameSeen += _ =>
            {
                var fraction = left.CanvasView.EdgeReveal(arrow);
                partialEdge |= fraction is > 0 and < 1;
            };
            Require((await MainWindow.DispatchLiveAsync(new("connect",target.Document,target.Page,arrow,
                From:owner.Id,To:second),CancellationToken.None)).Ok && partialEdge,"The edge did not grow across frames.");
            var middle = false;
            left.CanvasView.MotionFrameSeen += _ =>
            {
                var x = left.CanvasView.MovingNode?.Bounds.X;
                middle |= x is > 0 and < 45;
            };
            Require((await MainWindow.DispatchLiveAsync(new("moveNode",target.Document,target.Page,second,X:45,Y:104),
                CancellationToken.None)).Ok && middle,"The node did not move across intermediate frames.");
            var childId = Guid.NewGuid();
            Require(MainWindow.DispatchLive(new("addChild",target.Document,target.Page,owner.Id,ChildPageId:childId)).Ok,
                "Could not create a nested page.");
            left.CanvasView.BeginPrimary(left.CanvasView.ToScreen(owner.Bounds.Center),false,2);
            await Task.Delay(620);
            Require(left.CanvasView.Page?.Id == childId && left.ParentPageButton.Visibility == Visibility.Visible,
                "Double-click did not zoom into the child page.");
            left.ParentPageButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(left.CanvasView.Page?.Id == root.Id,"The return button did not return to the parent.");
            var queue = new EditQueue();
            queue.SetPaused(true);
            var jobA = Guid.NewGuid();
            var table = Guid.NewGuid();
            var jobB = Guid.NewGuid();
            var a = new LiveEdit("enqueue",Id:jobA,Change:new("addNode",target.Document,root.Id,table,
                Kind:NodeKind.InterfaceTable,Title:"缓冲",X:0,Y:218));
            var b = new LiveEdit("enqueue",Id:jobB,Change:new("addPort",target.Document,root.Id,table,Title:"颜色",
                RowId:Guid.NewGuid(),PortDirection:InterfaceDirection.Output));
            Require((await queue.Handle(a,CancellationToken.None)).Ok &&
                (await queue.Handle(b,CancellationToken.None)).Ok &&
                (await queue.Handle(a,CancellationToken.None)).Ok && root.Nodes.All(n=>n.Id != table),
                "The paused queue changed the graph while accepting instructions.");
            var rowStartedAfterNode = false;
            left.CanvasView.MotionFrameSeen += _ =>
            {
                if (root.Nodes.FirstOrDefault(n=>n.Id == table) is { Interfaces.Count:1 } n)
                {
                    var reveal = left.CanvasView.PortReveal(table,n.Interfaces[0].Id);
                    rowStartedAfterNode |= reveal is > 0 and < 1;
                }
            };
            queue.SetPaused(false);
            var until = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < until)
            {
                var snapshot = System.Text.Json.JsonSerializer.SerializeToElement(
                    (await queue.Handle(new("queueStatus"),CancellationToken.None)).Result);
                if (snapshot.GetProperty("completed").GetInt32() == 2) break;
                await Task.Delay(100);
            }
            Require(root.Nodes.Single(n=>n.Id==table).Interfaces.Count == 1 && rowStartedAfterNode,"FIFO queue did not present the row after its table.");
            File.WriteAllText(Path.Combine(output,"pacing.txt"),$"PASS: startup paused, one action per click, {shown.Count} Direct2D frames sampled, intermediate node/edge/move frames, animated child navigation and parent return.");
            var canvas=left.CanvasView;
            var targetTable=root.Nodes.Single(n=>n.Id==table);
            var targetRow=targetTable.Interfaces.Single();
            left.Activate();
            canvas.FocusNode(table);
            var nameAt=canvas.ToScreen(new(GraphPainter.RowNameX(targetTable.Bounds)+14,
                targetTable.Y+PortLayout.Header+PortLayout.RowHeight*.5));
            Require(!canvas.BeginPrimary(nameAt,false,2),"Editing a port grabbed the canvas pointer.");
            await left.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(canvas.HardwareCanvas && left.GpuLabel.Text.Contains("Direct2D") && canvas.InlineInput is { } &&
                PresentationSource.FromVisual(canvas.InlineInput) is System.Windows.Interop.HwndSource editorSource &&
                PresentationSource.FromVisual(left) is System.Windows.Interop.HwndSource windowSource && editorSource.Handle!=windowSource.Handle &&
                Window.GetWindow(canvas.InlineInput) is { IsActive:true, AllowsTransparency:false,Owner:var editOwner } &&
                editOwner==left && canvas.InlineInput.IsKeyboardFocused,
                "The inline input needs its own active, keyboard-focused window above the Direct2D canvas.");
            var input=canvas.InlineInput!;
            var expectedScreen=canvas.PointToScreen(new Point(nameAt.X,nameAt.Y));
            var inputOrigin=input.PointToScreen(new Point(0,0));
            var candidate=input.GetRectFromCharacterIndex(0);
            Require((expectedScreen-inputOrigin).Length<48 && !candidate.IsEmpty &&
                (input.PointToScreen(candidate.BottomLeft)-expectedScreen).Length<66,
                "The IME caret rectangle does not belong to the selected row on the screen.");
            input.Text="直接编辑的输出";
            input.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(input),0,System.Windows.Input.Key.Enter) { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Require(canvas.InlineInput is null && targetRow.Name=="直接编辑的输出","Enter did not commit from the hardware canvas editor.");
            canvas.BeginInlineEdit(targetTable,GraphCanvas.InlineField.Detail);
            await left.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            input=canvas.InlineInput!;
            input.Text="不要提交此摘要";
            input.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(input),0,System.Windows.Input.Key.Escape) { RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Require(canvas.InlineInput is null && targetTable.Detail.Length==0,"Escape unexpectedly saved the edit.");
            var menu=canvas.BuildCanvasMenu(canvas.ToScreen(new(-5000,-5000)))!;
            menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Relative;
            menu.HorizontalOffset=24;
            menu.VerticalOffset=30;
            try
            {
                menu.IsOpen=true;
                await left.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var more=menu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,UiStrings.T("更多节点类型")));
                more.IsSubmenuOpen=true;
                await left.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Require(more.Template.FindName("PART_Popup",more) is System.Windows.Controls.Primitives.Popup { IsOpen:true },
                    "The more-types submenu did not open over the native canvas.");
            }
            finally { menu.IsOpen=false; }
            File.WriteAllText(Path.Combine(output,"canvas-inline.txt"),"PASS: the Direct2D inline editor is active and keyboard-focused; the physical caret is positioned at the selected row. Enter commits, Esc cancels, and the nested menu opens.");
        }
        finally { left.Close(); right.Close(); }
    }

    private static void VerifyLiveEditing(string output)
    {
        var a = new MainWindow(confirmClose:false);
        var b = new MainWindow(confirmClose:false);
        a.SetDocument(BlenderDemo.Blank("Cycles"),null);
        b.SetDocument(BlenderDemo.Blank("EEVEE"),null);
        a.Show(); b.Show();
        a.EnableLive(true);
        try
        {
            var list = System.Text.Json.JsonSerializer.SerializeToElement(MainWindow.DispatchLive(new("list")).Result);
            Require(list.GetArrayLength() == 1,"Disabled windows were disclosed.");
            var id = list[0].GetProperty("documentId").GetGuid();
            var page = a.CanvasView.Page!;
            var node = Guid.NewGuid();
            var add = new LiveEdit("addNode",id,page.Id,node,Title:"当前文档",X:8,Y:12,Revision:0);
            Require(MainWindow.DispatchLive(add).Ok && a.CanvasView.Page == page && page.Nodes.Count == 1 &&
                    b.CanvasView.Page!.Nodes.Count == 0,"Edit reloaded the document or reached another window.");
            var move = add with { Op = "moveNode", X = 44, Y = 84 };
            Require(!MainWindow.DispatchLive(move).Ok && page.Nodes[0].X == 8,"Stale live update was not rejected.");
            Require(!MainWindow.DispatchLive(move with { Revision = 1, PageId = b.CanvasView.Page!.Id }).Ok,
                "Mismatched page was not rejected.");
            var moved = MainWindow.DispatchLive(move with { Revision = 1 });
            Require(moved.Ok && a.CanvasView.CollaborationMark?.Previous?.X == 8,
                "Move did not mark the previous live position.");
            var wire = System.Text.Json.JsonSerializer.SerializeToElement(moved.Result).GetProperty("mark");
            Require(wire.GetProperty("previous").GetProperty("X").GetDouble() == 8 &&
                    wire.GetProperty("bounds").GetProperty("X").GetDouble() == 44,
                "Live pointer coordinates did not round trip through JSON.");
            a.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(a.CanvasView.Page!.Nodes[0].X == 8,"Undo missed live changes.");
            a.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(a.CanvasView.Page!.Nodes[0].X == 44,"Redo missed live changes.");
            var doc = (DiagramDocument)MainWindow.DispatchLive(new("read",id)).Result!;
            var path = Path.Combine(output,"协作重开.structmap");
            DocumentFile.Write(path,doc);
            Require(DocumentFile.Read(path).Pages[0].Nodes[0].Y == 84,"Live result did not survive reopening.");
            a.SetDocument(BlenderDemo.Blank("Cycles"),null);
            Require(!MainWindow.DispatchLive(new("read",id)).Ok,"A prior document address remained active after switching.");
        }
        finally { a.Close(); b.Close(); }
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

    private static void VerifyAlignment()
    {
        var c=new GraphCanvas { Snap=true,SmartAlign=true };
        var a=new DiagramNode {X=11,Y=31,Width=100,Height=60};
        var b=new DiagramNode {X=50,Y=205,Width=120,Height=60};
        var fixedNode=new DiagramNode {X=213,Y=100,Width=144,Height=88};
        var page=new DiagramPage {Nodes=[a,b,fixedNode]};
        c.SetPage(page);
        int commits=0;
        c.Edited+=()=>commits++;
        var start=c.ToScreen(a.Bounds.Center);
        Require(c.BeginPrimary(start,false),"Smart drag did not start.");
        c.MovePointer(start+new Pt(101,71));
        Require(a.Bounds.Right==213 && a.Y==100 && c.GuideX==213 && c.GuideY==100,
            "Alignment did not snap independently to edges on both axes.");
        c.MovePointer(start+new Pt(101,71),true);
        Require(a.X==112 && a.Y==102 && c.GuideX is null && c.GuideY is null,
            "Temporary bypass did not free the drag.");
        c.CancelGesture();
        Require(a.X==11&&a.Y==31&&commits==0,"Cancel did not restore node or avoid commit.");

        c.ZoomAt(.24,new Pt(0,0));
        c.SmartAlign=false;
        start=c.ToScreen(a.Bounds.Center);
        Require(c.BeginPrimary(start,false),"Zoomed grid drag did not start.");
        c.EndPointer(start+new Pt(55,40)*c.Zoom);
        Require(c.VisibleGridStep==64 && a.X==64 && a.Y==64,
            "Zoomed grid and snapping use different steps.");
        c.ZoomAt(1/.24,new Pt(0,0));
        start=c.ToScreen(GraphCanvas.ResizePoint(a.Bounds));
        a.X+=3; a.Y+=5;
        start=c.ToScreen(GraphCanvas.ResizePoint(a.Bounds));
        Require(c.BeginPrimary(start,false),"Resize handle did not start.");
        c.EndPointer(start+new Pt(12,19));
        Require(a.Bounds.Right%c.VisibleGridStep==0&&a.Bounds.Bottom%c.VisibleGridStep==0,
            "Resize did not snap the visible right and bottom edges.");

        c.SelectNodes([a.Id,b.Id,fixedNode.Id]);
        var right=page.Nodes.Max(n=>n.Bounds.Right);
        var before=commits;
        Require(c.Arrange(NodeLayout.Right)&&page.Nodes.All(n=>n.Bounds.Right==right)&&commits==before+1,
            "Manual right alignment did not preserve widths or commit exactly once.");
        Require(!c.Arrange(NodeLayout.Right)&&commits==before+1,"No-op alignment was committed.");
        Require(c.Arrange(NodeLayout.CenterY)&&page.Nodes.Select(n=>n.Bounds.Center.Y).Distinct().Count()==1,
            "Vertical center alignment did not use visible bounds.");
        a.X=11; b.X=197; fixedNode.X=456;
        Require(c.Arrange(NodeLayout.SpaceX)&&Math.Abs((b.X-a.Bounds.Right)-(fixedNode.X-b.Bounds.Right))<.0001,
            "Horizontal distribution did not produce equal gaps between nodes of unequal widths.");
        var offset=new Pt(b.X-a.X,b.Y-a.Y);
        Require(c.Arrange(NodeLayout.Grid)&&a.X%c.VisibleGridStep==0&&
            (new Pt(b.X-a.X,b.Y-a.Y)-offset).Length<.0001,"Manual grid command changed relative offsets.");
        Require(c.BuildCanvasMenu(c.ToScreen(a.Bounds.Center))!.Items.OfType<System.Windows.Controls.MenuItem>()
            .Any(i => (string)i.Header==UiStrings.T("对齐与分布")),"Node menu has no layout commands.");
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

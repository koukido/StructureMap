using System.Numerics;
using System.Windows.Media;
using StructureMap.Core;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;
using SizeI = Vortice.Mathematics.SizeI;
using D2D = Vortice.Direct2D1;
using DW = Vortice.DirectWrite;

namespace StructureMap;

internal sealed class GpuPainter : IDisposable
{
    private readonly ID2D1Factory _factory = D2D1.D2D1CreateFactory<ID2D1Factory>(D2D.FactoryType.SingleThreaded);
    private readonly IDWriteFactory _textFactory = DWrite.DWriteCreateFactory<IDWriteFactory>(DW.FactoryType.Shared);
    private readonly Dictionary<Color,ID2D1SolidColorBrush> _brushes = [];
    private readonly Dictionary<(float,bool),IDWriteTextFormat> _formats = [];
    private readonly Dictionary<(string,float,float,bool),IDWriteTextLayout> _layouts = [];
    private ID2D1HwndRenderTarget? _target;
    private ID2D1StrokeStyle? _dash;
    private SizeI _pixelSize;

    private static readonly Brush White = Brushes.White;
    private static readonly Brush Border = GraphPainter.ColorOf("#C7D4DD");
    private static readonly Brush SelectedFill = GraphPainter.ColorOf("#E4F4F0");
    private static readonly Brush BoxFill = GraphPainter.ColorOf("#22087D70");
    private static readonly Brush GridMinor = GraphPainter.ColorOf("#E7EDF2");
    private static readonly Brush GridMajor = GraphPainter.ColorOf("#D5DFE7");
    private static readonly Brush GridOrigin = GraphPainter.ColorOf("#BECDD9");
    private static readonly Brush CollaborationInk = GraphPainter.ColorOf("#C56010");

    public void Draw(nint hwnd, int width, int height, float dpi, GraphCanvas canvas)
    {
        if (width < 1 || height < 1) return;
        var pixels = new SizeI(width,height);
        if (_target is null)
        {
            var settings = new RenderTargetProperties
            {
                Type = RenderTargetType.Hardware,
                PixelFormat = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm,Vortice.DCommon.AlphaMode.Ignore),
                DpiX = dpi, DpiY = dpi
            };
            _target = _factory.CreateHwndRenderTarget(settings,new HwndRenderTargetProperties
            {
                Hwnd = hwnd, PixelSize = pixels, PresentOptions = PresentOptions.None
            });
            _pixelSize = pixels;
        }
        else if (!_pixelSize.Equals(pixels))
        {
            _target.Resize(pixels);
            _pixelSize = pixels;
        }

        var t = _target;
        t.SetDpi(dpi,dpi);
        t.BeginDraw();
        try { DrawScene(t, width*96d/dpi, height*96d/dpi, canvas); }
        finally
        {
            var result = t.EndDraw();
            // D2DERR_RECREATE_TARGET: discard only target-bound resources and try again.
            if (unchecked((uint)result.Code) == 0x8899000Cu) ResetTarget();
            result.CheckError();
        }
    }

    private void DrawScene(ID2D1RenderTarget target, double width, double height, GraphCanvas canvas)
    {
        target.Transform = Matrix3x2.Identity;
        target.Clear(Value(GraphPainter.Paper));
        DrawGrid(target,width,height,canvas);
        if (canvas.GuideX is double guideX)
        {
            double x=guideX*canvas.Zoom+canvas.Offset.X;
            target.DrawLine(V(new(x,0)),V(new(x,height)),BrushFor(target,GraphCanvas.GuideInk),1.35f,Dash());
        }
        if (canvas.GuideY is double guideY)
        {
            double y=guideY*canvas.Zoom+canvas.Offset.Y;
            target.DrawLine(V(new(0,y)),V(new(width,y)),BrushFor(target,GraphCanvas.GuideInk),1.35f,Dash());
        }
        if (canvas.Page is { } page)
        {
            var z = (float)canvas.Zoom;
            var o = canvas.Offset;
            target.Transform = new Matrix3x2(z,0,0,z,(float)o.X,(float)o.Y);
            var moving = canvas.MovingNode;
            foreach(var frame in page.Nodes.Where(n=>n.Kind==NodeKind.Region))
                DrawMarkup(target,frame,frame.Bounds,canvas.Nodes.Contains(frame.Id),canvas.ShowsResize(frame.Id));
            var routes=GraphPainter.Routes(page,moving);
            foreach (var edge in routes)
                DrawEdge(target,edge,edge.Edge.Id == canvas.EdgeId,edge.Edge.Id == canvas.CollaborationMark?.EdgeId,
                    canvas.EdgeReveal(edge.Edge.Id));
            foreach (var edge in routes)
                if (edge.CommonStem is Pt join && routes.All(r=>r.Edge.ToRowId != edge.Edge.ToRowId ||
                    r.Edge.To != edge.Edge.To || canvas.EdgeReveal(r.Edge.Id)>=1))
                {
                    target.DrawLine(V(join),V(edge.Path.Points[^1]),BrushFor(target,GraphPainter.SharedInk),2.2f);
                    Circle(target,join,3.4f,GraphPainter.SharedInk,White);
                }

            foreach (var node in page.Nodes)
            {
                if(node.Kind==NodeKind.Region) continue;
                var reveal = canvas.NodeReveal(node.Id);
                if (reveal <= 0) continue;
                var bounds = moving?.Id == node.Id ? moving.Value.Bounds : node.Bounds;
                if (reveal < 1)
                    target.PushAxisAlignedClip(R(new(bounds.X-8,bounds.Y-10,(bounds.Width+16)*reveal,bounds.Height+20)),AntialiasMode.Aliased);
                DrawNode(target,node,bounds,canvas.Nodes.Contains(node.Id),canvas.Hover == node.Id,canvas);
                if (reveal < 1) target.PopAxisAlignedClip();
            }

            if (canvas.CollaborationMark is { Bounds: { } markBox } mark)
            {
                var activeBox = moving?.Id == mark.Id ? moving.Value.Bounds : markBox;
                var reveal = mark.RowId is Guid row ? canvas.PortReveal(mark.Id,row) : canvas.NodeReveal(mark.Id);
                if (reveal < 1) activeBox = activeBox with { Width = Math.Max(1,activeBox.Width*reveal) };
                var ink = BrushFor(target,CollaborationInk);
                if (mark.Previous is { } old)
                {
                    target.DrawRectangle(R(old.Inflate(3)),ink,1.8f,Dash());
                    target.DrawLine(V(old.Center),V(activeBox.Center),ink,1.8f,Dash());
                }
                Round(target,activeBox.Inflate(4),9,Brushes.Transparent,CollaborationInk,2.8f);
                var pointer = new Pt(activeBox.Right-14,activeBox.Y+7);
                target.DrawLine(V(pointer),V(pointer+new Pt(12,-15)),ink,3.5f);
                target.DrawLine(V(pointer),V(pointer+new Pt(1,-12)),ink,2.6f);
                target.DrawLine(V(pointer),V(pointer+new Pt(10,-3)),ink,2.6f);
            }

            if (canvas.Draft is { } draft)
            {
                target.DrawLine(V(draft.Start),V(draft.End),BrushFor(target,GraphPainter.ToolInk),1.5f);
                Circle(target,draft.Start,3,GraphPainter.ToolInk,null);
            }
            if (canvas.RectangleDraft is { } preview)
            {
                target.FillRectangle(R(preview),BrushFor(target,GraphPainter.ToolFill));
                target.DrawRectangle(R(preview),BrushFor(target,GraphPainter.ToolInk),1.4f);
            }
        }
        target.Transform = Matrix3x2.Identity;
        if (canvas.SelectionBox is { } box)
        {
            target.FillRectangle(R(box),BrushFor(target,BoxFill));
            target.DrawRectangle(R(box),BrushFor(target,GraphPainter.Accent),1);
        }
    }

    private void DrawGrid(ID2D1RenderTarget t,double width,double height,GraphCanvas canvas)
    {
        var step = canvas.VisibleGridStep*canvas.Zoom;
        var o = canvas.Offset;
        var minor = BrushFor(t,canvas.Snap?GraphCanvas.SnapGridInk:GridMinor);
        var major = BrushFor(t,GridMajor);
        var origin = BrushFor(t,GridOrigin);
        var ix = (long)Math.Ceiling(-o.X/step);
        for (var x = o.X+ix*step; x < width; x+=step,ix++)
            t.DrawLine(V(new(x,0)),V(new(x,height)),ix==0 ? origin : ix%4==0 ? major : minor,.8f);
        var iy = (long)Math.Ceiling(-o.Y/step);
        for (var y = o.Y+iy*step; y < height; y+=step,iy++)
            t.DrawLine(V(new(0,y)),V(new(width,y)),iy==0 ? origin : iy%4==0 ? major : minor,.8f);
    }

    private void DrawNode(ID2D1RenderTarget t, DiagramNode n,Box r,bool selected,bool hovered,GraphCanvas canvas)
    {
        if(n.Kind.IsMarkup()) { DrawMarkup(t,n,r,selected,canvas.ShowsResize(n.Id)); return; }
        var color = GraphPainter.NodeColor(n.Kind);
        if (n.Kind == NodeKind.Junction)
        {
            Circle(t,r.Center,7,color,selected ? GraphPainter.Accent : White);
            return;
        }
        var table=n.Kind==NodeKind.InterfaceTable;
        var plain=GraphPainter.PlainNode(n);
        Round(t,r,(float)GraphPainter.NodeRadius(n),selected && !table && !plain ? SelectedFill : White,
            selected ? plain?GraphPainter.ToolInk:GraphPainter.Accent : hovered ? color : Border,selected ? 1.6f : 1.1f);
        if (!plain)
        {
            Round(t,GraphPainter.HeaderAccent(r,n.Kind),1.5f,color,null,0);
            Label(t,GraphPainter.KindName(n.Kind),new(r.X+19,r.Y+8),10,r.Width-38,color,true);
        }
        if (n.ChildPageId.HasValue)
            Label(t,UiStrings.T("子图 ›"),new(r.Right-47,r.Y+8),10,42,GraphPainter.Accent,true);
        Label(t,n.Title,GraphPainter.TitlePosition(n,r),16,r.Width-32,GraphPainter.Ink,!plain);
        if (r.Height >= 69 && !n.PlainTable)
            Label(t,GraphPainter.VisibleDetail(n,selected),new(r.X+19,r.Y+50),11.5f,r.Width-35,GraphPainter.Muted);
        if (table)
        {
            for (var i=0;i<n.Interfaces.Count;i++)
            {
                var row = n.Interfaces[i];
                var reveal = canvas.PortReveal(n.Id,row.Id);
                if (reveal <= 0) continue;
                var y = r.Y+PortLayout.HeaderFor(n)+i*PortLayout.RowHeight;
                if (reveal < 1) t.PushAxisAlignedClip(R(new(r.X,y-1,r.Width*reveal,PortLayout.RowHeight+2)),AntialiasMode.Aliased);
                var band = new Box(r.X+1,y,r.Width-2,PortLayout.RowHeight);
                if (i%2==0) t.FillRectangle(R(band),BrushFor(t,GraphPainter.TableBand));
                t.DrawLine(V(new(r.X+1,y)),V(new(r.Right-1,y)),BrushFor(t,GraphPainter.TableDivider),.8f);
                if (!n.PlainTable)
                {
                    Label(t,GraphPainter.InterfaceLabel(row.Direction),new(r.X+17,y+6),10,40,GraphPainter.RowInk(row.Direction),true);
                    Label(t,row.Name,new(GraphPainter.RowNameX(r),y+5),12,r.Width-80,GraphPainter.Ink);
                }
                else
                    for (int j=0;j<Math.Max(1,n.Columns?.Count??0);j++)
                    {
                        var cell=GraphPainter.CellBox(n,r,i,j);
                        Label(t,GraphPainter.CellText(row,j),new(cell.X+8,y+5),12,cell.Width-14,GraphPainter.Ink);
                    }
                if (reveal < 1) t.PopAxisAlignedClip();
            }
            foreach(var x in GraphPainter.ColumnDividers(n,r))
                t.DrawLine(V(new(x,r.Y+PortLayout.HeaderFor(n))),V(new(x,r.Bottom-1)),BrushFor(t,GraphPainter.TableDivider),1);
            foreach (var port in PortLayout.Rows(n,r))
                if (n.Columns?.Any(col=>col.Id==port.RowId)==true || canvas.PortReveal(n.Id,port.RowId!.Value) >= 1)
                {
                    var p=Routing.Anchor(r,port);
                    var ink=GraphPainter.TablePortInk(n,port);
                    Circle(t,p,(float)GraphPainter.SocketRadius,GraphPainter.OutputArrow(n,port)?ink:White,ink);
                    if (GraphPainter.OutputArrow(n,port))
                    {
                        var (top,tip,bottom)=GraphPainter.OutputMark(p);
                        var mark=BrushFor(t,White);
                        t.DrawLine(V(top),V(tip),mark,1.05f); t.DrawLine(V(tip),V(bottom),mark,1.05f);
                    }
                }
        }
        if (canvas.ShowsBodyPorts(n.Id))
            foreach (var port in GraphPainter.BodyPorts(n.Kind))
            {
                var p=Routing.Anchor(r,port);
                Circle(t,p,(float)GraphPainter.AnchorRadius,White,GraphPainter.AnchorInk);
                Circle(t,p,(float)GraphPainter.AnchorDotRadius,GraphPainter.AnchorInk,null);
            }
        if (canvas.ShowsResize(n.Id))
        foreach(var corner in GraphCanvas.ResizeCorners(n.Kind))
        {
            var grip=GraphPainter.ResizeGrip(r,n.Kind,corner);
            var ink=BrushFor(t,GraphPainter.GripInk);
            Round(t,grip,2,White,GraphPainter.GripInk,1.1f);
            if (!table) continue;
            var (a,b,c,d)=GraphPainter.GripMark(grip);
            t.DrawLine(V(a),V(b),ink,1.1f); t.DrawLine(V(c),V(d),ink,1.1f);
        }
    }

    private void DrawEdge(ID2D1RenderTarget t, EdgeDrawing e,bool selected,bool collaboration,double reveal)
    {
        if (reveal <= 0) return;
        var p = e.Path.Points;
        var color = collaboration ? CollaborationInk : selected ? GraphPainter.Accent : GraphPainter.EdgeInk(e.ColorIndex);
        var ink = BrushFor(t,color);
        if (reveal < 1)
        {
            var trace = e.Path.Cubic ? Enumerable.Range(0,25).Select(i=>e.Path.At(i/24d)).ToArray() : p;
            var remaining = Enumerable.Range(1,trace.Length-1).Sum(i=>(trace[i]-trace[i-1]).Length) * reveal;
            for (var i=1;i<trace.Length && remaining>0;i++)
            {
                var d = trace[i]-trace[i-1];
                if (d.Length <= .0001) continue;
                t.DrawLine(V(trace[i-1]),V(trace[i-1]+d*Math.Min(1,remaining/d.Length)),ink,3.5f);
                remaining -= d.Length;
            }
            return;
        }
        using (var geometry = _factory.CreatePathGeometry())
        {
            using (var sink = geometry.Open())
            {
                sink.BeginFigure(V(p[0]),FigureBegin.Hollow);
                if (e.Path.Cubic)
                    sink.AddBezier(new D2D.BezierSegment { Point1 = V(p[1]), Point2 = V(p[2]), Point3 = V(p[3]) });
                else
                    for (var i=1;i<p.Length;i++) sink.AddLine(V(p[i]));
                sink.EndFigure(FigureEnd.Open);
                sink.Close();
            }
            t.DrawGeometry(geometry,ink,collaboration ? 3.5f : selected ? 2.6f : 1.65f,e.Edge.Dashed ? Dash() : null);
        }
        if (e.Edge.Direction != Direction.None && !e.ToJunction) Arrow(t,p[^1],p[^2],ink);
        if (e.Edge.Direction == Direction.Both && !e.FromJunction) Arrow(t,p[0],p[1],ink);
        if (selected)
        {
            if (e.Edge.FromSide != Side.Auto) Circle(t,p[0],4,GraphPainter.Accent,White);
            if (e.Edge.ToSide != Side.Auto) Circle(t,p[^1],4,GraphPainter.Accent,White);
        }

        var label = GraphPainter.EdgeText(e.Edge);
        if (string.IsNullOrWhiteSpace(label)) return;
        var layout = Layout(label,11,190,selected);
        var metrics = layout.Metrics;
        var c = e.Path.LabelPosition();
        var textHeight = metrics.Height;
        var textWidth = Math.Min(190,metrics.Width);
        Round(t,new(c.X-textWidth*.5-7,c.Y-textHeight*.5-3,textWidth+14,textHeight+6),4,
            selected ? SelectedFill : White,selected ? GraphPainter.Accent : Border,.75f);
        t.DrawTextLayout(V(new(c.X-textWidth*.5,c.Y-textHeight*.5)),layout,
            BrushFor(t,selected ? GraphPainter.Accent : GraphPainter.Muted),DrawTextOptions.Clip);
    }

    private void Arrow(ID2D1RenderTarget t,Pt tip,Pt prior,ID2D1Brush color)
    {
        var d = (tip-prior).Unit;
        var back = tip - d*10;
        var n = new Pt(-d.Y,d.X)*4.4;
        using var geometry = _factory.CreatePathGeometry();
        using (var sink = geometry.Open())
        {
            sink.BeginFigure(V(tip),FigureBegin.Filled);
            sink.AddLine(V(back+n));
            sink.AddLine(V(back-n));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        t.FillGeometry(geometry,color);
    }

    private void DrawMarkup(ID2D1RenderTarget t,DiagramNode n,Box r,bool selected,bool resize)
    {
        var ink=GraphPainter.MarkupInk(n.MarkupColor);
        var fill=GraphPainter.MarkupFill(n.MarkupColor);
        bool frame=n.Kind==NodeKind.Region;
        var border=new RoundedRectangle(R(r),5,5);
        if(frame) t.FillRectangle(R(GraphPainter.MarkupHeading(r)),BrushFor(t,fill));
        else t.FillRoundedRectangle(border,BrushFor(t,fill));
        t.DrawRoundedRectangle(border,BrushFor(t,ink),selected?2.75f:1.7f);
        Label(t,n.Title,new(r.X+12,r.Y+5),(float)GraphPainter.MarkupTitleSize,r.Width-26,ink,true);
        if(!frame)
        {
            int i=0;
            foreach(var line in GraphPainter.MarkupLines(n,r))
                Label(t,line,new(r.X+12,r.Y+32+i++*GraphPainter.MarkupLineHeight),
                    (float)GraphPainter.MarkupBodySize,r.Width-26,GraphPainter.Ink);
        }
        if(resize)
            foreach(var corner in GraphCanvas.ResizeCorners(n.Kind))
                Round(t,GraphPainter.ResizeGrip(r,n.Kind,corner),2,White,ink,1.25f);
    }

    private void Label(ID2D1RenderTarget t,string text,Pt origin,float size,double width,Brush brush,bool bold=false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        t.DrawTextLayout(V(origin),Layout(text,size,(float)width,bold),BrushFor(t,brush),DrawTextOptions.Clip);
    }

    private IDWriteTextLayout Layout(string value,float size,float width,bool bold)
    {
        var text = value.Replace('\r',' ').Replace('\n',' ');
        var key = (text,size,width,bold);
        if (_layouts.TryGetValue(key,out var layout)) return layout;
        if (_layouts.Count >= 1024) ClearLayouts();
        if (!_formats.TryGetValue((size,bold),out var format))
        {
            format = _textFactory.CreateTextFormat(UiLanguage.FontName,null,
                bold ? FontWeight.SemiBold : FontWeight.Normal,FontStyle.Normal,FontStretch.Normal,size,UiStrings.Language);
            format.WordWrapping = WordWrapping.NoWrap;
            using var ellipsis = _textFactory.CreateEllipsisTrimmingSign(format);
            format.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character },ellipsis);
            _formats[(size,bold)] = format;
        }
        return _layouts[key] = _textFactory.CreateTextLayout(text,format,width,size*2.1f);
    }

    private ID2D1StrokeStyle Dash() => _dash ??= _factory.CreateStrokeStyle(
        new StrokeStyleProperties { DashStyle = D2D.DashStyle.Dash, MiterLimit = 10 });
    private void Circle(ID2D1RenderTarget t,Pt p,float radius,Brush fill,Brush? stroke)
    {
        var ellipse = new Ellipse(V(p),radius,radius);
        t.FillEllipse(ellipse,BrushFor(t,fill));
        if (stroke is not null) t.DrawEllipse(ellipse,BrushFor(t,stroke),1.25f);
    }
    private void Round(ID2D1RenderTarget t,Box box,float radius,Brush fill,Brush? stroke,float weight)
    {
        var r = new RoundedRectangle(R(box),radius,radius);
        t.FillRoundedRectangle(r,BrushFor(t,fill));
        if (stroke is not null) t.DrawRoundedRectangle(r,BrushFor(t,stroke),weight);
    }
    private ID2D1SolidColorBrush BrushFor(ID2D1RenderTarget t,Brush brush)
    {
        var c = ((SolidColorBrush)brush).Color;
        if (_brushes.TryGetValue(c,out var b)) return b;
        return _brushes[c] = t.CreateSolidColorBrush(Value(brush));
    }
    private static Color4 Value(Brush brush)
    {
        var c = ((SolidColorBrush)brush).Color;
        return new(c.R/255f,c.G/255f,c.B/255f,c.A/255f);
    }
    private static Vector2 V(Pt point) => new((float)point.X,(float)point.Y);
    private static RawRectF R(Box r) => new((float)r.X,(float)r.Y,(float)r.Right,(float)r.Bottom);
    private void ResetTarget()
    {
        foreach (var b in _brushes.Values) b.Dispose();
        _brushes.Clear();
        _target?.Dispose();
        _target = null;
    }
    private void ClearLayouts()
    {
        foreach (var l in _layouts.Values) l.Dispose();
        _layouts.Clear();
    }
    public void Dispose()
    {
        ResetTarget();
        ClearLayouts();
        foreach (var f in _formats.Values) f.Dispose();
        _dash?.Dispose();
        _textFactory.Dispose();
        _factory.Dispose();
    }
}

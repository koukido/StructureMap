using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using StructureMap.Core;

namespace StructureMap;

public sealed partial class GraphCanvas
{
    internal enum InlineField { Title, Detail, PortName }
    private Window? _inlineEditor;
    private Action<bool>? _finishInline;
    internal TextBox? InlineInput { get; private set; }

    private static InterfaceRow? InterfaceRowAt(DiagramNode node,Pt world)
    {
        if (node.Kind!=NodeKind.InterfaceTable || !node.Bounds.Contains(world)) return null;
        var index=(int)Math.Floor((world.Y-node.Y-PortLayout.HeaderFor(node))/PortLayout.RowHeight);
        return index>=0 && index<node.Interfaces.Count ? node.Interfaces[index] : null;
    }

    internal void BeginInlineEdit(DiagramNode node,InlineField field,InterfaceRow? row=null,int column=0)
    {
        if (Page is not { } page || !page.Nodes.Contains(node) || IsNavigating ||
            (field==InlineField.PortName && (row is null || !node.Interfaces.Contains(row)))) return;
        _finishInline?.Invoke(false);
        SelectNodes([node.Id]);
        var (label,limit,fallback)=field switch
        {
            InlineField.Title => ("节点名称",120,GraphPainter.PlainNode(node)?null:"未命名节点"),
            InlineField.Detail => ("摘要",240,null),
            _ => (node.PlainTable?"编辑单元格":"接口名称",100,node.PlainTable?null:"接口")
        };
        string Read() => field switch { InlineField.Title=>node.Title, InlineField.Detail=>node.Detail, _=>GraphPainter.CellText(row!,column) };
        var before=Read();
        var b=node.Bounds;
        var cell=row is not null && node.PlainTable ? GraphPainter.CellBox(node,b,node.Interfaces.IndexOf(row),column) : (Box?)null;
        var title=GraphPainter.TitlePosition(node,b);
        var (left,top,size)=field switch
        {
            InlineField.PortName => (cell is Box box ? box.X+8 : GraphPainter.RowNameX(b),
                b.Y+PortLayout.HeaderFor(node)+node.Interfaces.IndexOf(row!)*PortLayout.RowHeight+1,12d),
            InlineField.Detail => (b.X+19,b.Y+47,11.5),
            _ => (title.X,title.Y,16d)
        };
        var point=ToScreen(new(left,top));
        var width=Math.Min(Math.Max(72,ActualWidth-12),Math.Clamp(((cell?.Right??b.Right)-left-8)*Zoom,72,420));
        var tip=UiStrings.T("Enter 确认 · Esc 取消");
        var input=new TextBox
        {
            Width=width, Text=before, MaxLength=limit, MinHeight=29, Padding=new Thickness(5,2,5,2),
            FontFamily=UiLanguage.Font, FontSize=Math.Clamp(size*Zoom,12,24),
            BorderBrush=GraphPainter.Accent, BorderThickness=new Thickness(1.5),
            FontWeight=field==InlineField.Title ? FontWeights.SemiBold : FontWeights.Normal
        };
        AutomationProperties.SetName(input,UiStrings.T(label));
        AutomationProperties.SetHelpText(input,tip);
        // The editor must be above the native Direct2D child, but a WPF Popup uses
        // a non-activating HWND. Give TSF a normal foreground window and caret.
        var editor=new Window
        {
            Title=UiStrings.T(label), Content=input, ShowInTaskbar=false, ShowActivated=true,
            WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, SizeToContent=SizeToContent.WidthAndHeight
        };
        var offset=new Point(Math.Clamp(point.X-4,0,Math.Max(0,ActualWidth-width)),
            Math.Clamp(point.Y,0,Math.Max(0,ActualHeight-32)));
        _inlineEditor=editor;
        InlineInput=input;
        bool composing=false, shown=false;
        _finishInline=Finish;
        TextCompositionManager.AddPreviewTextInputStartHandler(input,(_,e)=>composing=e.TextComposition.CompositionText.Length>0);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(input,(_,e)=>composing=e.TextComposition.CompositionText.Length>0);
        TextCompositionManager.AddPreviewTextInputHandler(input,(_,_)=>composing=false);
        input.PreviewKeyDown+=(_,e)=>
        {
            // Do not take Enter/Esc away from the IME while a candidate is being chosen.
            if (composing || e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled=true;
            Finish(e.Key==Key.Enter);
            Focus();
        };
        editor.Deactivated+=(_,_)=>Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(() =>
        {
            if (_inlineEditor==editor && shown && !editor.IsActive) Finish(!composing);
        }));
        editor.Closed+=(_,_)=> { shown=false; Finish(false); };
        Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(() =>
        {
            if (_inlineEditor!=editor || !ReferenceEquals(Page,page) || !IsVisible || !IsLoaded ||
                Window.GetWindow(this) is not { IsVisible:true } owner || !page.Nodes.Contains(node))
            {
                Finish(false);
                return;
            }
            editor.Owner=owner;
            var hwnd=new WindowInteropHelper(editor).EnsureHandle();
            var physical=PointToScreen(offset);
            // PointToScreen and SetWindowPos both use physical pixels, including on a scaled monitor.
            const uint noSize=0x0001,noZOrder=0x0004,noActivate=0x0010;
            SetWindowPos(hwnd,0,(int)Math.Round(physical.X),(int)Math.Round(physical.Y),0,0,noSize|noZOrder|noActivate);
            FocusManager.SetFocusedElement(editor,input);
            editor.Show();
            shown=true;
            input.Focus();
            Keyboard.Focus(input);
            input.SelectAll();
        }));

        void Finish(bool save)
        {
            if (_inlineEditor!=editor) return;
            _inlineEditor=null;
            InlineInput=null;
            _finishInline=null;
            if (shown) editor.Close();
            if (!save || !ReferenceEquals(Page,page) || !page.Nodes.Contains(node) ||
                (row is not null && !node.Interfaces.Contains(row)) || Read()!=before) return;
            var next=input.Text.ReplaceLineEndings(" ").Trim();
            if (next.Length==0 && fallback is not null) next=UiStrings.T(fallback);
            if (next==before) return;
            switch (field)
            {
                case InlineField.Title: node.Title=next; break;
                case InlineField.Detail: node.Detail=next; break;
                default:
                    if (column==0) row!.Name=next;
                    else
                    {
                        row!.Cells??=[];
                        while(row.Cells.Count<column) row.Cells.Add("");
                        row.Cells[column-1]=next;
                    }
                    break;
            }
            Commit();
        }
    }

    internal void FinishInlineEdit(bool save) => _finishInline?.Invoke(save);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
}

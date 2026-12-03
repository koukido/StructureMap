using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using StructureMap.Core;

namespace StructureMap;

internal sealed class GpuCanvasHost : HwndHost
{
    private readonly GraphCanvas _canvas;
    private GpuPainter? _painter;
    private nint _window;
    private bool _tracking, _ready, _retry;
    private int _captured;
    public event Action<string,string?>? Status;

    internal GpuCanvasHost(GraphCanvas canvas)
    {
        _canvas = canvas;
        _canvas.FrameRequested += RequestFrame;
        Focusable = false;
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _canvas.FrameRequested -= RequestFrame;
        _canvas.FrameRequested += RequestFrame;
        _window = CreateWindowEx(0,"STATIC",null,0x54000100,0,0,1,1,hwndParent.Handle,0,0,0);
        if (_window == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new HandleRef(this,_window);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        _canvas.FrameRequested -= RequestFrame;
        _painter?.Dispose();
        _painter = null;
        DestroyWindow(hwnd.Handle);
        _window = 0;
    }

    private void RequestFrame()
    {
        if (_window != 0) InvalidateRect(_window,0,false);
    }

    private void Draw()
    {
        if (!GetClientRect(_window,out var r) || r.Right <= 1 || r.Bottom <= 1) return;
        try
        {
            (_painter ??= new GpuPainter()).Draw(_window,r.Right,r.Bottom,Dpi(_window),_canvas);
            _canvas.LiveFramePresented();
            if (!_ready) Status?.Invoke("GPU · Direct2D",null);
            _retry = _ready = true;
        }
        catch (Exception ex) when (ex is SharpGen.Runtime.SharpGenException or DllNotFoundException)
        {
            _painter?.Dispose();
            _painter = null;
            _ready = false;
            Status?.Invoke(UiStrings.T("GPU 不可用"),ex.Message);
            if (_retry) { _retry = false; RequestFrame(); }
        }
    }

    protected override nint WndProc(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled)
    {
        if (_window == 0) return 0;
        handled = true;
        var raw = new NativePoint { X=(short)(long)lParam,Y=(short)((long)lParam>>16) };
        var scale = 96d/Dpi(hwnd);
        var pt = new Pt(raw.X*scale,raw.Y*scale);

        switch (msg)
        {
            case 0x000F: // WM_PAINT
                ValidateRect(hwnd,0);
                Draw();
                return 0;
            case 0x0014: return 1; // WM_ERASEBKGND
            case 0x0005: RequestFrame(); return 0; // WM_SIZE
            case 0x0084: return 1; // WM_NCHITTEST: HTCLIENT
            case 0x0020: // WM_SETCURSOR
                var id = _canvas.Mode switch { Tool.Connect or Tool.Place or Tool.Rectangle => 32515, Tool.Pan => 32649, _ => 32512 };
                SetCursor(LoadCursor(0,id));
                return 1;
            case 0x0201: // WM_LBUTTONDOWN
            case 0x0203: // WM_LBUTTONDBLCLK
                if (_captured != 0) return 0;
                _canvas.Focus();
                var extended = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
                if (_canvas.BeginPrimary(pt,extended,msg==0x0203 ? 2 : 1))
                {
                    _captured = 1;
                    SetCapture(hwnd);
                }
                return 0;
            case 0x0207: // WM_MBUTTONDOWN
                if (_captured != 0) return 0;
                _canvas.Focus();
                _captured = 2;
                _canvas.BeginPan(pt);
                SetCapture(hwnd);
                return 0;
            case 0x0202: // WM_LBUTTONUP
            case 0x0208: // WM_MBUTTONUP
                if (_captured == (msg == 0x0202 ? 1 : 2))
                {
                    _canvas.EndPointer(pt,GraphCanvas.BypassSnap);
                    _captured = 0;
                    ReleaseCapture();
                }
                return 0;
            case 0x0200: // WM_MOUSEMOVE
                if (!_tracking)
                {
                    var track = new MouseTrack { Size=(uint)Marshal.SizeOf<MouseTrack>(),Flags=2,Hwnd=hwnd };
                    _tracking = TrackMouseEvent(ref track);
                }
                _canvas.MovePointer(pt,GraphCanvas.BypassSnap);
                return 0;
            case 0x0205: // WM_RBUTTONUP
                _canvas.Focus();
                _canvas.OpenCanvasMenu(pt);
                return 0;
            case 0x02A3: // WM_MOUSELEAVE
                _tracking = false;
                _canvas.EndHover();
                return 0;
            case 0x020A: // WM_MOUSEWHEEL coordinates are relative to screen.
                if (ScreenToClient(hwnd,ref raw))
                {
                    var delta = (short)((long)wParam>>16);
                    _canvas.ZoomAt(Math.Pow(1.14,delta/120d),new(raw.X*scale,raw.Y*scale));
                }
                return 0;
            case 0x0215: // WM_CAPTURECHANGED
                if (_captured != 0)
                {
                    _captured = 0;
                    _canvas.CancelGesture();
                }
                return 0;
            default:
                handled = false;
                return 0;
        }
    }

    public static void Verify(GraphCanvas canvas)
    {
        var hwnd = CreateWindowEx(0,"STATIC",null,0x80000000,0,0,960,600,0,0,0,0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            using var painter = new GpuPainter();
            painter.Draw(hwnd,960,600,Dpi(hwnd),canvas);
            painter.Draw(hwnd,840,550,Dpi(hwnd),canvas);
        }
        finally { DestroyWindow(hwnd); }
    }

    private static float Dpi(nint hwnd) => Math.Max(96,GetDpiForWindow(hwnd));
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTrack { public uint Size,Flags; public nint Hwnd; public uint HoverTime; }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern nint CreateWindowEx(uint exStyle,string className,string? name,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd,out NativeRect r);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint hwnd,nint rect,bool erase);
    [DllImport("user32.dll")] private static extern bool ValidateRect(nint hwnd,nint rect);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint hwnd,ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTrack track);
    [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
    [DllImport("user32.dll",EntryPoint="LoadCursorW")] private static extern nint LoadCursor(nint instance,nint name);
}

using System.Diagnostics;
using System.Windows.Threading;
using StructureMap.Core;

namespace StructureMap;

public sealed partial class GraphCanvas
{
    private sealed class Motion(string operation,LiveMark mark,double duration)
    {
        public readonly TaskCompletionSource<bool> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Operation = operation;
        public LiveMark Mark = mark;
        public long LastFrame;
        public double Time;
        public double Fraction => Math.Clamp(Time / duration,0,1);
    }
    private Motion? _motion;
    private DispatcherTimer? _motionTimer;
    internal event Action<double>? MotionFrameSeen;
    private bool _navigating;
    internal bool IsNavigating => _navigating;

    internal Task<bool> AnimateLive(string operation,LiveMark mark)
    {
        CancelLiveMotion();
        if (!HardwareCanvas) return Task.FromResult(true);
        _motion = new(operation,mark,operation switch
        {
            "moveNode" => .84, "connect" => .69, "addNode" or "insertJunction" => .56, "addPort" => .49, _ => .30
        });
        if (_motionTimer is null)
        {
            _motionTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(24) };
            _motionTimer.Tick += (_,_) => { if (IsVisible) Redraw(); };
        }
        _motionTimer.Start();
        Redraw();
        return _motion.Done.Task;
    }

    // Called only after the Direct2D frame has completed. Never catch up by jumping over
    // the animation if the window was occluded or the message pump was blocked.
    internal void LiveFramePresented()
    {
        if (_motion is not { } motion || !IsVisible || motion.Mark.PageId != Page?.Id) return;
        MotionFrameSeen?.Invoke(motion.Fraction);
        if (motion.Fraction >= 1)
        {
            _motion = null;
            _motionTimer?.Stop();
            motion.Done.TrySetResult(true);
            return;
        }
        var now = Stopwatch.GetTimestamp();
        if (motion.LastFrame != 0)
            motion.Time += Math.Min(.045,Stopwatch.GetElapsedTime(motion.LastFrame,now).TotalSeconds);
        motion.LastFrame = now;
    }

    internal void CancelLiveMotion()
    {
        _motion?.Done.TrySetResult(false);
        _motion = null;
        _motionTimer?.Stop();
    }

    internal double NodeReveal(Guid id) => _motion is { Operation: "addNode" or "insertJunction" } m && m.Mark.Id == id ? Ease(m.Fraction) : 1;
    internal double EdgeReveal(Guid id) => _motion is { Operation: "connect" } m && m.Mark.Id == id ? m.Fraction : 1;
    internal double PortReveal(Guid table,Guid id) =>
        _motion is { Operation: "addPort" } m && m.Mark.Id == table && m.Mark.RowId == id ? Ease(m.Fraction) : 1;
    internal (Guid Id,Box Bounds)? MovingNode => _motion is { Mark: { Previous: { } start, Bounds: { } end } } m
        ? (m.Mark.Id,Blend(start,end,Ease(m.Fraction))) : null;

    private static double Ease(double t) => t*t*(3-2*t);
    private static double Lerp(double a,double b,double t) => a+(b-a)*t;
    private static Box Blend(Box a,Box b,double t) => new(
        Lerp(a.X,b.X,t),Lerp(a.Y,b.Y,t),Lerp(a.Width,b.Width,t),Lerp(a.Height,b.Height,t));

    internal async Task ZoomInto(Box target,CancellationToken token)
    {
        if (_navigating || ActualWidth < 10 || ActualHeight < 10) return;
        _navigating = true;
        CancelGesture();
        var origin = _offset;
        var zoom = _scale;
        var center = CenterScreen;
        var factor = Math.Clamp(Math.Min(ActualWidth / target.Width,ActualHeight / target.Height) * 1.22,zoom*1.25,zoom*3.5);
        var destination = center - target.Center * factor;
        var time = Stopwatch.StartNew();
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var fraction = Math.Clamp(time.Elapsed.TotalSeconds / .39,0,1);
                var t = Ease(fraction);
                _scale = Lerp(zoom,factor,t);
                _offset = new(Lerp(origin.X,destination.X,t),Lerp(origin.Y,destination.Y,t));
                UpdateView();
                if (fraction >= 1) break;
                await Task.Delay(16,token);
            }
        }
        finally { _navigating = false; }
    }
}

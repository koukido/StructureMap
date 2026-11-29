using System.Text.Json;
using System.Windows;
using StructureMap.Core;

namespace StructureMap;

internal sealed class BlenderDemoSession
{
    private readonly MainWindow[] _windows;
    private readonly (Guid Document,Guid Page,long Revision)[] _targets;
    private readonly BlenderDemo.Plan _plan;
    private readonly CancellationTokenSource _stop = new();
    private int _next;
    private bool _busy,_playing;
    private string? _message;

    internal BlenderDemoSession(MainWindow left,MainWindow right)
    {
        _windows = [left,right];
        _targets = _windows.Select(w=>w.DemoTarget).ToArray();
        _plan = BlenderDemo.Build(_targets.Select(t=>t.Page).ToArray());
        for (int side=0;side<_windows.Length;side++)
        {
            _windows[side].AttachDemo(this,_plan.Layouts[side]);
            _windows[side].Closed += (_,_) => { _stop.Cancel(); _playing = false; Update(); };
        }
        Update();
    }

    internal int Completed => _next;
    internal int Count => _plan.Steps.Count;
    internal async Task Next()
    {
        if (_busy || _next >= Count || _stop.IsCancellationRequested) return;
        _busy = true;
        var step = _plan.Steps[_next];
        var target = _targets[step.Side];
        _message = (step.Side == 0 ? UiStrings.T("左 · Cycles") : UiStrings.T("右 · EEVEE")) + "：" +
            (step.Edit.Op switch { "addNode" => UiStrings.T("绘制节点"), "connect" => UiStrings.T("连线"), "moveNode" => UiStrings.T("移动节点"),
                "addChild" => UiStrings.T("建立子图"), _ => UiStrings.T("编辑") }) + (step.Edit.Title is { } title ? " · " + title : "");
        Update();
        try
        {
            var reply = await MainWindow.DispatchLiveAsync(step.Edit with
                { DocumentId=target.Document,Revision=target.Revision },_stop.Token);
            if (!reply.Ok)
            {
                _message = reply.Error ?? UiStrings.T("这一步没有执行。");
                _playing = false;
                return;
            }
            var revisions = JsonSerializer.SerializeToElement(reply.Result);
            _targets[step.Side] = (target.Document,target.Page,revisions.GetProperty("revision").GetInt64());
            _next++;
            if (revisions.TryGetProperty("presented",out var shown) && shown.ValueKind == JsonValueKind.False)
            {
                _playing = false;
                _message = UiStrings.T("这一笔已记录但未完整显示。恢复画布后，再点下一步。");
            }
            if (_next == Count)
            {
                _playing = false;
                _message = UiStrings.T("绘制完成，可回总览或按 Ctrl+S 保存。");
            }
        }
        catch (OperationCanceledException) { }
        finally { _busy = false; Update(); }
    }

    internal async Task ToggleAuto()
    {
        if (_playing) { _playing = false; Update(); return; }
        if (_busy || _next >= Count || _stop.IsCancellationRequested) return;
        _playing = true;
        Update();
        while (_playing && !_stop.IsCancellationRequested && _next < Count)
        {
            await Next();
            if (_playing) await Task.Delay(550);
        }
        Update();
    }

    internal void ShowOverviews()
    {
        if (_busy || _playing) return;
        for (int i=0;i<_windows.Length;i++)
            if (_windows[i].IsLoaded) _windows[i].ShowDemoOverview(_targets[i].Page);
    }

    private void Update()
    {
        var text = _message ?? UiStrings.T("空白画布 · 点「下一步」开始");
        var step = _busy ? Math.Min(Count,_next+1) : _next;
        if (_stop.IsCancellationRequested) text = UiStrings.T("演示已停止；当前图仍可编辑和保存。");
        foreach (var window in _windows)
            window.SetDemoStatus(UiStrings.F("步骤 {0:D2}/{1:D2}  ·  {2}", step, Count, text),_busy,_playing,
                !_stop.IsCancellationRequested && _next < Count);
    }
}

public partial class MainWindow
{
    private BlenderDemoSession? _demo;
    private IReadOnlyDictionary<Guid,Box>? _demoLayout;
    internal (Guid Document,Guid Page,long Revision) DemoTarget => (_liveDocument,Current.Id,_revision);

    internal void AttachDemo(BlenderDemoSession session,IReadOnlyDictionary<Guid,Box> layout)
    {
        _demo = session;
        _demoLayout = layout;
        DemoBar.Visibility = Visibility.Visible;
    }
    internal void SetLiveLayout(IReadOnlyDictionary<Guid,Box> layout) => _demoLayout = layout;
    internal void SetDemoStatus(string text,bool busy,bool playing,bool hasMore)
    {
        DemoStatus.Text = text;
        DemoStatus.ToolTip = text;
        DemoNext.IsEnabled = hasMore && !playing && !busy;
        DemoPlay.IsEnabled = hasMore && (!busy || playing);
        DemoPlay.Content = playing ? UiStrings.T("暂停") : UiStrings.T("慢速播放");
        DemoOverview.IsEnabled = !busy && !playing;
    }
    internal void ShowDemoOverview(Guid pageId) => ShowPage(pageId,fit:true);
    private async void DemoNextClick(object sender,RoutedEventArgs e) { if (_demo is not null) await _demo.Next(); }
    private async void DemoPlayClick(object sender,RoutedEventArgs e) { if (_demo is not null) await _demo.ToggleAuto(); }
    private void DemoOverviewClick(object sender,RoutedEventArgs e) => _demo?.ShowOverviews();
    private void FitCurrentPage()
    {
        if (_demoLayout?.TryGetValue(Current.Id,out var box) == true) CanvasView.FitBounds(box);
        else CanvasView.Fit();
    }
}

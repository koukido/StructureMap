using System.Windows;
using StructureMap.Core;

namespace StructureMap;

// Transport only submits operations; the editor owns the order and draws each operation before advancing.
internal sealed class EditQueue
{
    private sealed record Job(Guid Id,LiveEdit Change);
    private readonly Queue<Job> _waiting = new();
    private readonly Dictionary<Guid,LiveAnswer> _outcomes = new();
    private readonly Queue<Guid> _retained = new();
    private Job? _active;
    private bool _working;
    private int _accepted,_completed,_failed,_cancelled;
    private string _message = "等待操作";
    internal bool IsPaused { get; private set; }

    internal async Task<LiveAnswer> Handle(LiveEdit request,CancellationToken token)
    {
        switch (request.Op)
        {
            case "enqueue":
                if (request.Change is not { } change || !MainWindow.AcceptsLiveDocument(change.DocumentId) ||
                    change.Op is not ("addPage" or "setPage" or "addChild" or "addNode" or "setNode" or "moveNode" or
                        "removeNode" or "addPort" or "setPort" or "removePort" or "connect" or "insertJunction"))
                    return new(false,"操作类型或协作文档无效。");
                if (_waiting.Count >= 400) return new(false,"队列已满，请等已有操作执行。");
                var id = request.Id == Guid.Empty ? Guid.NewGuid() : request.Id;
                if (_outcomes.ContainsKey(id) || _active?.Id == id || _waiting.Any(j=>j.Id == id))
                    return new(true,Result:new { jobId=id, duplicate=true });
                _waiting.Enqueue(new(id,change));
                _accepted++;
                Publish();
                StartPump();
                return new(true,Result:new { jobId=id, pending=_waiting.Count });
            case "queueStatus":
                return new(true,Result:new { accepted=_accepted, completed=_completed, failed=_failed,
                    pending=_waiting.Count, active=_active?.Id, paused=IsPaused, cancelled=_cancelled, message=_message });
            case "job":
                if (_outcomes.TryGetValue(request.Id,out var answer)) return answer;
                if (_active?.Id == request.Id || _waiting.Any(j=>j.Id == request.Id))
                    return new(true,Result:new { waiting=true });
                return new(false,"未找到该操作。");
            case "queuePause":
            case "queueResume":
                SetPaused(request.Op == "queuePause");
                return new(true,Result:new { paused=IsPaused });
            case "list":
            case "read":
                return MainWindow.DispatchLive(request);
            default:
                if (_working || _waiting.Count > 0) return new(false,"已有排队操作；请把新修改入队。");
                return await MainWindow.DispatchLiveAsync(request,token);
        }
    }

    internal void SetPaused(bool paused)
    {
        IsPaused = paused;
        if (!paused) StartPump();
        Publish();
    }

    internal void CancelFuture()
    {
        if (!IsPaused || _waiting.Count == 0) return;
        var unstarted = _waiting.ToArray();
        _waiting.Clear();
        foreach (var job in unstarted)
        {
            if (_active?.Id == job.Id) { _waiting.Enqueue(job); continue; }
            Remember(job.Id,new(false,"待执行操作已取消。"));
            _cancelled++;
        }
        _message = "已取消未开始的操作；现有图形保留。";
        Publish();
    }

    private void StartPump()
    {
        if (_working || IsPaused || _waiting.Count == 0) return;
        _working = true;
        _ = Pump();
    }

    private async Task Pump()
    {
        await Task.Yield(); // Acknowledge the submitter before starting the visible edit.
        try
        {
            while (!IsPaused && _waiting.TryPeek(out var job))
            {
                _active = job;
                var e = job.Change;
                _message = (e.Op switch
                {
                    "addNode"=>"新增节点", "addPort"=>"绘制接口", "connect"=>"连接", "moveNode"=>"移动",
                    "addChild"=>"建立子图", "insertJunction"=>"插入分流点", _=>"修改"
                }) + (e.Title is { } title ? $" · {title}" : "");
                Publish();
                var result = await MainWindow.DispatchLiveAsync(e,CancellationToken.None);
                if (!result.Ok && result.Error?.StartsWith("用户正在",StringComparison.Ordinal) == true)
                {
                    _message = result.Error;
                    Publish();
                    await Task.Delay(450);
                    continue; // Never take focus or skip to another item while the user edits.
                }
                _waiting.Dequeue();
                Remember(job.Id,result);
                if (!result.Ok)
                {
                    _failed++;
                    IsPaused = true;
                    _message = result.Error ?? "操作失败";
                }
                else
                {
                    _completed++;
                    if (!MainWindow.WasPresented(result))
                    {
                        IsPaused = true;
                        _message = "上一笔尚未完整显示，恢复画布后再继续。";
                    }
                }
                _active = null;
                Publish();
            }
        }
        catch (Exception error)
        {
            IsPaused = true;
            _message = error.Message;
        }
        finally
        {
            _working = false;
            _active = null;
            if (!IsPaused && _waiting.Count == 0) _message = _completed == 0 ? "等待操作" : "绘制完成，可直接编辑";
            Publish();
        }
    }

    private void Remember(Guid id,LiveAnswer answer)
    {
        _outcomes[id] = answer;
        _retained.Enqueue(id);
        if (_retained.Count > 512) _outcomes.Remove(_retained.Dequeue());
    }

    internal void Publish() => MainWindow.ShowQueueProgress(_accepted,_completed,_waiting.Count,IsPaused,_message);
}

using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using StructureMap.Core;

namespace StructureMap;

internal sealed record LiveAnswer(bool Ok, string? Error = null, object? Result = null);

internal sealed class LivePipe : IDisposable
{
    private const int RequestLimit = 65536;
    private const int ReplyLimit = 2 * 1024 * 1024;
    private readonly CancellationTokenSource _stop = new();
    internal static string Name(int pid) => $"StructureMap.Live.{pid}";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues:false) }
    };

    internal LivePipe(Dispatcher dispatcher,Func<LiveEdit,CancellationToken,Task<LiveAnswer>> handle)
    {
        var cancel = _stop.Token;
        _ = Task.Run(async () =>
        {
            while (!cancel.IsCancellationRequested)
            {
                using var server = new NamedPipeServerStream(Name(Environment.ProcessId),PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
                try
                {
                    await server.WaitForConnectionAsync(cancel);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    deadline.CancelAfter(TimeSpan.FromSeconds(15));
                    var token = deadline.Token;
                    LiveAnswer reply;
                    try
                    {
                        var bytes = await Read(server,RequestLimit,token);
                        var request = JsonSerializer.Deserialize<LiveEdit>(bytes,Options) ??
                            throw new InvalidDataException("协作指令为空。");
                        reply = await dispatcher.InvokeAsync(() => handle(request,token),DispatcherPriority.Background,token).Task.Unwrap();
                    }
                    catch (Exception error) when (error is JsonException or ArgumentException or InvalidDataException)
                    {
                        reply = new(false,error.Message);
                    }
                    byte[] body;
                    try { body = JsonSerializer.SerializeToUtf8Bytes(reply,Options); }
                    catch (JsonException)
                    {
                        body = JsonSerializer.SerializeToUtf8Bytes(new LiveAnswer(false,"无法返回操作状态，请重新读取文档。"),Options);
                    }
                    await Write(server,body.Length > ReplyLimit
                        ? JsonSerializer.SerializeToUtf8Bytes(new LiveAnswer(false,"协作返回内容过大。"),Options) : body,token);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
            }
        },cancel);
    }

    internal static async Task<LiveAnswer> Send(int pid,LiveEdit edit,CancellationToken token)
    {
        using var client = new NamedPipeClientStream(".",Name(pid),PipeDirection.InOut,PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(3500,token);
        await Write(client,JsonSerializer.SerializeToUtf8Bytes(edit,Options),token);
        var bytes = await Read(client,ReplyLimit,token);
        using var parsed = JsonDocument.Parse(bytes);
        var value = parsed.RootElement;
        return new(value.GetProperty("ok").GetBoolean(),value.GetProperty("error").GetString(),value.GetProperty("result").Clone());
    }

    private static async Task<byte[]> Read(Stream stream,int limit,CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header,token);
        var count = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (count is < 1 || count > limit) throw new InvalidDataException("协作消息大小无效。");
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer,token);
        return buffer;
    }

    private static async Task Write(Stream stream,byte[] bytes,CancellationToken token)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header,bytes.Length);
        await stream.WriteAsync(header,token);
        await stream.WriteAsync(bytes,token);
        await stream.FlushAsync(token);
    }

    public void Dispose() => _stop.Cancel();
}

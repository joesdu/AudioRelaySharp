using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;

namespace Relay;

// Full duplex: presses and releases may be acknowledged while an earlier
// four-second trial is still in progress. Each direction has one writer.
internal sealed class StudioPipe : IDisposable
{
    readonly NamedPipeClientStream pipe;
    readonly CancellationTokenSource life = new();
    readonly Channel<StudioCommand> outgoing = Channel.CreateBounded<StudioCommand>(
        new BoundedChannelOptions(128) { SingleReader = true });
    readonly ConcurrentDictionary<long, Pending> requests = new();
    readonly Task reader, writer;
    long sequence;
    int disposed;

    sealed class Pending(Action<CableStep>? progress)
    {
        public readonly TaskCompletionSource<StudioReply> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Progress(CableStep value) => progress?.Invoke(value);
    }

    StudioPipe(NamedPipeClientStream pipe)
    {
        this.pipe = pipe;
        reader = Read(life.Token);
        writer = Write(life.Token);
    }

    public bool Connected => !life.IsCancellationRequested;

    public static async Task<StudioPipe> Open(string home, int timeout, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", StudioWire.Endpoint(home), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout, token).ConfigureAwait(false);
            return new StudioPipe(pipe);
        }
        catch { pipe.Dispose(); throw; }
    }

    public Task<StudioReply> Send(StudioCommand command, Action<CableStep>? progress = null)
    {
        command.Id = Interlocked.Increment(ref sequence);
        var pending = new Pending(progress);
        requests[command.Id] = pending;
        if (!outgoing.Writer.TryWrite(command))
        {
            // Never silently discard a release. Closing the control socket
            // immediately ends any press owned by this connection.
            requests.TryRemove(command.Id, out _);
            life.Cancel();
            pending.Result.TrySetException(new IOException("音频服务连接已断开"));
        }
        return pending.Result.Task;
    }

    async Task Read(CancellationToken token)
    {
        var header = new byte[4];
        try
        {
            while (!token.IsCancellationRequested)
            {
                var reply = await StudioWire.Read(pipe, StudioJson.Default.StudioReply, header, token).ConfigureAwait(false);
                if (reply.Progress is { } step)
                {
                    if (requests.TryGetValue(reply.Id, out var current)) current.Progress(step);
                    continue;
                }
                if (!requests.TryRemove(reply.Id, out var pending)) throw new InvalidDataException();
                if (reply.Error != null) pending.Result.TrySetException(new InvalidOperationException(reply.Error));
                else pending.Result.TrySetResult(reply);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or OperationCanceledException
            or ObjectDisposedException) { }
        finally
        {
            outgoing.Writer.TryComplete();
            life.Cancel();
            pipe.Dispose();
            foreach (var entry in requests)
                if (requests.TryRemove(entry.Key, out var pending))
                    pending.Result.TrySetException(new IOException("音频服务连接已断开"));
        }
    }

    async Task Write(CancellationToken token)
    {
        using var json = new Utf8JsonWriter(Stream.Null);
        var bytes = new ArrayBufferWriter<byte>(512);
        try
        {
            await foreach (var command in outgoing.Reader.ReadAllAsync(token).ConfigureAwait(false))
                await StudioWire.Write(pipe, command, StudioJson.Default.StudioCommand, bytes, json, token)
                    .ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or OperationCanceledException
            or ObjectDisposedException) { }
        finally { life.Cancel(); }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        life.Cancel();
        pipe.Dispose();
        try { Task.WhenAll(reader, writer).GetAwaiter().GetResult(); }
        finally { life.Dispose(); }
    }
}

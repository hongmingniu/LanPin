using System.Threading.Channels;

namespace LanPin;

interface IStreamLink : IAsyncDisposable
{
    string PathName { get; }
    Task<Stream> Open(CancellationToken ct);
    Task<Stream> Accept(CancellationToken ct);
}

abstract class DuplexStream : Stream
{
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override void Flush() { }
    public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
}

sealed class BytePipe(int capacity = 262144)
{
    readonly object gate = new();
    readonly Queue<byte[]> queue = new();
    byte[]? current;
    int offset, bytes;
    bool ended;
    Exception? error;
    TaskCompletionSource changed = NewSignal();
    static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    void Signal() { var old = changed; changed = NewSignal(); old.TrySetResult(); }
    public int Buffered { get { lock (gate) return bytes; } }
    public void Push(byte[] data)
    {
        lock (gate)
        {
            if (ended) return;
            if (data.Length > capacity - bytes) throw new IOException("接收缓冲区已满");
            queue.Enqueue(data); bytes += data.Length; Signal();
        }
    }
    public void End(Exception? cause = null)
    {
        lock (gate) { ended = true; error = cause; Signal(); }
    }
    public async ValueTask PushAsync(byte[] data, CancellationToken ct)
    {
        if(data.Length>capacity)throw new IOException("接收帧过大");
        while(true)
        {
            Task wait;
            lock(gate)
            {
                if(ended)throw new IOException("接收连接已结束",error);
                if(data.Length<=capacity-bytes){queue.Enqueue(data);bytes+=data.Length;Signal();return;}
                wait=changed.Task;
            }
            await wait.WaitAsync(ct);
        }
    }
    public async ValueTask<int> Read(Memory<byte> output, CancellationToken ct)
    {
        if (output.Length == 0) return 0;
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (current == null && queue.Count > 0) { current = queue.Dequeue(); offset = 0; }
                if (current != null)
                {
                    int n = Math.Min(output.Length, current.Length - offset);
                    current.AsMemory(offset, n).CopyTo(output); offset += n; bytes -= n; Signal();
                    if (offset == current.Length) current = null;
                    return n;
                }
                if (error != null) throw new IOException("传输连接已结束", error);
                if (ended) return 0;
                wait = changed.Task;
            }
            await wait.WaitAsync(ct);
        }
    }
}

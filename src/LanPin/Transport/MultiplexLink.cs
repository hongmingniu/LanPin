using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace LanPin;

sealed class MultiplexLink : IStreamLink
{
    const int Window = 262144;
    readonly Stream wire;
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim sendGate = new(1, 1);
    readonly ConcurrentDictionary<uint, Logical> streams = new();
    readonly Channel<Stream> accepted = System.Threading.Channels.Channel.CreateBounded<Stream>(32);
    readonly Task reader;
    readonly bool creator;
    uint next;
    int disposed;
    public string PathName { get; }
    public MultiplexLink(Stream wire, bool creator, string pathName)
    {
        this.wire = wire; this.creator = creator; next = creator ? 1u : 2u; PathName = pathName;
        reader = ReadLoop();
    }
    public async Task<Stream> Open(CancellationToken ct)
    {
        stop.Token.ThrowIfCancellationRequested();
        if (streams.Count >= 32) throw new IOException("并发游戏通道已达到上限");
        uint id;
        lock (streams) { id = next; next = checked(next + 2); }
        var stream = new Logical(this, id);
        if (!streams.TryAdd(id, stream)) throw new IOException("重复的游戏通道");
        try { await Send(1, id, ReadOnlyMemory<byte>.Empty, ct); return stream; }
        catch { streams.TryRemove(id, out _); stream.Fail(new IOException("无法打开游戏通道")); throw; }
    }
    public async Task<Stream> Accept(CancellationToken ct) => await accepted.Reader.ReadAsync(ct);
    async Task Send(byte op, uint id, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stop.Token);
        await sendGate.WaitAsync(linked.Token);
        try
        {
            byte[] header = new byte[7]; header[0] = op;
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), id);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(5), checked((ushort)data.Length));
            await wire.WriteAsync(header, linked.Token);
            if (!data.IsEmpty) await wire.WriteAsync(data, linked.Token);
        }
        finally { sendGate.Release(); }
    }
    async Task ReadLoop()
    {
        Exception? failure = null;
        try
        {
            byte[] header = new byte[7];
            while (true)
            {
                await wire.ReadExactlyAsync(header, stop.Token);
                byte op = header[0]; uint id = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(1));
                int n = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(5));
                if (id == 0 || n > 16384) throw new IOException("无效的游戏通道帧");
                byte[] data = new byte[n];
                if (n > 0) await wire.ReadExactlyAsync(data, stop.Token);
                if (op == 1)
                {
                    if (n != 0 || (id % 2 == 1) == creator || streams.Count >= 32) throw new IOException("无效的通道请求");
                    var stream = new Logical(this, id);
                    if (!streams.TryAdd(id, stream) || !accepted.Writer.TryWrite(stream)) throw new IOException("游戏通道已满或重复");
                }
                else if (op == 2 && streams.TryGetValue(id, out var stream))
                { if (n == 0) throw new IOException("空的数据帧"); stream.Receive(data); }
                else if (op == 3 && n == 0)
                {
                    if (streams.TryRemove(id, out var closed))
                    { closed.End(); _ = AcknowledgeClose(id); }
                }
                else if (op == 4 && n == 4) { if (streams.TryGetValue(id, out var credited)) credited.Credit(BinaryPrimitives.ReadInt32BigEndian(data)); }
                else throw new IOException("未知的游戏通道消息");
            }
        }
        catch (Exception e) { failure = e; }
        finally
        {
            stop.Cancel(); accepted.Writer.TryComplete(failure);
            foreach (var stream in streams.Values) stream.Fail(failure ?? new IOException("连接结束"));
        }
    }
    async Task AcknowledgeClose(uint id)
    {
        // Keep draining incoming data/credit while the outbound wire is backpressured.
        try { await Send(3,id,ReadOnlyMemory<byte>.Empty,stop.Token); }
        catch { if(!stop.IsCancellationRequested)stop.Cancel(); }
    }
    sealed class Logical(MultiplexLink owner, uint id) : DuplexStream
    {
        readonly BytePipe pipe = new(Window);
        readonly object gate = new();
        readonly SemaphoreSlim writeGate = new(1, 1);
        TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int outstanding, closed;
        Exception? failure;
        void Signal() { var old = changed; changed = new(TaskCreationOptions.RunContinuationsAsynchronously); old.TrySetResult(); }
        public void Receive(byte[] data) => pipe.Push(data);
        public void End() { lock (gate) { closed = 1; Signal(); } pipe.End(); }
        public void Fail(Exception error) { lock (gate) { failure = error; closed = 1; Signal(); } pipe.End(error); }
        public void Credit(int n)
        {
            lock (gate)
            {
                if (n <= 0 || n > outstanding) throw new IOException("无效的流控确认");
                outstanding -= n; Signal();
            }
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            int n = await pipe.Read(buffer, ct);
            if (n > 0 && !owner.stop.IsCancellationRequested)
            {
                byte[] credit = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(credit, n);
                await owner.Send(4, id, credit, ct);
            }
            return n;
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, owner.stop.Token);
            await writeGate.WaitAsync(linked.Token);
            try
            {
                while (!buffer.IsEmpty)
                {
                    int n = Math.Min(buffer.Length, 16384);
                    while (true)
                    {
                        Task wait;
                        lock (gate)
                        {
                            if (failure != null) throw new IOException("游戏通道失败", failure);
                            if (closed != 0) throw new IOException("游戏通道已关闭");
                            if (outstanding + n <= Window) { outstanding += n; break; }
                            wait = changed.Task;
                        }
                        await wait.WaitAsync(linked.Token);
                    }
                    await owner.Send(2, id, buffer[..n], linked.Token); buffer = buffer[n..];
                }
            }
            finally { writeGate.Release(); }
        }
        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref closed, 1) == 0)
            {
                pipe.End(); lock (gate) Signal();
                // Keep the id until the peer closes so in-flight credit frames remain valid.
                _ = Close();
                async Task Close()
                {
                    try
                    {
                        await writeGate.WaitAsync(owner.stop.Token);
                        try { await owner.Send(3, id, ReadOnlyMemory<byte>.Empty, owner.stop.Token); }
                        finally { writeGate.Release(); }
                    }
                    catch { }
                }
            }
            base.Dispose(disposing);
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel(); wire.Dispose();
        try { await reader; } catch { }
        foreach (var stream in streams.Values) stream.Fail(new IOException("连接已断开"));
        streams.Clear(); stop.Dispose();
    }
}

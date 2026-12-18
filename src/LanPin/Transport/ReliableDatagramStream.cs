using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;

namespace LanPin;

// Bounded selective-repeat byte transport. Packet authentication precedes all state updates.
// Game payloads are still encrypted and PIN-authenticated by the existing endpoint TLS layer.
sealed class ReliableDatagramStream : DuplexStream
{
    const int Payload = 1100, Header = 34, Tag = 16, Window = 64, ReceiveCapacity = 1048576;
    sealed class Segment(uint seq, byte[] data)
    { public readonly uint Seq = seq; public readonly byte[] Data = data; public long Sent; public int Attempts; }
    readonly object gate = new();
    readonly byte[] session, key;
    readonly byte role;
    readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> transmit;
    readonly CancellationTokenSource stop = new();
    readonly BytePipe received = new(ReceiveCapacity);
    readonly SortedDictionary<uint, Segment> pending = [];
    readonly SortedDictionary<uint, byte[]> reordered = [];
    readonly SemaphoreSlim writeGate = new(1, 1);
    TaskCompletionSource changed = Signal();
    readonly Task pump;
    uint sendNext = 1, receiveNext = 1;
    int reorderedBytes, remoteWindow = Window, disposed;
    double cwnd = 4, rto = 250, smoothedRtt, variance;
    long lastReceived = Stopwatch.GetTimestamp(), lastAckSent;
    bool ackPending = true;
    Exception? failure;
    public long Retransmissions { get; private set; }
    public long InvalidPackets { get; private set; }
    static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    void Wake() { var old = changed; changed = Signal(); old.TrySetResult(); }
    public ReliableDatagramStream(byte[] sessionId, byte[] authenticationKey, byte role,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> transmit)
    {
        if (sessionId.Length != 16 || authenticationKey.Length != 32 || role > 1) throw new ArgumentException("UDP 会话参数无效");
        session = sessionId.ToArray(); key = authenticationKey.ToArray(); this.role = role; this.transmit = transmit;
        pump = Pump();
    }
    byte[] Packet(byte kind, uint seq, ReadOnlySpan<byte> data)
    {
        var packet = new byte[Header + data.Length + Tag];
        "LPD2"u8.CopyTo(packet); session.CopyTo(packet, 4); packet[20] = role; packet[21] = kind;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(22), seq);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(26), receiveNext);
        int free = ReceiveCapacity - received.Buffered - reorderedBytes;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(30), (ushort)Math.Clamp(free / Payload, 0, Window));
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(32), (ushort)data.Length);
        data.CopyTo(packet.AsSpan(Header));
        HMACSHA256.HashData(key, packet.AsSpan(0, packet.Length - Tag)).AsSpan(0, Tag).CopyTo(packet.AsSpan(packet.Length - Tag));
        return packet;
    }
    public void Receive(ReadOnlySpan<byte> packet)
    {
        lock (gate)
        {
            if (disposed != 0 || failure != null) return;
            if (packet.Length < Header + Tag || packet.Length > Header + Payload + Tag ||
                !packet[..4].SequenceEqual("LPD2"u8) || !packet.Slice(4, 16).SequenceEqual(session) || packet[20] == role || packet[20] > 1 ||
                BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(32)) != packet.Length - Header - Tag ||
                !CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key, packet[..^Tag]).AsSpan(0, Tag), packet[^Tag..]))
            { InvalidPackets++; return; }
            byte kind = packet[21]; uint seq = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(22));
            uint ack = BinaryPrimitives.ReadUInt32BigEndian(packet.Slice(26));
            int window = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(30));
            if (kind is < 1 or > 3 || ack == 0 || ack > sendNext || window > Window ||
                (kind != 1 && packet.Length != Header + Tag)) { InvalidPackets++; return; }
            long now = Stopwatch.GetTimestamp(); lastReceived = now; remoteWindow = window;
            foreach (var id in pending.Keys.TakeWhile(x => x < ack).ToArray())
            {
                var item = pending[id]; pending.Remove(id);
                if (item.Attempts == 1)
                {
                    double sample = Milliseconds(now - item.Sent);
                    if (smoothedRtt == 0) { smoothedRtt = sample; variance = sample / 2; }
                    else { variance = .75 * variance + .25 * Math.Abs(smoothedRtt - sample); smoothedRtt = .875 * smoothedRtt + .125 * sample; }
                    rto = Math.Clamp(smoothedRtt + 4 * variance, 80, 2000);
                }
                cwnd = Math.Min(Window, cwnd + 1 / cwnd);
            }
            if (kind == 3) { Fail(new IOException("对方已关闭 UDP 会话")); return; }
            if (kind == 1)
            {
                int n = packet.Length - Header - Tag;
                if (n == 0 || seq == 0) { InvalidPackets++; return; }
                if (seq >= receiveNext && (ulong)seq < (ulong)receiveNext + Window && !reordered.ContainsKey(seq)
                    && received.Buffered + reorderedBytes + n <= ReceiveCapacity)
                {
                    var data = packet.Slice(Header, n).ToArray(); reordered.Add(seq, data); reorderedBytes += n;
                    while (reordered.Remove(receiveNext, out var next))
                    {
                        reorderedBytes -= next.Length; received.Push(next); receiveNext = checked(receiveNext + 1);
                    }
                }
                ackPending = true;
            }
            Wake();
        }
    }
    void Fail(Exception error)
    {
        failure ??= error; stop.Cancel(); received.End(error); Wake();
    }
    async Task Pump()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var packets = new List<byte[]>();
                lock (gate)
                {
                    long now = Stopwatch.GetTimestamp();
                    if (Milliseconds(now - lastReceived) > 20000) throw new TimeoutException("UDP 对端超过 20 秒未响应");
                    int flight = pending.Values.Count(x => x.Attempts > 0);
                    bool reduced = false;
                    foreach (var segment in pending.Values)
                    {
                        bool retry = segment.Attempts > 0 && Milliseconds(now - segment.Sent) >= rto * Math.Min(4, 1 << Math.Min(segment.Attempts - 1, 2));
                        bool fresh = segment.Attempts == 0 && flight < Math.Min((int)cwnd, remoteWindow);
                        if (!retry && !fresh) continue;
                        if (segment.Attempts >= 12) throw new IOException("UDP 重传次数超过限制");
                        if (retry)
                        {
                            Retransmissions++;
                            if (!reduced) { cwnd = Math.Max(2, cwnd / 2); reduced = true; }
                        }
                        else flight++;
                        packets.Add(Packet(1, segment.Seq, segment.Data)); segment.Attempts++; segment.Sent = now;
                    }
                    if (ackPending || Milliseconds(now - lastAckSent) >= 3000)
                    { packets.Add(Packet(2, 0, [])); ackPending = false; lastAckSent = now; }
                }
                foreach (var packet in packets) await transmit(packet, stop.Token);
                await Task.Delay(10, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error) { lock (gate) Fail(error); }
    }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stop.Token);
        await writeGate.WaitAsync(linked.Token);
        try
        {
            while (!buffer.IsEmpty)
            {
                int n = Math.Min(Payload, buffer.Length);
                while (true)
                {
                    Task wait;
                    lock (gate)
                    {
                        if (failure != null) throw new IOException("UDP 会话失败", failure);
                        if (disposed != 0) throw new ObjectDisposedException(nameof(ReliableDatagramStream));
                        if (pending.Count < Window)
                        {
                            uint seq = sendNext; sendNext = checked(sendNext + 1);
                            pending.Add(seq, new Segment(seq, buffer[..n].ToArray())); break;
                        }
                        wait = changed.Task;
                    }
                    await wait.WaitAsync(linked.Token);
                }
                buffer = buffer[n..];
            }
        }
        finally { writeGate.Release(); }
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        int n = await received.Read(buffer, ct);
        if (n > 0) lock (gate) { ackPending = true; Wake(); }
        return n;
    }
    public override async Task FlushAsync(CancellationToken ct)
    {
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (failure != null) throw new IOException("UDP 会话失败", failure);
                if (pending.Count == 0) return;
                wait = changed.Task;
            }
            await wait.WaitAsync(ct);
        }
    }
    protected override void Dispose(bool disposing)
    {
        lock (gate)
        {
            if (disposed != 0) return;
            try { transmit(Packet(3, 0, []), CancellationToken.None).AsTask().Wait(200); } catch { }
            disposed = 1; stop.Cancel(); received.End(new IOException("UDP 会话已断开")); Wake();
            // Key bytes remain until any in-flight authenticated packet callback has left the lock.
            CryptographicOperations.ZeroMemory(key);
        }
        base.Dispose(disposing);
    }
}

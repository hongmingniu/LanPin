using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace LanPin;

sealed class WebSocketWire : DuplexStream
{
    readonly ClientWebSocket socket = new();
    readonly CancellationTokenSource stop = new();
    readonly BytePipe input = new();
    readonly SemaphoreSlim sendGate = new(1,1);
    readonly Channel<JsonElement> controls = System.Threading.Channels.Channel.CreateBounded<JsonElement>(32);
    Task? reader;
    int disposed;
    public async Task Connect(Uri uri,CancellationToken ct)
    {
        if(uri.Scheme!="wss" && !(uri.Scheme=="ws"&&uri.IsLoopback))throw new ArgumentException("协调服务器必须使用 wss:// 安全连接");
        socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(15);
        await socket.ConnectAsync(uri,ct);reader=ReadLoop();
    }
    async Task ReadLoop()
    {
        Exception? failure=null;
        try
        {
            byte[] buffer=new byte[16384];using var text=new MemoryStream();
            while(true)
            {
                var part=await socket.ReceiveAsync(buffer.AsMemory(),stop.Token);
                if(part.MessageType==WebSocketMessageType.Close)break;
                if(part.MessageType==WebSocketMessageType.Binary)
                {if(text.Length!=0)throw new IOException("协调消息帧无效");await input.PushAsync(buffer.AsSpan(0,part.Count).ToArray(),stop.Token);}
                else
                {
                    if(text.Length+part.Count>8192)throw new IOException("协调消息过长");
                    text.Write(buffer,0,part.Count);
                    if(part.EndOfMessage)
                    {
                        using var json=JsonDocument.Parse(text.ToArray());var message=json.RootElement.Clone();text.SetLength(0);
                        if(message.TryGetProperty("type",out var type)&&type.GetString()=="error")throw new IOException(message.GetProperty("message").GetString());
                        if(!controls.Writer.TryWrite(message))throw new IOException("协调消息过多");
                    }
                }
            }
        }
        catch(Exception e){failure=e;}
        finally{input.End(failure);controls.Writer.TryComplete(failure);}
    }
    public async Task SendControl(object value,CancellationToken ct)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);await sendGate.WaitAsync(ct);
        try{await socket.SendAsync(bytes,WebSocketMessageType.Text,true,ct);}
        finally{sendGate.Release();}
    }
    public async Task<JsonElement> Control(CancellationToken ct)=>await controls.Reader.ReadAsync(ct);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)=>input.Read(buffer,ct);
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data,CancellationToken ct=default)
    {
        await sendGate.WaitAsync(ct);
        try
        {
            while(!data.IsEmpty){int n=Math.Min(16384,data.Length);await socket.SendAsync(data[..n],WebSocketMessageType.Binary,true,ct);data=data[n..];}
        }
        finally{sendGate.Release();}
    }
    protected override void Dispose(bool disposing)
    {
        if(Interlocked.Exchange(ref disposed,1)==0){stop.Cancel();socket.Abort();socket.Dispose();input.End(new IOException("协调连接已断开"));}
        base.Dispose(disposing);
    }
}

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LanPin;

sealed record SmartOffer(int V,string Server,string Room,string Token,string Pin)
{
    public string Encode()=>"LanPin2:"+Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));
    public static SmartOffer Parse(string text)
    {
        text=text.Trim();if(!text.StartsWith("LanPin2:",StringComparison.Ordinal)||text.Length>8192)throw new ArgumentException("请粘贴完整的 LanPin2 分享信息");
        var value=JsonSerializer.Deserialize<SmartOffer>(Convert.FromBase64String(text[8..]))??throw new ArgumentException("分享信息无效");
        if(value.V!=2||value.Room.Length!=32||Convert.FromHexString(value.Room).Length!=16||Decode(value.Token).Length!=32)throw new ArgumentException("分享信息版本或房间无效");
        Protocol.Pin(value.Pin);var uri=new Uri(value.Server);if(uri.Scheme!="wss"&&!(uri.Scheme=="ws"&&uri.IsLoopback))throw new ArgumentException("分享中的协调服务器必须使用 wss://");
        if(!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))throw new ArgumentException("协调地址不能带账号、查询参数或片段");
        return value;
    }
    internal static byte[] Decode(string token)=>Convert.FromBase64String(token.Replace('-','+').Replace('_','/').PadRight((token.Length+3)/4*4,'='));
}

sealed class SmartLink : IStreamLink
{
    readonly WebSocketWire wire=new();
    readonly CancellationTokenSource stop=new();
    readonly Action<string> log;
    UdpClient? udp;
    MultiplexLink? mux;
    ReliableDatagramStream? reliable;
    Task? receiving;
    IPEndPoint? peer;
    byte[] room=[],token=[],proof=[];
    int reached,disposed;
    byte role;
    public string PathName=>mux?.PathName??"正在配对";
    SmartLink(Action<string> log){this.log=log;}
    public static async Task<SmartLink> Connect(bool creator,string server,string access,SmartOffer? offer,string pin,LanInterface nic,bool forceRelay,Action<string> shareReady,Action<string> log,CancellationToken ct)
    {
        var link=new SmartLink(log){role=(byte)(creator?0:1)};
        try{await link.Start(creator,server,access,offer,pin,nic,forceRelay,shareReady,ct);return link;}
        catch{await link.DisposeAsync();throw;}
    }
    async Task Start(bool creator,string server,string access,SmartOffer? offer,string pin,LanInterface nic,bool forceRelay,Action<string> shareReady,CancellationToken ct)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct,stop.Token);
        lifetime.CancelAfter(TimeSpan.FromMinutes(10));var cancel=lifetime.Token;
        var uri=new Uri(creator?server:offer!.Server);await wire.Connect(uri,cancel);
        if(creator)
        {
            await wire.SendControl(new{type="create",access,forceRelay},cancel);
            var created=await wire.Control(cancel);
            if(created.GetProperty("type").GetString()!="created")throw new IOException("协调服务器未创建房间");
            offer=new SmartOffer(2,uri.AbsoluteUri,created.GetProperty("room").GetString()!,created.GetProperty("token").GetString()!,pin);
            shareReady(offer.Encode());log("分享信息已生成，等待存档接入方；10 分钟内有效。");
        }
        else await wire.SendControl(new{type="join",room=offer!.Room,token=offer.Token,forceRelay},cancel);
        room=Convert.FromHexString(offer!.Room);token=SmartOffer.Decode(offer.Token);
        proof=HMACSHA256.HashData(Protocol.Pin(pin),Encoding.UTF8.GetBytes("LanPin UDP v2 "+offer.Room));
        using var negotiation=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Task? sending=null;string? selected=null;
        try
        {
            while(selected==null)
            {
                var message=await wire.Control(cancel);string? type=message.GetProperty("type").GetString();
                if(type=="peer")
                {
                    log(forceRelay?"双方已配对，准备中继连接。":"双方已配对，尝试 IPv4 UDP 打洞。");
                    if(forceRelay)continue;
                    var host=IPAddress.Parse(message.GetProperty("udpHost").GetString()!);int port=message.GetProperty("udpPort").GetInt32();
                    if(host.AddressFamily!=AddressFamily.InterNetwork||port<1024||port>65535)throw new IOException("无效的协调 UDP 端点");
                    if(host.Equals(IPAddress.Any)||host.GetAddressBytes()[0]>=224||(!uri.IsLoopback && (IPAddress.IsLoopback(host)||Subnet.IsPrivate(Subnet.Number(host)))))throw new IOException("协调服务返回了无效的 UDP 端点");
                    try{udp=new UdpClient(new IPEndPoint(nic.Address,0));receiving=ReceiveUdp();sending=Probes(new IPEndPoint(host,port),negotiation.Token);}
                    catch(SocketException e){log("UDP 不可用，将尝试中继："+e.Message);await wire.SendControl(new{type="fallback"},cancel);}
                }
                else if(type=="candidate")
                {
                    var host=IPAddress.Parse(message.GetProperty("host").GetString()!);int port=message.GetProperty("port").GetInt32();
                    if(host.AddressFamily!=AddressFamily.InterNetwork||port<1||port>65535||host.Equals(IPAddress.Any)||host.GetAddressBytes()[0]>=224)throw new IOException("无效的对端 UDP 候选");
                    peer=new IPEndPoint(host,port);
                }
                else if(type=="selected")selected=message.GetProperty("path").GetString();
            }
        }
        finally{negotiation.Cancel();if(sending!=null)try{await sending;}catch(Exception e)when(e is OperationCanceledException or SocketException){}}
        if(selected=="p2p"&&Volatile.Read(ref reached)!=0&&udp!=null&&peer!=null)
        {
            reliable=new ReliableDatagramStream(room,proof,role,async(data,c)=>{await udp.SendAsync(data,peer,c);});
            mux=new MultiplexLink(reliable,creator,"IPv4 P2P");log("连接路径：IPv4 P2P，游戏数据不经过协调服务器转发。");
        }
        else if(selected=="relay")
        {
            udp?.Dispose();udp=null;
            mux=new MultiplexLink(wire,creator,"加密中继");log("连接路径：加密中继；端到端 TLS/PIN 验证仍由两端完成。");
        }
        else throw new IOException("双方没有确认可用的连接路径");
    }
    byte[] Probe(string magic,byte[] signingKey)
    {
        byte[] packet=new byte[45];Encoding.ASCII.GetBytes(magic).CopyTo(packet,0);room.CopyTo(packet,4);packet[20]=role;
        RandomNumberGenerator.Fill(packet.AsSpan(21,8));HMACSHA256.HashData(signingKey,packet.AsSpan(0,29)).AsSpan(0,16).CopyTo(packet.AsSpan(29));return packet;
    }
    async Task Probes(IPEndPoint coordinator,CancellationToken ct)
    {
        int tick=0;
        while(true)
        {
            if(tick++%5==0)await udp!.SendAsync(Probe("LPR2",token),coordinator,ct);
            var target=peer;if(target!=null)await udp!.SendAsync(Probe("LPP2",proof),target,ct);
            await Task.Delay(200,ct);
        }
    }
    async Task ReceiveUdp()
    {
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var datagram=await udp!.ReceiveAsync(stop.Token);var expected=peer;
                if(expected==null||!datagram.RemoteEndPoint.Equals(expected))continue;
                var bytes=datagram.Buffer;
                if(bytes.Length==45&&bytes.AsSpan(0,4).SequenceEqual("LPP2"u8)&&bytes.AsSpan(4,16).SequenceEqual(room)&&bytes[20]==1-role&&
                    CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(proof,bytes.AsSpan(0,29)).AsSpan(0,16),bytes.AsSpan(29)))
                {
                    if(Interlocked.Exchange(ref reached,1)==0){log("已收到对端认证打洞探测。");await wire.SendControl(new{type="punch"},stop.Token);}
                }
                else if(bytes.Length>=4&&bytes.AsSpan(0,4).SequenceEqual("LPD2"u8))reliable?.Receive(bytes);
            }
        }
        catch(Exception e)when(e is OperationCanceledException or ObjectDisposedException or SocketException){if(!stop.IsCancellationRequested&&udp!=null)log("UDP 接收已结束："+e.Message);}
    }
    public Task<Stream> Open(CancellationToken ct)=>mux!.Open(ct);
    public Task<Stream> Accept(CancellationToken ct)=>mux!.Accept(ct);
    public async ValueTask DisposeAsync()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();if(mux!=null)await mux.DisposeAsync();reliable?.Dispose();udp?.Dispose();wire.Dispose();
        if(receiving!=null)try{await receiving;}catch{}
        CryptographicOperations.ZeroMemory(token);CryptographicOperations.ZeroMemory(proof);
    }
}

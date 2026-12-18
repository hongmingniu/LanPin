using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using LanPin;

static class TransportTests
{
    sealed class Bridge : IDisposable
    {
        readonly Random random = new(18421);
        readonly ConcurrentBag<Task> tasks = [];
        readonly CancellationTokenSource stop = new();
        readonly object gate = new();
        readonly double loss, corrupt;
        public ReliableDatagramStream? A,B;
        public Bridge(double loss, double corrupt=0) {this.loss=loss;this.corrupt=corrupt;}
        public ValueTask Send(bool toB,ReadOnlyMemory<byte> data,CancellationToken ct)
        {
            byte[] packet=data.ToArray();int delay;bool duplicate;
            lock(gate)
            {
                if(random.NextDouble()<loss)return ValueTask.CompletedTask;
                if(random.NextDouble()<corrupt)packet[^1]^=1;
                delay=random.Next(1,15);duplicate=random.NextDouble()<.1;
            }
            tasks.Add(Deliver());return ValueTask.CompletedTask;
            async Task Deliver()
            {
                try {await Task.Delay(delay,stop.Token);(toB?B:A)?.Receive(packet);if(duplicate){await Task.Delay(2,stop.Token);(toB?B:A)?.Receive(packet);}}
                catch(OperationCanceledException){}
            }
        }
        public void Dispose(){A?.Dispose();B?.Dispose();stop.Cancel();}
    }
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static (ReliableDatagramStream,ReliableDatagramStream,Bridge) Pair(double loss,double corrupt=0)
    {
        var session=RandomNumberGenerator.GetBytes(16);var key=RandomNumberGenerator.GetBytes(32);var bridge=new Bridge(loss,corrupt);
        var a=new ReliableDatagramStream(session,key,0,(m,c)=>bridge.Send(true,m,c));bridge.A=a;
        var b=new ReliableDatagramStream(session,key,1,(m,c)=>bridge.Send(false,m,c));bridge.B=b;
        return(a,b,bridge);
    }
    public static async Task Run(CancellationToken ct)
    {
        var (a,b,bridge)=Pair(.10,.02);using(bridge)
        {
            var sentA=RandomNumberGenerator.GetBytes(262144);var sentB=RandomNumberGenerator.GetBytes(262144);
            var readA=new byte[sentB.Length];var readB=new byte[sentA.Length];
            await Task.WhenAll(a.WriteAsync(sentA,ct).AsTask(),b.WriteAsync(sentB,ct).AsTask(),a.ReadExactlyAsync(readA,ct).AsTask(),b.ReadExactlyAsync(readB,ct).AsTask());
            Check(sentA.AsSpan().SequenceEqual(readB)&&sentB.AsSpan().SequenceEqual(readA),"Original UDP transport survives 10% loss, reordering, duplicates and corrupted tags in both directions");
            Check(a.Retransmissions+b.Retransmissions>0,"Lost UDP segments are retransmitted");
            Check(a.InvalidPackets+b.InvalidPackets>0,"Corrupted UDP packets are rejected before stream delivery");
            await Task.WhenAll(a.FlushAsync(ct),b.FlushAsync(ct));
        }
        var (left,right,bridge2)=Pair(.02);using(bridge2)
        await using(var sender=new MultiplexLink(left,true,"test"))
        await using(var receiver=new MultiplexLink(right,false,"test"))
        {
            async Task Echo()
            {
                using var stream=await receiver.Accept(ct);var bytes=new byte[32768];int total=0;
                while(total<1048576){int n=await stream.ReadAsync(bytes.AsMemory(0,Math.Min(bytes.Length,1048576-total)),ct);if(n==0)throw new EndOfStreamException();total+=n;await stream.WriteAsync(bytes.AsMemory(0,n),ct);}
            }
            async Task Player()
            {
                using var stream=await sender.Open(ct);var sent=RandomNumberGenerator.GetBytes(1048576);var received=new byte[sent.Length];
                var write=stream.WriteAsync(sent,ct).AsTask();await stream.ReadExactlyAsync(received,ct);await write;
                if(!sent.AsSpan().SequenceEqual(received))throw new IOException("Mux payload mismatch");
            }
            await Task.WhenAll(Enumerable.Range(0,4).Select(_=>Echo()).Concat(Enumerable.Range(0,4).Select(_=>Player())));
            Check(true,"Four flow-controlled game streams multiplex over lossy UDP; 4 MiB echoed exactly");
            // A fresh channel after closed ones exercises close acknowledgement and slot reuse.
            var opening=sender.Open(ct);using var accepted=await receiver.Accept(ct);using var opened=await opening;
            await opened.WriteAsync(new byte[]{17},ct);var one=new byte[1];await accepted.ReadExactlyAsync(one,ct);
            Check(one[0]==17,"Multiplexer can open a new stream after previous game channels close");
            for(int i=0;i<40;i++)
            {
                using var next=await sender.Open(ct);using var peer=await receiver.Accept(ct);
                await next.WriteAsync(new byte[]{(byte)i},ct);await peer.ReadExactlyAsync(one,ct);
                if(one[0]!=i)throw new IOException("Reused channel payload mismatch");
            }
            Check(true,"Forty sequential channel open/close cycles reuse bounded stream slots");
        }
        var (x,y,bridge3)=Pair(.03);using(bridge3)
        using(var server=new SslStream(x,true))using(var client=new SslStream(y,true,(_,_,_,_)=>true))using(var cert=Protocol.Certificate())
        {
            var pin=RandomNumberGenerator.GetBytes(16);
            async Task Host(){await server.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},ct);await Protocol.Authenticate(server,pin,true,cert.RawData,ct);await server.WriteAsync(new byte[]{91},ct);}
            async Task Guest(){await client.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="LanPin",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13},ct);await Protocol.Authenticate(client,pin,false,client.RemoteCertificate!.GetRawCertData(),ct);var one=new byte[1];await client.ReadExactlyAsync(one,ct);if(one[0]!=91)throw new IOException();}
            await Task.WhenAll(Host(),Guest());Check(true,"Existing TLS and certificate-bound PIN work over original reliable UDP");
        }
    }
}

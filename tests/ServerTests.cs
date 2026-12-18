using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using LanPin;

static class ServerTests
{
    public static async Task Run(CancellationToken ct)
    {
        var script=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../server/coordinator.cjs"));
        async Task Scenario(bool forceRelay,bool blockUdp)
        {
            string access=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var info=new ProcessStartInfo(Environment.GetEnvironmentVariable("LANPIN_NODE")??"node"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            info.ArgumentList.Add(script);info.Environment["LANPIN_ACCESS_SHA256"]=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(access))).ToLowerInvariant();
            info.Environment["LANPIN_HTTP_PORT"]="0";info.Environment["LANPIN_UDP_PORT"]="0";info.Environment["LANPIN_PUBLIC_IPV4"]="127.0.0.1";info.Environment["LANPIN_PUNCH_MS"]="1000";
            info.Environment["LANPIN_DISABLE_UDP"]=blockUdp?"1":"0";
            using var process=Process.Start(info)!;
            try
            {
                string ready=await process.StandardOutput.ReadLineAsync(ct)??throw new Exception(await process.StandardError.ReadToEndAsync(ct));
                using var json=JsonDocument.Parse(ready);int port=json.RootElement.GetProperty("httpPort").GetInt32();
                var uri=$"ws://127.0.0.1:{port}/connect";var nic=new LanInterface("loopback",IPAddress.Loopback,IPAddress.Parse("255.0.0.0"));
                using(var denied=new WebSocketWire())
                {
                    await denied.Connect(new Uri(uri),ct);await denied.SendControl(new{type="create",access="incorrect-access"},ct);
                    bool rejected=false;try{await denied.Control(ct);}catch(IOException){rejected=true;}catch(System.Threading.Channels.ChannelClosedException){rejected=true;}
                    if(!rejected)throw new Exception("Invalid coordinator access was accepted");
                }
                var offer=new TaskCompletionSource<SmartOffer>(TaskCreationOptions.RunContinuationsAsynchronously);string pin=Protocol.NewPin();
                var creating=SmartLink.Connect(true,uri,access,null,pin,nic,forceRelay,text=>offer.TrySetResult(SmartOffer.Parse(text)),Console.WriteLine,ct);
                var shared=await offer.Task.WaitAsync(TimeSpan.FromSeconds(5),ct);
                using(var denied=new WebSocketWire())
                {
                    await denied.Connect(new Uri(uri),ct);await denied.SendControl(new{type="join",room=shared.Room,token=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+','-').Replace('/','_')},ct);
                    bool rejected=false;try{await denied.Control(ct);}catch(IOException){rejected=true;}catch(System.Threading.Channels.ChannelClosedException){rejected=true;}
                    if(!rejected)throw new Exception("Invalid room token was accepted");
                }
                Console.WriteLine("PASS Wrong coordinator access and room token rejected; valid room remains usable");
                var joining=SmartLink.Connect(false,"","",shared,pin,nic,forceRelay,_=>{},Console.WriteLine,ct);
                var links=await Task.WhenAll(creating,joining);string expected=forceRelay||blockUdp?"加密中继":"IPv4 P2P";
                if(links.Any(x=>x.PathName!=expected))throw new Exception("Incorrect selected path");
                Console.WriteLine("PASS Both endpoints agree on "+expected+(blockUdp?" after UDP is deliberately blocked":""));
                await SelfTest.ThroughLink(links[0],links[1],ct);
                Console.WriteLine("PASS Real discovery and four game proxy connections, 4 MiB exact echo over "+expected);
                await links[0].DisposeAsync();await links[1].DisposeAsync();
            }
            finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync(ct);}}
        }
        await Scenario(false,false);
        await Scenario(true,false);
        await Scenario(false,true);
    }
}

using System.Net;
using System.Net.Sockets;

namespace LanPin;

static class DirectListener
{
    public static TcpListener Start(int port, bool ipv4Only = false)
    {
        if (ipv4Only || !Socket.OSSupportsIPv6) return StartV4(port);
        TcpListener? candidate = null;
        try
        {
            candidate = new TcpListener(IPAddress.IPv6Any, port);
            candidate.Server.DualMode = true;
            candidate.Start(16);
            return candidate;
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressFamilyNotSupported
            or SocketError.ProtocolNotSupported or SocketError.OperationNotSupported)
        {
            candidate?.Stop();
            return StartV4(port);
        }
        catch { candidate?.Stop(); throw; }
    }

    static TcpListener StartV4(int port)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        try { listener.Start(16); return listener; }
        catch { listener.Stop(); throw; }
    }
}

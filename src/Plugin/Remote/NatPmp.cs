using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public sealed class NatPmpAddressReply
    {
        public int ResultCode;
        public uint Epoch;
        public IPAddress ExternalAddress;
    }

    public sealed class NatPmpMapReply
    {
        public int ResultCode;
        public uint Epoch;
        public int InternalPort;
        public int ExternalPort;
        public uint LifetimeSeconds;
    }

    public interface INatPmpTransport
    {
        /// <summary>Sends one request to the gateway (with retries inside the time budget) and returns its reply, or null. Never throws.</summary>
        byte[] Exchange(IPAddress gateway, IPAddress localAddress, byte[] request, int totalTimeoutMs, CancellationToken ct);
    }

    /// <summary>NAT-PMP (RFC 6886) wire format. No sockets here.</summary>
    public static class NatPmp
    {
        public const int Port = 5351;
        public const int OpExternalAddress = 0;
        public const int OpMapUdp = 1;
        public const int OpMapTcp = 2;

        public static byte[] EncodeExternalAddressRequest() { return new byte[] { 0, OpExternalAddress }; }

        public static byte[] EncodeMapRequest(bool tcp, int internalPort, int suggestedExternalPort, uint lifetimeSeconds)
        {
            return new byte[]
            {
                0, (byte)(tcp ? OpMapTcp : OpMapUdp), 0, 0,
                (byte)(internalPort >> 8), (byte)internalPort,
                (byte)(suggestedExternalPort >> 8), (byte)suggestedExternalPort,
                (byte)(lifetimeSeconds >> 24), (byte)(lifetimeSeconds >> 16), (byte)(lifetimeSeconds >> 8), (byte)lifetimeSeconds
            };
        }

        private static uint U32(byte[] b, int i) { return ((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3]; }
        private static int U16(byte[] b, int i) { return (b[i] << 8) | b[i + 1]; }

        /// <summary>False if this is not a well-formed reply to an external address request. Check ResultCode on true.</summary>
        public static bool TryDecodeExternalAddress(byte[] r, out NatPmpAddressReply reply)
        {
            reply = null;
            if (r == null || r.Length < 8 || r[0] != 0 || r[1] != 128 + OpExternalAddress) return false;
            var x = new NatPmpAddressReply { ResultCode = U16(r, 2), Epoch = U32(r, 4) };
            if (x.ResultCode == 0)
            {
                if (r.Length < 12) return false;
                x.ExternalAddress = new IPAddress(new[] { r[8], r[9], r[10], r[11] });
            }
            reply = x;
            return true;
        }

        public static bool TryDecodeMap(byte[] r, bool tcp, out NatPmpMapReply reply)
        {
            reply = null;
            if (r == null || r.Length < 8 || r[0] != 0 || r[1] != 128 + (tcp ? OpMapTcp : OpMapUdp)) return false;
            var x = new NatPmpMapReply { ResultCode = U16(r, 2), Epoch = U32(r, 4) };
            if (x.ResultCode == 0)
            {
                if (r.Length < 16) return false;
                x.InternalPort = U16(r, 8);
                x.ExternalPort = U16(r, 10);
                x.LifetimeSeconds = U32(r, 12);
            }
            reply = x;
            return true;
        }

        public static string DescribeResult(int code)
        {
            switch (code)
            {
                case 0: return "success";
                case 1: return "unsupported version";
                case 2: return "not authorized (the feature is switched off on the router)";
                case 3: return "network failure (the router has no internet address)";
                case 4: return "out of resources";
                case 5: return "unsupported opcode";
                default: return "unknown result " + code;
            }
        }
    }

    public sealed class UdpNatPmpTransport : INatPmpTransport
    {
        private readonly int _port;
        public UdpNatPmpTransport(int port = NatPmp.Port) { _port = port; }

        public byte[] Exchange(IPAddress gateway, IPAddress localAddress, byte[] request, int totalTimeoutMs, CancellationToken ct)
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Bind(new IPEndPoint(localAddress ?? IPAddress.Any, 0));
                    var target = new IPEndPoint(gateway, _port);
                    var sw = Stopwatch.StartNew();
                    int wait = 250; // RFC 6886: start at 250 ms and double
                    var buf = new byte[64];
                    while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < totalTimeoutMs)
                    {
                        s.SendTo(request, target);
                        long until = Math.Min(totalTimeoutMs, sw.ElapsedMilliseconds + wait);
                        while (!ct.IsCancellationRequested)
                        {
                            int left = (int)(until - sw.ElapsedMilliseconds);
                            if (left <= 0) break;
                            if (!s.Poll(Math.Min(left, 200) * 1000, SelectMode.SelectRead)) continue;
                            EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                            int got;
                            try { got = s.ReceiveFrom(buf, ref ep); }
                            catch (SocketException) { break; } // e.g. ICMP port unreachable: nobody listens
                            if (!((IPEndPoint)ep).Address.Equals(gateway)) continue; // replies must come from the gateway
                            var r = new byte[got];
                            Buffer.BlockCopy(buf, 0, r, 0, got);
                            return r;
                        }
                        wait *= 2;
                    }
                }
            }
            catch { }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>Finds the home-network IPv4 address(es) to show to guests. No UnityEngine references.</summary>
    public static class NetInfo
    {
        public sealed class Candidate
        {
            public string Address;
            public string Name;
            public bool HasGateway;
            public bool LooksVirtual;
            public string Source;

            public override string ToString()
            {
                return Address + " [" + Name + "; " + (HasGateway ? "has gateway" : "no gateway") +
                       (LooksVirtual ? "; looks virtual" : "") + "; via " + Source + "]";
            }
        }

        private static readonly string[] VirtualHints =
        {
            "virtual", "vethernet", "hyper-v", "vmware", "virtualbox", "wsl", "loopback", "tap-", "tunnel",
            "tailscale", "zerotier", "wireguard", "vpn", "bluetooth", "docker", "hamachi", "npcap"
        };

        /// <summary>
        /// Best first: real adapter with a default gateway, then real without, then virtual.
        /// Never throws; <paramref name="notes"/> receives anything worth logging.
        /// </summary>
        public static List<Candidate> FindLanAddresses(List<string> notes)
        {
            var list = new List<Candidate>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        var props = ni.GetIPProperties();
                        bool gw = false;
                        try
                        {
                            foreach (var g in props.GatewayAddresses)
                                if (g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                    !g.Address.Equals(IPAddress.Any)) gw = true;
                        }
                        catch (Exception e) { notes.Add("gateway lookup failed on " + ni.Name + ": " + e.GetType().Name); }
                        string label = (ni.Name + " / " + ni.Description);
                        string lower = label.ToLowerInvariant();
                        bool virt = ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel;
                        foreach (var h in VirtualHints) if (lower.Contains(h)) virt = true;
                        foreach (var ua in props.UnicastAddresses)
                        {
                            if (!Usable(ua.Address)) continue;
                            Add(list, new Candidate { Address = ua.Address.ToString(), Name = label, HasGateway = gw, LooksVirtual = virt, Source = "adapter list" });
                        }
                    }
                    catch (Exception e) { notes.Add("adapter skipped: " + e.GetType().Name + " " + e.Message); }
                }
            }
            catch (Exception e) { notes.Add("adapter list unavailable: " + e.GetType().Name + " " + e.Message); }

            // Fallback 1: ask the OS which local address it would route outward from.
            // Connect on UDP sends no packet.
            try
            {
                using (var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    u.Connect(new IPEndPoint(IPAddress.Parse("192.0.2.1"), 9));
                    var a = ((IPEndPoint)u.LocalEndPoint).Address;
                    if (Usable(a))
                    {
                        string s = a.ToString();
                        var known = list.Find(c => c.Address == s);
                        if (known != null) known.Source += " + default route";
                        else Add(list, new Candidate { Address = s, Name = "default route", HasGateway = true, Source = "default route" });
                    }
                }
            }
            catch (Exception e) { notes.Add("default route lookup failed: " + e.GetType().Name); }

            // Fallback 2: host name lookup, only if nothing else worked.
            if (list.Count == 0)
            {
                try
                {
                    foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                        if (Usable(a)) Add(list, new Candidate { Address = a.ToString(), Name = "host name lookup", Source = "host name" });
                }
                catch (Exception e) { notes.Add("host name lookup failed: " + e.GetType().Name); }
            }

            list.Sort((x, y) => Rank(x).CompareTo(Rank(y)));
            return list;
        }

        private static int Rank(Candidate c)
        {
            int r = c.LooksVirtual ? 4 : 0;
            if (!c.HasGateway) r += 2;
            if (!c.Source.Contains("default route")) r += 1;
            return r;
        }

        private static void Add(List<Candidate> list, Candidate c)
        {
            if (!list.Exists(x => x.Address == c.Address)) list.Add(c);
        }

        private static bool Usable(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) return false;
            var b = a.GetAddressBytes();
            return !(b[0] == 169 && b[1] == 254) && b[0] != 0; // skip self-assigned "no network" addresses
        }
    }
}

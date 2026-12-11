using System;
using System.Net;
using System.Net.Sockets;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public enum AddressClass { Unknown, Public, PrivateRange, CarrierGradeNat }

    /// <summary>IPv4 helpers: strict parsing, range classification, subnet tests. No I/O.</summary>
    public static class AddressClassifier
    {
        /// <summary>Accepts only plain dotted-quad decimal ("1.2.3.4"): no spaces, signs, hex, or leading zeros.</summary>
        public static bool TryParseIPv4Strict(string s, out IPAddress address)
        {
            address = null;
            if (s == null || s.Length < 7 || s.Length > 15) return false;
            var parts = s.Split('.');
            if (parts.Length != 4) return false;
            var b = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                string p = parts[i];
                if (p.Length == 0 || p.Length > 3) return false;
                if (p.Length > 1 && p[0] == '0') return false;
                int v = 0;
                foreach (char c in p)
                {
                    if (c < '0' || c > '9') return false;
                    v = v * 10 + (c - '0');
                }
                if (v > 255) return false;
                b[i] = (byte)v;
            }
            address = new IPAddress(b);
            return true;
        }

        public static AddressClass Classify(string s)
        {
            IPAddress a;
            return TryParseIPv4Strict(s, out a) ? Classify(a) : AddressClass.Unknown;
        }

        public static AddressClass Classify(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return AddressClass.Unknown;
            byte[] b = a.GetAddressBytes();
            if (b[0] == 10) return AddressClass.PrivateRange;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return AddressClass.PrivateRange;
            if (b[0] == 192 && b[1] == 168) return AddressClass.PrivateRange;
            if (b[0] == 169 && b[1] == 254) return AddressClass.PrivateRange;
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return AddressClass.CarrierGradeNat;
            if (b[0] == 0 || b[0] == 127 || b[0] >= 224) return AddressClass.Unknown;
            if (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2)) return AddressClass.Unknown;
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return AddressClass.Unknown;
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return AddressClass.Unknown;
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return AddressClass.Unknown;
            return AddressClass.Public;
        }

        /// <summary>True for home-network ranges a router's own address can be in.</summary>
        public static bool IsPrivateLan(IPAddress a)
        {
            return Classify(a) == AddressClass.PrivateRange;
        }

        public static bool SameSubnet(IPAddress a, IPAddress b, IPAddress mask)
        {
            if (a == null || b == null || mask == null) return false;
            if (a.AddressFamily != AddressFamily.InterNetwork || b.AddressFamily != AddressFamily.InterNetwork ||
                mask.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes(), m = mask.GetAddressBytes();
            bool any = false;
            for (int i = 0; i < 4; i++)
            {
                if (m[i] != 0) any = true;
                if ((x[i] & m[i]) != (y[i] & m[i])) return false;
            }
            return any; // a 0.0.0.0 mask proves nothing
        }
    }
}

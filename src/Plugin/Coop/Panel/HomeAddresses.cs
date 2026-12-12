using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>
    /// This PC's home-network addresses (LAN addresses) that a phone can reach, and which one the panel shows.
    /// Never holds 127.0.0.1 (loopback: only this PC can open it), so a QR code is never made from an address a phone
    /// cannot reach. The bridge scans again while F8 is open and hands the result to <see cref="Update"/>.
    /// No Unity types: tests/Bridge/HomeAddressesTests.cs covers it.
    /// </summary>
    public sealed class HomeAddresses
    {
        private readonly List<string> _addresses = new List<string>(), _names = new List<string>();
        private int _index;

        public int Count { get { return _addresses.Count; } }
        public int Index { get { return _index; } }
        /// <summary>The address in view; null when there is none.</summary>
        public string Current { get { return _addresses.Count == 0 ? null : _addresses[_index]; } }
        /// <summary>The network adapter's name for the address in view.</summary>
        public string CurrentName { get { return _addresses.Count == 0 ? null : _names[_index]; } }
        /// <summary>The best address (first in the scan's order); null when there is none.</summary>
        public string Best { get { return _addresses.Count == 0 ? null : _addresses[0]; } }

        public string Address(int i) { return _addresses[i]; }
        public string Name(int i) { return _names[i]; }

        /// <summary>"Try Another Address".</summary>
        public void Next()
        {
            if (_addresses.Count > 0) _index = (_index + 1) % _addresses.Count;
        }

        /// <summary>
        /// A new scan, best first. True = the list changed (links and codes must be made again). The address in view
        /// stays in view while it still exists; otherwise the best one is shown. Loopback and empty entries are left out.
        /// </summary>
        public bool Update(IList<string> addresses, IList<string> names)
        {
            var a = new List<string>();
            var n = new List<string>();
            if (addresses != null)
                for (int i = 0; i < addresses.Count; i++)
                {
                    string one = addresses[i];
                    if (string.IsNullOrEmpty(one) || IsLoopback(one) || a.Contains(one)) continue;
                    a.Add(one);
                    n.Add(names != null && i < names.Count ? names[i] ?? "" : "");
                }
            bool same = a.Count == _addresses.Count;
            for (int i = 0; same && i < a.Count; i++) same = a[i] == _addresses[i] && n[i] == _names[i];
            if (same) return false;
            string shown = Current;
            _addresses.Clear(); _addresses.AddRange(a);
            _names.Clear(); _names.AddRange(n);
            int at = shown == null ? -1 : _addresses.IndexOf(shown);
            _index = at < 0 ? 0 : at;
            return true;
        }

        public static bool IsLoopback(string address)
        {
            return address != null && (address.StartsWith("127.", System.StringComparison.Ordinal) || address == "localhost" || address == "::1");
        }
    }
}

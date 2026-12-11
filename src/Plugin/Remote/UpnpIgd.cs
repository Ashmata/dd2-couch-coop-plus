using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public sealed class IgdService
    {
        public string ServiceType;
        public Uri ControlUrl;
    }

    public sealed class SoapResult
    {
        public bool Ok;
        public int ErrorCode;          // UPnP error code when the router answered with a fault
        public string ErrorDescription;
        public string Failure;         // transport / parse problem, in technical words
        public XmlNode Doc;

        public string Get(string name)
        {
            if (Doc == null) return null;
            var n = Doc.Find(name);
            return n == null ? null : n.Text;
        }
    }

    /// <summary>UPnP Internet Gateway Device: description parsing and SOAP calls. No sockets here.</summary>
    public static class UpnpIgd
    {
        public const int ErrNoSuchEntry = 714;
        public const int ErrConflict = 718;
        public const int ErrSamePortValuesRequired = 724;
        public const int ErrOnlyPermanentLeases = 725;
        public const int ErrConflictWithOtherMechanisms = 729;

        private static readonly string[] Preferred =
        {
            "urn:schemas-upnp-org:service:WANIPConnection:2",
            "urn:schemas-upnp-org:service:WANIPConnection:1",
            "urn:schemas-upnp-org:service:WANPPPConnection:1"
        };

        /// <summary>
        /// Router addresses must be plain http, an IPv4 literal in a home-network range, and on the same
        /// subnet as the interface the router was discovered on. Anything else is refused.
        /// </summary>
        public static bool IsAllowedRouterUrl(Uri u, LocalInterface iface, out string reason)
        {
            reason = null;
            IPAddress ip;
            if (u == null || !u.IsAbsoluteUri) { reason = "not an absolute address"; return false; }
            if (u.Scheme != "http") { reason = "not plain http"; return false; }
            if (!string.IsNullOrEmpty(u.UserInfo)) { reason = "contains credentials"; return false; }
            if (!AddressClassifier.TryParseIPv4Strict(u.Host, out ip)) { reason = "host is not an IPv4 address"; return false; }
            if (!AddressClassifier.IsPrivateLan(ip)) { reason = "not a home-network address"; return false; }
            if (iface == null || !AddressClassifier.SameSubnet(ip, iface.Address, iface.Mask)) { reason = "outside this PC's subnet"; return false; }
            return true;
        }

        /// <summary>Finds the WAN connection service and its control URL. Returns null (with why) if unusable.</summary>
        public static IgdService ParseDescription(string xml, Uri descriptionUrl, LocalInterface iface, out string why)
        {
            why = null;
            var doc = TinyXml.Parse(xml);
            if (doc == null) { why = "description is not valid XML"; return null; }
            Uri baseUrl = descriptionUrl;
            var ub = doc.Find("URLBase");
            if (ub != null && ub.Text.Length > 0)
            {
                Uri b;
                string r;
                if (Uri.TryCreate(ub.Text, UriKind.Absolute, out b) && IsAllowedRouterUrl(b, iface, out r)) baseUrl = b;
            }
            var services = new List<XmlNode>();
            doc.All("service", services);
            foreach (string want in Preferred)
            {
                foreach (var s in services)
                {
                    string type = s.ChildText("serviceType");
                    string ctl = s.ChildText("controlURL");
                    if (!string.Equals(type, want, StringComparison.Ordinal) || string.IsNullOrEmpty(ctl)) continue;
                    Uri u;
                    if (!Uri.TryCreate(baseUrl, ctl, out u)) { why = "control address is malformed"; continue; }
                    string r;
                    if (!IsAllowedRouterUrl(u, iface, out r)) { why = "control address refused: " + r; continue; }
                    return new IgdService { ServiceType = want, ControlUrl = u };
                }
            }
            if (why == null) why = "no WAN connection service in description";
            return null;
        }

        public static string BuildEnvelope(string serviceType, string action, IList<KeyValuePair<string, string>> args)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\"?>");
            sb.Append("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">");
            sb.Append("<s:Body><u:").Append(action).Append(" xmlns:u=\"").Append(TinyXml.Escape(serviceType)).Append("\">");
            if (args != null)
                foreach (var a in args)
                    sb.Append('<').Append(a.Key).Append('>').Append(TinyXml.Escape(a.Value)).Append("</").Append(a.Key).Append('>');
            sb.Append("</u:").Append(action).Append("></s:Body></s:Envelope>");
            return sb.ToString();
        }

        public static HttpCall BuildCall(IgdService svc, string action, IList<KeyValuePair<string, string>> args, int timeoutMs)
        {
            var c = new HttpCall { Method = "POST", Url = svc.ControlUrl, TimeoutMs = timeoutMs, MaxBytes = 65536 };
            c.Headers.Add(new KeyValuePair<string, string>("Content-Type", "text/xml; charset=\"utf-8\""));
            c.Headers.Add(new KeyValuePair<string, string>("SOAPAction", "\"" + svc.ServiceType + "#" + action + "\""));
            c.Body = Encoding.UTF8.GetBytes(BuildEnvelope(svc.ServiceType, action, args));
            return c;
        }

        public static SoapResult ParseReply(HttpReply reply, string action)
        {
            var r = new SoapResult();
            if (reply == null) { r.Failure = "no reply"; return r; }
            if (reply.TooLarge) { r.Failure = "reply too large"; return r; }
            if (reply.Error != null) { r.Failure = reply.Error; return r; }
            var doc = TinyXml.Parse(reply.Text);
            if (doc == null) { r.Failure = "reply is not valid XML (http " + reply.Status + ")"; return r; }
            r.Doc = doc;
            var code = doc.Find("errorCode");
            if (code != null)
            {
                int ec;
                if (!int.TryParse(code.Text, out ec)) ec = -1;
                r.ErrorCode = ec;
                var d = doc.Find("errorDescription");
                r.ErrorDescription = d == null ? "" : d.Text;
                r.Failure = "router error " + ec + (r.ErrorDescription.Length > 0 ? " (" + r.ErrorDescription + ")" : "");
                return r;
            }
            if (reply.Status != 200) { r.Failure = "http " + reply.Status; return r; }
            if (doc.Find(action + "Response") == null) { r.Failure = "unexpected reply"; return r; }
            r.Ok = true;
            return r;
        }

        public static SoapResult Invoke(IHttpTransport http, IgdService svc, string action, int timeoutMs, params string[] nameValuePairs)
        {
            try
            {
                var args = new List<KeyValuePair<string, string>>();
                for (int i = 0; i + 1 < nameValuePairs.Length; i += 2)
                    args.Add(new KeyValuePair<string, string>(nameValuePairs[i], nameValuePairs[i + 1]));
                return ParseReply(http.Send(BuildCall(svc, action, args, timeoutMs)), action);
            }
            catch (Exception e)
            {
                return new SoapResult { Failure = e.GetType().Name };
            }
        }
    }
}

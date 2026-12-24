using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Remote;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>What the bridge knows when it asks for the "Remote play" section. All plain values.</summary>
    public sealed class RemotePanelInput
    {
        /// <summary>The status of the route in view (the one whose link is shown); null = remote play does not exist in this build or failed to set up.</summary>
        public RemoteStatus Status;
        /// <summary>All switched-on routes together; null = <see cref="Status"/> is the only route.</summary>
        public RoutesSummary Overall;
        /// <summary>The host has switched remote play on (and not off again). False shows "Off" whatever the library still says.</summary>
        public bool Wanted;
        /// <summary>The route whose link is shown ("Invite link from"): the host's choice, and the only route whose link is shown.</summary>
        public RemoteRoute Route;
        /// <summary>The switch of each route, by (int)RemoteRoute; null = only the route whose link is shown, switched on.</summary>
        public bool[] Switches;
        /// <summary>Each route's status as the host should see it, by (int)RemoteRoute; null = none.</summary>
        public RemoteStatus[] Routes;
        /// <summary>The relay's name ("play.ashmatonia.dev") when a relay address is set; else null.</summary>
        public string RelayHost;
        /// <summary>The full remote join link (with its #k= key); null unless on.</summary>
        public string Link;
        /// <summary>Typed codes (docs/typed-code.md): null = not possible; "" = none yet; else "K7MP-3QXD".</summary>
        public string TypedCode;
        /// <summary>The code was made without the relay: it works only through this PC's own address (home network, router way, own port forward).</summary>
        public bool TypedCodeHomeOnly;
        public int TypedCodeSeconds;
        public bool TypedCodeWaiting;
        public string TypedCodeProblem;
        public List<SeatDetail> Seats;
        /// <summary>This PC's home-network address and port, for the port-forwarding steps while the library has none.</summary>
        public string LanAddress;
        public int Port;
    }

    /// <summary>
    /// Turns the remote library's status and the hub's facts into what the host panel shows. No Unity types, no
    /// side effects: tests/Bridge/RemotePanelTests.cs covers it. The wording here is what the host reads.
    /// </summary>
    public static class RemotePanelPresenter
    {
        public const string OffLine = "Let a friend join over the internet. They only need the link.";
        public const string Reachable = "Reachable from the internet";
        public const string QrTooLong = "Link too long for a code. Click the link to copy it:";
        public const string BadAddress = "That address does not look right. Type only the address or name, for example 93.184.216.34 or 93.184.216.34:26953.";
        public const string MarkerText = "Remote play on";
        /// <summary>The fold that holds the two direct ways (Players &amp; Settings, "Remote Play: How It Connects"). Closed by default.</summary>
        public const string AdvancedTitle = "Advanced: Direct Connection (Untested)";
        /// <summary>
        /// First thing inside the fold. Each sentence is what the code does: both ways give an http:// link to this PC's
        /// own web server (RemoteAccess.FillDirect), which a port on the router lets the internet reach; controller
        /// messages are sealed on every way (docs/sealed-channel.md).
        /// </summary>
        public const string AdvancedWarning = "Warning: these two ways need a port open on your router, so this PC can be reached from the internet. The phone page then arrives over plain http (not encrypted), so someone on the network path could change it. Game messages stay encrypted. Both ways are less tested than Auto Relay: if Auto Relay works, leave these off.";
        /// <summary>The chooser of the way whose link the invite and the QR codes use. Shown while there is something to choose.</summary>
        public const string ShownTitle = "Invite link from";
        public const string ShownAbout = "The invite and the QR codes use this way's link. It only picks the link: no way is turned on or off by it.";

        public static string RouteLabel(RemoteRoute r)
        {
            switch (r)
            {
                case RemoteRoute.Router: return "Direct through your router";
                case RemoteRoute.OwnPort: return "I forwarded a port myself";
                default: return "Auto Relay (Recommended)";
            }
        }

        /// <summary>The hub's words for a guest that came in one way: "internet (relay)" and so on.</summary>
        public static string RouteHow(RemoteRoute r)
        {
            switch (r)
            {
                case RemoteRoute.Router: return CoopHub.HowRouter;
                case RemoteRoute.OwnPort: return CoopHub.HowOwnPort;
                default: return CoopHub.HowRelay;
            }
        }

        /// <summary>
        /// Every host name of every way that is on, with that way's words, for <see cref="CoopHub.SetRouteHosts"/>.
        /// Two ways on the same name (router and own port forward to one address) cannot be told apart: "internet (direct)".
        /// </summary>
        public static Dictionary<string, string> RouteHosts(RemoteStatus[] byRoute)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (byRoute == null) return map;
            foreach (RemoteRoute r in RemoteRoutes.All)
            {
                RemoteStatus s = (int)r < byRoute.Length ? byRoute[(int)r] : null;
                if (s == null || s.Phase != RemotePhase.On || s.AllowedHosts == null) continue;
                string how = RouteHow(r), had;
                foreach (string h in s.AllowedHosts)
                {
                    if (string.IsNullOrEmpty(h)) continue;
                    map[h] = map.TryGetValue(h, out had) && had != how ? CoopHub.HowDirect : how;
                }
            }
            return map;
        }

        public static string RouteHint(RemoteRoute r)
        {
            switch (r)
            {
                case RemoteRoute.Router: return "Asks your router to open a port. Off unless you turn it on.";
                case RemoteRoute.OwnPort: return "Changes nothing on your network. Uses the port you opened in your router.";
                default: return "Your game and your friends' phones both connect to a relay: a server on the internet that passes messages between them. You set nothing up, and nobody needs your home internet address.";
            }
        }

        /// <summary>The same choice in the usual technical words.</summary>
        public static string RouteTech(RemoteRoute r)
        {
            switch (r)
            {
                case RemoteRoute.Router: return "UPnP or NAT-PMP port mapping.";
                case RemoteRoute.OwnPort: return "Manual TCP port forwarding.";
                default: return "WebSocket relay. Outbound connection only, no open ports. Game messages are encrypted end to end.";
            }
        }

        /// <summary>Short words for one route's state: "On", "Off", "Starting", "Not connected: why".</summary>
        public static string RouteState(bool on, bool wanted, RemoteStatus s)
        {
            if (!on) return "Switched off";
            if (!wanted || s == null || s.Phase == RemotePhase.Off) return "On when you start remote play";
            switch (s.Phase)
            {
                case RemotePhase.On: return "Connected";
                case RemotePhase.Working: return "Starting: " + (string.IsNullOrEmpty(s.Step) ? "getting ready…" : s.Step);
                default: return "Not connected: " + (string.IsNullOrEmpty(s.Step) ? "could not be started." : s.Step);
            }
        }

        /// <summary>The arrows of "Invite link from" go round every route, in a fixed order.</summary>
        public static RemoteRoute StepRoute(RemoteRoute r, int step)
        {
            RemoteRoute[] all = RemoteRoutes.All;
            return all[(Math.Max(0, Array.IndexOf(all, r)) + step + all.Length) % all.Length];
        }

        public static string MethodWords(RemoteMethod m)
        {
            switch (m)
            {
                case RemoteMethod.DirectUpnp:
                case RemoteMethod.DirectNatPmp: return "Direct connection through your router";
                case RemoteMethod.Relay: return "Auto Relay";
                case RemoteMethod.Manual: return "Your own port forward";
                default: return "";
            }
        }

        /// <summary>"482913" -> "482 913", the way it is read out. Anything that is not six characters is passed through.</summary>
        /// <summary>
        /// "They type K7MP-3QXD at play.ashmatonia.dev" on the relay's link; on another way (or for a code made without
        /// the relay) "They open 203.0.113.9:26953 and type K7MP-3QXD"; or how to get a code.
        /// </summary>
        public static void TypedCodeLine(RemotePanelModel m, RemotePanelInput i)
        {
            if (i.TypedCode == null) return;
            bool relay = i.Route == RemoteRoute.Relay && !string.IsNullOrEmpty(i.RelayHost) && !i.TypedCodeHomeOnly;
            string where = relay ? i.RelayHost : i.Route != RemoteRoute.Relay ? AddressOf(i.Link)
                : string.IsNullOrEmpty(i.LanAddress) || i.Port <= 0 ? null : i.LanAddress + ":" + i.Port;
            if (where == null) return;
            if (i.TypedCode.Length > 0)
            {
                int min = Math.Max(1, (i.TypedCodeSeconds + 59) / 60);
                m.TypedCode = "Friend can't scan? They " + (relay ? "type " + i.TypedCode + " at " + where : "open " + where + " and type " + i.TypedCode)
                    + ". Works " + min + " more minute" + (min == 1 ? "" : "s") + " or until 5 wrong tries.";
                m.TypedCodeButton = "New Code";
                return;
            }
            bool waiting = relay && i.TypedCodeWaiting;
            m.TypedCode = waiting ? "Asking " + i.RelayHost + " for a code…" : i.TypedCodeProblem ?? "Friend can't scan? Make a short code they can type.";
            m.TypedCodeButton = waiting ? null : "Code to Type";
        }

        /// <summary>"http://203.0.113.9:26953/#k=..." -> "203.0.113.9:26953"; an https name without its port; null if none.</summary>
        private static string AddressOf(string link)
        {
            Uri u;
            if (string.IsNullOrEmpty(link) || !Uri.TryCreate(link, UriKind.Absolute, out u)) return null;
            return u.Scheme == "https" ? "https://" + u.Authority : u.Authority;
        }

        /// <summary>"internet (relay), 73.12.x.x"; just "home network" when there is no address worth adding.</summary>
        public static string WhereText(string how, string from)
        {
            string h = string.IsNullOrEmpty(how) ? CoopHub.UnknownHow : how;
            if (h == CoopHub.UnknownHow) h = "connection unknown";
            return string.IsNullOrEmpty(from) || from == how ? h : h + ", " + from;
        }

        /// <summary>The Accept prompt: "Quinn's phone: internet (relay), 73.12.x.x".</summary>
        public static string PendingLine(string name, string how, string from)
        {
            return (string.IsNullOrEmpty(name) ? "A device" : name) + ": " + WhereText(how, from);
        }

        /// <summary>True when the device sits outside the home network (the hub's "internet (relay)", "internet (direct)" and so on).</summary>
        public static bool IsRemote(string how)
        {
            return how != null && how.StartsWith("internet", StringComparison.Ordinal);
        }

        /// <summary>
        /// What the host typed into the address field: "93.184.216.34", "my.name.example:8080", and, to be kind,
        /// a pasted "http://93.184.216.34:26953/". Empty text is fine and means "detect my address" (host null).
        /// False = show <see cref="BadAddress"/>. Port 0 = the game's own port.
        /// </summary>
        public static bool TryParseAddress(string text, out string host, out int port)
        {
            host = null;
            port = 0;
            string t = (text ?? "").Trim();
            if (t.Length == 0) return true;
            if (t.Length > 300) return false;
            string lower = t.ToLowerInvariant();
            if (lower.StartsWith("http://", StringComparison.Ordinal)) t = t.Substring(7);
            else if (lower.StartsWith("https://", StringComparison.Ordinal)) t = t.Substring(8);
            int cut = t.IndexOfAny(new[] { '/', '#', '?' });
            if (cut >= 0) t = t.Substring(0, cut);
            int colon = t.LastIndexOf(':');
            if (colon >= 0)
            {
                string p = t.Substring(colon + 1);
                if (p.Length == 0 || p.Length > 5) return false;
                int n = 0;
                foreach (char c in p)
                {
                    if (c < '0' || c > '9') return false;
                    n = n * 10 + (c - '0');
                }
                if (n < 1 || n > 65535) return false;
                port = n;
                t = t.Substring(0, colon);
            }
            host = RemoteAccess.NormalizeHost(t);
            if (host != null) return true;
            port = 0;
            return false;
        }

        /// <summary>One way as Players &amp; Settings shows it: its name, switch, state and words.</summary>
        private static RemotePanelWay Way(RemotePanelInput i, RemoteRoute r)
        {
            bool on = i.Switches == null ? r == i.Route : i.Switches[(int)r];
            RemoteStatus s = i.Routes != null ? i.Routes[(int)r] : r == i.Route ? i.Status : null;
            string state = RouteState(on, i.Wanted, s);
            return new RemotePanelWay
            {
                Label = RouteLabel(r), Hint = RouteHint(r), Tech = RouteTech(r), On = on, State = state,
                Bad = state.StartsWith("Not connected", StringComparison.Ordinal)
            };
        }

        public static RemotePanelModel Build(RemotePanelInput i)
        {
            var m = new RemotePanelModel();
            if (i == null || i.Status == null)
            {
                m.Summary = "Not available";
                return m;
            }
            RemoteStatus s = i.Status;
            m.Available = true;
            bool relayOn = i.Switches == null ? i.Route == RemoteRoute.Relay : i.Switches[(int)RemoteRoute.Relay];
            m.RelayHost = relayOn ? i.RelayHost : null;
            m.Relay = Way(i, RemoteRoute.Relay);
            m.Router = Way(i, RemoteRoute.Router);
            m.OwnPort = Way(i, RemoteRoute.OwnPort);
            // A direct way that is switched on is named outside the closed "Advanced" fold: nothing that is on is hidden.
            if (m.Router.On) m.DirectOn.Add(m.Router.Label + " (" + m.Router.State + ")");
            if (m.OwnPort.On) m.DirectOn.Add(m.OwnPort.Label + " (" + m.OwnPort.State + ")");
            m.ShownLabel = RouteLabel(i.Route);
            m.ShownIndex = Array.IndexOf(RemoteRoutes.All, i.Route);
            m.ShownCount = RemoteRoutes.All.Length;
            // With Auto Relay alone there is nothing to choose. The chooser never moves by itself.
            m.ShownChoice = m.DirectOn.Count > 0 || i.Route != RemoteRoute.Relay;
            string shownState = (i.Route == RemoteRoute.Router ? m.Router : i.Route == RemoteRoute.OwnPort ? m.OwnPort : m.Relay).State;

            // The host's switch decides "off"; between the press and the library's first step it reads "Getting ready".
            RemotePhase all = i.Overall == null ? s.Phase : i.Overall.Phase;
            RemotePhase phase = !i.Wanted ? RemotePhase.Off : all == RemotePhase.Off ? RemotePhase.Working : all;
            InstructionSet steps = s.Instructions;
            if (steps == null || steps.Steps == null || steps.Steps.Count == 0)
                steps = PortForwardInstructions.Build(string.IsNullOrEmpty(s.LanAddress) ? i.LanAddress : s.LanAddress, s.Port > 0 ? s.Port : i.Port, null, s.PublicAddress);
            m.InstructionsTitle = steps.Title;
            for (int n = 0; n < steps.Steps.Count; n++) m.InstructionSteps.Add((n + 1) + ". " + steps.Steps[n]);

            switch (phase)
            {
                case RemotePhase.Working:
                    m.State = RemotePanelState.Working;
                    m.Summary = "Starting";
                    string step = i.Overall == null ? (s.Phase == RemotePhase.Working ? s.Step : null) : i.Overall.Step;
                    m.Lines.Add(!string.IsNullOrEmpty(step) ? step : "Getting ready…");
                    break;
                case RemotePhase.On:
                    m.State = RemotePanelState.On;
                    m.Summary = "On";
                    m.Headline = Reachable;
                    if (s.Phase == RemotePhase.On)
                    {
                        // Only the route in view gives the link: never another one in its place.
                        m.MethodText = MethodWords(s.Method);
                        m.Link = i.Link;
                        TypedCodeLine(m, i);
                        if (s.Warnings != null)
                            foreach (string w in s.Warnings)
                                if (!string.IsNullOrEmpty(w)) { m.Warnings.Add(w); if (w == RemoteAccess.WarnRelayAway) m.LinkDown = true; }
                    }
                    else m.ShownNote = "No link from " + RouteLabel(i.Route) + " (" + shownState + "). Another way is connected: to show its link, pick it at \"" + ShownTitle + "\" under Players & Settings, \"Remote Play: How It Connects\".";
                    if (i.Seats != null)
                        foreach (SeatDetail d in i.Seats)
                            if (d != null && !d.IsHost && d.CanKick && d.Connected && IsRemote(d.How))
                                m.Devices.Add(new RemotePanelDevice { Seat = d.Seat, Name = d.Name, Where = WhereText(d.How, d.From) });
                    break;
                case RemotePhase.Failed:
                    m.State = RemotePanelState.Failed;
                    m.Summary = "Not connected";
                    string why = i.Overall == null ? s.Step : i.Overall.Step;
                    m.Alert = string.IsNullOrEmpty(why) ? "Remote play could not be started." : why;
                    break;
                default:
                    m.State = RemotePanelState.Off;
                    m.Summary = "Off";
                    m.Lines.Add(OffLine);
                    break;
            }
            return m;
        }
    }
}

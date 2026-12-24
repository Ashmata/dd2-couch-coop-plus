using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Connections: opening, the sealed transport, hello and joining, closing.
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ connections

        public const string HowRelay = "internet (relay)", HowRouter = "internet (router)",
            HowOwnPort = "internet (own port forward)", HowDirect = "internet (direct)";
        /// <summary>
        /// Passed on by a proxy on this PC (a loopback socket with a forwarded address) under a name no way of ours
        /// gave: a reverse proxy of the host's own. The relay's guests arrive the same way and read <see cref="HowRelay"/>.
        /// </summary>
        public const string HowProxy = "internet (proxy)";

        private volatile Dictionary<string, string> _routeHosts = new Dictionary<string, string>();

        /// <summary>
        /// Which way in each internet host name belongs to ("play.example.dev" -> <see cref="HowRelay"/>), from every
        /// way that is on. The Host a guest used names the way it came, so the relay and a direct way can both be on
        /// and still be told apart. Words only: the Host header is the guest's to write.
        /// </summary>
        public void SetRouteHosts(IDictionary<string, string> hostToHow)
        {
            _routeHosts = hostToHow == null ? new Dictionary<string, string>()
                : new Dictionary<string, string>(hostToHow, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The address says where the device is; the Host it used says which way it took, if that fits.</summary>
        private string RouteHow(ClientInfo info, string how)
        {
            string via;
            if (string.IsNullOrEmpty(info.Host) || !_routeHosts.TryGetValue(info.Host, out via)) return how;
            if (info.ViaProxy) return via == HowRelay ? via : how;
            return how == HowDirect && via != HowRelay ? via : how;
        }

        private void OnOpened(ClientInfo info)
        {
            if (_conns.ContainsKey(info.Id)) return; // both server events were subscribed: the first one wins
            Where w = Describe(info.PeerAddress, info.ViaProxy, info.DisplayRemote);
            w.How = RouteHow(info, w.How);
            var c = new Conn { Id = info.Id, OpenedMs = _clock.NowMs, How = w.How, From = w.From, Place = w.Place };
            _conns[info.Id] = c;
            if (info.ShareTool) { OpenShare(c); return; }       // the host's screen share page: Hub/ScreenShare.cs
            if (!info.Sealed)
            {
                if (_allowLegacy) return;
                _log("conn " + c.Id + " used a version 1 link, which is switched off; closed");
                CloseConn(c, 1008, "old link");
                return;
            }
            // One channel per connection, never reused. The server speaks first so the hello can name this connection.
            c.Channel = SealedChannel.ForServer(_key.Key);
            Send(c, new JsonOut().Obj().Str("type", "hi").Num("protocol", CoopView.SealedProtocolVersion)
                .Str("sid", c.Channel.LocalId).Str("e", c.Channel.Offer()).EndObj().ToString());
        }

        /// <summary>
        /// The one way out for every message. A sealed connection gets the text sealed; sealing and handing the
        /// frame to the transport happen under one lock per connection, so frames leave in the order they were sealed.
        /// </summary>
        private bool Send(Conn c, string json)
        {
            if (c.Closed) return false;
            if (c.Channel == null) return _net.Send(c.Id, json);
            lock (c.SendLock)
            {
                string frame;
                try { frame = c.Channel.Seal(json); }
                catch (System.Text.EncoderFallbackException e)
                {
                    // A bug on our side: some text holds half a character. MiniJson.Quote should make this impossible.
                    _log("ERROR conn " + c.Id + " message not sent, text that cannot be encoded: " + e.Message + " in " + json.Substring(0, Math.Min(60, json.Length)));
                    return false;
                }
                catch (ArgumentException)
                {
                    // Too large for a sealed frame. Nothing was sealed, so the channel is still in step; skip this one.
                    SealLog("conn " + c.Id + " message of " + json.Length + " characters is too large to seal; not sent");
                    return false;
                }
                return _net.Send(c.Id, frame);
            }
        }

        /// <summary>Closes from our side. The entry stays until the transport reports the close, but is deaf and mute from now on.</summary>
        private void CloseConn(Conn c, int code, string reason)
        {
            if (c.Closed) return;
            c.Closed = true;
            _net.Close(c.Id, code, reason);
        }

        /// <summary>At most one line every few seconds, however many bad frames arrive.</summary>
        private void SealLog(string line)
        {
            long now = _clock.NowMs;
            if (now - _sealLogAt < SealLogEveryMs) { _sealLogSkipped++; return; }
            _log(line + (_sealLogSkipped > 0 ? " (" + _sealLogSkipped + " similar line(s) not logged)" : ""));
            _sealLogAt = now;
            _sealLogSkipped = 0;
        }

        private void OnClosed(int id)
        {
            Conn c;
            if (!_conns.TryGetValue(id, out c)) return;
            _conns.Remove(id);
            if (!c.Closed) c.MayReturn = true;                   // the line dropped; the host did not end it
            ShareConnClosed(c);                                  // screen share: Hub/ScreenShare.cs
            if (c.PendingId != 0) TickPending(_clock.NowMs);     // the request stays (asleep) until the phone is back or 5 minutes pass: Hub/HostActions.cs
            if (c.Seat == 0) return;
            foreach (var other in _conns.Values) if (other.Seat == c.Seat) return;
            _session.MarkAway(c.Seat);
            Pointers.Enter(c.Seat, "");
            _log("seat " + c.Seat + " lost its controller (conn " + id + ")");
        }

        private void OnText(int id, string text)
        {
            Conn c;
            if (!_conns.TryGetValue(id, out c) || c.Closed) return;
            if (c.Channel != null)
            {
                // Sealed connection: the frame must open, in order, or the connection ends. No reason is given to the other side.
                string plain, error;
                if (!c.Channel.TryOpen(text, out plain, out error))
                {
                    SealLog("conn " + c.Id + " sent a frame that does not open (" + error + "); closed");
                    CloseConn(c, 1008, "bad frame");
                    return;
                }
                text = plain;
            }
            var m = MiniJson.ParseFlat(text);
            string type;
            if (m == null || !m.TryGetValue("type", out type)) return; // unreadable: ignore
            if (c == _shareConn) { ShareText(c, type, m); return; }    // the host's screen share page: Hub/ScreenShare.cs
            if (c.Channel != null && !c.HelloOk && type == "key")
            {
                // From here on this connection has a key of its own, so another guest with the same link cannot read its seat token.
                string half;
                bool ok;
                m.TryGetValue("e", out half);
                lock (c.SendLock) ok = c.Channel.Agree(half);
                if (!ok) CloseConn(c, 1008, "bad key");
                return;
            }
            if (c.Channel != null && !c.HelloOk && type != "hello") return; // nothing counts before the hello
            switch (type)
            {
                case "hello": Hello(c, m); break;
                case "ping": Ping(c, m); break;
                case "act": Act(c, m); break;
                case "look":
                    // Only the newest one counts; it is answered in Pump.
                    string looked;
                    if (c.Seat == 0) break;
                    uint unit;
                    if (TryId(m, "actor", out unit)) { if (m.ContainsKey("quiet")) c.ReadActor = unit; else c.LookActor = unit; break; } // 0 = stop looking; quiet = only the stats, nothing on the Shared Screen
                    if (TryId(m, "moves", out unit)) { c.ReadMoves = unit; break; }
                    if (m.TryGetValue("skill", out looked) && looked != null && looked.Length <= 80)
                    {
                        c.Look = looked;
                        if (!TryId(m, "target", out c.LookTarget)) c.LookTarget = 0;
                        if (!TryId(m, "hero", out c.LookHero)) c.LookHero = 0;
                    }
                    else if (_director != null && m.TryGetValue("option", out looked) && looked != null && looked.Length <= 64)
                    {
                        string decision;
                        m.TryGetValue("decision", out decision);
                        _director.OnLook(decision, looked);
                    }
                    break;
                case "manage": Manage(c, m); break;
                case "roll":
                    string toRoll;
                    if (c.Seat != 0) RollDice(c.Seat, m.TryGetValue("decision", out toRoll) && toRoll != null ? toRoll : "");
                    break;
                case "camp":
                    if (c.Seat == 0 || Camp == null) break;
                    string answer = Camp.Handle(c.Seat, m, Icons);
                    if (answer != null) Send(c, answer);
                    break;
                case "at":
                    string at;
                    if (c.Seat != 0 && m.TryGetValue("name", out at)) Pointers.Point(c.Seat, at, _clock.NowMs);
                    if (c.Seat != 0 && m.TryGetValue("room", out at)) Pointers.Enter(c.Seat, at);
                    break;
                case "loot":
                    if (c.Seat == 0 || Loot == null) break;
                    string took = Loot.Handle(c.Seat, m);
                    if (took != null) Send(c, took);
                    break;
                case "inn":
                    if (c.Seat == 0 || Inn == null) break;
                    string told = Inn.Handle(c.Seat, m);
                    if (told != null) Send(c, told);
                    break;
                case "pc":
                    // The host's own phone, and guests when the host allows it. Only over the sealed link.
                    if (Pc == null || !Pc.May(c.Seat) || c.Channel == null) break;
                    c.PcFront = Pc.Handle(c.Seat, m, _clock.NowMs);
                    TellPc(c);
                    break;
                case "join":
                    uint waiting;
                    string yes;
                    if (c.Seat != Session.HostSeat || c.Channel == null || !TryId(m, "id", out waiting) || !m.TryGetValue("ok", out yes)) break;
                    if (yes == "true") ApprovePending((int)waiting); else RejectPending((int)waiting);
                    break;
                case "hero": HeroMessage(c, m); break;             // pass a hero on, ask for one: Hub/Heroes.cs
                case "playFor":
                case "remove": HostSeatCommand(c, type, m); break; // the host's phone: Hub/HostPhoneSeats.cs
                case "screen": ScreenMessage(c, m); break;          // run end, tutorials, memories: Hub/ScreenCards.cs
                case "signal": SignalMessage(c, m); break;          // pings and reactions: Hub/Signals.cs
                case "dibs": DibsMessage(c, m); break;              // dibs on bag items: Hub/Dibs.cs
                case "wish": WishMessage(c, m); break;              // trinket wishlist: Hub/Wishlist.cs
                case "drop": DropMessage(c, m); break;              // "Drop from bag": Hub/Dropping.cs
                case "sell": SellMessage(c, m); break;              // selling from the shared bag: Hub/Selling.cs
                case "watch": WatchMessage(c, m); break;            // screen share: Hub/ScreenShare.cs
                case "qr": ViewerQr(c, m); break;                   // the join link's code for a watcher: Hub/Viewers.cs
                case "rtc": RtcFromGuest(c, m); break;
                case "panel":
                    if (c.Seat == Session.HostSeat && TogglePanel != null) { _log("seat " + c.Seat + " pressed the host panel button"); TogglePanel(); }
                    break;
                case "vote":
                case "ready":
                case "decline":
                case "propose": Decide(c, type, m); break;
                case "rename":
                    string name;
                    if (c.Seat != 0 && m.TryGetValue("name", out name)) _session.Rename(c.Seat, name);
                    break;
            }
        }

        private void Hello(Conn c, Dictionary<string, string> m)
        {
            string token, name;
            m.TryGetValue("token", out token);
            m.TryGetValue("name", out name);
            string seen;
            int seenId;
            c.SignalSeen = m.TryGetValue("signalSeen", out seen) && int.TryParse(seen, out seenId) && seenId >= 0 ? seenId : -1;
            if (c.Channel != null)
            {
                // The hello must name OUR connection id, which is new for every connection: a recording of an
                // earlier connection, played back from its start, cannot contain it.
                string peer;
                m.TryGetValue("peer", out peer);
                bool ok = c.HelloOk && peer == null ? true : TextEquals(peer, c.Channel.LocalId);
                if (!ok)
                {
                    SealLog("conn " + c.Id + " hello does not name this connection; closed");
                    CloseConn(c, 1008, "bad hello");
                    return;
                }
                c.HelloOk = true;
            }
            string role;
            if (m.TryGetValue("role", out role) && role == "watch" && c.Channel != null) { ViewerHello(c, m); return; }   // the watch link: Hub/Viewers.cs
            // The HOST CONTROLLER QR's one-time code (Hub/HostClaim.cs): to the host's one confirm. Not live = a normal join, told why.
            string claimNote;
            if (HostClaimHello(c, m, name, out claimNote)) return;
            // A second hello on the same socket keeps the identity it already has.
            if (string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(c.Token)) token = c.Token;
            // A device the host kicked with "forget" starts again as a stranger.
            if (!string.IsNullOrEmpty(token) && _forgotten.Contains(token)) token = null;

            JoinResult j = null;
            if (!string.IsNullOrEmpty(token))
            {
                if (_refused.Contains(token))
                {
                    SendWelcome(c, "rejected", token, 0, "", "The host did not accept this device.");
                    return;
                }
                j = _session.Reconnect(token);
                // A token this session never issued (kept from an earlier game launch): treat as a new device.
                if (j.Code == JoinCode.Rejected) j = null;
            }
            if (j == null)
            {
                // A new device: it waits for the host. Holding a token for a seat or a waiting place (above) is the only other way in.
                if (NoRoomToWait(c))
                {
                    SendWelcome(c, "rejected", "", 0, "", PendingFull);
                    return;
                }
                // The connection only exists because it proved the link key (sealed) or carried the session token (version 1).
                j = _session.RequestJoin(_session.SessionToken, name);
            }

            if (j.Code == JoinCode.Seated)
            {
                Seat(c, j);
            }
            else if (j.Code == JoinCode.Pending)
            {
                string device;
                bool asHost = IsHostClaim(j.PendingId, out device);
                Wait(c, j, asHost ? HostClaimWait : claimNote != null ? claimNote + " " + j.Message : j.Message, asHost);
            }
            else
            {
                c.Seat = 0;
                c.PendingId = 0;
                SendWelcome(c, "rejected", "", 0, "", j.Message);
            }
        }

        /// <summary>
        /// Too many are waiting already, in all or from this device's address. Never asked for a device that is let in.
        /// Counts requests, not connections: one whose phone sleeps still holds its place, so asking and leaving again and
        /// again gains nothing. When full, the oldest sleeping request from the same address makes room (a phone that lost its token),
        /// else the oldest sleeping one from whichever address holds the most places, if that is more than one.
        /// </summary>
        private bool NoRoomToWait(Conn c)
        {
            int all = 0, here = 0;
            var held = new Dictionary<string, int>();                    // address -> places it holds
            var oldest = new Dictionary<string, KeyValuePair<long, int>>(); // address -> since when its oldest sleeper sleeps, and which
            foreach (var p in _session.PendingJoins())
            {
                if (p.PendingId == c.PendingId) continue;
                all++;
                Where w;
                if (!_pendingWhere.TryGetValue(p.PendingId, out w) || string.IsNullOrEmpty(w.Place)) continue;
                int n;
                held.TryGetValue(w.Place, out n);
                held[w.Place] = n + 1;
                if (w.Place == c.Place) here++;
                long slept;
                KeyValuePair<long, int> first;
                if (_pendingAlone.TryGetValue(p.PendingId, out slept) && !_claimWaiting.ContainsKey(p.PendingId) && (!oldest.TryGetValue(w.Place, out first) || slept < first.Key))
                    oldest[w.Place] = new KeyValuePair<long, int>(slept, p.PendingId);
            }
            foreach (var v in _viewers.Values)
            {
                if (v.Approved || v.Conn == c || v.Conn.Closed) continue;
                all++;
                if (!string.IsNullOrEmpty(c.Place) && v.Conn.Place == c.Place) here++;
            }
            if (all < MaxWaiting && here < MaxWaitingPerPlace) return false;
            KeyValuePair<long, int> goes;
            if (string.IsNullOrEmpty(c.Place) || !oldest.TryGetValue(c.Place, out goes))
            {
                if (here >= MaxWaitingPerPlace) return true;
                int most = 1;
                goes = new KeyValuePair<long, int>(0, 0);
                foreach (var kv in oldest) if (held[kv.Key] > most) { most = held[kv.Key]; goes = kv.Value; }
                if (goes.Value == 0) return true;
            }
            DropPending(goes.Value, "its phone was gone and another device asks");
            return false;
        }

        /// <summary>The same device opened a new connection: the old one goes, so one device never holds two places.</summary>
        private void Retire(Conn old, string message, string why)
        {
            old.PendingId = 0;
            Send(old, new JsonOut().Obj().Str("type", "bye").Str("message", message).EndObj().ToString());
            CloseConn(old, 1000, why);
        }

        /// <summary>The device waits in "Needs You Now" for the host.</summary>
        private void Wait(Conn c, JoinResult j, string message, bool hostClaim = false)
        {
            c.Token = j.Token;
            c.Seat = 0;
            c.PendingId = j.PendingId;
            foreach (var old in new List<Conn>(_conns.Values))
                if (old != c && old.PendingId == j.PendingId && !old.Closed) Retire(old, "This page was opened again on this device.", "waiting moved");
            _pendingWhere[j.PendingId] = new Where { How = c.How, From = c.From, Place = c.Place };
            if (_pendingAlone.Remove(j.PendingId)) _viewerRev++; // back from sleep
            _pendingDetails = null;
            string shown = "";
            foreach (var p in _session.PendingJoins()) if (p.PendingId == j.PendingId) shown = p.Name;
            _log("conn " + c.Id + " waiting for the host (" + shown + ", " + c.How + ", token " + TextClean.Tail(j.Token) + ")");
            SendWelcome(c, "pending", j.Token, 0, shown, message, hostClaim);
        }

        /// <summary>Binds the connection to its seat, retires an older connection of that seat, sends welcome + view.</summary>
        private void Seat(Conn c, JoinResult j)
        {
            foreach (var old in new List<Conn>(_conns.Values))
            {
                if (old.Id == c.Id || old.Seat != j.Seat) continue;
                old.Seat = 0;
                Send(old, new JsonOut().Obj().Str("type", "bye").Str("message", "This seat was opened on another device.").EndObj().ToString());
                old.MayReturn = old.Token == j.Token;
                CloseConn(old, 1000, "seat moved");
                _log("conn " + old.Id + " retired: seat " + j.Seat + " opened on conn " + c.Id);
            }
            c.Token = j.Token;
            c.Seat = j.Seat;
            c.PendingId = 0;
            _seatTokens[j.Seat] = j.Token;
            _seatWhere[j.Seat] = new Where { How = c.How, From = c.From };
            _whereRev++;
            _log("conn " + c.Id + " is seat " + j.Seat + " (" + _session.NameOf(j.Seat) + ", " + c.How + ", token " + TextClean.Tail(j.Token) + ")");
            SendWelcome(c, "seated", j.Token, j.Seat, _session.NameOf(j.Seat), j.Message);
            SendView(c);
            ReplayMissedSignals(c, c.SignalSeen);
        }

        /// <param name="hostClaim">Waiting with the host code (Hub/HostClaim.cs): the page says "Confirm on the PC".</param>
        private void SendWelcome(Conn c, string status, string token, int seat, string name, string message, bool hostClaim = false)
        {
            var o = new JsonOut().Obj().Str("type", "welcome").Str("status", status).Str("token", token ?? "")
                .Num("seat", seat).Str("name", name ?? "")
                .Num("protocol", c.Channel != null ? CoopView.SealedProtocolVersion : CoopView.ProtocolVersion).Str("message", message ?? "");
            // The client's connection id as we saw it: the page checks it is its own, so our frames cannot be an old recording either.
            if (c.Channel != null) o.Str("echo", c.Channel.PeerId ?? "");
            if (hostClaim) o.Bool("hostClaim", true);
            c.RefusedMs = status == "rejected" ? _clock.NowMs : -1; // closed in Pump, after the phone has read why
            Send(c, o.EndObj().ToString());
        }

        private void Ping(Conn c, Dictionary<string, string> m)
        {
            string raw;
            double d;
            long n = 0;
            if (m.TryGetValue("n", out raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d) &&
                d > long.MinValue && d < long.MaxValue) n = (long)d;
            if (c.Seat != 0) _session.Touch(c.Seat);
            int ms;
            if (c.Seat != 0 && m.TryGetValue("ms", out raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) _session.NoteDelay(c.Seat, ms);
            Send(c, "{\"type\":\"pong\",\"n\":" + n.ToString(CultureInfo.InvariantCulture) + "}");
        }
    }
}

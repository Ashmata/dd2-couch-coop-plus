using System;
using Dd2CouchCoopPlus.Plugin.Remote;
using UnityEngine;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The Players &amp; Settings tab, second part: what guests may do, the host's mouse and keys, how remote play connects, same Wi-Fi, About.</summary>
    public sealed partial class PanelDrawer
    {
        private const string FieldName = "dd2ss.address";

        private float Settings(PanelTheme t, PanelModel p, HostPanelModel m, HostPanelActions a, float y)
        {
            y = Group(t, 0f, y + 30f, "Guests May");
            if (Switch(t, ref y, m.GuestsDrive, "Drive and use the mouse", "Steer the coach and click in the game from a phone.") && a.SetGuestsDrive != null) a.SetGuestsDrive(!m.GuestsDrive);
            if (Switch(t, ref y, m.GuestsSpend, "Spend candles", "Buy at the Altar of Hope.") && a.SetGuestsSpend != null) a.SetGuestsSpend(!m.GuestsSpend);

            y = Group(t, 0f, y + 14f, "My Mouse and Keys");
            if (Switch(t, ref y, p.GuardEnabled, "Wait on guests' turns", "In a fight, only the player whose turn it is can act.") && a.SetGuard != null) a.SetGuard(!p.GuardEnabled);
            if (Switch(t, ref y, m.ManageGuardOn, "Only change my own heroes", "Other players' heroes are left to them.") && a.SetManageGuard != null) a.SetManageGuard(!m.ManageGuardOn);
            if (Switch(t, ref y, m.ShieldOn, "Keep clicks on this panel", "Off: a click here also hits the game behind it.") && a.SetShield != null) a.SetShield(!m.ShieldOn);

            RemotePanelModel r = m.Remote;
            if (r != null && r.Available) y = Connection(t, r, a, Group(t, 0f, y + 14f, "Remote Play: How It Connects"));

            y = Group(t, 0f, y + 24f, "Same Wi-Fi");
            y = Say(0f, y, Wide, m.HomeOff ? HostFlow.HomeOffLine
                : string.IsNullOrEmpty(m.Url) ? HostFlow.NoHomeNetwork : "On: phones on " + HostFlow.SameNetwork + " can join from the room.", t.PanelText) + 8f;
            if (!m.HomeOff && !string.IsNullOrEmpty(m.UrlNote)) y = Say(0f, y, Wide, "Network in use: " + m.UrlNote, t.PanelSmall) + 8f;
            if (!m.HomeOff && m.UrlCount > 1)
            {
                if (B.Press(t, new Rect(0f, y, Wide, High), "Try Another Address (" + (m.UrlIndex + 1) + " of " + m.UrlCount + ")", true, false) && a.NextAddress != null) a.NextAddress();
                y += High;
            }

            y = Group(t, 0f, y + 24f, "About");
            y = Say(0f, y, Wide, HostFlow.VersionLine(m.Version) + ", an Ashmatonian Mod by Ashmatonia Studios.", t.PanelText) + 8f;
            y = UpdateSwitch(t, m, a, y + 6f);
            // Ashmata, 2026-12-22: a quiet, always-findable way to say thanks. Thanks first; the words never hint at future work.
            y = Say(0f, y + 10f, Wide, "DD2 Couch Co-op+ is free. If you enjoy it and would like to say thanks, a tip is welcome and never needed.", t.PanelSmall) + 4f;
            if (B.Link(t, new Rect(0f, y, Wide, 26f), "Say thanks: the studio's Ko-fi page") && a.OpenSupport != null) a.OpenSupport();
            y += 34f;
            return Say(0f, y, Wide, HostPanelModel.Legal, t.PanelSmall);
        }

        /// <summary>
        /// How remote play connects. Auto Relay is the one way shown. The two direct ways (router, own port forward) are
        /// under the "Advanced" fold, closed at every opening, with the warning first. A direct way that is on is named
        /// under the closed fold, and "Invite link from" (whose link the invite shows) appears whenever there is a choice:
        /// nothing that is on is hidden, and nothing switches by itself.
        /// </summary>
        private float Connection(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y)
        {
            y = Way(t, r.Relay, RemoteRoute.Relay, r, a, y) + 4f;

            if (B.Fold(t, new Rect(0f, y, Wide, 32f), RemotePanelPresenter.AdvancedTitle, _advanced)) _next = () => _advanced = !_advanced;
            y += 38f;
            if (!_advanced)
                foreach (string line in r.DirectOn) y = Say(22f, y, Wide - 22f, "On: " + line, t.PanelGoldText) + 4f;
            else
            {
                y = Say(0f, y, Wide, RemotePanelPresenter.AdvancedWarning, t.PanelGoldText) + 16f;
                y = Way(t, r.Router, RemoteRoute.Router, r, a, y);
                y = Way(t, r.OwnPort, RemoteRoute.OwnPort, r, a, y);
                y = OwnAddress(t, r, a, y);
            }

            if (r.ShownChoice)
            {
                // Which way's link the invite shows: the host's own choice, in reach whenever more than Auto Relay is in play.
                y = Say(0f, y + 12f, Wide, RemotePanelPresenter.ShownTitle, t.PanelText) + 4f;
                int step = B.Choose(t, new Rect(0f, y, Wide, High), r.ShownLabel ?? "", r.ShownIndex, r.ShownCount);
                if (step != 0 && a.RemoteStepShown != null) a.RemoteStepShown(step);
                y = Say(0f, y + High + 18f, Wide, RemotePanelPresenter.ShownAbout, t.PanelSmall);
            }
            if (!string.IsNullOrEmpty(r.MethodText)) y = Say(0f, y + 6f, Wide, "The invite's watch link uses: " + r.MethodText + ".", t.PanelSmall);
            foreach (RemotePanelAction act in r.Actions)
            {
                if (act == null || string.IsNullOrEmpty(act.Label)) continue;
                y += 8f;
                if (B.Press(t, new Rect(0f, y, Wide, High), act.Label, true, act.Primary) && act.Run != null && a.Run != null) a.Run(act.Run);
                y += High;
            }
            return y;
        }

        /// <summary>One way: its switch with the plain words, its state, the technical words. Turning one on or off leaves the others as they are.</summary>
        private float Way(PanelTheme t, RemotePanelWay w, RemoteRoute route, RemotePanelModel r, HostPanelActions a, float y)
        {
            if (w == null) return y;
            if (Switch(t, ref y, w.On, w.Label ?? "", w.Hint ?? "") && a.RemoteToggleRoute != null)
            {
                // Switching the own-port way on takes the address in the field. A bad one is said in red (the bridge) and
                // the switch stays off, instead of quietly going on with the old address.
                bool taking = route == RemoteRoute.OwnPort && !w.On;
                if (taking && a.RemoteSetAddress != null) a.RemoteSetAddress(_manual);
                if (!taking || AddressOk()) a.RemoteToggleRoute(route);
            }
            y -= 8f;
            if (!string.IsNullOrEmpty(w.State)) y = Say(40f, y, Wide - 40f, w.State, w.Bad ? t.PanelBad : t.PanelText) + 4f;
            if (!string.IsNullOrEmpty(w.Tech)) y = Say(40f, y, Wide - 40f, "Technical: " + w.Tech, t.PanelSmall);
            return y + 14f;
        }

        /// <summary>Under the own-port way: the host's public address, Paste and Apply, and the router steps.</summary>
        private float OwnAddress(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y)
        {
            bool on = r.OwnPort != null && r.OwnPort.On;
            y = Say(40f, y, Wide - 40f, "Your public address. Leave it empty to find it automatically.", t.PanelText) + 4f;
            const float bw = 96f;
            Address(t, new Rect(0f, y, Wide - 2f * bw - 20f, 36f));
            if (B.Press(t, new Rect(Wide - 2f * bw - 8f, y - 2f, bw, High), "Paste", true, false))
            {
                try { _pasted = CleanPaste(GUIUtility.systemCopyBuffer); } // read now, shown from the next frame
                catch (Exception) { _pasted = null; }
            }
            // Apply: saves the address and, when this way is already on, starts it again with the new one.
            bool applied = Time.unscaledTime - _appliedAt < 2f;
            if (B.Press(t, new Rect(Wide - bw, y - 2f, bw, High), applied ? "Applied" : "Apply", true, false) && a.RemoteApplyAddress != null)
            {
                if (AddressOk()) _appliedAt = Time.unscaledTime;
                a.RemoteApplyAddress(_manual);
            }
            y = Say(0f, y + 46f, Wide, "Apply saves the address" + (on ? " and starts this way again with it." : "; it is used when you turn this way on."), t.PanelSmall) + 8f;
            if (B.Fold(t, new Rect(0f, y, Wide, 32f), "Router Steps", _steps)) _next = () => _steps = !_steps;
            y += 38f;
            if (!_steps) return y;
            foreach (string line in r.InstructionSteps)
                if (!string.IsNullOrEmpty(line)) y = Say(0f, y, Wide, line, t.PanelSmall) + 4f;
            return y;
        }

        private void Address(PanelTheme t, Rect box)
        {
            if (_typeDead) { GUI.Label(box, _manual.Length == 0 ? "(use Paste)" : _manual, t.Field); return; }
            try
            {
                GUI.SetNextControlName(FieldName);
                _manual = GUI.TextField(box, _manual, 260, t.Field) ?? "";
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e)
            {
                _typeDead = true;
                if (_log != null) _log("[Dd2CouchCoopPlus][panel] the address field cannot take typing here (" + e.GetType().Name + "); use Paste");
            }
        }

        /// <summary>The field holds a usable address (empty counts: the mod then finds it by itself).</summary>
        private bool AddressOk()
        {
            string host;
            int port;
            return RemotePanelPresenter.TryParseAddress(_manual, out host, out port);
        }

        private void NoteTextFocus()
        {
            try { TextFocused = GUIUtility.keyboardControl != 0 && GUI.GetNameOfFocusedControl() == FieldName; }
            catch (ExitGUIException) { throw; }
            catch (Exception) { TextFocused = false; }
        }

        /// <summary>The first line of the clipboard, trimmed and cut to a sane length.</summary>
        private static string CleanPaste(string text)
        {
            string s = (text ?? "").Trim();
            int cut = s.IndexOfAny(new[] { '\r', '\n' });
            if (cut >= 0) s = s.Substring(0, cut).Trim();
            return s.Length > 260 ? s.Substring(0, 260) : s;
        }

        private static bool Switch(PanelTheme t, ref float y, bool on, string label, string about)
        {
            float tall = Height(t.PanelSmall, about, Wide - 40f);
            bool pressed = B.Check(t, new Rect(0f, y, Wide, 26f + tall), on, label);
            Say(40f, y + 26f, Wide - 40f, about, t.PanelSmall);
            y += 26f + tall + 14f;
            return pressed;
        }
    }
}

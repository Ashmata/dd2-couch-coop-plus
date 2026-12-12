using System;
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
            return Say(0f, y, Wide, HostPanelModel.Legal, t.PanelSmall);
        }

        /// <summary>For the few who need it: the way chooser, its switch, its words, and the own-port address and router steps.</summary>
        private float Connection(PanelTheme t, RemotePanelModel r, HostPanelActions a, float y)
        {
            int step = B.Choose(t, new Rect(0f, y, Wide, High), r.ModeLabel ?? "", r.ModeIndex, r.ModeCount);
            if (step != 0 && a.RemoteStepMode != null) a.RemoteStepMode(step);
            y += High + 18f;
            // Each way has its own switch; turning one on or off leaves the others as they are.
            if (!string.IsNullOrEmpty(r.RouteState)) y = Say(0f, y, Wide, r.RouteState, r.RouteState.StartsWith("Not connected", StringComparison.Ordinal) ? t.PanelBad : t.PanelText) + 8f;
            if (B.Press(t, new Rect(0f, y, Wide, High), r.RouteOn ? "Turn This Way Off" : "Turn This Way On", true, false) && a.RemoteToggleRoute != null)
            {
                // Switching the own-port way on takes the address in the field. A bad one is said in red (the bridge) and
                // the switch stays off, instead of quietly going on with the old address.
                bool taking = r.ModeManual && !r.RouteOn;
                if (taking && a.RemoteSetAddress != null) a.RemoteSetAddress(_manual);
                if (!taking || AddressOk()) a.RemoteToggleRoute();
            }
            y += High + 14f;
            y = Say(0f, y, Wide, r.ModeHint ?? "", t.PanelText);
            if (!string.IsNullOrEmpty(r.ModeTech)) y = Say(0f, y + 10f, Wide, "Technical: " + r.ModeTech, t.PanelSmall);
            if (r.RouteLines.Count > 0)
            {
                y += 10f;
                foreach (string line in r.RouteLines) y = Say(0f, y, Wide, line, t.PanelSmall) + 2f;
            }
            if (!string.IsNullOrEmpty(r.MethodText)) y = Say(0f, y + 6f, Wide, "The invite's watch link uses: " + r.MethodText + ".", t.PanelSmall);
            foreach (RemotePanelAction act in r.Actions)
            {
                if (act == null || string.IsNullOrEmpty(act.Label)) continue;
                y += 8f;
                if (B.Press(t, new Rect(0f, y, Wide, High), act.Label, true, act.Primary) && act.Run != null && a.Run != null) a.Run(act.Run);
                y += High;
            }
            if (!r.ModeManual) return y;
            y = Say(0f, y + 14f, Wide, "Your public address. Leave it empty to find it automatically.", t.PanelText) + 4f;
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
            y = Say(0f, y + 46f, Wide, "Apply saves the address" + (r.RouteOn ? " and starts this way again with it." : "; it is used when you turn this way on."), t.PanelSmall) - 52f + 8f;
            y += 52f;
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

using UnityEngine;
using Dd2CouchCoopPlus.Plugin.Coop.Update;
using B = Dd2CouchCoopPlus.Plugin.Coop.Panel.PanelBrush;

namespace Dd2CouchCoopPlus.Plugin.Coop.Panel
{
    /// <summary>The update line above the tabs, and "What's new" in place of the tab while it is open (docs/host-panel.md, "Updates").</summary>
    public sealed partial class PanelDrawer
    {
        private const float LinkW = 120f;
        private bool _notes;

        private bool NotesOpen(HostPanelModel m)
        {
            return _notes && m.Update != null && m.Update.Version != null && !string.IsNullOrEmpty(m.Update.Notes);
        }

        private float UpdateLine(PanelTheme t, HostPanelModel m, HostPanelActions a, float x, float y)
        {
            UpdateView v = m.Update;
            if (v == null || !v.Shown) return y;
            string line = UpdateText.Line(v);
            var choices = UpdateText.Choices(v);
            bool notes = choices.Contains(UpdateChoice.Notes), cancel = choices.Contains(UpdateChoice.Cancel);
            bool main = choices.Contains(UpdateChoice.Install) || choices.Contains(UpdateChoice.Retry);
            const float w = 110f;
            GUIStyle style = v.Phase == UpdatePhase.Failed ? t.PanelBad : v.Phase == UpdatePhase.Idle ? t.PanelGood : t.PanelGold;
            if (cancel)
            {
                // Like the other status lines: the words, and one button at the right.
                float h = Mathf.Max(High, Height(style, line, Wide - w - 12f) + 8f);
                Say(x, y + 8f, Wide - w - 12f, line, style);
                if (B.Press(t, new Rect(x + Wide - w, y, w, High), "Cancel", true, false) && a.Update != null) a.Update(UpdateChoice.Cancel);
                y += h + 2f;
                if (notes) { if (B.Link(t, new Rect(x, y, LinkW, 24f), NotesLabel())) Toggle(); y += 26f; }
                return y + 6f;
            }
            float room = notes || (!main && choices.Contains(UpdateChoice.Dismiss)) ? Wide - LinkW - 8f : Wide;
            float top = y;
            y = Say(x, y, room, line, style) + 6f;
            if (notes) { if (B.Link(t, new Rect(x + Wide - LinkW, top, LinkW, 24f), NotesLabel(), true)) Toggle(); }
            else if (!main && choices.Contains(UpdateChoice.Dismiss) && B.Link(t, new Rect(x + Wide - LinkW, top, LinkW, 24f), "Dismiss", true) && a.Update != null) a.Update(UpdateChoice.Dismiss);
            if (main)
            {
                UpdateChoice go = choices.Contains(UpdateChoice.Install) ? UpdateChoice.Install : UpdateChoice.Retry;
                if (B.Press(t, new Rect(x, y, Wide - LinkW - 12f, High), UpdateText.Label(go), true, true) && a.Update != null) a.Update(go);
                if (B.Link(t, new Rect(x + Wide - LinkW, y + 9f, LinkW, 24f), "Dismiss", true) && a.Update != null) { _notes = false; a.Update(UpdateChoice.Dismiss); }
                y += High;
            }
            return y + 10f;
        }

        private string NotesLabel() { return _notes ? "Hide what's new" : UpdateText.Label(UpdateChoice.Notes); }

        private void Toggle() { _next = () => { _notes = !_notes; _hostQr = false; _scroll = Vector2.zero; }; }

        /// <summary>The release notes as plain text, where the tab would be.</summary>
        private float Notes(PanelTheme t, UpdateView v)
        {
            float y = Group(t, 0f, 4f, "What's New in " + v.Version);
            y = Say(0f, y, Wide, v.Notes, t.PanelText) + 14f;
            if (B.Link(t, new Rect(0f, y, Wide, 26f), "Close")) Toggle();
            return y + 30f;
        }

        /// <summary>The switch under About (Players &amp; Settings).</summary>
        private float UpdateSwitch(PanelTheme t, HostPanelModel m, HostPanelActions a, float y)
        {
            if (m.Update == null) return y;
            bool on = m.Update.CheckOn;
            if (Switch(t, ref y, on, "Check for updates", "Once when the game starts, asks GitHub if a newer version is out. Off: the mod never asks.") && a.SetCheckUpdates != null) a.SetCheckUpdates(!on);
            return y;
        }
    }
}

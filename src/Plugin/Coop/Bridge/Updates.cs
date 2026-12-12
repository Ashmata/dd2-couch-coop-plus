using System;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using Dd2CouchCoopPlus.Plugin.Coop.Update;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Updates (docs/host-panel.md, "Updates"): one check at game start, the F8 line, and Setup started as the game quits.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs). The rules live in Coop/Update/Updater.cs.
    /// </summary>
    public partial class CoopBridge
    {
        private Updater _updater;

        private sealed class ConfigUpdateStore : IUpdateStore
        {
            private readonly ConfigEntry<bool> _on;
            private readonly ConfigEntry<string> _dismissed, _last;
            private bool _plainOn = true;
            private string _plainDismissed = "", _plainLast = "";

            public ConfigUpdateStore(ConfigFile file)
            {
                if (file == null) return; // no settings file: defaults for this session only
                _on = file.Bind("Updates", "Check for updates", true, "On = once when the game starts, the mod asks GitHub whether a newer version is out, and F8 says so. Off = the mod never asks.");
                _dismissed = file.Bind("Updates", "Dismissed version", "", "The version whose update line you dismissed. It shows again when a newer one comes out.");
                _last = file.Bind("Updates", "Last version run", "", "The mod version that ran last; F8 says \"Updated to\" once when it goes up.");
            }

            public bool CheckOn { get { return _on != null ? _on.Value : _plainOn; } set { if (_on != null) _on.Value = value; else _plainOn = value; } }
            public string Dismissed { get { return _dismissed != null ? _dismissed.Value : _plainDismissed; } set { if (_dismissed != null) _dismissed.Value = value ?? ""; else _plainDismissed = value ?? ""; } }
            public string LastRun { get { return _last != null ? _last.Value : _plainLast; } set { if (_last != null) _last.Value = value ?? ""; else _plainLast = value ?? ""; } }
        }

        private void StartUpdates()
        {
            try
            {
                ConfigFile file = null;
                PluginInfo info;
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(Plugin.Guid, out info) && info != null && !ReferenceEquals(info.Instance, null)) file = info.Instance.Config;
                _updater = new Updater(Plugin.Version, new RealUpdateWeb(Plugin.Version), new RealUpdateFiles(), new RealUpdateStarter(), new ConfigUpdateStore(file), LogRaw,
                    work => ThreadPool.QueueUserWorkItem(_ => { try { work(); } catch (Exception e) { LogRaw("[Dd2CouchCoopPlus][update] " + e.GetType().Name + " " + e.Message); } }));
                _updater.Begin();
            }
            catch (Exception e) { LogRaw("[Dd2CouchCoopPlus][update] not started: " + e.GetType().Name + " " + e.Message); }
        }

        private void InstallUpdateOnQuit()
        {
            var u = _updater;
            if (u == null) return;
            try { u.InstallOnQuit(Paths.GameRootPath); }
            catch (Exception e) { LogRaw("[Dd2CouchCoopPlus][update] " + e.GetType().Name + " " + e.Message); }
        }

        private void UpdateAction(Action<Updater> act)
        {
            _uiActions.Add(() => { var u = _updater; if (u != null) act(u); });
        }

        /// <summary>The plain panel's update line (Shift+F8): the same words as the themed one.</summary>
        private void DrawPlainUpdate()
        {
            UpdateView v = _frame.Update;
            if (v == null || !v.Shown) return;
            UnityEngine.GUILayout.Label(UpdateText.Line(v), v.Phase == UpdatePhase.Failed ? _title : _label);
            UnityEngine.GUILayout.BeginHorizontal();
            foreach (UpdateChoice c in UpdateText.Choices(v))
            {
                UpdateChoice pick = c;
                if (UnityEngine.GUILayout.Button(UpdateText.Label(pick), _button)) _uiActions.Add(() => { if (pick == UpdateChoice.Notes) _plainNotes = !_plainNotes; else RunUpdateChoice(pick); });
            }
            UnityEngine.GUILayout.EndHorizontal();
            if (_plainNotes && !string.IsNullOrEmpty(v.Notes)) UnityEngine.GUILayout.Label(v.Notes, _small);
        }

        private bool _plainNotes;

        private void RunUpdateChoice(UpdateChoice c)
        {
            var u = _updater;
            if (u == null) return;
            switch (c)
            {
                case UpdateChoice.Install: case UpdateChoice.Retry: u.Download(); break;
                case UpdateChoice.Cancel: u.Cancel(); break;
                case UpdateChoice.Dismiss: u.Dismiss(); break;
            }
        }
    }
}

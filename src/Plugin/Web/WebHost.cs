using System;
using System.Collections.Generic;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Web
{
    /// <summary>
    /// Experiment S4: embedded controller page and live connection.
    /// The only Unity-facing file of the web host; everything else in this folder is plain .NET.
    /// F8 toggles a small panel with the address; F7 pushes a counter update to all controllers;
    /// F6 cuts all controller connections on purpose so their automatic reconnect can be watched.
    /// </summary>
    public class WebHost : MonoBehaviour
    {
        public const int DefaultPort = 26953;
        private const string Prefix = "[Dd2CouchCoopPlus][web] ";
        private const float AutoBumpSeconds = 10f;

        private ExperimentSession _session;
        private readonly List<string> _urls = new List<string>();
        private string _status = "not started";
        private bool _showPanel = true;
        private bool _legacyInputBroken;
        private float _nextAutoBump;
        private Rect _panel = new Rect(12, 12, 560, 150);

        private static void Log(string line)
        {
            // BepInEx log sources are thread-safe; network threads call this too.
            try
            {
                var l = Plugin.Log;
                if (l != null) l.LogInfo(Prefix + line);
            }
            catch { }
        }

        private void Start()
        {
            try
            {
                var page = ExperimentSession.LoadPage(typeof(WebHost).Assembly);
                if (page == null)
                {
                    _status = "controller page missing from the plugin file";
                    Log("ERROR " + _status);
                    return;
                }
                _session = new ExperimentSession(page, Log);
                _session.Start(DefaultPort, 4);

                var notes = new List<string>();
                var candidates = NetInfo.FindLanAddresses(notes);
                foreach (var n in notes) Log("network note: " + n);
                if (candidates.Count == 0) Log("no home-network address found; only this PC can connect");
                foreach (var c in candidates) Log("address candidate: " + c);
                // The one place the full token is logged: the address guests need.
                foreach (var c in candidates)
                {
                    string url = "http://" + c.Address + ":" + _session.Port + "/?t=" + _session.Token;
                    _urls.Add(url);
                    Log("open " + url);
                }
                string local = "http://127.0.0.1:" + _session.Port + "/?t=" + _session.Token;
                _urls.Add(local);
                Log("open " + local + "  (this PC only)");
                _status = "running on port " + _session.Port;
                _nextAutoBump = Time.realtimeSinceStartup + AutoBumpSeconds;
            }
            catch (Exception e)
            {
                _status = "failed to start: " + e.GetType().Name + " " + e.Message;
                Log("ERROR " + _status);
                StopServer();
            }
        }

        private void Update()
        {
            var s = _session;
            if (s == null || !s.Running) return;
            try
            {
                s.Pump();

                if (!_legacyInputBroken)
                {
                    try
                    {
                        if (Input.GetKeyDown(KeyCode.F8)) TogglePanel();
                        if (Input.GetKeyDown(KeyCode.F7)) s.Bump("F7 pressed on the host");
                        if (Input.GetKeyDown(KeyCode.F6)) s.DropAllConnections();
                    }
                    catch (Exception e)
                    {
                        // Game built without the old input system: fall back to key events in OnGUI.
                        _legacyInputBroken = true;
                        Log("legacy input unavailable (" + e.GetType().Name + "); using on-screen key events instead");
                    }
                }

                if (Time.realtimeSinceStartup >= _nextAutoBump)
                {
                    _nextAutoBump = Time.realtimeSinceStartup + AutoBumpSeconds;
                    s.Bump("automatic 10 s tick");
                }
            }
            catch (Exception e)
            {
                Log("update error: " + e.GetType().Name + " " + e.Message);
            }
        }

        private void TogglePanel()
        {
            _showPanel = !_showPanel;
            Log("panel " + (_showPanel ? "shown" : "hidden"));
        }

        private void OnGUI()
        {
            try
            {
                var ev = Event.current;
                if (_legacyInputBroken && ev != null && ev.type == EventType.KeyDown)
                {
                    if (ev.keyCode == KeyCode.F8) TogglePanel();
                    else if (ev.keyCode == KeyCode.F7 && _session != null) _session.Bump("F7 pressed on the host");
                    else if (ev.keyCode == KeyCode.F6 && _session != null) _session.DropAllConnections();
                }
                if (!_showPanel) return;

                _panel.height = 110 + 20 * _urls.Count;
                GUI.Box(_panel, "DD2 Couch Co-op+: controller test (F8 hide, F7 send update, F6 cut connections)");
                float y = _panel.y + 24;
                float x = _panel.x + 8;
                float w = _panel.width - 16;
                GUI.Label(new Rect(x, y, w, 20), "Server: " + _status);
                y += 20;
                foreach (var u in _urls)
                {
                    GUI.Label(new Rect(x, y, w, 20), u);
                    y += 20;
                }
                var s = _session;
                GUI.Label(new Rect(x, y, w, 20), "Controllers connected: " + (s == null ? 0 : s.ConnectionCount) +
                                                 "    Counter: " + (s == null ? 0 : s.Counter));
                y += 20;
                GUI.Label(new Rect(x, y, w, 20), "Last message: " + (s == null ? "" : s.LastMessage));
            }
            catch (Exception)
            {
                // Never let a drawing problem spam the log or disturb the game.
            }
        }

        private void StopServer()
        {
            var s = _session;
            if (s == null) return;
            try { if (s.Running) s.Stop(); }
            catch (Exception e) { Log("stop error: " + e.Message); }
        }

        private void OnDestroy()
        {
            Log("component destroyed; stopping server");
            StopServer();
        }

        private void OnApplicationQuit()
        {
            StopServer();
        }
    }
}

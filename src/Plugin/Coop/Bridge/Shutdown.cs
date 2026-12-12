using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop.Panel;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;
using Dd2CouchCoopPlus.Plugin.Qr;
using Dd2CouchCoopPlus.Plugin.Remote;
using Dd2CouchCoopPlus.Plugin.Web;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Stopping everything: on Stop, when the component is destroyed and when the game quits.
    /// Part of <see cref="CoopBridge"/> (Coop/CoopBridge.cs).
    /// </summary>
    public partial class CoopBridge
    {
        private void StopAll()
        {
            try { if (_shareBrowser != null) _shareBrowser.Close(); } catch { }   // the screen share window ends with the mod
            try { if (_shareTitle != null && _shareTitle.Active) { _shareTitle.Restore(); Log("game window title restored"); } } catch { }
            try { _listeners.Unsubscribe(); } catch { }
            try { NativeInputGuard.SetBlocked(false, null); } catch { }
            try { NativeInputGuard.HostMayManageHero = null; NativeInputGuard.OwnerNameForHero = null; } catch { }
            try { NativeInputGuard.NativeDecisionHandler = null; NativeInputGuard.LastDecisionNotice = null; } catch { }
            try { NativeInputGuard.SetUiShield(null); } catch { }
            var s = _server;
            try { if (s != null && _hub != null && _hub.SayGameOver() > 0) System.Threading.Thread.Sleep(250); } catch { }   // let the goodbye leave first
            StopRemoteForGood(s, _hub);
            _server = null;
            _hub = null;
            _harvester = null;
            IconHarvester.OrderBusy = false;
            if (s != null)
            {
                try { s.Stop(); }
                catch (Exception e) { Log("stop error: " + e.Message); }
            }
            var r = _random;
            _random = null;
            if (r != null) r.Dispose();
        }

        /// <summary>
        /// Quit and destroy: close the router port and stop the helper before the process goes. This one waits (a few
        /// seconds at most), because nothing may be left open behind a closed game. Safe to call twice.
        /// </summary>
        private void StopRemoteForGood(MiniServer server, CoopHub hub)
        {
            _closing = true;
            var routes = _routes;
            _routes = null;
            try { if (server != null) server.ClearRemoteAllowList(); } catch { }
            try { if (hub != null) hub.SetPin(null); } catch { }
            _remoteUrl = null;
            if (routes == null) return;
            try { routes.StopForGood(); } catch { } // a start or stop already under way finishes first
            DrainRemoteLog(int.MaxValue);
        }

        private void OnDestroy()
        {
            Log("component destroyed; stopping");
            StopAll();
            try { NativeInputGuard.DisposeShield(); } catch { }
            if (_bgTex != null) Destroy(_bgTex);
            if (_qrTex != null) Destroy(_qrTex);
            if (_dice != null) _dice.Dispose();
            var panel = _panel;
            _panel = null;
            if (panel != null) panel.Dispose();
        }

        private void OnApplicationQuit()
        {
            StopAll();
            InstallUpdateOnQuit(); // last: a checked Setup starts and waits for the game to be gone
        }
    }
}

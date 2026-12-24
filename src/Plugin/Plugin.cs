using BepInEx;
using BepInEx.Logging;
using Dd2CouchCoopPlus.Core;

namespace Dd2CouchCoopPlus.Plugin
{
    [BepInPlugin(Guid, Name, Version)]
    public partial class Plugin : BaseUnityPlugin
    {
        public const string Guid = "ashmatonia.dd2couchcoopplus";
        public const string Name = "DD2 Couch Co-op+";
        public const string Version = "1.0.5";

        internal static ManualLogSource Log;
        /// <summary>F6 checks and the F8 combinations for developing the mod. Only a developers' own build can switch them on (AttachDevTools).</summary>
        internal static bool TestKeys;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo($"[Dd2CouchCoopPlus] loaded v{Version}, protocol {CoreInfo.ProtocolVersion}.");
            // The game destroys the loader's own object shortly after startup (seen in the first test),
            // so our components live on a separate hidden object that survives scene changes.
            var host = new UnityEngine.GameObject("Dd2CouchCoopPlusHost");
            host.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            // Each part on its own: after a game update one of them may no longer load, and F8 must still open and say so.
            Attach("game hooks", () => host.AddComponent<Adapter.GameHooks>());
            Attach("the co-op bridge", () => host.AddComponent<Coop.CoopBridge>());
            Attach("title screen", () => Coop.TitleScreen.Install(host, Config));
            Attach("developer tools", () => AttachDevTools(host));
            Log.LogInfo("[Dd2CouchCoopPlus] host object created");
        }

        private static void Attach(string what, System.Action a)
        {
            try { a(); }
            catch (System.Exception e) { Log.LogError("[Dd2CouchCoopPlus] " + what + " could not start (was the game updated?): " + e.GetType().Name + ": " + e.Message); }
        }

        /// <summary>Tools for developing the mod attach here in the developers' own builds. The released mod has none, and then this call is compiled away.</summary>
        partial void AttachDevTools(UnityEngine.GameObject host);
    }
}

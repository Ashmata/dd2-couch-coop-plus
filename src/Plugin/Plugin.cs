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
        public const string Version = "1.0.3";

        internal static ManualLogSource Log;
        /// <summary>Harmless checks on F6 (icon report, dice sounds).</summary>
        internal static bool TestKeys;
        /// <summary>The old experiment keys (F2 to F4, F7, F9 to F12). They can block the host or act in the game, and sit beside F8, so they have their own switch.</summary>
        internal static bool ExperimentKeys;

        private void Awake()
        {
            Log = Logger;
            TestKeys = Config.Bind("Testing", "Test keys", false, "For developing the mod: F6 writes an icon report, Shift+F6 plays the dice sounds.").Value;
            ExperimentKeys = Config.Bind("Testing", "Experiment keys", false, "For developing the mod: F2 to F4, F7 and F9 to F12. They can block your clicks or act in the game. Leave off while playing.").Value;
            Log.LogInfo($"[Dd2CouchCoopPlus] loaded v{Version}, protocol {CoreInfo.ProtocolVersion}.");
            // The game destroys the loader's own object shortly after startup (seen in the first test),
            // so our components live on a separate hidden object that survives scene changes.
            var host = new UnityEngine.GameObject("Dd2CouchCoopPlusHost");
            host.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Adapter.CombatProbe>();
            host.AddComponent<Adapter.Party.PartyProbe>();
            host.AddComponent<Adapter.Journey.JourneyProbe>();
            host.AddComponent<InputGuard.InputGuardProbe>();
            host.AddComponent<Adapter.CombatDetail.CombatDetailProbe>();
            host.AddComponent<Coop.CoopBridge>();
            Coop.TitleScreen.Install(host, Config);
            AttachDevTools(host);
            Log.LogInfo("[Dd2CouchCoopPlus] host object created");
        }

        /// <summary>Tools for developing the mod attach here in the developers' own builds. The released mod has none, and then this call is compiled away.</summary>
        partial void AttachDevTools(UnityEngine.GameObject host);
    }
}

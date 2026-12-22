using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Coop;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Icons
{
    /// <summary>
    /// Fills the <see cref="IconStore"/> from the running game's own loaded art, a little at a time.
    /// Unity main thread only. Never throws. At most <see cref="MaxPerFrame"/> lookups per frame,
    /// none while an order is being carried out.
    ///
    /// For each wanted icon the routes are tried in this order, stopping at the first sprite:
    ///   skills:    1 data:actor-resource   2 ui:skill-button   3 data:skill-database
    ///   portraits: 1 data:combat-actor     2 ui:turn-order     3 data:actor-database
    ///   items:     1 ui:item-slot          2 data:loaded-prefab   (keys "item/&lt;id&gt;", asked for with <see cref="RequestItems"/>)
    /// Routes 1 and 2 only read objects the fight already holds. Route 3 asks the game's
    /// resource database (see the notes in <see cref="GameIconSources"/>), so it goes last.
    /// </summary>
    public sealed class IconHarvester
    {
        public const string Prefix = "[Dd2CouchCoopPlus][icons] ";
        public const int MaxSide = 128;
        public const int MaxPerFrame = 2;
        public const int MaxConversionAttempts = 3;
        public const float RetrySeconds = 5f;
        /// <summary>A sprite that could not be FOUND (nothing on screen yet) is looked for again at this slower pace.</summary>
        public const float SlowRetrySeconds = 30f;
        /// <summary>
        /// While the game is loading a picture WE asked for (a load takes a few frames), look again this soon, for at most
        /// <see cref="LoadWaitSeconds"/>. Before 1.0.3 this case waited <see cref="RetrySeconds"/> like a real failure, so every
        /// new item (spoils after a fight, a shop's shelf) showed its letter on the phones for five seconds or more.
        /// </summary>
        public const float LoadRetrySeconds = 0.15f;
        public const float LoadWaitSeconds = 8f;

        /// <summary>Set by the bridge every frame: true while an order is on its way through the game. No icon work then.</summary>
        public static volatile bool OrderBusy;

        /// <summary>Icon kind for bag items, equipped items and currencies: keys "item/&lt;id&gt;", address /icon/item/&lt;id&gt;.png.</summary>
        public const string Item = "item";
        /// <summary>At most this many different item ids are remembered as wanted (the icon store has its own caps too).</summary>
        public const int MaxItemWants = 1500;

        // Item ids asked for by the party adapter. Main thread only. Shared by every harvester instance.
        private static readonly List<string> s_itemIds = new List<string>();
        private static readonly HashSet<string> s_itemIdSet = new HashSet<string>();
        private static readonly List<string> s_itemKinds = new List<string>(); // parallel to s_itemIds: "item" or "ui"
        private static int s_itemVersion;

        /// <summary>Icon kind for interface pictures (node types, road types, region art): keys "ui/&lt;id&gt;", address /icon/ui/&lt;id&gt;.png.</summary>
        public const string Ui = "ui";

        /// <summary>Finds the sprite for one "ui/&lt;id&gt;" key. Set by the journey adapter, which owns the game types involved.</summary>
        public delegate Sprite UiSpriteFinder(string id, out string note);
        public static UiSpriteFinder UiFinder;

        /// <summary>
        /// Asks for interface pictures by id (for example "node_hospital", "road_hazard", "region_forest").
        /// Same queue, cap and per-frame budget as item pictures. Unity main thread only. Never throws.
        /// </summary>
        public static void RequestUi(IEnumerable<string> ids) { Request(Ui, ids); }

        /// <summary>
        /// Asks for item pictures. Call as often as you like with the item ids currently in the bag and on
        /// heroes; new ids are queued and looked for a few per frame under the same budget as other icons.
        /// Unity main thread only. Never throws.
        /// </summary>
        public static void RequestItems(IEnumerable<string> itemIds) { Request(Item, itemIds); }

        private static void Request(string kind, IEnumerable<string> ids)
        {
            try
            {
                if (ids == null) return;
                foreach (string id in ids)
                {
                    if (s_itemIds.Count >= MaxItemWants) return;
                    // Item ids keep their bare form in the set (as before); other kinds are prefixed.
                    if (IconStore.Key(kind, id) == null || !s_itemIdSet.Add(kind == Item ? id : kind + "/" + id)) continue;
                    s_itemIds.Add(id);
                    s_itemKinds.Add(kind);
                    s_itemVersion++;
                }
            }
            catch { }
        }

        private delegate Sprite Finder(GameIconSources.Scene scene, out string note);

        private sealed class Route
        {
            public string Name;
            public Finder Find;
        }

        private sealed class Want
        {
            public string Key;
            public string Kind;
            public string Id;     // skill id or actor data id
            public uint Actor;    // the acting hero for skills, the actor itself for portraits
        }

        private sealed class State
        {
            public int Attempts;
            public float NextTry;
            public bool Failed;   // gave up for good
            public bool FailureLogged;
            public float LoadSince = -1f;   // when we first saw "the game is loading it"; -1 = never
        }

        private readonly IconStore _store;
        private readonly Action<string> _log;
        private readonly List<Want> _wants = new List<Want>();
        private readonly Dictionary<string, State> _states = new Dictionary<string, State>();
        private string _wantSignature = "";
        private readonly List<Want> _itemWants = new List<Want>();
        private int _itemVersionSeen;
        private bool _idle = true;
        private float _idleUntil;

        public IconHarvester(IconStore store, Action<string> log)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _log = log ?? (s => { });
            s_current = this;
        }

        // The harvester made most recently (there is one per plugin run); lets the party probe ask for an item report.
        private static IconHarvester s_current;

        /// <summary>
        /// Diagnostic: tries every route for every wanted ITEM icon right now and logs what each found.
        /// Returns false when no harvester exists yet (the co-op bridge has not started).
        /// </summary>
        public static bool ReportItemsNow(float now)
        {
            IconHarvester h = s_current;
            if (h == null) return false;
            h.ReportItems(now);
            return true;
        }

        private void ReportItems(float now)
        {
            try
            {
                if (OrderBusy) { Log("item icon report skipped: an order is being carried out right now."); return; }
                SyncItemWants();
                Log("==== item and ui icon report: " + _itemWants.Count + " ids asked for so far ====");
                var scene = new GameIconSources.Scene();
                int stored = 0;
                foreach (Want w in _itemWants)
                {
                    var lines = new List<string>();
                    Log("  " + w.Key + "  (game id '" + w.Id + "')");
                    Attempt(w, StateOf(w.Key), scene, now, lines);
                    foreach (string l in lines) Log(l);
                    if (_store.Has(w.Key)) stored++;
                }
                Log("==== item totals: " + stored + " of " + _itemWants.Count + " item icons stored; store holds " + _store.Count + " icons, " + _store.TotalBytes + " bytes ====");
                _idle = false;
            }
            catch (Exception e) { Log("item report error: " + e.GetType().Name + " " + e.Message); }
        }

        private void Log(string line)
        {
            try { _log(Prefix + line); } catch { }
        }

        // ------------------------------------------------------------ what is wanted

        /// <summary>
        /// Call whenever the fight picture changed. Wanted: a portrait for every actor in the fight,
        /// and an icon for every skill listed for the hero now choosing (the pass entry excepted).
        /// </summary>
        public void Feed(CombatSnapshot snap)
        {
            try
            {
                var wants = new List<Want>();
                var seen = new HashSet<string>();
                if (snap != null && snap.InCombat)
                {
                    foreach (var a in snap.Actors)
                    {
                        if (a == null) continue;
                        Add(wants, seen, TurnTracker.IsHero(a) ? IconStore.Hero : IconStore.Enemy, a.DataId, a.Id);
                    }
                    if (snap.IsSelectState && snap.CurrentActorIsPlayerControlled)
                        foreach (var s in snap.Skills)
                            if (s != null && !s.IsPass) Add(wants, seen, IconStore.Skill, s.SkillId, snap.CurrentActorId);
                }
                var sig = new System.Text.StringBuilder();
                foreach (var w in wants) sig.Append(w.Key).Append('@').Append(w.Actor).Append(';');
                string signature = sig.ToString();
                if (signature == _wantSignature) return;
                _wantSignature = signature;
                _wants.Clear();
                _wants.AddRange(wants);
                _idle = false;
            }
            catch (Exception e) { Log("feed error (ignored): " + e.GetType().Name + " " + e.Message); }
        }

        private static void Add(List<Want> wants, HashSet<string> seen, string kind, string id, uint actor)
        {
            string key = IconStore.Key(kind, id);
            if (key == null || !seen.Add(key)) return;
            wants.Add(new Want { Key = key, Kind = kind, Id = id, Actor = actor });
        }

        // ------------------------------------------------------------ per frame

        /// <param name="now">Seconds, unscaled (Time.unscaledTime).</param>
        public void Tick(float now)
        {
            try
            {
                if (OrderBusy) return;
                SyncItemWants();
                int total = _wants.Count + _itemWants.Count;
                if (total == 0) return;
                if (_idle && now < _idleUntil) return;
                int budget = MaxPerFrame;
                bool waiting = false;
                float soonest = float.MaxValue;
                GameIconSources.Scene scene = null;
                for (int i = 0; i < total; i++)
                {
                    // Fight icons first, then item icons, under the one per-frame budget.
                    Want w = i < _wants.Count ? _wants[i] : _itemWants[i - _wants.Count];
                    if (_store.Has(w.Key)) continue;
                    State st = StateOf(w.Key);
                    if (st.Failed) continue;
                    if (now < st.NextTry) { waiting = true; soonest = Math.Min(soonest, st.NextTry); continue; }
                    if (budget == 0) { waiting = true; soonest = now; break; }
                    budget--;
                    if (scene == null) scene = new GameIconSources.Scene();
                    Attempt(w, st, scene, now, null);
                    if (!_store.Has(w.Key) && !st.Failed) { waiting = true; soonest = Math.Min(soonest, st.NextTry); }
                }
                // Nothing due: sleep until the next retry time or until the wanted list changes.
                _idle = true;
                _idleUntil = waiting ? soonest : float.MaxValue;
            }
            catch (Exception e) { Log("tick error (ignored): " + e.GetType().Name + " " + e.Message); }
        }

        /// <summary>Picks up item ids asked for since the last frame.</summary>
        private void SyncItemWants()
        {
            if (_itemVersionSeen == s_itemVersion) return;
            _itemVersionSeen = s_itemVersion;
            for (int i = _itemWants.Count; i < s_itemIds.Count; i++)
            {
                string id = s_itemIds[i];
                string kind = s_itemKinds[i];
                _itemWants.Add(new Want { Key = IconStore.Key(kind, id), Kind = kind, Id = id });
            }
            _idle = false;
        }

        private State StateOf(string key)
        {
            State st;
            if (!_states.TryGetValue(key, out st)) _states[key] = st = new State();
            return st;
        }

        private List<Route> RoutesFor(Want w)
        {
            var routes = new List<Route>(3);
            if (w.Kind == IconStore.Skill)
            {
                routes.Add(new Route { Name = "data:actor-resource", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.SkillFromActorResource(sc, w.Actor, w.Id, out n) });
                routes.Add(new Route { Name = "ui:skill-button", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.SkillFromButton(sc, w.Actor, w.Id, out n) });
                routes.Add(new Route { Name = "data:skill-database", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.SkillFromDatabase(w.Id, out n) });
            }
            else if (w.Kind == Ui)
            {
                routes.Add(new Route { Name = "data:ui-sprite", Find = (GameIconSources.Scene sc, out string n) =>
                {
                    UiSpriteFinder finder = UiFinder;
                    if (finder == null) { n = "no finder registered for ui pictures"; return null; }
                    return finder(w.Id, out n);
                } });
            }
            else if (w.Kind == Item)
            {
                routes.Add(new Route { Name = "ui:item-slot", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.ItemFromInventoryUi(sc, w.Id, out n) });
                routes.Add(new Route { Name = "data:loaded-prefab", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.ItemFromLoadedPrefab(w.Id, out n) });
            }
            else
            {
                bool hero = w.Kind == IconStore.Hero;
                routes.Add(new Route { Name = "data:combat-actor", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.PortraitFromCombatActor(sc, w.Actor, hero, out n) });
                routes.Add(new Route { Name = "ui:turn-order", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.PortraitFromTurnOrder(sc, w.Actor, out n) });
                routes.Add(new Route { Name = "data:actor-database", Find = (GameIconSources.Scene sc, out string n) => GameIconSources.PortraitFromDatabase(w.Actor, w.Id, hero, out n) });
            }
            return routes;
        }

        private static Sprite Run(Route route, GameIconSources.Scene scene, out string note)
        {
            try
            {
                Sprite s = route.Find(scene, out note);
                return s == null ? null : s; // Unity's "destroyed object" counts as none
            }
            catch (Exception e)
            {
                // Also lands here when a game update removed a member this route was built against.
                note = "route unavailable: " + e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        /// <summary>One try for one key. With <paramref name="report"/> set, every route is tried and described.</summary>
        private void Attempt(Want w, State st, GameIconSources.Scene scene, float now, List<string> report)
        {
            Sprite sprite = null;
            string usedRoute = null, usedNote = null;
            var tried = new List<string>(3);
            foreach (Route route in RoutesFor(w))
            {
                string note;
                Sprite s = Run(route, scene, out note);
                if (report != null)
                    report.Add("    " + route.Name + ": " + (s != null ? SpritePng.Describe(s) + " <- " + note : "nothing (" + (note ?? "no detail") + ")"));
                if (s == null) { tried.Add(route.Name + ": " + (note ?? "nothing")); continue; }
                if (sprite == null) { sprite = s; usedRoute = route.Name; usedNote = note; }
                if (report == null) break;
            }

            if (_store.Has(w.Key))
            {
                byte[] have;
                _store.TryGet(w.Key, out have);
                if (report != null) report.Add("    already stored: " + (have == null ? 0 : have.Length) + " bytes");
                return;
            }
            if (sprite == null)
            {
                // The game is loading the picture we asked for: not a failure. Look again in a moment, without using up a try.
                if (report == null && tried.Count > 0 && tried[tried.Count - 1].EndsWith(GameIconSources.LoadingNote, StringComparison.Ordinal))
                {
                    if (st.LoadSince < 0f) st.LoadSince = now;
                    if (now - st.LoadSince < LoadWaitSeconds) { st.NextTry = now + LoadRetrySeconds; return; }
                }
                st.Attempts++;
                st.NextTry = now + (st.Attempts < MaxConversionAttempts ? RetrySeconds : SlowRetrySeconds);
                if (report != null) report.Add("    RESULT: no sprite found by any route");
                FailOnce(w, st, "no sprite found yet (will look again). " + string.Join(" | ", tried));
                return;
            }

            byte[] png;
            string failure;
            if (!SpritePng.TryEncode(sprite, MaxSide, out png, out failure))
            {
                st.Attempts++;
                st.NextTry = now + RetrySeconds;
                if (st.Attempts >= MaxConversionAttempts) st.Failed = true;
                if (report != null) report.Add("    RESULT: conversion FAILED via " + usedRoute + ": " + failure);
                FailOnce(w, st, "conversion failed via " + usedRoute + ": " + failure + " [" + SpritePng.Describe(sprite) + "]");
                return;
            }
            string refusal;
            if (!_store.Put(w.Key, png, out refusal))
            {
                st.Failed = true;
                if (report != null) report.Add("    RESULT: converted (" + png.Length + " bytes) but NOT stored: " + refusal);
                FailOnce(w, st, "converted but not stored: " + refusal);
                return;
            }
            if (report != null) report.Add("    RESULT: PNG " + png.Length + " bytes via " + usedRoute + ", stored");
            Log("stored " + w.Key + " (" + png.Length + " bytes) via " + usedRoute + ": " + SpritePng.Describe(sprite) + " <- " + usedNote +
                "; store now " + _store.Count + " icons, " + _store.TotalBytes + " bytes");
        }

        private void FailOnce(Want w, State st, string why)
        {
            if (st.FailureLogged) return;
            st.FailureLogged = true;
            Log("FAILED " + w.Key + ": " + why);
        }

        // ------------------------------------------------------------ F6 report

        /// <summary>
        /// Diagnostic: tries EVERY route for every wanted icon right now (ignoring the per-frame
        /// budget and earlier failures), logs what each route found, and stores what converts.
        /// </summary>
        public void Report(float now)
        {
            try
            {
                if (OrderBusy)
                {
                    Log("report skipped: an order is being carried out right now. Press F6 again in a moment.");
                    return;
                }
                Log("==== icon report (F6) ====");
                if (_wants.Count == 0)
                {
                    Log("nothing is wanted right now: not in a fight (or the fight has not been read yet). Press F6 during a hero's turn.");
                }
                var scene = new GameIconSources.Scene();
                int skills = 0;
                foreach (Want w in _wants)
                {
                    if (w.Kind == IconStore.Skill) skills++;
                    var lines = new List<string>();
                    State st = StateOf(w.Key);
                    Log("  " + w.Key + "  (game id '" + w.Id + "', actor " + w.Actor + ")");
                    Attempt(w, st, scene, now, lines);
                    if (w.Kind != IconStore.Skill)
                    {
                        string kinds;
                        try { kinds = GameIconSources.PortraitKinds(scene, w.Actor); }
                        catch (Exception e) { kinds = "unavailable: " + e.GetType().Name; }
                        Log("    portrait kinds on " + kinds);
                    }
                    foreach (string l in lines) Log(l);
                }
                if (_wants.Count > 0 && skills == 0)
                    Log("no skills listed: skill icons are only looked for while a player hero is choosing. Press F6 again on a hero's turn.");
                int stored = 0, failed = 0;
                foreach (Want w in _wants)
                {
                    if (_store.Has(w.Key)) stored++;
                    else failed++;
                }
                Log("==== totals: " + stored + " of " + _wants.Count + " wanted icons stored, " + failed + " missing; store holds " +
                    _store.Count + " icons, " + _store.TotalBytes + " bytes (limits " + IconStore.MaxEntries + " icons, " + IconStore.MaxTotalBytes + " bytes) ====");
                _idle = false;
            }
            catch (Exception e) { Log("report error: " + e.GetType().Name + " " + e.Message); }
        }
    }
}

using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop.Decisions
{
    /// <summary>The region map and the coach's place on it. Main thread only; nothing throws. The real one is GameMapAdapter.</summary>
    public interface IGameMap
    {
        bool TryReadSignature(out int signature);
        bool TryReadMap(out MapSnapshot map);
        bool TryReadCoach(out CoachProgress coach);
    }

    /// <summary>
    /// Turns the game's map into two small messages for the controllers: "map" (only when something drawn changed) and
    /// "pos" (the coach, a few times a second, only while it moves). Nothing is read during a fight. The last map is
    /// kept when the game has none to show (the Inn), until the next region replaces it. Positions are in tenths.
    /// </summary>
    public sealed class MapFeed
    {
        public const int PosMs = 250, SignatureMs = 1000, RebuildMs = 3000, FullMs = 15000;

        private readonly IGameMap _game;
        private MapSnapshot _map;
        private int _signature, _tick = -1, _x = int.MinValue, _y = int.MinValue, _row = -1;
        private long _nextPos, _nextSignature, _nextBuild, _nextFull;

        public MapFeed(IGameMap game) { _game = game; }

        /// <summary>Null until there is a map. <see cref="MapRev"/> goes up with every new text.</summary>
        public string MapJson { get; private set; }
        public string PosJson { get; private set; }
        public int MapRev { get; private set; }
        public int PosRev { get; private set; }

        public void Update(long now, bool inCombat, int changeTick, ForkInfo fork, IIconIndex icons)
        {
            if (inCombat) return;
            bool build = false;
            if (changeTick != _tick || now >= _nextSignature)
            {
                _tick = changeTick;
                _nextSignature = now + SignatureMs;
                int signature;
                if (_game.TryReadSignature(out signature) && (_map == null || signature != _signature || now >= _nextFull))
                {
                    _nextFull = now + FullMs; // candle and contract marks can appear without the signature changing
                    MapSnapshot fresh;
                    if (_game.TryReadMap(out fresh) && fresh != null && fresh.Valid) { _map = fresh; _signature = signature; }
                }
                build = true;
            }
            if (now >= _nextPos)
            {
                _nextPos = now + PosMs;
                CoachProgress p;
                float fx = 0f, fy = 0f;
                bool found = false;
                if (_map != null && _game.TryReadCoach(out p) && p.Valid)
                {
                    // Parked at a stop (a town, a village, any node): the stop's own place on the map is exact. The
                    // minimap's reading there can be missing or far off the map, which hid the coach (play test 2026-12-10).
                    MapNode at = p.AtNode && p.NodeId != null ? _map.FindNode(p.NodeId) : null;
                    if (at != null) { fx = at.X; fy = at.Y; found = true; _row = p.RowIndex; }
                    else if (p.HasXY && p.BiomeIndex == _map.BiomeIndex && OnMap(_map, p.X, p.Y)) { fx = p.X; fy = p.Y; found = true; _row = p.RowIndex; }
                }
                if (!found && _map != null)
                {
                    MapNode here = Current(_map); // the coach cannot be read: it is where the map says the party is
                    if (here != null) { fx = here.X; fy = here.Y; found = true; }
                }
                if (found)
                {
                    int x = Tenths(fx), y = Tenths(fy);
                    if (x != _x || y != _y)
                    {
                        _x = x;
                        _y = y;
                        PosJson = new JsonOut().Obj().Str("type", "pos").Num("x", x).Num("y", y).EndObj().ToString();
                        PosRev++;
                    }
                }
            }
            if (_map == null || (!build && now < _nextBuild)) return;
            _nextBuild = now + RebuildMs; // pictures arrive later than the map
            string json = Build(_map, ForkNodes(_map, fork, _row), icons);
            if (json == MapJson) return;
            MapJson = json;
            MapRev++;
        }

        private static int Tenths(float v) { return (int)Math.Round(v * 10f); }

        private static MapNode Current(MapSnapshot map)
        {
            MapNode at = map.AtNode != null ? map.FindNode(map.AtNode) : null;
            if (at != null) return at;
            foreach (MapRow r in map.Rows) foreach (MapNode n in r.Nodes) if (n.State == "current") return n;
            return null;
        }

        /// <summary>Within the stops' bounds, with a margin of a quarter of the map (or 50 units) on each side.</summary>
        public static bool OnMap(MapSnapshot map, float x, float y)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (MapRow r in map.Rows)
                foreach (MapNode n in r.Nodes) { x0 = Math.Min(x0, n.X); x1 = Math.Max(x1, n.X); y0 = Math.Min(y0, n.Y); y1 = Math.Max(y1, n.Y); }
            if (x0 > x1) return false;
            float mx = Math.Max(50f, (x1 - x0) / 4f), my = Math.Max(50f, (y1 - y0) / 4f);
            return x >= x0 - mx && x <= x1 + mx && y >= y0 - my && y <= y1 + my;
        }

        /// <summary>
        /// Which stop each road of an open fork leads to: option id by node id. All or nothing: if any road does not
        /// match the map (no such stop, or another kind of stop), none is marked, because a wrong label is worse than none.
        /// </summary>
        public static Dictionary<string, string> ForkNodes(MapSnapshot map, ForkInfo fork, int row)
        {
            var found = new Dictionary<string, string>();
            if (map == null || fork == null || !fork.Open || row < 0) return found;
            foreach (ForkOption o in fork.Options)
            {
                MapNode hit = null;
                foreach (MapRow r in map.Rows)
                    foreach (MapNode n in r.Nodes)
                        if (n.Row == row + 1 && n.Index == o.NodeIndexInRow) hit = n;
                if (hit == null || hit.Revealed != o.NodeRevealed || (hit.Revealed && hit.TypeId != o.NodeType) || found.ContainsKey(hit.Id))
                    return new Dictionary<string, string>();
                found[hit.Id] = o.Id;
            }
            return found;
        }

        private static string RoadIcon(MapLink k, IIconIndex icons)
        {
            string key = k.Revealed && icons != null && k.Icon != null ? IconStore.Key("ui", k.Icon) : null;
            return key != null && icons.Has(key) ? IconStore.Url(key) : "";
        }

        private static string Build(MapSnapshot map, Dictionary<string, string> fork, IIconIndex icons)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "map").Str("region", TextClean.Plain(map.RegionName)).Str("distance", map.DistanceText ?? "");
            j.Key("goals").Arr();
            foreach (string g in map.GoalLines) j.Val(TextClean.Plain(g));
            j.EndArr();
            j.Key("nodes").Arr();
            foreach (MapRow r in map.Rows)
                foreach (MapNode n in r.Nodes)
                {
                    j.Obj().Str("id", n.Id).Num("row", n.Row).Num("x", Tenths(n.X)).Num("y", Tenths(n.Y)).Str("state", n.State)
                     .Str("kind", n.Revealed ? n.TypeId : "unknown").Str("name", n.Revealed ? TextClean.Plain(n.Name) : "");
                    string key = n.Revealed && icons != null && n.Icon != null ? IconStore.Key("ui", n.Icon) : null;
                    if (key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
                    if (n.Revealed)
                    {
                        j.Str("desc", TextClean.Plain(n.Desc));
                        if (n.Candles != null) j.Str("candles", TextClean.Plain(n.Candles));
                        if (n.Loathing) j.Bool("loathing", true);
                        if (n.Contract) j.Bool("contract", true);
                    }
                    string option;
                    if (fork.TryGetValue(n.Id, out option)) j.Str("option", option);
                    j.EndObj();
                }
            j.EndArr();
            j.Key("roads").Arr();
            foreach (MapLink k in map.Links)
                j.Obj().Str("from", k.From).Str("to", k.To).Str("kind", k.Revealed ? k.RoadTypeId : "unknown")
                 .Str("name", k.Revealed ? TextClean.Plain(k.RoadName) : "").Bool("taken", k.Taken).Str("icon", RoadIcon(k, icons)).EndObj();
            j.EndArr();
            return j.EndObj().ToString();
        }
    }
}

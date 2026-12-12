using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Game;
using Assets.Code.Inn.Presentation;
using Assets.Code.Locale;
using Assets.Code.Map;
using Assets.Code.Map.Generation;
using Assets.Code.Map.Generation.Biome;
using Assets.Code.Map.Generation.Route;
using Assets.Code.Map.Minimap;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Icons;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Journey
{
    /// <summary>
    /// Read-only region map and coach position, taken from the game's own minimap model
    /// (MinimapMgrBhv / MinimapRow / MinimapIcon / MinimapLink) so that it can never show more than the
    /// native map does: a node or road the minimap has not revealed is reported as "unknown" with no name.
    /// Unity main thread only. Nothing here throws to the caller. Nothing here changes the game.
    /// </summary>
    internal static class GameMapApi
    {
        private const string Prefix = GameJourneyApi.Prefix;
        private const int MaxRows = 64;

        // Minimap icon object -> node id, for the region currently loaded. Rebuilt when the region or row count changes.
        private static readonly Dictionary<MinimapIcon, string> s_iconIds = new Dictionary<MinimapIcon, string>();
        private static int s_idsBiome = -1, s_idsRows = -1;

        private static readonly Dictionary<string, string> s_nodeNames = new Dictionary<string, string>();
        private static readonly HashSet<string> s_logged = new HashSet<string>();

        // ------------------------------------------------------------ context

        private static bool Context(out MapMgrBhv map, out MinimapMgrBhv mini, out string why)
        {
            map = null;
            mini = null;
            why = null;
            if (!SingletonMonoBehaviour<MapMgrBhv>.HasInstance(false)) { why = "no map (not in a run)"; return false; }
            map = SingletonMonoBehaviour<MapMgrBhv>.Instance;
            if (!map.IsBiomeSet()) { why = "no region is loaded"; return false; }
            mini = map.GetMinimapMgr();
            if (mini == null) { why = "the game's minimap is not ready"; return false; }
            return true;
        }

        private static int RowCount(MapMgrBhv map)
        {
            try
            {
                ProgressInfo info = map.GetProgress();
                if (info.IsValid && info.GetRowCount() > 0) return Math.Min(MaxRows, info.GetRowCount());
            }
            catch (Exception e) { Once("rowcount", e); }
            return MaxRows;
        }

        private static MinimapRow Row(MinimapMgrBhv mini, int biome, int row)
        {
            try { return mini.GetMinimapRow(biome, row); }
            catch { return null; } // past the last row the minimap holds
        }

        private static string NodeId(int biome, int row, int index) => "b" + biome + "r" + row + "n" + index;

        private static void EnsureIds(MapMgrBhv map, MinimapMgrBhv mini, int biome, int rows)
        {
            if (s_idsBiome == biome && s_idsRows == rows && s_iconIds.Count > 0) return;
            s_iconIds.Clear();
            for (int r = 0; r < rows; r++)
            {
                MinimapRow row = Row(mini, biome, r);
                if (row == null) break;
                IReadOnlyList<MinimapIcon> icons = row.GetMinimapIcons();
                for (int i = 0; icons != null && i < icons.Count; i++)
                    if (icons[i] != null) s_iconIds[icons[i]] = NodeId(biome, r, i);
            }
            s_idsBiome = biome;
            s_idsRows = rows;
        }

        private static string IdOf(MinimapIcon icon)
        {
            string id;
            return icon != null && s_iconIds.TryGetValue(icon, out id) ? id : null;
        }

        // ------------------------------------------------------------ signature

        /// <summary>
        /// A number that changes when anything a controller would draw changes: region, rows, a reveal, a node
        /// or road becoming chosen, the party reaching or leaving a node. It does not change as the coach
        /// moves along a road. Cheap: no text is looked up.
        /// </summary>
        public static bool TryReadMapSignature(out int signature)
        {
            signature = 0;
            try
            {
                MapMgrBhv map;
                MinimapMgrBhv mini;
                string why;
                if (!Context(out map, out mini, out why)) return false;
                int biome = map.GetCurrentBiomeIndex();
                int rows = RowCount(map);
                unchecked
                {
                    int h = 17 * 31 + biome;
                    int seenRows = 0;
                    for (int r = 0; r < rows; r++)
                    {
                        MinimapRow row = Row(mini, biome, r);
                        if (row == null) break;
                        seenRows++;
                        IReadOnlyList<MinimapIcon> icons = row.GetMinimapIcons();
                        for (int i = 0; icons != null && i < icons.Count; i++)
                        {
                            MinimapIcon icon = icons[i];
                            if (icon == null) continue;
                            bool shown = icon.IsRevealed();
                            h = h * 31 + (shown ? 1 + (icon.GetNodeType()?.GetName() ?? "").GetHashCode() : 0);
                            h = h * 31 + (int)icon.GetChosenState();
                        }
                        List<MinimapLink> links = row.GetLinks();
                        for (int k = 0; links != null && k < links.Count; k++)
                        {
                            MinimapLink link = links[k];
                            if (link == null) continue;
                            bool shown = link.IsRevealed();
                            h = h * 31 + (shown ? 1 + (link.RouteDef?.m_RouteType?.GetName() ?? "").GetHashCode() : 0);
                            h = h * 31 + (int)link.GetChosenState();
                        }
                    }
                    h = h * 31 + seenRows;
                    ProgressInfo info = map.GetProgress();
                    if (info.IsValid) h = h * 31 + (info.IsAtNode() ? 1000 + info.GetRowIndex() * 16 + info.GetIndex() : info.GetRowIndex());
                    signature = h;
                }
                return true;
            }
            catch (Exception e) { Once("signature", e); return false; }
        }

        // ------------------------------------------------------------ full map

        public static bool TryReadMap(out MapSnapshot snap, out string error)
        {
            snap = new MapSnapshot();
            error = null;
            try
            {
                MapMgrBhv map;
                MinimapMgrBhv mini;
                string why;
                if (!Context(out map, out mini, out why)) { snap.WhyNot = why; return true; }
                ReadMapCore(map, mini, snap);
                int sig;
                if (TryReadMapSignature(out sig)) snap.Signature = sig;
                return true;
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                Once("TryReadMap", e);
                return false;
            }
        }

        private static void ReadMapCore(MapMgrBhv map, MinimapMgrBhv mini, MapSnapshot s)
        {
            int biome = map.GetCurrentBiomeIndex();
            int rows = RowCount(map);
            s.BiomeIndex = biome;
            EnsureIds(map, mini, biome, rows);

            Soft(s, "region", () =>
            {
                BiomeType type = MapMgrBhv.LoadedBiome;
                s.RegionTypeId = type?.GetName();
                s.RegionName = Title(s.RegionTypeId);
                BiomeManager bm = Singleton<GameTypeMgr>.HasInstance() ? Singleton<GameTypeMgr>.Instance.BiomeManager : null;
                if (bm == null) return;
                s.BiomeCount = bm.BiomeCount;
                s.BiomeOptionalCount = bm.BiomeOptionalCount;
                s.BiomeTypicalTotal = bm.GetRunNumberOfTypicalBiomes();
                s.RegionNumber = s.BiomeCount > 0 ? s.BiomeCount : biome + 1;
                s.RegionTotal = Math.Max(s.RegionNumber, s.BiomeTypicalTotal + s.BiomeOptionalCount);
                // The current region's goal and modifier were shown to the players when they chose it.
                if (bm.CurrentBiomeGoal != null) s.GoalLines.Add("Goal: " + Title(bm.CurrentBiomeGoal.m_Id));
                if (bm.CurrentBiomeModifier != null)
                {
                    string text = GamePartyApi.Plain(BiomeDescription.GetBiomeModifierDescription(bm.CurrentBiomeModifier));
                    s.GoalLines.Add("Modifier: " + (string.IsNullOrEmpty(text) ? Title(bm.CurrentBiomeModifier.m_Id) : text));
                }
            });

            var nodes = new Dictionary<string, MapNode>();
            var chosen = new Dictionary<string, MinimapState>();
            var iconWants = new List<string>();
            for (int r = 0; r < rows; r++)
            {
                MinimapRow row = Row(mini, biome, r);
                if (row == null) break;
                var mr = new MapRow { Index = r };
                IReadOnlyList<MinimapIcon> icons = row.GetMinimapIcons();
                for (int i = 0; icons != null && i < icons.Count; i++)
                {
                    MinimapIcon icon = icons[i];
                    if (icon == null) continue;
                    var n = new MapNode { Id = NodeId(biome, r, i), Row = r, Index = i };
                    Vector2 pos = icon.GetPosition();
                    n.X = pos.x;
                    n.Y = pos.y;
                    // Fairness: only what the minimap has revealed leaves this method. If the reveal test fails, it stays hidden.
                    bool shown = false;
                    try { shown = icon.IsRevealed(); } catch (Exception e) { Once("icon.revealed", e); }
                    if (shown)
                    {
                        NodeType type = icon.GetNodeType();
                        string typeName = type?.GetName();
                        if (!string.IsNullOrEmpty(typeName) && typeName != NodeType.UNKNOWN?.GetName())
                        {
                            n.Revealed = true;
                            n.TypeId = typeName.ToLowerInvariant();
                            n.Name = NodeName(type);
                            n.Icon = "node_" + n.TypeId;
                            iconWants.Add(n.Icon);
                            try { n.Desc = GamePartyApi.Plain(Loc(type.m_roadIndicatorDescKey)); } catch (Exception e) { Once("icon.desc", e); }
                            try
                            {
                                // The marks the minimap itself draws on this stop.
                                GameObject candle = Mark(icon, "m_candleObj");
                                if (candle != null)
                                {
                                    var number = candle.GetComponentInChildren<TMPro.TMP_Text>(true);
                                    n.Candles = number == null ? "" : GamePartyApi.Plain(number.text);
                                }
                                n.Loathing = Mark(icon, "m_doomObj") != null;
                                n.Contract = Mark(icon, "m_killContractObj") != null;
                            }
                            catch (Exception e) { Once("icon.marks", e); }
                        }
                    }
                    chosen[n.Id] = icon.GetChosenState();
                    nodes[n.Id] = n;
                    mr.Nodes.Add(n);
                }
                s.Rows.Add(mr);

                List<MinimapLink> links = row.GetLinks();
                for (int k = 0; links != null && k < links.Count; k++)
                {
                    MinimapLink link = links[k];
                    if (link == null) continue;
                    string from = IdOf(link.FromIcon), to = IdOf(link.ApproachingIcon);
                    if (from == null || to == null) continue;
                    var ml = new MapLink { From = from, To = to };
                    bool shown = false;
                    try { shown = link.IsRevealed(); } catch (Exception e) { Once("link.revealed", e); }
                    string route = shown ? link.RouteDef?.m_RouteType?.GetName() : null;
                    if (!string.IsNullOrEmpty(route))
                    {
                        ml.Revealed = true;
                        ml.RoadTypeId = route.ToLowerInvariant();
                        ml.RoadName = RoadText(route);
                        ml.Icon = "road_" + ml.RoadTypeId;
                        iconWants.Add(ml.Icon);
                    }
                    try { ml.Taken = link.IsChosen(); } catch (Exception e) { Once("link.chosen", e); }
                    s.Links.Add(ml);
                }
            }

            // Where the party is.
            ProgressInfo info = map.GetProgress();
            if (info.IsValid)
            {
                if (info.IsAtNode())
                {
                    string id = NodeId(biome, info.GetRowIndex(), info.GetIndex());
                    if (nodes.ContainsKey(id)) s.AtNode = id;
                }
                else
                {
                    Soft(s, "currentLink", () =>
                    {
                        MinimapLink cur = mini.GetCurrentChosenLink();
                        if (cur == null) return;
                        s.LinkFrom = IdOf(cur.FromIcon);
                        s.LinkTo = IdOf(cur.ApproachingIcon);
                        if (s.LinkFrom == null || s.LinkTo == null) { s.LinkFrom = null; s.LinkTo = null; }
                    });
                }
                if (s.Rows.Count > 0)
                {
                    s.RowsToEnd = Math.Max(0, s.Rows.Count - 1 - info.GetRowIndex());
                    s.DistanceText = s.RowsToEnd == 0 ? "Last stop of this region" : s.RowsToEnd == 1 ? "1 stop to the end of this region" : s.RowsToEnd + " stops to the end of this region";
                }
            }

            // Node states: visited / current / reachable / unreachable.
            string start = s.AtNode ?? s.LinkTo;
            var reach = new HashSet<string>();
            if (start != null)
            {
                var queue = new Queue<string>();
                queue.Enqueue(start);
                reach.Add(start);
                while (queue.Count > 0)
                {
                    string at = queue.Dequeue();
                    foreach (MapLink l in s.Links)
                        if (l.From == at && reach.Add(l.To)) queue.Enqueue(l.To);
                }
            }
            foreach (MapNode n in nodes.Values)
            {
                MinimapState st;
                chosen.TryGetValue(n.Id, out st);
                if (n.Id == s.AtNode) n.State = "current";
                else if (st == MinimapState.CHOSEN) n.State = "visited";
                else if (st == MinimapState.UPCOMING && (start == null || reach.Contains(n.Id))) n.State = "reachable";
                else n.State = "unreachable";
            }

            s.Valid = true;
            try { IconHarvester.RequestUi(iconWants); } catch { }
        }

        // ------------------------------------------------------------ coach progress

        /// <summary>
        /// Cheap enough for several calls a second: one progress struct from the map manager, one minimap
        /// position, the vehicle's speed. No text, no scene searches.
        /// </summary>
        public static bool TryReadCoachProgress(out CoachProgress p)
        {
            p = new CoachProgress();
            try
            {
                MapMgrBhv map;
                MinimapMgrBhv mini;
                string why;
                if (!Context(out map, out mini, out why)) return false;
                ProgressInfo info = map.GetProgress();
                if (!info.IsValid) return false;
                p.Valid = true;
                p.AtNode = info.IsAtNode();
                p.BiomeIndex = info.GetBiomeIndex();
                p.RowIndex = info.GetRowIndex();
                p.Index = info.GetIndex();
                p.RowFraction = info.GetMinimapRatioBetweenRows();
                p.RegionFraction = info.GetBiomeTravelRatio();
                try
                {
                    Vector2 at = mini.ToMinimapPosition(info);
                    p.X = at.x;
                    p.Y = at.y;
                    p.HasXY = true;
                }
                catch (Exception e) { Once("progress.xy", e); }

                int biome = map.GetCurrentBiomeIndex();
                if (p.AtNode) p.NodeId = NodeId(biome, p.RowIndex, p.Index);
                else
                {
                    try
                    {
                        EnsureIds(map, mini, biome, RowCount(map));
                        MinimapLink cur = mini.GetCurrentChosenLink();
                        if (cur != null)
                        {
                            p.LinkFrom = IdOf(cur.FromIcon);
                            p.LinkTo = IdOf(cur.ApproachingIcon);
                            if (p.LinkFrom == null || p.LinkTo == null) { p.LinkFrom = null; p.LinkTo = null; }
                        }
                    }
                    catch (Exception e) { Once("progress.link", e); }
                }
                try
                {
                    AVehicleControl vehicle = map.HasSpawnedCarriage() ? map.GetVehicleControl() : null;
                    if (vehicle != null)
                    {
                        p.Speed = vehicle.GetSpeed();
                        p.SpeedRatio = vehicle.GetSpeedRatio();
                        p.Motion = p.Speed < -0.05f ? "reversing" : p.Speed > 0.05f ? "moving" : "stopped";
                    }
                }
                catch (Exception e) { Once("progress.speed", e); }
                return true;
            }
            catch (Exception e) { Once("TryReadCoachProgress", e); p.Valid = false; return false; }
        }

        // ------------------------------------------------------------ names

        /// <summary>The name the game's own road sign uses for this kind of place (cached).</summary>
        public static string NodeName(NodeType type)
        {
            string id = type?.GetName();
            if (string.IsNullOrEmpty(id)) return "";
            string name;
            if (s_nodeNames.TryGetValue(id, out name)) return name;
            name = null;
            try { name = GamePartyApi.Plain(Loc(type.m_roadIndicatorNameKey)); } catch (Exception e) { Once("node.name", e); }
            if (string.IsNullOrEmpty(name)) name = Title(id);
            s_nodeNames[id] = name;
            return name;
        }

        public static string Loc(string key)
        {
            if (string.IsNullOrEmpty(key) || !Singleton<Localization>.HasInstance()) return null;
            return Singleton<Localization>.Instance.TryGetString(key, false);
        }

        /// <summary>Plain consequence wording written by this project (not game text) for each road type id.</summary>
        public static string RoadText(string routeTypeName)
        {
            switch ((routeTypeName ?? "").ToUpperInvariant())
            {
                case "SAFE": return "Clear road";
                case "ROUGH_PATCH": return "Rough road: wears the wheels";
                case "HAZARD": return "Hazards: batters the armour";
                case "COMBAT": return "A fight on the road";
                case "GANG_COMBAT": return "A gang fight on the road";
                case "OBLIVION_TEAR": return "Oblivion tear";
                default: return Title(routeTypeName);
            }
        }

        public static string Title(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            // "AltarOfHope" and "ALTAR_OF_HOPE" both read "Altar of Hope".
            id = System.Text.RegularExpressions.Regex.Replace(id, "(?<=[a-z0-9])(?=[A-Z])", "_");
            string[] parts = id.Replace('-', '_').Replace(' ', '_').ToLowerInvariant().Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                if (i == 0 || parts[i] != "of" && parts[i] != "the" && parts[i] != "and") parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }

        // ------------------------------------------------------------ ui pictures

        private static Dictionary<string, NodeType> s_nodeTypes;
        private static Dictionary<string, RouteType> s_routeTypes;
        private static Dictionary<string, BiomeType> s_biomeTypes;

        /// <summary>Lists the public static members of one of the game's named-value classes by lowercase name. Names only.</summary>
        private static Dictionary<string, T> Named<T>() where T : class
        {
            var d = new Dictionary<string, T>();
            foreach (FieldInfo f in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(T)) continue;
                var v = f.GetValue(null) as T;
                if (v == null) continue;
                string key = f.Name.ToLowerInvariant();
                d[key] = v;
                // The map names a type by its own name ("storyassist", "creatureden"), which for two-word types is
                // not the field's name ("story_assist"): every such stop had no picture on the phone's map (play-test
                // log, 2026-12-10: "ui/node_storyassist ... no such node type"). Both spellings find it.
                string bare = key.Replace("_", "");
                if (!d.ContainsKey(bare)) d[bare] = v;
                if (v is NodeType node)
                {
                    string own = null;
                    try { own = node.GetName(); } catch { }
                    if (!string.IsNullOrEmpty(own) && !d.ContainsKey(own.ToLowerInvariant())) d[own.ToLowerInvariant()] = v;
                }
            }
            return d;
        }

        /// <summary>
        /// Finder for "ui/&lt;id&gt;" pictures: node_&lt;type&gt; (the road sign's node icon), road_&lt;type&gt;
        /// (the minimap's road type picture), region_&lt;type&gt; (the Inn's region card art).
        /// Only reads sprites the game already holds; starts no loading.
        /// </summary>
        public static Sprite FindUiSprite(string id, out string note)
        {
            note = null;
            if (string.IsNullOrEmpty(id)) { note = "no id"; return null; }
            if (id.StartsWith(Camp.GameCampApi.PicturePrefix, StringComparison.Ordinal)) return Camp.GameCampApi.FindPicture(id, out note);
            if (id.StartsWith("node_", StringComparison.Ordinal))
            {
                if (s_nodeTypes == null) s_nodeTypes = Named<NodeType>();
                NodeType type;
                if (!s_nodeTypes.TryGetValue(id.Substring(5), out type)) { note = "no such node type"; return null; }
                if (!SingletonMonoBehaviour<MapMgrBhv>.HasInstance(false)) { note = "no map right now"; return null; }
                Sprite s = SingletonMonoBehaviour<MapMgrBhv>.Instance.GetNodeIcon(type);
                note = "MapMgrBhv.GetNodeIcon(" + type.GetName() + ")" + (s == null ? " returned nothing" : "");
                return s;
            }
            if (id.StartsWith("road_", StringComparison.Ordinal))
            {
                if (s_routeTypes == null) s_routeTypes = Named<RouteType>();
                RouteType type;
                if (!s_routeTypes.TryGetValue(id.Substring(5), out type)) { note = "no such road type"; return null; }
                MapMgrBhv map;
                MinimapMgrBhv mini;
                string why;
                if (!Context(out map, out mini, out why)) { note = why; return null; }
                UnityEngine.UI.Image image = mini.GetRouteTypeImage(type);
                Sprite s = image == null ? null : image.sprite;
                note = "MinimapMgrBhv.GetRouteTypeImage(" + type.GetName() + ")" + (s == null ? " has no sprite" : "");
                return s;
            }
            if (id.StartsWith("region_", StringComparison.Ordinal))
            {
                if (s_biomeTypes == null) s_biomeTypes = Named<BiomeType>();
                BiomeType type;
                if (!s_biomeTypes.TryGetValue(id.Substring(7), out type)) { note = "no such region type"; return null; }
                if (!SingletonMonoBehaviour<InnPresentationBhv>.HasInstance(false)) { note = "region art is only held while at the Inn"; return null; }
                Dictionary<BiomeType, Sprite> sprites = SingletonMonoBehaviour<InnPresentationBhv>.Instance.BiomeChoiceSprites;
                Sprite s;
                if (sprites == null || !sprites.TryGetValue(type, out s)) { note = "InnPresentationBhv.BiomeChoiceSprites has no entry for " + type.GetName(); return null; }
                note = "InnPresentationBhv.BiomeChoiceSprites[" + type.GetName() + "]";
                return s;
            }
            if (id.StartsWith("token_", StringComparison.Ordinal))
            {
                Sprite s = TextSprite(id, out note);
                return s != null ? s : NearSprite(id.Substring(6), out note);
            }
            if (id.StartsWith("dot_", StringComparison.Ordinal))
            {
                Sprite s = TextSprite(id, out note);
                return s != null ? s : NearSprite(id.Substring(4), out note);
            }
            // Anything else a game text shows as a small picture: "icon_bleed", "stat_speed", ...
            {
                Sprite s = TextSprite(id, out note);
                int cut = id.IndexOf('_');
                if (s != null || cut < 3 || id.StartsWith("node_", StringComparison.Ordinal)) return s;
                return NearSprite(id.Substring(cut + 1), out note);
            }
            return null;
        }

        private static readonly Dictionary<string, System.Reflection.FieldInfo> s_marks = new Dictionary<string, System.Reflection.FieldInfo>();

        private static GameObject Mark(MinimapIcon icon, string field)
        {
            System.Reflection.FieldInfo f;
            if (!s_marks.TryGetValue(field, out f))
                s_marks[field] = f = typeof(MinimapIcon).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var go = f == null ? null : f.GetValue(icon) as GameObject;
            return go != null && go.activeSelf ? go : null;
        }

        private static readonly Dictionary<string, Sprite> s_textSprites = new Dictionary<string, Sprite>();

        /// <summary>A picture the game uses inside its texts (token_block, ...), cut from the sheet it already holds.</summary>
        private static Sprite TextSprite(string id, out string note)
        {
            Sprite known;
            if (s_textSprites.TryGetValue(id, out known) && known != null) { note = "text sprite (kept)"; return known; }
            foreach (TMPro.TMP_SpriteAsset sheet in Resources.FindObjectsOfTypeAll<TMPro.TMP_SpriteAsset>())
            {
                if (sheet == null || sheet.spriteCharacterTable == null) continue;
                foreach (TMPro.TMP_SpriteCharacter c in sheet.spriteCharacterTable)
                {
                    if (c == null || c.glyph == null || !string.Equals(c.name, id, StringComparison.OrdinalIgnoreCase)) continue;
                    var tex = sheet.spriteSheet as Texture2D;
                    var r = c.glyph.glyphRect;
                    if (tex == null || r.width <= 0 || r.height <= 0) continue;
                    Sprite s = Sprite.Create(tex, new Rect(r.x, r.y, r.width, r.height), new Vector2(0.5f, 0.5f));
                    s.name = id;
                    s_textSprites[id] = s;
                    note = "text sprite in " + sheet.name;
                    return s;
                }
            }
            note = "no text sprite of that name";
            return null;
        }

        private static bool s_namesLogged;

        /// <summary>Shortest text picture whose name contains the id ("bleed"). The names are logged once, as evidence.</summary>
        private static Sprite NearSprite(string id, out string note)
        {
            string best = null;
            var names = new List<string>();
            foreach (TMPro.TMP_SpriteAsset sheet in Resources.FindObjectsOfTypeAll<TMPro.TMP_SpriteAsset>())
            {
                if (sheet == null || sheet.spriteCharacterTable == null) continue;
                foreach (TMPro.TMP_SpriteCharacter c in sheet.spriteCharacterTable)
                {
                    if (c == null || string.IsNullOrEmpty(c.name)) continue;
                    names.Add(c.name);
                    if (c.name.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0 && (best == null || c.name.Length < best.Length)) best = c.name;
                }
            }
            if (!s_namesLogged && best == null)
            {
                s_namesLogged = true;
                Plugin.Log?.LogInfo("[Dd2CouchCoopPlus][icons] text pictures the game has: " + string.Join(" ", names.ToArray()));
            }
            if (best == null) { note = "no text sprite contains '" + id + "'"; return null; }
            return TextSprite(best, out note);
        }

        // ------------------------------------------------------------ helpers

        private static void Soft(MapSnapshot s, string what, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                s.Warnings.Add(what + ": " + e.GetType().Name + ": " + e.Message);
                Once("map." + what, e);
            }
        }

        private static void Once(string key, Exception e)
        {
            string msg = e.GetType().Name + ": " + e.Message;
            if (!s_logged.Add(key + "|" + msg) || s_logged.Count > 100) return;
            Plugin.Log?.LogWarning($"{Prefix} map error (logged once) in {key}: {msg}");
        }
    }
}

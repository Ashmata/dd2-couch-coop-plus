using System.Globalization;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    /// <summary>The City region exactly as the mod read it in the real game on 2026-12-06. Shared by the tests and the harness.</summary>
    public sealed class ScriptedMap : IGameMap
    {
        private const string Rows = "gate:visited:-2,955|storyassist:current:-94,1095 storyassist:unreachable:-6,1079 watchtower:unreachable:78,1087|store:reachable:-37,1244 dungeon:reachable:39,1238|storyresist:reachable:-38,1386 storyresist:reachable:33,1390|storyassist:reachable:-52,1539 ?:reachable:53,1562|cache:reachable:-32,1710 oasis:reachable:45,1695|?:reachable:-77,1882 storyhero:reachable:9,1850 storyassist:reachable:68,1854|guardian:reachable:-7,2031";
        private const string Links = "00>10:rough_patch:t 00>11:combat 00>12:? 10>20:? 10>21:combat 11>21:combat 12>21:? 20>30:safe 20>31:combat 21>31:combat 30>40:? 30>41:oblivion_tear 31>41:? 40>50:oblivion_tear 41>50:rough_patch 41>51:combat 50>60:combat 50>61:? 50>62:combat 51>62:combat 60>70:oblivion_tear 61>70:combat 62>70:?";

        public int Signature = 1, MapReads;
        public bool Available = true;
        public CoachProgress Coach = new CoachProgress { Valid = true, HasXY = true, BiomeIndex = 1, RowIndex = 1, X = -93.8f, Y = 1094.7f };

        public bool TryReadSignature(out int signature) { signature = Signature; return Available; }
        public bool TryReadMap(out MapSnapshot map) { MapReads++; map = City(); return Available; }
        public bool TryReadCoach(out CoachProgress coach) { coach = Coach; return Available; }

        public static MapSnapshot City()
        {
            var m = new MapSnapshot { Valid = true, RegionName = "City", BiomeIndex = 1, DistanceText = "6 stops to the end of this region", GoalLines = { "Goal: Visit Oasis", "Modifier: +10% Resolute Chance" } };
            foreach (string line in Rows.Split('|'))
            {
                var row = new MapRow { Index = m.Rows.Count };
                foreach (string cell in line.Split(' '))
                {
                    string[] p = cell.Split(':'), xy = p[2].Split(',');
                    bool shown = p[0] != "?";
                    row.Nodes.Add(new MapNode
                    {
                        Id = "b1r" + row.Index + "n" + row.Nodes.Count, Row = row.Index, Index = row.Nodes.Count, Revealed = shown, State = p[1],
                        TypeId = shown ? p[0] : "unknown", Name = shown ? char.ToUpperInvariant(p[0][0]) + p[0].Substring(1) : "", Icon = shown ? "node_" + p[0] : null,
                        X = float.Parse(xy[0], CultureInfo.InvariantCulture), Y = float.Parse(xy[1], CultureInfo.InvariantCulture)
                    });
                }
                m.Rows.Add(row);
            }
            foreach (MapRow row in m.Rows)
                foreach (MapNode n in row.Nodes)
                {
                    if (n.TypeId == "dungeon") { n.Candles = "4"; n.Desc = "A lair. Its boss holds a trophy."; }
                    if (n.TypeId == "guardian") n.Loathing = true;
                }
            {
            }
            foreach (string link in Links.Split(' '))
            {
                string[] p = link.Split(':');
                bool shown = p[1] != "?";
                m.Links.Add(new MapLink
                {
                    From = "b1r" + p[0][0] + "n" + p[0][1], To = "b1r" + p[0][3] + "n" + p[0][4], Revealed = shown, Taken = p.Length > 2,
                    RoadTypeId = shown ? p[1] : "unknown", RoadName = shown ? char.ToUpperInvariant(p[1][0]) + p[1].Substring(1).Replace('_', ' ') : ""
                });
            }
            return m;
        }
    }
}

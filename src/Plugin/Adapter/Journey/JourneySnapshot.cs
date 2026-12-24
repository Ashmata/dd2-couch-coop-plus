using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Journey
{
    /// <summary>
    /// Plain read model of where the party is and which shared decision (if any) the game is waiting on.
    /// Holds no game types. See docs/journey-adapter.md.
    /// </summary>
    public sealed class JourneySnapshot
    {
        public PlaceInfo Place = new PlaceInfo();

        /// <summary>
        /// Which decision is on screen right now: "none", "dialog", "lair", "fork", "nodeChoice", "confession",
        /// "regionChoice", "innPhase" or "embark". The matching object below is filled.
        /// </summary>
        public string Moment = MomentKinds.None;

        public ForkInfo Fork;
        public NodeChoiceInfo NodeChoice;
        /// <summary>Filled whenever the party is at the Inn and the game is waiting on the player, even if the region screen is closed.</summary>
        public RegionChoiceInfo Region;
        public ConfessionInfo Confession;
        /// <summary>Filled whenever the party is at the Inn.</summary>
        public InnInfo Inn;
        public EmbarkInfo Embark;
        /// <summary>A yes/no dialog on screen (generic confirmation, or the Lair "continue or leave" prompt).</summary>
        public DialogInfo Dialog;

        /// <summary>Evidence: the game's own mode name and the adapter's event counter at the moment of reading.</summary>
        public string GameMode;
        /// <summary>Which controller tab matches the window the host has open: "heroes", "bag", "map", "drive" (the main menu), or null.</summary>
        public string HostScreen;
        /// <summary>On the road, the bag window is open; it is open with no loot or shop beside it; how many stacks too many the bag holds.
        /// The game opens it by itself when there are too many, and keeps the coach still until it is 0.</summary>
        public bool BagShown, BagOpen;
        public int BagOver;
        public int ChangeTick;
        public string LastEvent;
        /// <summary>Goes up each time the adapter builds a new snapshot; the same number means the same object.</summary>
        public int Version;
        public List<string> Warnings = new List<string>();

        public List<string> ToLines()
        {
            var l = new List<string>();
            l.Add($"journey place={Place.Kind} title=\"{Place.Title}\" moment={Moment} gameMode={GameMode ?? "?"} tick={ChangeTick} lastEvent={LastEvent ?? "-"}");
            foreach (string s in Place.Lines) l.Add("  place: " + s);
            if (Fork != null) Fork.AppendLines(l);
            if (NodeChoice != null) NodeChoice.AppendLines(l);
            if (Inn != null) Inn.AppendLines(l);
            if (Region != null) Region.AppendLines(l);
            if (Confession != null) Confession.AppendLines(l);
            if (Embark != null) l.Add($"  embark screenUp={Embark.ScreenUp} canConfirm={Embark.CanConfirm} relationshipsApplied={Embark.RelationshipsApplied} applying={Embark.Applying}");
            if (Dialog != null) Dialog.AppendLines(l);
            foreach (string w in Warnings) l.Add("  warning: " + w);
            return l;
        }
    }

    public static class MomentKinds
    {
        public const string None = "none", Dialog = "dialog", Lair = "lair", Fork = "fork", NodeChoice = "nodeChoice",
            Confession = "confession", RegionChoice = "regionChoice", InnPhase = "innPhase", Embark = "embark";
    }

    public static class PlaceKinds
    {
        public const string Road = "road", Fork = "fork", Node = "node", Inn = "inn", Hospital = "hospital", Hoarder = "hoarder",
            Embark = "embark", HeroSelect = "heroSelect", BossSelect = "bossSelect", Combat = "combat", Other = "other";
    }

    public sealed class PlaceInfo
    {
        public string Kind = PlaceKinds.Other;
        public string Title = "";
        public List<string> Lines = new List<string>();
        /// <summary>Type id of the node the party is at (null on the open road).</summary>
        public string NodeType;
    }

    public sealed class ForkInfo
    {
        /// <summary>Stable for this fork: changes each time the coach enters a new fork.</summary>
        public string Id;
        /// <summary>The game's own fork state name: ENTER, SLOW_DOWN, CHOICE_SELECTED, CHOICE_RESULT, EXIT (null = not seen).</summary>
        public string State;
        /// <summary>True while a choice may still be made (indicators up, nothing selected yet).</summary>
        public bool Open;
        /// <summary>Option index the game has accepted, or -1.</summary>
        public int SelectedIndex = -1;
        /// <summary>The adapter's own time-limited hold is on.</summary>
        public bool Held;
        /// <summary>Coach speed as the game reports it, and whether that counts as standing still.</summary>
        public float Speed;
        public bool Stopped;
        public List<ForkOption> Options = new List<ForkOption>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  fork id={Id} state={State ?? "?"} open={Open} selected={SelectedIndex} held={Held} speed={Speed:0.00} stopped={Stopped} options={Options.Count}");
            foreach (ForkOption o in Options)
                l.Add($"    option id={o.Id} dir={o.Direction} selectable={o.Selectable} nodeRevealed={o.NodeRevealed} node={o.NodeType} \"{o.NodeName}\" " +
                      $"desc=\"{o.NodeDescription}\" roadRevealed={o.RoadRevealed} road={o.RoadType} \"{o.RoadText}\" icons=[{o.NodeIcon ?? "-"}, {o.RoadIcon ?? "-"}] nodeIndexInRow={o.NodeIndexInRow}");
        }
    }

    public sealed class ForkOption
    {
        /// <summary>The game's option index for this fork, as text. Pass to TryChooseFork.</summary>
        public string Id;
        /// <summary>"left", "middle", "right", or "unknown" when the game gave no direction.</summary>
        public string Direction = "unknown";
        public bool Selectable;
        public int NodeIndexInRow = -1;
        /// <summary>False = the game shows "?" for the node; type is "unknown" and the name is the game's unknown label.</summary>
        public bool NodeRevealed;
        public string NodeType = "unknown";
        public string NodeName = "";
        public string NodeDescription = "";
        public bool RoadRevealed;
        public string RoadType = "unknown";
        /// <summary>Plain consequence text written by this project (not game text), e.g. "Rough road: wheel damage".</summary>
        public string RoadText = "";
        /// <summary>Icon ids for IconStore kind "ui" (null when hidden).</summary>
        public string NodeIcon, RoadIcon;
    }

    public sealed class NodeChoiceInfo
    {
        /// <summary>Changes each time a new encounter starts.</summary>
        public string Id;
        public string StoryType;
        public string Title = "";
        /// <summary>This screen has no body text in the game; kept for the protocol and left empty.</summary>
        public string Body = "";
        /// <summary>The game's story state name (CHOOSE = waiting for a pick).</summary>
        public string State;
        public bool Selectable;
        /// <summary>Hero whose option the game has accepted, or 0.</summary>
        public uint SelectedHeroId;
        public List<NodeOption> Options = new List<NodeOption>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  nodeChoice id={Id} type={StoryType} title=\"{Title}\" state={State ?? "?"} selectable={Selectable} selectedHero={SelectedHeroId} options={Options.Count}");
            foreach (NodeOption o in Options)
                l.Add($"    option id={o.Id} hero={o.HeroId} \"{o.HeroName}\" selectable={o.Selectable} label=\"{o.Label}\" party=[{string.Join(" | ", o.PartyLines)}] foe=[{string.Join(" | ", o.FoeLines)}]");
        }
    }

    public sealed class NodeOption
    {
        /// <summary>The proposing hero's actor id as text. Pass to TryChooseNodeOption.</summary>
        public string Id;
        public uint HeroId;
        public string HeroName = "";
        /// <summary>What the hero says on the option (the game's own line), plain text.</summary>
        public string Label = "";
        public bool Selectable;
        /// <summary>The preview icons the game shows for this option, as text: effects on the party and on the other side.</summary>
        public List<string> PartyLines = new List<string>();
        public List<string> FoeLines = new List<string>();
        /// <summary>Heroes who glow gold / red when this hero is hovered on the Shared Screen (the game's own rule).</summary>
        public List<uint> Approve = new List<uint>(), Disapprove = new List<uint>();
        /// <summary>The same previews with the game's own icon id kept alongside the words.</summary>
        public List<PreviewLine> PartyPreviews = new List<PreviewLine>();
        public List<PreviewLine> FoePreviews = new List<PreviewLine>();
    }

    public sealed class PreviewLine
    {
        public string RawId;
        public string Text;
    }

    /// <summary>Puts an encounter preview icon id (icon_story_relic_loot_Preview) into plain words.</summary>
    public static class PreviewText
    {
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>
        {
            { "combat", "Fight" }, { "avoid", "Avoid" }, { "relic", "Relics" }, { "candle", "Candles" }, { "trinket", "Trinket" },
            { "combat item", "Combat item" }, { "rest", "Inn item" }, { "stress dmg", "Stress" }, { "stress heal", "Stress relief" },
            { "health heal", "Healing" }, { "health dmg", "Damage" }, { "quirk positive", "Good quirk" },
            { "quirk negative", "Bad quirk" }, { "quirk mixed", "Good or bad quirk" },
        };

        /// <summary>The game's own text wins if there is one. Unknown ids are only tidied up, never given a meaning.</summary>
        public static PreviewLine Make(string rawId, double value, bool showNumber, string gameText)
        {
            var line = new PreviewLine { RawId = rawId };
            string text = gameText;
            bool loot = false;
            if (string.IsNullOrEmpty(text))
            {
                var words = new List<string>(rawId.Replace('_', ' ').ToLowerInvariant().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries));
                if (words.Count > 2 && words[0] == "icon" && words[1] == "story") words.RemoveRange(0, 2);
                if (words.Count > 1 && words[words.Count - 1] == "preview") words.RemoveAt(words.Count - 1);
                if (words.Count > 1 && words[words.Count - 1] == "loot") { loot = true; words.RemoveAt(words.Count - 1); }
                bool team = words.Count > 1 && words[0] == "team";
                if (team) words.RemoveAt(0);
                bool token = words.Count > 1 && words[0] == "token";
                if (token) words.RemoveAt(0);
                string key = string.Join(" ", words.ToArray());
                if (token || !Known.TryGetValue(key, out text)) text = key.Length == 0 ? rawId : char.ToUpperInvariant(key[0]) + key.Substring(1);
                if (token) text += " token";
                if (team) text = "Whole party: " + text;
            }
            if (showNumber) text += (value > 0 ? " +" : " ") + value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            else if (loot) text += " (loot)";
            line.Text = text;
            return line;
        }
    }

    public sealed class RegionChoiceInfo
    {
        /// <summary>True while the game's region screen is on the Shared Screen.</summary>
        public bool ScreenOpen;
        /// <summary>Index highlighted in the game, or -1.</summary>
        public int Highlighted = -1;
        public bool CanEmbark;
        public List<RegionOption> Options = new List<RegionOption>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  region screenOpen={ScreenOpen} highlighted={Highlighted} canEmbark={CanEmbark} options={Options.Count}");
            foreach (RegionOption o in Options)
                l.Add($"    option index={o.Index} type={o.TypeId} name=\"{o.Name}\" goal=\"{o.GoalText}\" modifier=\"{o.ModifierText}\" icon={o.Icon ?? "-"} screen=[{string.Join(" | ", o.ScreenLines)}]");
        }
    }

    public sealed class RegionOption
    {
        public int Index;
        public string TypeId;
        public string Name = "";
        public string GoalText = "";
        public string ModifierText = "";
        /// <summary>What reaching the goal pays, for example "Relics x24".</summary>
        public List<string> Rewards = new List<string>();
        public string Icon;
        /// <summary>Every text line on this option's card while the region screen is open, in the game's wording.</summary>
        public List<string> ScreenLines = new List<string>();
    }

    public sealed class ConfessionInfo
    {
        /// <summary>Id of the option highlighted in the game, or null.</summary>
        public string Highlighted;
        public bool CanConfirm;
        public List<ConfessionOption> Options = new List<ConfessionOption>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  confession highlighted={Highlighted ?? "-"} canConfirm={CanConfirm} options={Options.Count}");
            foreach (ConfessionOption o in Options)
                l.Add($"    option id={o.Id} name=\"{o.Name}\" locked={o.Locked} selected={o.Selected} lines=[{string.Join(" | ", o.Lines)}]");
        }
    }

    public sealed class ConfessionOption
    {
        public string Id;
        public string Name = "";
        public bool Locked;
        public bool Selected;
        /// <summary>Text on the option as the game shows it.</summary>
        public List<string> Lines = new List<string>();
    }

    public sealed class InnInfo
    {
        /// <summary>The game's inn state name. WAIT_ON_PLAYER is the only one in which the party acts.</summary>
        public string State;
        public bool WaitingOnPlayer;
        public bool RegionChosen;
        /// <summary>The game would accept the Embark button now (a region is chosen).</summary>
        public bool CanEmbark;
        /// <summary>A sub screen (store, mastery, region select...) is open over the inn.</summary>
        public bool SubScreenOpen;
        /// <summary>
        /// This Inn ends the run (InnPresentationBhv.IsForcedRunEnd): the prologue's last Inn, an Inn with no road on, or a
        /// party that cannot go on. The game offers no region and hides every room but End Run; Embark does nothing.
        /// </summary>
        public bool RunEnds;
        /// <summary>The game's own "you still have ..." reminders it would show when leaving, as lines.</summary>
        public List<string> ExitReminders = new List<string>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  inn state={State} waitingOnPlayer={WaitingOnPlayer} regionChosen={RegionChosen} canEmbark={CanEmbark} subScreenOpen={SubScreenOpen} runEnds={RunEnds}");
            foreach (string r in ExitReminders) l.Add("    exit reminder: " + r);
        }
    }

    public sealed class EmbarkInfo
    {
        public bool ScreenUp;
        public bool CanConfirm;
        public bool RelationshipsApplied;
        /// <summary>New relationships to show on this screen.</summary>
        public int Relationships;
        public bool Applying;
    }

    public sealed class DialogInfo
    {
        /// <summary>"confirm" (generic) or "lair".</summary>
        public string Kind;
        /// <summary>The game's own name for a generic dialog ("InnEmbark", "AbandonRun", ...); null when unknown.</summary>
        public string Type;
        public string Title = "";
        public string Body = "";
        public string ConfirmLabel = "";
        public string DeclineLabel = "";
        public bool HasDecline;
        /// <summary>Every text line in the dialog, in order, as shown.</summary>
        public List<string> Lines = new List<string>();

        internal void AppendLines(List<string> l)
        {
            l.Add($"  dialog kind={Kind} title=\"{Title}\" body=\"{Body}\" confirm=\"{ConfirmLabel}\" decline=\"{DeclineLabel}\" hasDecline={HasDecline}");
            l.Add("    lines: [" + string.Join(" | ", Lines) + "]");
        }
    }

    // ==================================================================== map

    /// <summary>
    /// The region map exactly as far as the game's own minimap shows it. Anything the minimap draws as "?"
    /// comes through as type "unknown" with no name.
    /// </summary>
    public sealed class MapSnapshot
    {
        public bool Valid;
        public string WhyNot;
        public string RegionTypeId;
        public string RegionName = "";
        /// <summary>"Region N of M" numbers. See the doc: derived from the game's counters, to be confirmed in play.</summary>
        public int RegionNumber, RegionTotal;
        /// <summary>The raw counters behind RegionNumber/RegionTotal (evidence).</summary>
        public int BiomeIndex, BiomeCount, BiomeOptionalCount, BiomeTypicalTotal;
        public List<MapRow> Rows = new List<MapRow>();
        public List<MapLink> Links = new List<MapLink>();
        /// <summary>Node the party is at, or null while on a road.</summary>
        public string AtNode;
        /// <summary>The road being travelled (both null while at a node or unknown).</summary>
        public string LinkFrom, LinkTo;
        /// <summary>Rows between the party and the last row of the region (-1 = unknown).</summary>
        public int RowsToEnd = -1;
        /// <summary>Distance wording. The game's "leagues" text was not found, so this is this project's wording.</summary>
        public string DistanceText = "";
        public List<string> GoalLines = new List<string>();
        /// <summary>Changes whenever anything a controller would draw changes (not the coach's fraction along a road).</summary>
        public int Signature;
        public List<string> Warnings = new List<string>();

        public MapNode FindNode(string id)
        {
            foreach (MapRow r in Rows) foreach (MapNode n in r.Nodes) if (n.Id == id) return n;
            return null;
        }

        public List<string> ToLines()
        {
            var l = new List<string>();
            if (!Valid) { l.Add("map not available: " + WhyNot); return l; }
            l.Add($"map region=\"{RegionName}\" ({RegionTypeId}) {RegionNumber} of {RegionTotal} [biomeIndex={BiomeIndex} count={BiomeCount} optional={BiomeOptionalCount} typical={BiomeTypicalTotal}] " +
                  $"rows={Rows.Count} links={Links.Count} at={AtNode ?? "-"} on={(LinkFrom == null ? "-" : LinkFrom + ">" + LinkTo)} rowsToEnd={RowsToEnd} \"{DistanceText}\" signature={Signature}");
            foreach (string g in GoalLines) l.Add("  goal: " + g);
            foreach (MapRow r in Rows)
            {
                var sb = new StringBuilder("  row " + r.Index + ":");
                foreach (MapNode n in r.Nodes)
                    sb.Append(" [").Append(n.Id).Append(' ').Append(n.Revealed ? n.TypeId : "?").Append(' ').Append(n.State)
                      .Append(n.Candles == null ? "" : " candles=" + n.Candles).Append(n.Loathing ? " loathing" : "").Append(n.Contract ? " contract" : "")
                      .Append(" @").Append(n.X.ToString("0")).Append(',').Append(n.Y.ToString("0")).Append(']');
                l.Add(sb.ToString());
            }
            var lk = new StringBuilder("  links:");
            foreach (MapLink k in Links)
                lk.Append(' ').Append(k.From).Append('>').Append(k.To).Append('(').Append(k.Revealed ? k.RoadTypeId : "?").Append(k.Taken ? ",taken" : "").Append(')');
            l.Add(lk.ToString());
            foreach (string w in Warnings) l.Add("  warning: " + w);
            return l;
        }
    }

    public sealed class MapRow
    {
        public int Index;
        public List<MapNode> Nodes = new List<MapNode>();
    }

    public sealed class MapNode
    {
        /// <summary>"b{region}r{row}n{index}", stable for the run.</summary>
        public string Id;
        public int Row, Index;
        /// <summary>Position in the game's own minimap layout units (same space as CoachProgress.X/Y).</summary>
        public float X, Y;
        public bool Revealed;
        /// <summary>"unknown" unless revealed.</summary>
        public string TypeId = "unknown";
        /// <summary>Empty unless revealed.</summary>
        public string Name = "";
        /// <summary>"visited", "current", "reachable" or "unreachable".</summary>
        public string State = "unreachable";
        /// <summary>Icon id for IconStore kind "ui" (null unless revealed).</summary>
        public string Icon;
        /// <summary>What the stop is, in the game's words. Empty unless revealed.</summary>
        public string Desc = "";
        /// <summary>The candle mark the minimap draws on the stop: the text drawn with it ("" = no number); null = no candle.</summary>
        public string Candles;
        /// <summary>The minimap's loathing ("doom") and kill contract marks.</summary>
        public bool Loathing, Contract;
    }

    public sealed class MapLink
    {
        public string From, To;
        public bool Revealed;
        /// <summary>"unknown" unless revealed; otherwise safe / rough_patch / hazard / combat / gang_combat / oblivion_tear.</summary>
        public string RoadTypeId = "unknown";
        public string RoadName = "";
        /// <summary>The party took (or is taking) this road.</summary>
        public bool Taken;
        public string Icon;
    }

    /// <summary>Where the coach is right now. Cheap to read several times a second.</summary>
    public sealed class CoachProgress
    {
        public bool Valid;
        public bool AtNode;
        public int BiomeIndex, RowIndex;
        /// <summary>The game's index for the node (at a node) or the lane (on a road) in this row.</summary>
        public int Index;
        public string NodeId;
        public string LinkFrom, LinkTo;
        /// <summary>The game's own 0..1 "minimap ratio between rows": how far the coach marker is from this row to the next.</summary>
        public float RowFraction;
        /// <summary>The game's own 0..1 travel ratio across the whole region.</summary>
        public float RegionFraction;
        /// <summary>Where the game's minimap would draw the coach, in the same units as MapNode.X/Y.</summary>
        public float X, Y;
        public bool HasXY;
        public float Speed, SpeedRatio;
        /// <summary>"moving", "stopped" or "reversing" (reversing only if the game reports a negative speed).</summary>
        public string Motion = "stopped";

        public override string ToString()
        {
            return Valid
                ? $"coach atNode={AtNode} biome={BiomeIndex} row={RowIndex} index={Index} node={NodeId ?? "-"} link={(LinkFrom == null ? "-" : LinkFrom + ">" + LinkTo)} " +
                  $"rowFraction={RowFraction:0.000} regionFraction={RegionFraction:0.0000} xy={(HasXY ? X.ToString("0.0") + "," + Y.ToString("0.0") : "-")} speed={Speed:0.00} ratio={SpeedRatio:0.00} {Motion}"
                : "coach progress not available";
        }
    }

    public enum HoldKind
    {
        /// <summary>Keep the stagecoach from driving on (used while a fork vote is open).</summary>
        Fork = 0
    }
}

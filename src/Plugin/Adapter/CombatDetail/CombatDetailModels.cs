using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail
{
    // Plain read models. No game types in this file, so everything here is safe to hand to other layers.

    /// <summary>Everything the game's own inspect view shows about one actor in the fight.</summary>
    public sealed class ActorDetail
    {
        public uint Id;
        public string DataId;
        public string Name;
        public string ClassName;
        public int Team = -1;
        /// <summary>True for the player's party.</summary>
        public bool IsHero;
        /// <summary>Front rank as the game numbers it, -1 when the game has not placed the actor.</summary>
        public int Rank = -1;
        /// <summary>How many ranks the actor fills (2 for large enemies).</summary>
        public int Size = 1;
        /// <summary>Every rank the actor fills, front first.</summary>
        public List<int> Ranks = new List<int>();
        public int Hp;
        public int HpMax;
        /// <summary>Null when the actor has no stress bar (monsters).</summary>
        public int? Stress;
        public int? StressMax;
        public bool DeathsDoor;
        public bool Alive;
        public bool Corpse;
        public string Speed;
        public List<TokenLine> Tokens = new List<TokenLine>();
        public List<DotLine> Dots = new List<DotLine>();
        /// <summary>Buffs the native combat UI shows, one plain line each.</summary>
        public List<string> Buffs = new List<string>();
        public List<string> Debuffs = new List<string>();
        public List<ResistLine> Resistances = new List<ResistLine>();
        /// <summary>Only filled for enemies: the skill list of the native enemy inspect view. Unseen skills stay hidden.</summary>
        public List<EnemySkillLine> Skills = new List<EnemySkillLine>();
        /// <summary>Non-fatal problems hit while reading (a field left at its default).</summary>
        public List<string> Warnings = new List<string>();

        public List<string> ToLines()
        {
            var lines = new List<string>();
            var sb = new StringBuilder();
            sb.Append("actor id=").Append(Id).Append(" \"").Append(Name ?? "?").Append("\" class=\"").Append(ClassName ?? "?").Append("\" dataId=").Append(DataId ?? "?")
              .Append(" team=").Append(Team).Append(IsHero ? " (hero)" : " (enemy)")
              .Append(" ranks=[").Append(string.Join(",", Ranks)).Append("] size=").Append(Size)
              .Append(" hp=").Append(Hp).Append('/').Append(HpMax);
            if (Stress.HasValue) sb.Append(" stress=").Append(Stress.Value).Append('/').Append(StressMax.HasValue ? StressMax.Value.ToString() : "?");
            sb.Append(" speed=").Append(Speed ?? "?").Append(" alive=").Append(Alive).Append(" corpse=").Append(Corpse).Append(" deathsDoor=").Append(DeathsDoor);
            lines.Add(sb.ToString());
            foreach (TokenLine t in Tokens)
                lines.Add($"  token {t.Id} x{t.Count} \"{t.Name}\" {(t.Positive ? "(+)" : t.Negative ? "(-)" : "(neutral)")}: {t.Description}");
            foreach (DotLine d in Dots)
                lines.Add($"  dot {d.Kind} \"{d.Name}\" {d.AmountPerTurn}/turn, {d.TurnsLeft} turn(s) left{(d.IsHeal ? " (heals)" : "")}: {d.Text}");
            foreach (string b in Buffs) lines.Add("  buff " + b);
            foreach (string b in Debuffs) lines.Add("  debuff " + b);
            foreach (ResistLine r in Resistances) lines.Add($"  resist {r.Key} \"{r.Label}\" = {r.Percent} (raw {r.Raw})");
            foreach (EnemySkillLine k in Skills)
                lines.Add(k.Seen ? $"  skill {k.Id} \"{k.Name}\": {string.Join("; ", k.Lines)}" : "  skill (not seen yet, hidden like the native view)");
            foreach (string w in Warnings) lines.Add("  warning " + w);
            return lines;
        }
    }

    public sealed class TokenLine
    {
        public string Id;
        public string Name;
        public int Count;
        public string Description;
        public bool Positive;
        public bool Negative;
    }

    public sealed class DotLine
    {
        /// <summary>The game's kind id, e.g. bleed, blight, burn.</summary>
        public string Kind;
        public string Name;
        public int AmountPerTurn;
        public int TurnsLeft;
        /// <summary>True for a heal-over-time effect.</summary>
        public bool IsHeal;
        /// <summary>The game's own tooltip wording.</summary>
        public string Text;
    }

    public sealed class ResistLine
    {
        public string Key;
        public string Label;
        /// <summary>As the game words it, e.g. "30%".</summary>
        public string Percent;
        public string Raw;
    }

    public sealed class EnemySkillLine
    {
        public string Id;
        public string Name;
        /// <summary>False = the player has not seen this skill yet; name and lines are withheld, as in the native view.</summary>
        public bool Seen;
        public List<string> Lines = new List<string>();
    }

    /// <summary>A token or a damage over time that one move could put on someone.</summary>
    public sealed class MoveEffect
    {
        /// <summary>The picture's name without its folder ("token_blind", "dot_bleed").</summary>
        public string Icon;
        public string Name, Description, SkillId, SkillName;
        /// <summary>good, bad, dot or neutral, as in the marks under a character.</summary>
        public string Tone;
        /// <summary>Who gets it: "the target", "an ally", "themselves", "the party", "the enemies", or "".</summary>
        public string On;
    }

    /// <summary>What one skill would do to one target, as the native preview shows it.</summary>
    public sealed class SkillPreview
    {
        public uint ActorId;
        public string SkillId;
        public string SkillName;
        public uint TargetId;
        public string TargetName;
        /// <summary>"live" = numbers come from the game's own preview for this exact target; "static" = skill text only.</summary>
        public string Source = "static";
        /// <summary>The skill's effect lines from its tooltip (movement, tokens, damage over time and so on).</summary>
        public List<string> EffectLines = new List<string>();
        /// <summary>The skill tooltip's damage and crit text (not target specific).</summary>
        public string StaticDamageCrit;
        public bool IsFreeAction;
        public bool IsFriendly;
        public int Cooldown;
        public int CooldownLeft;
        /// <summary>-1 = unlimited.</summary>
        public int UsesLeft = -1;
        /// <summary>-1 = not an item skill.</summary>
        public int ItemCount = -1;
        /// <summary>Ranks the skill can be used from / can hit, front rank first (true = lit dot). Null when unknown.</summary>
        public bool[] LaunchRanks;
        public bool[] TargetRanks;
        /// <summary>The live part for the chosen target (null when Source is "static").</summary>
        public PreviewPart Main;
        /// <summary>Other live parts: extra targets, riposte, act-out, additional effects.</summary>
        public List<PreviewPart> Others = new List<PreviewPart>();
        /// <summary>The target (or its guard) will strike back.</summary>
        public bool WillBeRiposted;
        public uint GuardedById;
        public string GuardedByName;

        public string ToLine()
        {
            var sb = new StringBuilder();
            sb.Append('"').Append(SkillName ?? SkillId).Append("\" (").Append(SkillId).Append(") -> ").Append(TargetId).Append(" \"").Append(TargetName ?? "?").Append("\" source=").Append(Source);
            if (Main != null) sb.Append(' ').Append(Main);
            if (WillBeRiposted) sb.Append(" WILL-BE-RIPOSTED");
            if (GuardedById != 0) sb.Append(" guardedBy=").Append(GuardedById).Append(" \"").Append(GuardedByName ?? "?").Append('"');
            foreach (PreviewPart p in Others) sb.Append(" | ").Append(p);
            sb.Append(" | static: ").Append(string.IsNullOrEmpty(StaticDamageCrit) ? "-" : StaticDamageCrit);
            if (EffectLines.Count > 0) sb.Append(" ; ").Append(string.Join("; ", EffectLines));
            sb.Append(" | free=").Append(IsFreeAction).Append(" cooldown=").Append(CooldownLeft).Append('/').Append(Cooldown)
              .Append(" usesLeft=").Append(UsesLeft).Append(" items=").Append(ItemCount)
              .Append(" launch=").Append(Dots(LaunchRanks)).Append(" target=").Append(Dots(TargetRanks));
            return sb.ToString();
        }

        private static string Dots(bool[] ranks)
        {
            if (ranks == null) return "?";
            var sb = new StringBuilder();
            foreach (bool b in ranks) sb.Append(b ? 'O' : '.');
            return sb.ToString();
        }
    }

    public sealed class PreviewPart
    {
        /// <summary>target | riposte | actout | additional</summary>
        public string Kind;
        public uint PerformerId;
        public uint TargetId;
        public string TargetName;
        public uint GuardedById;
        /// <summary>The preview shows a hit chance (only when something makes the hit uncertain, e.g. Blind or Dodge).</summary>
        public bool HitShown;
        public int HitPercent;
        public float HitRaw;
        public bool DamageShown;
        public int DamageLow;
        public int DamageHigh;
        public bool CritShown;
        public int CritPercent;
        public float CritRaw;
        public int CritDamage;
        public bool HealShown;
        public int HealLow;
        public int HealHigh;
        /// <summary>Tokens the native preview highlights as about to be spent (display names).</summary>
        public List<string> PerformerTokensUsed = new List<string>();
        public List<string> TargetTokensUsed = new List<string>();
        public List<string> GuardTokensUsed = new List<string>();
        public List<string> TargetTokensRemoved = new List<string>();
        /// <summary>The target's resistances the native preview highlights for this skill.</summary>
        public List<ResistLine> TargetResists = new List<ResistLine>();

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append('[').Append(Kind).Append(" ->").Append(TargetId);
            if (HitShown) sb.Append(" hit=").Append(HitPercent).Append("%(raw ").Append(HitRaw.ToString("0.###", CultureInfo.InvariantCulture)).Append(')');
            if (DamageShown) sb.Append(" dmg=").Append(DamageLow).Append('-').Append(DamageHigh);
            if (CritShown) sb.Append(" crit=").Append(CritPercent).Append("%(raw ").Append(CritRaw.ToString("0.###", CultureInfo.InvariantCulture)).Append(") critDmg=").Append(CritDamage);
            if (HealShown) sb.Append(" heal=").Append(HealLow).Append('-').Append(HealHigh);
            if (PerformerTokensUsed.Count > 0) sb.Append(" spends=[").Append(string.Join(",", PerformerTokensUsed)).Append(']');
            if (TargetTokensUsed.Count > 0) sb.Append(" targetSpends=[").Append(string.Join(",", TargetTokensUsed)).Append(']');
            if (GuardTokensUsed.Count > 0) sb.Append(" guardSpends=[").Append(string.Join(",", GuardTokensUsed)).Append(']');
            if (TargetTokensRemoved.Count > 0) sb.Append(" removes=[").Append(string.Join(",", TargetTokensRemoved)).Append(']');
            foreach (ResistLine r in TargetResists) sb.Append(" resist:").Append(r.Label).Append('=').Append(r.Percent);
            sb.Append(']');
            return sb.ToString();
        }
    }

    /// <summary>Result of previewing every legal skill/target pair of the acting hero.</summary>
    public sealed class SkillPreviewBatch
    {
        public uint ActorId;
        public List<SkillPreview> Previews = new List<SkillPreview>();
        /// <summary>True when the time budget ran out and some pairs were skipped.</summary>
        public bool Partial;
        public int Skipped;
        public int Live;
        public int Static;
        public float Milliseconds;
    }

    /// <summary>One thing that just happened in the fight.</summary>
    public sealed class FeedEntry
    {
        public long Id;
        /// <summary>skill | pass | dot | death | deathsdoor-survived | meltdown | resolute | actout | reinforcement | damage | heal | stress</summary>
        public string Kind;
        public int Round;
        public uint ActorId;
        public string ActorName;
        public string SkillId;
        public string SkillName;
        public List<FeedTarget> Targets = new List<FeedTarget>();
        /// <summary>A ready sentence.</summary>
        public string Text;

        public override string ToString() => $"#{Id} r{Round} {Kind}: {Text}";
    }

    public sealed class FeedTarget
    {
        public uint Id;
        public string Name;
        /// <summary>hit | crit | miss | dodged | blocked | heal | crit-heal | effect | riposte | tick</summary>
        public string Outcome;
        /// <summary>Negative = damage, positive = healing.</summary>
        public int HpChange;
        /// <summary>Positive = stress gained, negative = stress healed.</summary>
        public int StressChange;
        public List<string> TokensGained = new List<string>();
        public List<string> TokensLost = new List<string>();
        public bool Died;
        public bool DeathsDoor;
    }

    /// <summary>Running totals for one actor.</summary>
    public sealed class TallyLine
    {
        public uint ActorId;
        public string Name;
        public bool IsHero;
        public int DamageDealt;
        public int HealingDone;
        public int Kills;
        public int Crits;
        public int DamageTaken;
        public int StressTaken;
        public int StressHealed;
        public int Turns;

        public TallyLine Clone() => (TallyLine)MemberwiseClone();

        public override string ToString() =>
            $"{ActorId} \"{Name ?? "?"}\"{(IsHero ? "" : " (enemy)")} dealt={DamageDealt} healed={HealingDone} kills={Kills} crits={Crits} taken={DamageTaken} stress+={StressTaken} stress-={StressHealed} turns={Turns}";
    }

    public sealed class FightTally
    {
        /// <summary>The current (or last) fight.</summary>
        public List<TallyLine> Fight = new List<TallyLine>();
        /// <summary>Since the plugin started, within the current run.</summary>
        public List<TallyLine> Run = new List<TallyLine>();
        public int FightsSeen;
    }
}

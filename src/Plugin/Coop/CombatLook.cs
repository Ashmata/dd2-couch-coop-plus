using System.Collections.Generic;
using System.Text;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>Tokens, skill previews and the Shared Screen skill highlight. Main thread only; nothing throws. The real one is GameDetailAdapter.</summary>
    public interface IGameDetail
    {
        /// <summary>Tokens, damage over time and Death's Door of everyone. Called often, so it must be cheap.</summary>
        bool TryReadAll(out List<ActorDetail> details);
        /// <summary>Everything about one character. Only when a player asks.</summary>
        bool TryReadOne(uint id, out ActorDetail detail);
        bool TryPreview(uint actor, string skill, uint target, out SkillPreview preview);
        /// <summary>The tokens and damage over time these moves could add; <paramref name="skills"/> null = everything the hero has equipped. Only when a player asks.</summary>
        bool TryMoveEffects(uint actor, List<string> skills, out List<MoveEffect> effects);
        /// <summary>Selects the skill in the game as a click on the skill bar does, so the Shared Screen marks who it can reach. Uses nothing.</summary>
        bool TryHighlight(uint actor, string skill, out string error);
        /// <summary>The skill selected on the Shared Screen for the acting hero; "" = none, null = cannot tell right now.</summary>
        string Selected(uint actor);
        /// <summary>Shows a target on the Shared Screen as resting the mouse on it does. 0 = take it off.</summary>
        bool TryHover(uint target, out string error);
    }

    /// <summary>What a controller shows about the fight beyond the plain view. No game types.</summary>
    public static class CombatLook
    {
        /// <summary>Changes when anything <see cref="Status"/> writes changes.</summary>
        public static string Signature(List<ActorDetail> details)
        {
            var sb = new StringBuilder();
            foreach (ActorDetail d in details)
            {
                sb.Append('|').Append(d.Id).Append(d.DeathsDoor ? "!" : "");
                foreach (TokenLine t in d.Tokens) sb.Append(',').Append(t.Id).Append('x').Append(t.Count);
                foreach (DotLine t in d.Dots) sb.Append(';').Append(t.Kind).Append(t.AmountPerTurn).Append('/').Append(t.TurnsLeft);
            }
            return sb.ToString();
        }

        /// <summary>"status": the marks under a unit's health bar, as on the Shared Screen.</summary>
        public static void Status(JsonOut j, ActorDetail d, IIconIndex icons)
        {
            if (d == null) return;
            if (d.DeathsDoor) j.Bool("deathsDoor", true);
            if (d.Tokens.Count + d.Dots.Count == 0) return;
            j.Key("status").Arr();
            int n = 0;
            foreach (DotLine t in d.Dots)
            {
                if (n++ >= 12) break;
                j.Obj().Str("name", TextClean.Plain(t.Name, t.Kind)).Num("n", t.AmountPerTurn).Num("turns", t.TurnsLeft).Str("tone", t.IsHeal ? "good" : "dot");
                Icon(j, icons, "dot_" + t.Kind);
                j.EndObj();
            }
            foreach (TokenLine t in d.Tokens)
            {
                if (n++ >= 12) break;
                j.Obj().Str("name", TextClean.Plain(t.Name, t.Id)).Num("n", t.Count).Str("tone", t.Positive ? "good" : t.Negative ? "bad" : "neutral");
                Icon(j, icons, "token_" + t.Id);
                j.EndObj();
            }
            j.EndArr();
        }

        private static void Icon(JsonOut j, IIconIndex icons, string id)
        {
            string key = icons == null ? null : IconStore.Key("ui", IconId(id));
            if (key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
        }

        public static string IconId(string id) { return (id ?? "").ToLowerInvariant(); }

        /// <summary>The answer to looking at a character: what the game's own inspect view shows.</summary>
        public static string Unit(ActorDetail d)
        {
            var j = new JsonOut();
            j.Obj().Str("type", "unit").Num("id", d.Id).Str("speed", TextClean.Plain(d.Speed));
            j.Key("resists").Arr();
            foreach (ResistLine r in d.Resistances) j.Obj().Str("label", TextClean.Plain(r.Label)).Str("value", TextClean.Plain(r.Percent)).EndObj();
            j.EndArr().Key("lines").Arr();
            foreach (DotLine t in d.Dots) j.Val(TextClean.Plain(t.Text, TextClean.Plain(t.Name, t.Kind)));
            foreach (TokenLine t in d.Tokens)
            {
                string about = TextClean.Plain(t.Description);
                j.Val(TextClean.Plain(t.Name, t.Id) + (t.Count > 1 ? " x" + t.Count : "") + (about.Length > 0 ? ": " + about : ""));
            }
            foreach (string t in d.Buffs) j.Val("+ " + TextClean.Plain(t));
            foreach (string t in d.Debuffs) j.Val("- " + TextClean.Plain(t));
            j.EndArr().Key("skills").Arr();
            foreach (EnemySkillLine s in d.Skills) j.Val(s.Seen ? TextClean.Plain(s.Name) + (s.Lines.Count > 0 ? ": " + TextClean.Plain(string.Join(", ", s.Lines.ToArray())) : "") : "Not seen yet");
            return j.EndArr().EndObj().ToString();
        }

        /// <summary>The answer to "look" with "moves": each effect the hero's moves could add, once, with the moves that give it and to whom.</summary>
        public static string Moves(uint hero, bool turn, List<MoveEffect> effects, IIconIndex icons)
        {
            var order = new List<string>();
            var by = new Dictionary<string, List<MoveEffect>>();
            foreach (MoveEffect e in effects)
            {
                List<MoveEffect> same;
                if (!by.TryGetValue(e.Icon, out same)) { if (order.Count >= 40) continue; by[e.Icon] = same = new List<MoveEffect>(); order.Add(e.Icon); }
                same.Add(e);
            }
            var j = new JsonOut();
            j.Obj().Str("type", "moves").Num("hero", hero).Bool("turn", turn).Key("effects").Arr();
            foreach (string id in order)
            {
                MoveEffect e = by[id][0];
                j.Obj().Str("name", TextClean.Plain(e.Name)).Str("tone", e.Tone).Str("desc", TextClean.Plain(e.Description));
                Icon(j, icons, id);
                j.Key("by").Arr();
                foreach (MoveEffect x in by[id]) j.Obj().Str("skill", TextClean.Plain(x.SkillName)).Str("on", x.On).EndObj();
                j.EndArr().EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }

        /// <summary>The answer to "look": what the skill does, and what it would do to each legal target.</summary>
        public static string Answer(uint hero, string skill, List<SkillPreview> previews) { return Answer(hero, skill, previews, ""); }

        private static string Ranks(bool[] lit)
        {
            var on = new List<string>();
            for (int i = 0; lit != null && i < lit.Length && i < 4; i++) if (lit[i]) on.Add((i + 1).ToString());
            return on.Count == 0 || on.Count == 4 ? "" : (on.Count == 1 ? "rank " : "ranks ") + string.Join(", ", on.ToArray());
        }

        /// <summary>Why a skill is greyed out. <paramref name="validity"/> is the game's own verdict (null when it is not this hero's turn); <paramref name="rank"/> counts from 1.</summary>
        public static string Why(string validity, SkillPreview p, int rank)
        {
            string v = (validity ?? "").ToLowerInvariant(), from = Ranks(p.LaunchRanks), at = Ranks(p.TargetRanks);
            if (v.Contains("cooldown") || p.CooldownLeft > 0) return p.CooldownLeft > 0 ? "On cooldown: " + p.CooldownLeft + (p.CooldownLeft == 1 ? " more turn" : " more turns") : "On cooldown";
            if (v.Contains("limit") || p.UsesLeft == 0) return "No uses left in this fight";
            if (p.ItemCount == 0) return "None left";
            bool wrongPlace = rank >= 1 && from != "" && rank <= p.LaunchRanks.Length && !p.LaunchRanks[rank - 1];
            if (v.Contains("launch") || wrongPlace) return "Wrong position" + (from == "" ? "" : ": works from " + from) + (rank >= 1 ? (from == "" ? ": " : ", ") + "now in rank " + rank : "");
            if (v.Contains("target")) return "Nobody it can reach" + (at == "" ? "" : ": it hits " + at);
            if (v.Contains("block")) return "Blocked by an effect on this hero";
            if (v.Contains("cost")) return "The cost cannot be paid";
            if (v.Contains("forced")) return "Another skill has to be used this turn";
            if (v.Contains("condition")) return "Its requirement is not met right now";
            return validity == null ? "" : "The game does not allow it right now";
        }

        public static string Answer(uint hero, string skill, List<SkillPreview> previews, string why)
        {
            SkillPreview first = previews.Count > 0 ? previews[0] : null;
            var j = new JsonOut();
            j.Obj().Str("type", "look").Num("hero", hero).Str("skill", skill).Str("why", why);
            j.Str("damage", first == null ? "" : TextClean.Plain(first.StaticDamageCrit));
            j.Key("effects").Arr();
            if (first != null)
                foreach (string line in first.EffectLines)
                {
                    string t = TextClean.Plain(line);
                    if (t.Length > 0) j.Val(t);
                }
            j.EndArr();
            j.Key("facts").Arr();
            if (first != null)
            {
                if (Ranks(first.LaunchRanks) != "") j.Val("Use from " + Ranks(first.LaunchRanks));
                if (Ranks(first.TargetRanks) != "") j.Val("Hits " + Ranks(first.TargetRanks));
                if (first.IsFreeAction) j.Val("Free action");
                if (first.Cooldown > 0) j.Val("Cooldown " + first.Cooldown);
                if (first.UsesLeft >= 0) j.Val(first.UsesLeft + (first.UsesLeft == 1 ? " use left" : " uses left"));
                if (first.ItemCount >= 0) j.Val(first.ItemCount + " held");
            }
            j.EndArr();
            j.Key("targets").Arr();
            foreach (SkillPreview p in previews)
            {
                if (p.TargetId == 0) continue; // a skill that cannot be used: no targets
                j.Obj().Num("id", p.TargetId).Str("text", p.Main == null ? "" : Part(p.Main)).Key("notes").Arr();
                if (p.GuardedById != 0) j.Val("Guarded by " + TextClean.Plain(p.GuardedByName, "an ally"));
                if (p.WillBeRiposted) j.Val("Will strike back");
                if (p.Main != null)
                {
                    foreach (string t in p.Main.TargetTokensUsed) j.Val("Meets " + TextClean.Plain(t));
                    foreach (string t in p.Main.TargetTokensRemoved) j.Val("Removes " + TextClean.Plain(t));
                    foreach (string t in p.Main.PerformerTokensUsed) j.Val("Uses your " + TextClean.Plain(t));
                    foreach (ResistLine r in p.Main.TargetResists) j.Val(TextClean.Plain(r.Label) + " resist " + TextClean.Plain(r.Percent));
                }
                j.EndArr().Key("also").Arr();
                foreach (PreviewPart o in p.Others)
                    if (o.Kind != "riposte" && o.TargetId != p.TargetId && o.TargetId != 0) j.Val((long)o.TargetId);
                j.EndArr().EndObj();
            }
            return j.EndArr().EndObj().ToString();
        }

        private static string Part(PreviewPart p)
        {
            var lines = new List<string>();
            if (p.DamageShown) lines.Add(Range(p.DamageLow, p.DamageHigh) + " damage");
            if (p.HealShown) lines.Add("heals " + Range(p.HealLow, p.HealHigh));
            if (p.CritShown) lines.Add(p.CritPercent + "% crit");
            if (p.HitShown) lines.Add(p.HitPercent + "% to hit");
            return string.Join(" · ", lines.ToArray());
        }

        private static string Range(int low, int high) { return low == high ? low.ToString() : low + "-" + high; }
    }
}

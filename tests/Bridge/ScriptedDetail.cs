using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;

namespace Dd2CouchCoopPlus.Plugin.Coop.Testing
{
    /// <summary>Made-up tokens and previews for whoever is in the scripted fight. Shared by the tests and the harness.</summary>
    public sealed class ScriptedDetail : IGameDetail
    {
        private readonly IGameCombat _game;
        public readonly List<string> Highlights = new List<string>();

        public ScriptedDetail(IGameCombat game) { _game = game; }

        public bool TryReadAll(out List<ActorDetail> details)
        {
            details = new List<ActorDetail>();
            CombatSnapshot snap;
            string error;
            if (!_game.TryReadSnapshot(out snap, out error)) return false;
            foreach (ActorSnapshot a in snap.Actors)
            {
                var d = new ActorDetail { Id = a.Id };
                if (a.Id % 2 == 1) d.Tokens.Add(new TokenLine { Id = "block", Name = "Block", Count = 2, Positive = true });
                if (a.Id % 3 == 0) d.Tokens.Add(new TokenLine { Id = "blind", Name = "Blind", Count = 1, Negative = true });
                if (a.Id % 4 == 0) d.Dots.Add(new DotLine { Kind = "bleed", Name = "Bleed", AmountPerTurn = 3, TurnsLeft = 2 });
                details.Add(d);
            }
            return true;
        }

        public bool TryReadOne(uint id, out ActorDetail detail)
        {
            List<ActorDetail> all;
            detail = TryReadAll(out all) ? all.Find(x => x.Id == id) : null;
            return detail != null;
        }

        public bool TryPreview(uint actor, string skill, uint target, out SkillPreview preview)
        {
            preview = new SkillPreview
            {
                ActorId = actor, SkillId = skill, TargetId = target, Source = "live", StaticDamageCrit = "4-7 DMG, 5% CRIT", Cooldown = 2,
                EffectLines = { "Target: Combo", "Forward 1" },
                Main = new PreviewPart { Kind = "target", TargetId = target, DamageShown = true, DamageLow = 2, DamageHigh = 4, CritShown = true, CritPercent = 5, TargetTokensUsed = { "Block" } }
            };
            return true;
        }

        public bool TryMoveEffects(uint actor, List<string> skills, out List<MoveEffect> effects)
        {
            effects = new List<MoveEffect>();
            foreach (string s in skills ?? new List<string> { "equipped_one", "equipped_two" })
            {
                effects.Add(new MoveEffect { Icon = "token_blind", Name = "Blind", Description = "50% chance to miss.", Tone = "bad", On = "the target", SkillId = s, SkillName = s });
                effects.Add(new MoveEffect { Icon = "dot_bleed", Name = "Bleed", Description = "", Tone = "dot", On = "the target", SkillId = s, SkillName = s });
            }
            return true;
        }

        public string Selected(uint actor)
        {
            string last = Highlights.FindLast(x => x.Contains(":"));
            return last != null && last.StartsWith(actor + ":") ? last.Substring(last.IndexOf(':') + 1) : "";
        }

        public bool TryHover(uint target, out string error)
        {
            error = null;
            Highlights.Add("target " + target);
            return true;
        }

        public bool TryHighlight(uint actor, string skill, out string error)
        {
            error = null;
            Highlights.Add(actor + ":" + skill);
            return true;
        }
    }
}

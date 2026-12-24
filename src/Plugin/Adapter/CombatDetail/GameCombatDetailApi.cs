using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Assets.Code.Actor;
using Assets.Code.Actor.ActorController;
using Assets.Code.Actor.Events;
using Assets.Code.Buff;
using Assets.Code.Combat;
using Assets.Code.Combat.Events;
using Assets.Code.Combat.Queries;
using Assets.Code.UI.Queries;
using Assets.Code.Dot;
using Assets.Code.Dot.Events;
using Assets.Code.Effect;
using Assets.Code.Events;
using Assets.Code.Library;
using Assets.Code.Profile;
using Assets.Code.Resist;
using Assets.Code.Skill;
using Assets.Code.Skill.Events;
using Assets.Code.Skill.Queries;
using Assets.Code.Stress;
using Assets.Code.Token;
using Assets.Code.Token.Events;
using Assets.Code.Utils;
using Assets.Code.Utils.Serialization;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;

namespace Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail
{
    /// <summary>
    /// Read-only combat detail: what the native inspect view and the native skill preview show.
    /// Every call is a direct, compile-checked read of public game members; nothing here raises a game
    /// event, changes a selection or touches the UI. Reflection is used only by <see cref="RunHookCheck"/>.
    /// Unity main thread only. Nothing here throws to the caller.
    ///
    /// Fairness rule: only what the game's own UI shows the player. Hidden tokens and buffs are skipped and
    /// enemy skills the player has not seen yet are withheld, exactly as the native enemy view does.
    /// </summary>
    internal static class GameCombatDetailApi
    {
        public const string Prefix = "[Dd2CouchCoopPlus][detail]";
        /// <summary>Time budget of <see cref="TryPreviewAll(uint, out SkillPreviewBatch, out string)"/>.</summary>
        public const float DefaultBudgetMs = 2f;
        private const int MaxRanks = 4;
        private const int MaxCacheEntries = 4000;

        private static readonly HashSet<string> s_loggedErrors = new HashSet<string>();

        // Static text, looked up once per id. Cleared at the start of every fight (numbers can move between fights).
        private static readonly Dictionary<string, string[]> s_tokenTexts = new Dictionary<string, string[]>();
        private static readonly Dictionary<string, string> s_dotNames = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> s_skillNames = new Dictionary<string, string>();
        private static readonly Dictionary<string, List<string>> s_enemySkillLines = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, StaticSkillText> s_skillTexts = new Dictionary<string, StaticSkillText>();
        private static readonly Dictionary<string, KeyValuePair<float, string>> s_resistTexts = new Dictionary<string, KeyValuePair<float, string>>();

        private static readonly Dictionary<string, List<MoveEffect>> s_moveEffects = new Dictionary<string, List<MoveEffect>>();

        private sealed class StaticSkillText
        {
            public List<string> Lines = new List<string>();
            public string DamageCrit;
            public bool[] Launch, Target;
        }

        public static void ClearTextCaches()
        {
            s_tokenTexts.Clear();
            s_dotNames.Clear();
            s_skillNames.Clear();
            s_enemySkillLines.Clear();
            s_skillTexts.Clear();
            s_resistTexts.Clear();
            s_moveEffects.Clear();
        }

        // ================================================================ actor detail

        public static bool TryReadActorDetail(uint actorId, out ActorDetail detail, out string error)
        {
            detail = null;
            error = null;
            try
            {
                ActorInstance actor = FindActor(actorId);
                if (actor == null) { error = "actor " + actorId + " not found"; return false; }
                detail = ReadActorDetail(actor);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryReadActorDetail", error);
                return false;
            }
        }

        /// <summary>Detail for every actor the game lists in the current fight.</summary>
        public static bool TryReadAllActorDetails(out List<ActorDetail> details, out string error)
        {
            details = new List<ActorDetail>();
            error = null;
            try
            {
                if (!InFight()) { error = "not in a fight"; return false; }
                foreach (uint id in CurrentActorIds())
                {
                    ActorInstance actor = FindActor(id);
                    if (actor != null) details.Add(ReadActorDetail(actor));
                }
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryReadAllActorDetails", error);
                return false;
            }
        }

        /// <summary>
        /// Only what is drawn under a health bar: tokens, damage over time, Death's Door. The full read costs 5 to 19 ms
        /// in the game (stat and skill texts), far too much to repeat during a fight.
        /// </summary>
        public static bool TryReadMarks(out List<ActorDetail> details)
        {
            details = new List<ActorDetail>();
            try
            {
                if (!InFight()) return false;
                foreach (uint id in CurrentActorIds())
                {
                    ActorInstance actor = FindActor(id);
                    if (actor == null) continue;
                    var d = new ActorDetail { Id = id };
                    Quiet(() => d.DeathsDoor = actor.GetIsStatusActive(ActorStatusType.DEATHS_DOOR));
                    Soft(d, "tokens", () => ReadTokens(actor, d.Tokens));
                    Soft(d, "dots", () => ReadDots(actor, d.Dots));
                    details.Add(d);
                }
                return true;
            }
            catch (Exception e)
            {
                LogErrorOnce("TryReadMarks", Describe(e));
                return false;
            }
        }

        private static ActorDetail ReadActorDetail(ActorInstance actor)
        {
            var d = new ActorDetail { Id = actor.ActorGuid };
            Quiet(() => d.DataId = actor.ActorDataId);
            Quiet(() => d.Name = Plain(actor.ActorName));
            Quiet(() => d.ClassName = Plain(ActorDescription.GetClassName(actor)));
            if (string.IsNullOrEmpty(d.Name)) d.Name = d.ClassName;
            Quiet(() => d.Team = actor.TeamIndex);
            Quiet(() => d.IsHero = actor.IsInParty);
            Quiet(() => d.Size = Math.Max(1, actor.Size));
            Quiet(() =>
            {
                if (!actor.GetIsRankSet()) return;
                d.Rank = actor.GetFrontRank();
                int back = actor.GetBackRank();
                for (int r = d.Rank; r <= back && d.Ranks.Count < 8; r++) d.Ranks.Add(r);
                if (d.Ranks.Count == 0) d.Ranks.Add(d.Rank);
            });
            // The same two numbers the native health bars and the enemy inspect bar read.
            Quiet(() => { d.Hp = Whole(actor.DisplayedHp); d.HpMax = Whole(actor.DisplayedHpMax); });
            Quiet(() =>
            {
                if (!actor.GetIsStressEnabled()) return;
                d.Stress = Whole(actor.Stress);
                d.StressMax = Whole(actor.StressMax);
            });
            Quiet(() => d.DeathsDoor = actor.GetIsStatusActive(ActorStatusType.DEATHS_DOOR));
            Quiet(() => d.Alive = actor.IsLiving);
            Quiet(() => d.Corpse = actor.ActorDataClass != null && actor.ActorDataClass.ContainsTag(CommonActorTags.TAG_CORPSE));
            Quiet(() => d.Speed = Number(actor.GetClampedStatValue(ActorStatType.SPEED)));
            Soft(d, "resistances", () => ReadResistances(actor, d.Resistances));
            Soft(d, "tokens", () => ReadTokens(actor, d.Tokens));
            Soft(d, "dots", () => ReadDots(actor, d.Dots));
            Soft(d, "buffs", () => ReadBuffs(actor, d));
            if (!d.IsHero) Soft(d, "skills", () => ReadEnemySkills(actor, d.Skills));
            return d;
        }

        private static void ReadResistances(ActorInstance actor, List<ResistLine> into)
        {
            string[] keys = actor.GetSubstatKeys(ActorStatType.RESISTANCE);
            for (int i = 0; keys != null && i < keys.Length; i++)
            {
                string k = keys[i];
                if (string.IsNullOrEmpty(k)) continue;
                into.Add(ResistOf(actor, k, actor.GetClampedStatValue(ActorStatType.RESISTANCE, k)));
            }
        }

        /// <summary>One resistance line, worded by the game where it can be (cached while the value does not move).</summary>
        private static ResistLine ResistOf(ActorInstance actor, string key, float raw)
        {
            string cacheKey = actor.ActorGuid + "|" + key;
            string text;
            KeyValuePair<float, string> cached;
            if (s_resistTexts.TryGetValue(cacheKey, out cached) && cached.Key == raw) text = cached.Value;
            else
            {
                text = null;
                try { text = Plain(ActorDescription.GetActorStatTypeString(actor, ActorStatType.RESISTANCE, true, key)); }
                catch (Exception e) { LogErrorOnce("resist.text", Describe(e)); }
                if (s_resistTexts.Count > MaxCacheEntries) s_resistTexts.Clear();
                s_resistTexts[cacheKey] = new KeyValuePair<float, string>(raw, text);
            }
            return new ResistLine
            {
                Key = key,
                Label = Title(key),
                Percent = string.IsNullOrEmpty(text) ? Percent(raw) + "%" : text,
                Raw = raw.ToString("0.###", CultureInfo.InvariantCulture)
            };
        }

        private static void ReadTokens(ActorInstance actor, List<TokenLine> into)
        {
            TokenContainer container = actor.TokenContainer;
            IReadOnlyList<TokenInstance> list = container?.GetVisibleInstances();
            if (list == null) return;
            var byId = new Dictionary<string, TokenLine>();
            // Copy first: the game may hand back a shared list.
            foreach (TokenInstance inst in new List<TokenInstance>(list))
            {
                TokenDefinition def = inst?.Definition;
                if (def == null || inst.IsHidden || def.IsHidden) continue;
                string id = def.Id;
                if (string.IsNullOrEmpty(id)) continue;
                TokenLine line;
                if (!byId.TryGetValue(id, out line))
                {
                    string[] texts = TokenTexts(def);
                    line = new TokenLine { Id = id, Name = texts[0], Description = texts[1], Positive = def.IsPositive, Negative = def.IsNegative };
                    byId[id] = line;
                    into.Add(line);
                }
                line.Count++;
            }
        }

        private static string[] TokenTexts(TokenDefinition def)
        {
            string[] texts;
            if (s_tokenTexts.TryGetValue(def.Id, out texts)) return texts;
            texts = new string[2];
            try { texts[0] = Plain(TokenDescription.GetUnglyphedNameString(def)); } catch (Exception e) { LogErrorOnce("token.name", Describe(e)); }
            try { texts[1] = Plain(TokenDescription.GetDescription(def)); } catch (Exception e) { LogErrorOnce("token.desc", Describe(e)); }
            if (string.IsNullOrEmpty(texts[0])) texts[0] = Title(def.Id);
            if (texts[1] == null) texts[1] = "";
            if (s_tokenTexts.Count > MaxCacheEntries) s_tokenTexts.Clear();
            s_tokenTexts[def.Id] = texts;
            return texts;
        }

        /// <summary>Display name of a token by id (cached). Falls back to the id.</summary>
        internal static string TokenName(string tokenId)
        {
            if (string.IsNullOrEmpty(tokenId)) return "";
            string[] texts;
            if (s_tokenTexts.TryGetValue(tokenId, out texts)) return texts[0];
            TokenDefinition def = FindToken(tokenId);
            if (def != null) return TokenTexts(def)[0];
            string name = null;
            try { name = Plain(TokenDescription.GetNameString(tokenId)); } catch (Exception e) { LogErrorOnce("token.nameById", Describe(e)); }
            return string.IsNullOrEmpty(name) ? Title(tokenId) : name;
        }

        internal static TokenDefinition FindToken(string tokenId)
        {
            try
            {
                if (!SingletonMonoBehaviour<Library<string, TokenDefinition>>.HasInstance(false)) return null;
                TokenDefinition def;
                return SingletonMonoBehaviour<Library<string, TokenDefinition>>.Instance.TryGetLibraryElement(tokenId, out def) ? def : null;
            }
            catch (Exception e) { LogErrorOnce("token.find", Describe(e)); return null; }
        }

        private static void ReadDots(ActorInstance actor, List<DotLine> into)
        {
            DotContainer container = actor.DotContainer;
            IReadOnlyList<DotInstance> list = container?.GetVisibleInstances();
            if (list == null) return;
            var byKind = new Dictionary<string, DotLine>();
            foreach (DotInstance inst in new List<DotInstance>(list))
            {
                DotDefinition def = inst?.Definition;
                if (def == null || inst.IsHidden) continue;
                string kind = def.m_Type ?? def.Id ?? "dot";
                DotLine line;
                if (!byKind.TryGetValue(kind, out line))
                {
                    line = new DotLine { Kind = kind, Name = DotName(kind), IsHeal = def.IsHoT, Text = "" };
                    byKind[kind] = line;
                    into.Add(line);
                }
                // Stacks of one kind add up per turn; the longest stack decides how long the effect lasts.
                Quiet(() => line.AmountPerTurn += DotDescription.GetDotMagnitude(inst));
                Quiet(() => line.TurnsLeft = Math.Max(line.TurnsLeft, inst.GetDurationAmount()));
                Quiet(() =>
                {
                    string t = Plain(DotDescription.GetDescriptionWithDuration(inst));
                    if (!string.IsNullOrEmpty(t)) line.Text = line.Text.Length == 0 ? t : line.Text + " + " + t;
                });
            }
        }

        internal static string DotName(string kind)
        {
            if (string.IsNullOrEmpty(kind)) return "";
            string name;
            if (s_dotNames.TryGetValue(kind, out name)) return name;
            name = null;
            try { name = Plain(DotDescription.GetUnglyphedName(kind)); } catch (Exception e) { LogErrorOnce("dot.name", Describe(e)); }
            if (string.IsNullOrEmpty(name)) name = Title(kind);
            Remember(s_dotNames, kind, name);
            return name;
        }

        private static void ReadBuffs(ActorInstance actor, ActorDetail d)
        {
            BuffContainer container = actor.BuffContainer;
            IReadOnlyList<BuffInstance> list = container?.GetVisibleInstances();
            if (list == null) return;
            var seen = new Dictionary<string, int>();
            foreach (BuffInstance inst in new List<BuffInstance>(list))
            {
                BuffDefinition def = inst?.Definition;
                if (def == null || inst.IsHidden || !def.m_IsVisible) continue;
                // Only the buffs the combat UI draws as a buff or a debuff icon. Everything else on the actor
                // (trinket stats, path stats and so on) belongs to the character sheet, not to the fight view.
                bool good = def.IsEligibleToShowAsBuffCombatUi, bad = def.IsEligibleToShowAsDebuffCombatUi;
                if (!good && !bad) continue;
                string text = null;
                try { text = Plain(BuffDescription.GetDescriptionWithDuration(inst)); } catch (Exception e) { LogErrorOnce("buff.text", Describe(e)); }
                if (string.IsNullOrEmpty(text)) continue;
                List<string> into = bad ? d.Debuffs : d.Buffs;
                string key = (bad ? "-" : "+") + text;
                int at;
                if (seen.TryGetValue(key, out at)) continue; // identical line already listed
                seen[key] = into.Count;
                into.Add(text);
            }
        }

        private static void ReadEnemySkills(ActorInstance actor, List<EnemySkillLine> into)
        {
            // The same three lists, filters and "seen" gate as the native enemy inspect view (found by call-site scan).
            var ids = new List<string>();
            foreach (SkillType type in new[] { SkillType.TURN, SkillType.START_ROUND, SkillType.END_ROUND })
            {
                if (type == null) continue;
                SkillType t = type;
                Quiet(() =>
                {
                    IReadOnlyList<string> list = actor.GetEquippedCombatSkillIds(t, false, false);
                    for (int i = 0; list != null && i < list.Count; i++)
                        if (!string.IsNullOrEmpty(list[i]) && !ids.Contains(list[i])) ids.Add(list[i]);
                });
            }
            PlayerCollectionSaveInstance collection = null;
            Quiet(() =>
            {
                if (SingletonMonoBehaviour<PlayerCollectionMgr>.HasInstance(false))
                    collection = SingletonMonoBehaviour<PlayerCollectionMgr>.Instance.SaveInstance;
            });
            var covered = new HashSet<string>();
            foreach (string id in ids)
            {
                if (covered.Contains(id)) continue;
                ActorDataSkill data = FindSkillData(id);
                if (data == null || !data.m_IsTokenViewVisible || data.IsPassSkill || data.IsMoveSkill || data.IsItemSkill) continue;
                // Variants of one skill are listed once.
                Quiet(() =>
                {
                    IReadOnlyList<string> same = data.MatchingSkillIds;
                    for (int i = 0; same != null && i < same.Count; i++) covered.Add(same[i]);
                });
                bool seen = false;
                if (collection != null) Quiet(() => seen = collection.HasSeenSkill(id));
                var line = new EnemySkillLine { Seen = seen };
                if (seen)
                {
                    line.Id = id;
                    line.Name = SkillName(id);
                    line.Lines.AddRange(EnemySkillLines(data));
                }
                into.Add(line);
            }
        }

        private static List<string> EnemySkillLines(ActorDataSkill data)
        {
            List<string> lines;
            if (s_enemySkillLines.TryGetValue(data.Id, out lines)) return lines;
            lines = new List<string>();
            try
            {
                List<string> raw = SkillDescription.GetTokensAndDotsByTargetType(data);
                for (int i = 0; raw != null && i < raw.Count; i++) AddLine(lines, raw[i]);
            }
            catch (Exception e) { LogErrorOnce("enemySkill.lines", Describe(e)); }
            try
            {
                var ignores = data.TokenIgnores;
                if (ignores != null && ignores.Count > 0) AddLine(lines, SkillDescription.GetTokenIgnoreDescriptions(ignores));
            }
            catch (Exception e) { LogErrorOnce("enemySkill.ignores", Describe(e)); }
            if (s_enemySkillLines.Count > MaxCacheEntries) s_enemySkillLines.Clear();
            s_enemySkillLines[data.Id] = lines;
            return lines;
        }

        // ================================================================ what the moves could add

        /// <summary>
        /// Every token and damage over time these moves could put on someone, from the skills' own data (the same data the
        /// game's tooltips are written from). <paramref name="skills"/> null = the skills the hero has equipped. Changes nothing.
        /// </summary>
        public static bool TryReadMoveEffects(uint actorId, List<string> skills, out List<MoveEffect> effects)
        {
            effects = new List<MoveEffect>();
            try
            {
                ActorInstance actor = FindActor(actorId);
                if (actor == null) return false;
                if (skills == null)
                {
                    IReadOnlyList<string> own = actor.GetEquippedCharacterSheetCombatSkillIds();
                    skills = own == null ? new List<string>() : new List<string>(own);
                }
                foreach (string id in skills) effects.AddRange(EffectsOf(id));
                return true;
            }
            catch (Exception e) { LogErrorOnce("TryReadMoveEffects", Describe(e)); return false; }
        }

        private static List<MoveEffect> EffectsOf(string skillId)
        {
            List<MoveEffect> list;
            if (string.IsNullOrEmpty(skillId)) return new List<MoveEffect>();
            if (s_moveEffects.TryGetValue(skillId, out list)) return list;
            list = new List<MoveEffect>();
            ActorDataSkill data = FindSkillData(skillId);
            if (data == null) return list;
            try
            {
                // The sum over the skill's parts: what the game's own tooltip reads.
                ActorDataEffects all = data.GetDataContainerSum<ActorDataEffects>();
                var seen = new HashSet<string>();
                if (all != null && all.EffectGroups != null)
                    foreach (EffectGroup<ActorDataEffectType> group in all.EffectGroups)
                    {
                        if (group == null || group.SourceEffects == null) continue;
                        string on = Whom(group.m_EffectType == null ? "" : group.m_EffectType.GetName(), data.m_IsFriendly);
                        foreach (var source in group.SourceEffects)
                        {
                            EffectDefinition def = source == null ? null : source.Definition;
                            if (def == null || !def.m_IsVisible) continue;
                            IReadOnlyList<TokenDefinition> tokens = null;
                            Quiet(() => tokens = def.GetPotentialAddedTokens());
                            for (int i = 0; tokens != null && i < tokens.Count; i++)
                            {
                                TokenDefinition t = tokens[i];
                                if (t == null || t.IsHidden || string.IsNullOrEmpty(t.Id) || !seen.Add("t" + t.Id + "|" + on)) continue;
                                string[] texts = TokenTexts(t);
                                list.Add(new MoveEffect { Icon = "token_" + t.Id, Name = texts[0], Description = texts[1], Tone = t.IsPositive ? "good" : t.IsNegative ? "bad" : "neutral", On = on, SkillId = skillId, SkillName = SkillName(skillId) });
                            }
                            if (string.IsNullOrEmpty(def.m_DotAddId)) continue;
                            DotDefinition dot = FindDot(def.m_DotAddId);
                            if (dot == null || string.IsNullOrEmpty(dot.m_Type) || !seen.Add("d" + dot.m_Type + "|" + on)) continue;
                            list.Add(new MoveEffect { Icon = "dot_" + dot.m_Type, Name = DotName(dot.m_Type), Description = "", Tone = dot.IsHoT ? "good" : "dot", On = on, SkillId = skillId, SkillName = SkillName(skillId) });
                        }
                    }
            }
            catch (Exception e) { LogErrorOnce("skill.effects", Describe(e)); }
            if (s_moveEffects.Count > MaxCacheEntries) s_moveEffects.Clear();
            s_moveEffects[skillId] = list;
            return list;
        }

        private static DotDefinition FindDot(string id)
        {
            if (!SingletonMonoBehaviour<Library<string, DotDefinition>>.HasInstance(false)) return null;
            DotDefinition def;
            return SingletonMonoBehaviour<Library<string, DotDefinition>>.Instance.TryGetLibraryElement(id, out def) ? def : null;
        }

        /// <summary>Who an effect lands on, in plain words, from the game's name for it (TARGET, PERFORMER_TEAM, ...).</summary>
        internal static string Whom(string type, bool friendly)
        {
            string t = (type ?? "").ToUpperInvariant();
            if (t.EndsWith("_TO_PERFORMER", StringComparison.Ordinal)) return "themselves";
            if (t.EndsWith("_TO_TARGET", StringComparison.Ordinal)) return friendly ? "an ally" : "the target";
            if (t.StartsWith("PERFORMER_TEAM", StringComparison.Ordinal) || t.StartsWith("PERFORMER_NEIGHBOR", StringComparison.Ordinal) || t.StartsWith("FRIENDLY_TEAM", StringComparison.Ordinal)) return "the party";
            if (t.StartsWith("PERFORMER", StringComparison.Ordinal) || t == "TARGET_SELF") return "themselves";
            if (t.StartsWith("ENEMY_TEAM", StringComparison.Ordinal)) return "the enemies";
            if (t.StartsWith("TARGET_TEAM", StringComparison.Ordinal) || t.StartsWith("TARGET_NEIGHBOR", StringComparison.Ordinal)) return friendly ? "the party" : "the enemies";
            return t == "TARGET" ? friendly ? "an ally" : "the target" : "";
        }

        // ================================================================ skill preview

        /// <summary>
        /// What the native preview shows for this actor using this skill on this target.
        /// Live numbers come from the game's own preview query, which only looks up results the game has
        /// already worked out for the acting hero's legal skill/target pairs; for anything else the preview
        /// is the skill's tooltip text (<c>Source = "static"</c>). Raises no game events and selects nothing.
        /// </summary>
        public static bool TryPreview(uint actorId, string skillId, uint targetId, out SkillPreview preview, out string error)
        {
            preview = null;
            error = null;
            try
            {
                ActorInstance actor = FindActor(actorId);
                if (actor == null) { error = "actor " + actorId + " not found"; return false; }
                if (string.IsNullOrEmpty(skillId)) { error = "no skill id given"; return false; }
                ActorDataSkill data = FindSkillData(skillId);
                if (data == null) { error = "skill '" + skillId + "' not found"; return false; }
                preview = PreviewCore(actor, data, skillId, targetId);
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryPreview", error);
                return false;
            }
        }

        public static bool TryPreviewAll(uint actorId, out SkillPreviewBatch batch, out string error) =>
            TryPreviewAll(actorId, DefaultBudgetMs, out batch, out error);

        /// <summary>
        /// Previews every legal skill/target pair of the acting hero. Stops when <paramref name="budgetMs"/>
        /// is used up (the rest is counted in <c>Skipped</c> and <c>Partial</c> is set); pass 0 or less for no limit.
        /// </summary>
        public static bool TryPreviewAll(uint actorId, float budgetMs, out SkillPreviewBatch batch, out string error)
        {
            batch = new SkillPreviewBatch { ActorId = actorId };
            error = null;
            try
            {
                CombatBhv combat = GetCombat();
                if (combat == null || !InFight()) { error = "not in a fight"; return false; }
                if (combat.GetCurrentActorGuid() != actorId) { error = "actor " + actorId + " is not the one acting"; return false; }
                ActorInstance actor = FindActor(actorId);
                ActorControllerBase controller = actor?.Controller;
                if (controller == null) { error = "actor " + actorId + " has no controller"; return false; }
                var entries = controller.GetValidSkillTargetEntries();
                Stopwatch watch = Stopwatch.StartNew();
                for (int i = 0; entries != null && i < entries.Count; i++)
                {
                    SkillTargetEntry e = entries[i];
                    if (e == null || !e.IsValid || e.m_ValidTargetActorGuids == null) continue;
                    ActorDataSkill data = null;
                    foreach (uint target in new List<uint>(e.m_ValidTargetActorGuids))
                    {
                        if (budgetMs > 0f && watch.Elapsed.TotalMilliseconds > budgetMs) { batch.Partial = true; batch.Skipped++; continue; }
                        if (data == null) data = FindSkillData(e.m_SkillId);
                        if (data == null) { batch.Skipped++; continue; }
                        SkillPreview p = PreviewCore(actor, data, e.m_SkillId, target);
                        batch.Previews.Add(p);
                        if (p.Source == "live") batch.Live++; else batch.Static++;
                    }
                }
                batch.Milliseconds = (float)watch.Elapsed.TotalMilliseconds;
                return true;
            }
            catch (Exception e)
            {
                error = Describe(e);
                LogErrorOnce("TryPreviewAll", error);
                return false;
            }
        }

        private static SkillPreview PreviewCore(ActorInstance actor, ActorDataSkill data, string skillId, uint targetId)
        {
            uint actorId = actor.ActorGuid;
            var p = new SkillPreview { ActorId = actorId, SkillId = skillId, TargetId = targetId, SkillName = SkillName(skillId) };
            p.TargetName = ActorName(targetId);

            StaticSkillText st = StaticText(actor, data, skillId);
            p.EffectLines.AddRange(st.Lines);
            p.StaticDamageCrit = st.DamageCrit;
            p.LaunchRanks = st.Launch;
            p.TargetRanks = st.Target;
            p.IsFreeAction = data.m_IsFreeAction;
            p.IsFriendly = data.m_IsFriendly;
            p.Cooldown = data.m_Cooldown;
            Quiet(() => p.CooldownLeft = actor.GetRemainingSkillCooldown(data));
            Quiet(() => { if (data.m_Limit > 0) p.UsesLeft = actor.GetRemainingSkillLimitUses(data); });
            Quiet(() => { if (data.IsItemSkill) p.ItemCount = actor.GetItemCountFromSkillId(skillId); });

            try { ReadLive(p, actorId, skillId, targetId); }
            catch (Exception e) { LogErrorOnce("preview.live", Describe(e)); }
            return p;
        }

        /// <summary>
        /// The same query the native skill bar makes when the mouse rests on a target. Its handler only reads a
        /// table the game filled when it worked out the acting hero's legal skills, and writes into the query object.
        /// The preview objects it returns are pooled by the game, so everything is copied out before returning.
        /// </summary>
        private static void ReadLive(SkillPreview p, uint actorId, string skillId, uint targetId)
        {
            QuerySkillPreview q = QuerySkillPreview.Trigger(actorId, skillId, targetId);
            if (q == null || !q.IsValid) return;
            var list = q.m_SkillPreviews;
            if (list == null || list.Count == 0) return;
            for (int i = 0; i < list.Count; i++)
            {
                SkillCalculation.ActorResult.SkillPreview sp = list[i];
                if (sp == null || !sp.IsValid) continue;
                PreviewPart part = CopyPart(sp);
                bool isTarget = sp.m_ResultType == SkillCalculation.ResultType.TARGET;
                if (sp.m_ResultType == SkillCalculation.ResultType.RIPOSTE_TARGET) p.WillBeRiposted = true;
                if (isTarget && p.Main == null && (part.TargetId == targetId || part.GuardedById != 0)) p.Main = part;
                else p.Others.Add(part);
            }
            if (p.Main == null)
                for (int i = 0; i < p.Others.Count; i++)
                    if (p.Others[i].Kind == "target") { p.Main = p.Others[i]; p.Others.RemoveAt(i); break; }
            if (p.Main == null && p.Others.Count == 0) return;
            p.Source = "live";
            if (p.Main != null && p.Main.GuardedById != 0)
            {
                p.GuardedById = p.Main.GuardedById;
                p.GuardedByName = ActorName(p.GuardedById);
            }
        }

        private static PreviewPart CopyPart(SkillCalculation.ActorResult.SkillPreview sp)
        {
            var part = new PreviewPart
            {
                Kind = KindOf(sp.m_ResultType),
                PerformerId = sp.m_PerformerActorGuid,
                TargetId = sp.m_TargetActorGuid,
                GuardedById = sp.m_GuardingActorGuid == LibraryActors.INVALID_ACTOR_GUID ? 0u : sp.m_GuardingActorGuid,
                HitShown = sp.m_IsToHitValid,
                HitRaw = sp.m_ToHitChance,
                HitPercent = Percent(sp.m_ToHitChance),
                DamageShown = sp.m_IsDamageValid,
                DamageLow = Whole(sp.m_DamageLow),
                DamageHigh = Whole(sp.m_DamageHigh),
                CritShown = sp.m_IsCritValid,
                CritRaw = sp.m_CritChance,
                CritPercent = Percent(sp.m_CritChance),
                CritDamage = Whole(sp.m_CritDamage),
                HealShown = sp.m_IsHealValid && !sp.m_HideHealPreview,
                HealLow = Whole(sp.m_TargetHealthHealBase),
                HealHigh = Whole(sp.m_TargetHealthHealBase + sp.m_TargetHealthHealRange)
            };
            part.TargetName = ActorName(part.TargetId);
            AddTokenNames(part.PerformerTokensUsed, sp.PerformerAttemptedTokenConsumeIds);
            AddTokenNames(part.TargetTokensUsed, sp.TargetAttemptedTokenConsumeIds);
            AddTokenNames(part.GuardTokensUsed, sp.GuardAttemptedTokenConsumeIds);
            AddTokenNames(part.TargetTokensRemoved, sp.TargetTokenRemoveIds);

            // The resistances the native bar highlights on the target for this skill.
            Quiet(() =>
            {
                IReadOnlyList<ResistDefinition> resists = sp.TargetResists;
                IReadOnlyDictionary<string, float> values = sp.TargetResistanceStatValues;
                ActorInstance target = FindActor(part.TargetId);
                for (int i = 0; resists != null && i < resists.Count; i++)
                {
                    ResistDefinition r = resists[i];
                    if (r == null) continue;
                    string key = !string.IsNullOrEmpty(r.m_ActorStatSubType) ? r.m_ActorStatSubType : r.m_Id;
                    if (string.IsNullOrEmpty(key)) continue;
                    float v = 0f;
                    bool have = false;
                    if (values != null) have = values.TryGetValue(key, out v) || (r.m_Id != null && values.TryGetValue(r.m_Id, out v));
                    if (!have)
                    {
                        if (target == null) continue;
                        v = target.GetClampedStatValue(ActorStatType.RESISTANCE, key);
                    }
                    part.TargetResists.Add(new ResistLine
                    {
                        Key = key,
                        Label = Title(key),
                        Percent = Percent(v) + "%",
                        Raw = v.ToString("0.###", CultureInfo.InvariantCulture)
                    });
                }
            });
            return part;
        }

        private static string KindOf(SkillCalculation.ResultType type)
        {
            switch (type)
            {
                case SkillCalculation.ResultType.TARGET: return "target";
                case SkillCalculation.ResultType.RIPOSTE_TARGET: return "riposte";
                case SkillCalculation.ResultType.ACT_OUT_TARGET: return "actout";
                default: return "additional";
            }
        }

        private static void AddTokenNames(List<string> into, IReadOnlyList<string> ids)
        {
            for (int i = 0; ids != null && i < ids.Count; i++)
            {
                string name = TokenName(ids[i]);
                if (!string.IsNullOrEmpty(name)) into.Add(name);
            }
        }

        private static StaticSkillText StaticText(ActorInstance actor, ActorDataSkill data, string skillId)
        {
            string key = actor.ActorGuid + "|" + skillId;
            StaticSkillText st;
            if (s_skillTexts.TryGetValue(key, out st)) return st;
            st = new StaticSkillText();
            try
            {
                // The same call the game's skill tooltip uses for its effect lines.
                List<string> lines = SkillDescription.GetResultStringsByTargetType(data, false, actor.ActorGuid);
                for (int i = 0; lines != null && i < lines.Count; i++) AddLine(st.Lines, lines[i]);
            }
            catch (Exception e) { LogErrorOnce("skill.lines", Describe(e)); }
            try { st.DamageCrit = Plain(SkillDescription.GetDamageCritString(data)); }
            catch (Exception e) { LogErrorOnce("skill.damageCrit", Describe(e)); }
            try
            {
                bool allLaunch;
                bool[] launch, target, multi;
                if (SkillDescription.TryGetRankInfo(data, MaxRanks, out allLaunch, out launch, out target, out multi))
                {
                    st.Launch = launch != null ? (bool[])launch.Clone() : null;
                    st.Target = target != null ? (bool[])target.Clone() : null;
                }
            }
            catch (Exception e) { LogErrorOnce("skill.ranks", Describe(e)); }
            if (s_skillTexts.Count > MaxCacheEntries) s_skillTexts.Clear();
            s_skillTexts[key] = st;
            return st;
        }

        // ================================================================ shared reads (also used by the feed)

        internal static bool InFight()
        {
            CombatBhv combat = GetCombat();
            if (combat == null) return false;
            BattleState state = combat.CurrentBattleState;
            return state != null && !ReferenceEquals(state, BattleState.INACTIVE) && state.GetName() != BattleState.INACTIVE?.GetName();
        }

        internal static int CurrentRound()
        {
            try { CombatBhv combat = GetCombat(); return combat == null ? 0 : combat.CurrentRound; }
            catch { return 0; }
        }

        internal static uint CurrentActorId()
        {
            try { CombatBhv combat = GetCombat(); return combat == null ? 0u : combat.GetCurrentActorGuid(); }
            catch { return 0u; }
        }

        internal static List<uint> CurrentActorIds()
        {
            var ids = new List<uint>();
            var q = QueryCurrentActors.Trigger();
            if (q?.m_CurrentActorGuids != null) ids.AddRange(q.m_CurrentActorGuids);
            return ids;
        }

        internal static string RunId()
        {
            try { return SaveUtils.GetRunGuid().ToString(); }
            catch { return null; }
        }

        /// <summary>Display name of an actor, or null when the game no longer holds it.</summary>
        internal static string ActorName(uint id)
        {
            if (id == 0 || id == LibraryActors.INVALID_ACTOR_GUID) return null;
            try
            {
                ActorInstance actor = FindActor(id);
                if (actor == null) return null;
                string name = Plain(actor.ActorName);
                if (string.IsNullOrEmpty(name)) name = Plain(ActorDescription.GetClassName(actor));
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch (Exception e) { LogErrorOnce("actor.name", Describe(e)); return null; }
        }

        internal static bool IsHero(uint id)
        {
            try { ActorInstance actor = FindActor(id); return actor != null && actor.IsInParty; }
            catch { return false; }
        }

        internal static string SkillName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string name;
            if (s_skillNames.TryGetValue(id, out name)) return name;
            name = null;
            try { name = Plain(SkillDescription.GetNameText(id)); } catch (Exception e) { LogErrorOnce("skill.name", Describe(e)); }
            if (string.IsNullOrEmpty(name)) name = id;
            Remember(s_skillNames, id, name);
            return name;
        }

        internal static ActorDataSkill FindSkillData(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (!SingletonMonoBehaviour<Library<string, ActorDataSkill>>.HasInstance(false)) return null;
            ActorDataSkill data;
            return SingletonMonoBehaviour<Library<string, ActorDataSkill>>.Instance.TryGetLibraryElement(id, out data) ? data : null;
        }

        internal static ActorInstance FindActor(uint id)
        {
            if (!SingletonMonoBehaviour<Library<uint, ActorInstance>>.HasInstance(false)) return null;
            ActorInstance actor;
            return SingletonMonoBehaviour<Library<uint, ActorInstance>>.Instance.TryGetLibraryElement(id, out actor) ? actor : null;
        }

        private static CombatBhv GetCombat()
        {
            return SingletonMonoBehaviour<CombatBhv>.HasInstance(false) ? SingletonMonoBehaviour<CombatBhv>.Instance : null;
        }

        // ================================================================ startup check

        /// <summary>Looks up, by name, every game member this folder binds to and logs the result once. Reads names only.</summary>
        public static void RunHookCheck(Action<string> info, Action<string> warn)
        {
            int ok = 0;
            var missing = new List<string>();
            void Check(Type t, params string[] members)
            {
                foreach (string m in members)
                {
                    try
                    {
                        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                        var found = t.GetMember(m, all);
                        if (found != null && found.Length > 0) ok++; else missing.Add(t.Name + "." + m);
                    }
                    catch (Exception e) { missing.Add(t.Name + "." + m + " (" + e.GetType().Name + ")"); }
                }
            }
            try
            {
                // actor detail
                Check(typeof(ActorInstance), "ActorGuid", "ActorDataId", "ActorName", "TeamIndex", "IsInParty", "Size", "GetIsRankSet", "GetFrontRank", "GetBackRank",
                    "DisplayedHp", "DisplayedHpMax", "GetIsStressEnabled", "Stress", "StressMax", "GetIsStatusActive", "IsLiving", "ActorDataClass",
                    "GetClampedStatValue", "GetSubstatKeys", "TokenContainer", "DotContainer", "BuffContainer", "GetEquippedCombatSkillIds",
                    "GetRemainingSkillCooldown", "GetRemainingSkillLimitUses", "GetItemCountFromSkillId", "Controller");
                Check(typeof(ActorStatusType), "DEATHS_DOOR");
                Check(typeof(ActorStatType), "SPEED", "RESISTANCE");
                Check(typeof(ActorDataClass), "ContainsTag");
                Check(typeof(CommonActorTags), "TAG_CORPSE");
                Check(typeof(ActorDescription), "GetClassName", "GetActorStatTypeString");
                Check(typeof(TokenContainer), "GetVisibleInstances");
                Check(typeof(TokenInstance), "Definition", "IsHidden");
                Check(typeof(TokenDefinition), "Id", "IsHidden", "IsPositive", "IsNegative");
                Check(typeof(TokenDescription), "GetUnglyphedNameString", "GetDescription", "GetNameString");
                Check(typeof(Library<string, TokenDefinition>), "TryGetLibraryElement");
                Check(typeof(DotContainer), "GetVisibleInstances");
                Check(typeof(DotInstance), "Definition", "IsHidden", "GetDurationAmount");
                Check(typeof(DotDefinition), "m_Type", "IsHoT");
                Check(typeof(DotDescription), "GetDotMagnitude", "GetDescriptionWithDuration", "GetUnglyphedName");
                Check(typeof(BuffContainer), "GetVisibleInstances");
                Check(typeof(BuffDefinition), "m_IsVisible", "IsEligibleToShowAsBuffCombatUi", "IsEligibleToShowAsDebuffCombatUi");
                Check(typeof(BuffDescription), "GetDescriptionWithDuration");
                Check(typeof(SkillType), "TURN", "START_ROUND", "END_ROUND");
                Check(typeof(PlayerCollectionMgr), "SaveInstance");
                Check(typeof(PlayerCollectionSaveInstance), "HasSeenSkill");
                Check(typeof(ActorDataSkill), "Id", "m_IsTokenViewVisible", "IsPassSkill", "IsMoveSkill", "IsItemSkill", "MatchingSkillIds", "TokenIgnores",
                    "m_IsFreeAction", "m_IsFriendly", "m_Cooldown", "m_Limit");
                Check(typeof(SkillDescription), "GetNameText", "GetTokensAndDotsByTargetType", "GetTokenIgnoreDescriptions", "GetResultStringsByTargetType",
                    "GetDamageCritString", "TryGetRankInfo");
                // preview
                Check(typeof(QuerySkillPreview), "Trigger", "IsValid", "m_SkillPreviews");
                Check(typeof(SkillCalculation.ActorResult.SkillPreview), "IsValid", "m_ResultType", "m_PerformerActorGuid", "m_TargetActorGuid", "m_GuardingActorGuid",
                    "m_IsToHitValid", "m_ToHitChance", "m_IsDamageValid", "m_DamageLow", "m_DamageHigh", "m_IsCritValid", "m_CritChance", "m_CritDamage",
                    "m_IsHealValid", "m_HideHealPreview", "m_TargetHealthHealBase", "m_TargetHealthHealRange", "PerformerAttemptedTokenConsumeIds",
                    "TargetAttemptedTokenConsumeIds", "GuardAttemptedTokenConsumeIds", "TargetTokenRemoveIds", "TargetResists", "TargetResistanceStatValues");
                Check(typeof(ResistDefinition), "m_Id", "m_ActorStatSubType");
                Check(typeof(ActorControllerBase), "GetValidSkillTargetEntries");
                Check(typeof(SkillTargetEntry), "m_SkillId", "m_ValidTargetActorGuids", "IsValid");
                Check(typeof(CombatBhv), "CurrentBattleState", "CurrentRound", "GetCurrentActorGuid");
                Check(typeof(QueryCurrentActors), "Trigger", "m_CurrentActorGuids");
                Check(typeof(SaveUtils), "GetRunGuid");
                // feed
                Check(typeof(EventManager), "AddListener", "RemoveListener", "PRIORITY_VERY_LOW");
                Check(typeof(EventSkillFinalizeResults), "ActorResults", "PerformerGuid", "SkillId", "RiposteResult");
                Check(typeof(SkillCalculation.ActorResult), "m_Type", "m_PerformerActorGuid", "m_TargetActorGuid", "IsMiss", "IsDodge", "IsBlocked", "IsCrit", "IsHit",
                    "IsHealthHeal", "IsHealthHealCrit", "IsDamaging", "HealthDamage", "HealthHeal", "StressDamage", "StressHeal", "IsKill", "IsEnteringDeathsDoor", "IsEmptyResult");
                Check(typeof(EventBattleBegin), "m_IsLoad");
                Check(typeof(EventBattleStateChanged), "m_ToBattleState", "m_CurrentActorActorGuid");
                Check(typeof(BattleState), "INACTIVE", "START_TURN", "IN_TURN_SELECT", "END_TURN", "BEFORE_TURN", "AFTER_TURN", "GetName");
                Check(typeof(EventActorHealthDamage), "m_ActorGuid", "m_HealthDamage", "IsEnteringDeathsDoor", "IsKill");
                Check(typeof(EventActorHealthHeal), "m_ActorGuid", "m_HealthHeal");
                Check(typeof(EventStressDamage), "m_ActorGuid", "m_StressDamageAmount");
                Check(typeof(EventStressHeal), "m_ActorGuid", "m_StressHealAmount");
                Check(typeof(EventDotApplied), "m_actorGuid", "m_dotType", "m_effectApplyCombinedResult");
                Check(typeof(EffectApplyCombinedResult), "IsHeal", "HealthChange", "StressChange");
                Check(typeof(EventActorDeath), "m_KillingActorGuids", "m_DyingActorGuid");
                Check(typeof(EventActorSurviveDeathsDoor), "m_ActorGuid");
                Check(typeof(EventActorOverstress), "m_ActorGuid", "m_OverstressDefinition");
                Check(typeof(OverstressDefinition), "m_Id", "IsPositive");
                Check(typeof(Assets.Code.ActOut.Events.EventActOutApplied), "m_PerformerActorGuid", "m_TargetActorGuid", "m_SourceActOut");
                Check(typeof(Assets.Code.ActOut.ActOutDefinition), "m_DisplayType", "m_Id");
                Check(typeof(EventTokenAdded), "m_ActorGuid", "m_TokenId", "m_AddAmount", "m_IsUiValid");
                Check(typeof(EventTokenRemoved), "Actor", "Token");
                Check(typeof(EventSummonProcessed), "m_IsWave");
            }
            catch (Exception e)
            {
                warn("hook check FAILED to run: " + Describe(e) + " (a game type this plugin was built against is gone; rebuild against this game version)");
                return;
            }
            if (missing.Count == 0) info($"hook check OK ({ok} items)");
            else warn($"hook check: {ok} OK, {missing.Count} MISSING: {string.Join(", ", missing)}");
        }

        // ================================================================ small helpers

        internal static string Plain(string text) => GamePartyApi.Plain(text);

        private static void AddLine(List<string> into, string raw)
        {
            string line = GamePartyApi.Plain(raw, 400);
            if (!string.IsNullOrEmpty(line)) into.Add(line);
        }

        /// <summary>Whole number the way the game's pop-up numbers read: halves round away from zero.</summary>
        internal static int Whole(float v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        /// <summary>The game stores chances and resistances as fractions (0.25 = 25%).</summary>
        internal static int Percent(float fraction) => (int)Math.Round(fraction * 100.0, MidpointRounding.AwayFromZero);

        private static string Number(float v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);

        internal static string Title(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            string t = key.Replace('_', ' ').Trim();
            return t.Length == 0 ? "" : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        private static void Remember(Dictionary<string, string> cache, string key, string value)
        {
            if (cache.Count > MaxCacheEntries) cache.Clear();
            cache[key] = value;
        }

        private static void Soft(ActorDetail d, string what, Action read)
        {
            try { read(); }
            catch (Exception e)
            {
                string msg = what + ": " + Describe(e);
                d.Warnings.Add(msg);
                LogErrorOnce("read." + what, msg);
            }
        }

        internal static void Quiet(Action read)
        {
            try { read(); }
            catch (Exception e) { LogErrorOnce("quiet", Describe(e)); }
        }

        internal static string Describe(Exception e)
        {
            string where = null;
            try { where = e.TargetSite != null ? e.TargetSite.DeclaringType?.Name + "." + e.TargetSite.Name : null; } catch { }
            return e.GetType().Name + ": " + e.Message + (where != null ? " @ " + where : "");
        }

        internal static void LogErrorOnce(string key, string message)
        {
            if (!s_loggedErrors.Add(key + "|" + message)) return;
            if (s_loggedErrors.Count > 200) return; // keep the log bounded if something goes badly wrong
            Plugin.Log?.LogWarning($"{Prefix} error (logged once) in {key}: {message}");
        }
    }
}

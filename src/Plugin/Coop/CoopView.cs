using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>Builds the per-seat "view" message of docs/protocol.md. Game-free.</summary>
    public static class CoopView
    {
        public const int ProtocolVersion = 1;
        /// <summary>What "hi" and "welcome" say on a sealed connection (docs/protocol.md, version 3).</summary>
        public const int SealedProtocolVersion = 3;
        /// <summary>Icon kind for bag items, equipped items and currencies (same word as IconHarvester.Item).</summary>
        public const string ItemIcon = "item";
        public const int MaxDesc = 300, MaxBondDesc = 600;
        public const string ManageClosedDefault = "Heroes cannot be changed right now.";
        /// <summary>Trim levels for <see cref="Build"/>: keep everything / empty the descriptions of spare skills / also of bag items.</summary>
        public const int TrimNone = 0, TrimSpareSkills = 1, TrimBag = 2;

        /// <summary>One hero of the view, from the fight, the party sheets, or both.</summary>
        private sealed class HeroRow
        {
            public uint Id;
            public string Name, Cls, DataId;
            public int Rank;
            public bool Alive;
            public long Hp, HpMax, Stress;
            public HeroSheet Sheet;
        }

        public static string HeroName(HeroSheet h)
        {
            return TextClean.Plain(h.Name, TextClean.Plain(h.ClassName, "Hero " + h.Id));
        }

        public static string HeroName(ActorSnapshot a)
        {
            return TextClean.Plain(a.Name, TextClean.Plain(a.ClassName, "Hero " + a.Id));
        }

        public static string EnemyName(ActorSnapshot a)
        {
            return TextClean.Plain(a.Name, TextClean.Plain(a.ClassName, "Enemy " + a.Id));
        }

        /// <summary>Rank as shown on screen: 1 = front. 0 = unknown.</summary>
        public static int Rank1(ActorSnapshot a)
        {
            int r = a.Rank >= 0 ? a.Rank : a.Position;
            return r < 0 ? 0 : r + 1;
        }

        private static long Whole(float f) { return (long)Math.Round(f); }

        /// <summary>Adds the optional "icon" field (a relative address) only when that icon exists.</summary>
        private static void Icon(JsonOut j, IIconIndex icons, string kind, string id)
        {
            if (icons == null) return;
            string key = IconStore.Key(kind, id);
            if (key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
        }

        /// <param name="rev">Top-level "v": must go up whenever anything in the view changed.</param>
        /// <param name="icons">Optional: which icons can be fetched right now.</param>
        /// <param name="party">Optional: latest character sheets and bag. Adds "manage", "bag", each hero's "sheet", and the heroes outside a fight.</param>
        /// <param name="trim">See <see cref="TrimNone"/>: used by the hub to keep the message small.</param>
        public static string Build(Session session, TurnTracker tracker, int seat, ulong rev, IIconIndex icons = null,
                                   PartySnapshot party = null, int trim = TrimNone, Decisions.DecisionDirector decisions = null,
                                   Dictionary<uint, Adapter.CombatDetail.ActorDetail> details = null)
        {
            SessionView sv = session.GetViewFor(seat);
            CombatSnapshot snap = tracker.Snapshot;
            bool inCombat = snap.InCombat;

            var heroes = new List<HeroRow>();
            var enemies = new List<ActorSnapshot>();
            if (inCombat)
            {
                int heroTeam = 0;
                foreach (var a in snap.Actors) if (TurnTracker.IsHero(a)) { heroTeam = a.Team; break; }
                foreach (var a in snap.Actors)
                {
                    if (TurnTracker.IsHero(a))
                        heroes.Add(new HeroRow
                        {
                            Id = a.Id, Name = HeroName(a), Cls = TextClean.Plain(a.ClassName), DataId = a.DataId, Rank = Rank1(a), Alive = a.Alive,
                            Hp = Whole(a.Hp), HpMax = Whole(a.HpMax), Stress = a.Stress.HasValue ? Whole(a.Stress.Value) : 0
                        });
                    // A corpse still stands in its rank, as on the Shared Screen.
                    else if ((a.Team != heroTeam && (TurnTracker.IsCorpse(a) ? a.Alive && a.Rank >= 0 : a.Alive)) || tracker.IsOpenTarget(a.Id)) enemies.Add(a);
                }
                enemies.Sort((x, y) => Rank1(x).CompareTo(Rank1(y)));
            }
            if (party != null)
            {
                // One list by hero id: the fight wins for hp, stress and rank; the sheets add everything else
                // and the heroes themselves whenever no fight is showing them.
                for (int i = 0; i < party.Heroes.Count; i++)
                {
                    HeroSheet h = party.Heroes[i];
                    if (h == null) continue;
                    HeroRow row = heroes.Find(x => x.Id == h.Id);
                    if (row == null)
                    {
                        heroes.Add(row = new HeroRow
                        {
                            Id = h.Id, Name = HeroName(h), Cls = TextClean.Plain(h.ClassName), DataId = h.DataId,
                            Rank = h.Position >= 0 ? h.Position + 1 : i + 1, Alive = h.Alive, Hp = h.Hp, HpMax = h.HpMax, Stress = h.Stress
                        });
                    }
                    row.Sheet = h;
                }
            }
            // List.Sort is not stable: ties keep their first-seen order through the index.
            var order = new Dictionary<HeroRow, int>();
            for (int i = 0; i < heroes.Count; i++) order[heroes[i]] = i;
            heroes.Sort((x, y) => x.Rank != y.Rank ? x.Rank.CompareTo(y.Rank) : order[x].CompareTo(order[y]));

            var j = new JsonOut();
            j.Obj().Str("type", "view").Num("v", rev);

            j.Key("you").Obj().Num("seat", sv.YourSeat).Str("name", sv.YourSeat == 0 ? "" : session.NameOf(sv.YourSeat)).Bool("isHost", sv.IsHost).EndObj();

            j.Key("seats").Arr();
            foreach (var s in sv.Seats)
                j.Obj().Num("seat", s.Seat).Str("name", s.Name).Str("state", s.State == SeatState.Connected ? "connected" : "away")
                 .Bool("takeover", s.Takeover).Bool("slow", s.Slow).EndObj();
            j.EndArr();

            j.Bool("inCombat", inCombat).Num("round", inCombat && snap.Round > 0 ? snap.Round : 0);

            j.Key("heroes").Arr();
            foreach (var a in heroes)
            {
                j.Obj().Num("id", a.Id).Str("name", a.Name).Str("cls", a.Cls).Num("owner", session.OwnerOf(a.Id))
                 .Num("rank", a.Rank).Bool("alive", a.Alive).Num("hp", a.Hp).Num("hpMax", a.HpMax).Num("stress", a.Stress);
                HeroMoveView next = sv.HeroMoves.Find(x => x.HeroId == a.Id), was = sv.HeroesBefore.Find(x => x.HeroId == a.Id);
                if (next != null) j.Num("next", next.Seat).Bool("nextHost", next.ByHost);
                if (was != null) j.Num("was", was.Seat);
                Icon(j, icons, IconStore.Hero, a.DataId);
                Adapter.CombatDetail.ActorDetail seen;
                if (details != null && details.TryGetValue(a.Id, out seen)) CombatLook.Status(j, seen, icons);
                if (a.Sheet != null) Sheet(j, icons, a.Sheet, trim);
                j.EndObj();
            }
            j.EndArr();

            j.Key("asks").Arr();
            foreach (HeroAskView a in sv.HeroAsks) j.Obj().Num("id", a.Id).Num("hero", a.HeroId).Num("from", a.FromSeat).Bool("answer", a.YouAnswer).EndObj();
            j.EndArr();

            j.Key("enemies").Arr();
            foreach (var a in enemies)
            {
                j.Obj().Num("id", a.Id).Str("name", EnemyName(a)).Num("rank", Rank1(a)).Num("size", a.Size).Bool("alive", a.Alive && !TurnTracker.IsCorpse(a))
                 .Num("hp", Whole(a.Hp)).Num("hpMax", Whole(a.HpMax));
                Icon(j, icons, IconStore.Enemy, a.DataId);
                Adapter.CombatDetail.ActorDetail seen;
                if (details != null && details.TryGetValue(a.Id, out seen)) CombatLook.Status(j, seen, icons);
                j.EndObj();
            }
            j.EndArr();

            j.Key("order").Arr();
            if (inCombat)
                foreach (uint id in snap.TurnOrderIds)
                    if (heroes.Exists(a => a.Id == id) || enemies.Exists(a => a.Id == id && !TurnTracker.IsCorpse(a))) j.Val((long)id);
            j.EndArr();

            // ---- turn ----
            HeroActionView ha = inCombat ? sv.HeroAction : null;
            ActorSnapshot actor = inCombat ? snap.FindActor(ha != null ? ha.HeroId : snap.CurrentActorId) : null;
            bool actorIsHero = TurnTracker.IsHero(actor);
            string phase;
            if (!inCombat) phase = "idle";
            else if (ha != null) phase = ha.State == HeroActionState.Open ? "choose" : "acting";
            else if (actor != null && !actorIsHero) phase = "enemy";
            else phase = "acting";
            int owner = actorIsHero ? session.OwnerOf(actor.Id) : 0;
            bool mayAct = phase == "choose" && ha.YouMayAct;

            j.Key("turn").Obj()
             .Num("v", ha != null ? ha.OpenedAtVersion : sv.Version)
             .Str("phase", phase)
             .Num("actor", actor == null ? 0 : actor.Id)
             .Str("actorName", actor == null ? "" : actorIsHero ? HeroName(actor) : EnemyName(actor))
             .Bool("actorIsHero", actorIsHero)
             .Num("owner", owner)
             .Str("ownerName", owner == 0 ? "" : session.NameOf(owner))
             .Bool("youMayAct", mayAct)
             .Bool("canPass", phase == "choose" && ha.CanPass);
            if (phase == "choose") // everyone: the others follow along
            {
                j.Key("skills").Arr();
                foreach (var o in ha.Options)
                {
                    SkillMeta m = tracker.MetaOf(o.SkillId);
                    j.Obj().Str("id", o.SkillId).Str("name", m == null ? o.SkillId : m.Name).Str("kind", m == null ? "skill" : m.Kind);
                    Icon(j, icons, IconStore.Skill, o.SkillId);
                    j.Key("targets").Arr();
                    foreach (uint t in o.TargetIds) j.Val((long)t);
                    j.EndArr().EndObj();
                }
                j.EndArr();
            }
            j.EndObj();

            if (party != null)
            {
                ManageView mv = sv.Manage;
                bool open = mv != null && mv.Open;
                j.Key("manage").Obj().Num("v", mv == null ? 0UL : mv.Version).Bool("open", open);
                if (open) j.Key("why").Null();
                else j.Str("why", mv == null || string.IsNullOrEmpty(mv.Why) ? ManageClosedDefault : mv.Why);
                // Server addition: skills can be open while items are not (an encounter screen is up).
                bool itemsOpen = open && party.ItemsOpen;
                j.Bool("itemsOpen", itemsOpen);
                if (itemsOpen || !open) j.Key("itemsWhy").Null();
                else j.Str("itemsWhy", TextClean.Plain(party.ItemsWhy, TextClean.Plain(party.ManageWhy, ManageClosedDefault)));
                j.EndObj();
                Bag(j, icons, party.Bag ?? new BagSnapshot(), trim);
            }

            if (decisions != null) decisions.WriteView(j, sv, icons);

            List<PendingJoin> joins = seat == Session.HostSeat ? session.PendingJoins() : null;
            if (joins != null && joins.Count > 0)
            {
                j.Key("joins").Arr();
                foreach (PendingJoin p in joins) j.Obj().Num("id", p.PendingId).Str("name", p.Name).EndObj();
                j.EndArr();
            }

            j.Key("notices").Arr();
            foreach (var n in sv.Notices) j.Obj().Num("v", n.Version).Str("text", n.Text).EndObj();
            j.EndArr();

            return j.EndObj().ToString();
        }
            // ------------------------------------------------------------ version 2: sheets and the bag

        /// <summary>Stats, the Rank and Target circles, the helper lines and the goal: the same on every hero screen.</summary>
        internal static void HeroFacts(JsonOut j, HeroSheet h)
        {
            j.Key("stats").Arr();
            foreach (StatLine st in h.Stats)
                if (st != null) j.Obj().Str("key", st.Key ?? "").Str("label", TextClean.Plain(st.Label, st.Key)).Str("value", TextClean.Plain(st.Value)).EndObj();
            j.EndArr();
            if (h.Fit != null && h.Reach != null)
            {
                j.Key("fit").Arr();
                foreach (int n in h.Fit) j.Val((long)n);
                j.EndArr().Key("reach").Arr();
                foreach (int n in h.Reach) j.Val((long)n);
                j.EndArr().Str("aid", h.Aid ?? "");
            }
            j.Key("roles").Arr();
            foreach (string r in h.Roles) j.Val(TextClean.Capped(r, 60));
            j.EndArr().Str("goal", TextClean.Capped(h.Goal, 200));
        }

        /// <summary>What a skill does at a glance: damage, ranks it is used from and reaches, cooldown.</summary>
        internal static void SkillFacts(JsonOut j, SheetSkill k)
        {
            j.Str("dmg", TextClean.Capped(k.Damage, 80)).Str("from", k.From ?? "").Str("to", k.To ?? "");
            if (k.Friendly) j.Bool("ally", true);
            if (k.Self) j.Bool("self", true);
            if (k.Cooldown > 0) j.Num("cd", k.Cooldown);
        }

        private static void Sheet(JsonOut j, IIconIndex icons, HeroSheet h, int trim)
        {
            j.Key("sheet").Obj().Str("path", TextClean.Plain(h.PathName));

            HeroFacts(j, h);

            j.Key("quirks").Arr();
            foreach (QuirkLine q in h.Quirks)
                if (q != null) j.Obj().Str("name", TextClean.Plain(q.Name, q.Id)).Bool("good", q.Good).Str("desc", TextClean.Lines(q.Description, MaxDesc)).EndObj();
            j.EndArr();

            if (h.Bonds.Count > 0)
            {
                j.Key("bonds").Arr();
                foreach (BondLine b in h.Bonds)
                    j.Obj().Num("hero", b.Hero).Str("label", TextClean.Plain(b.Label, "?")).Num("tone", b.Tone).Bool("formed", b.Formed).Num("score", b.Score).Num("max", b.Max)
                     .Str("desc", TextClean.Lines(b.Description, MaxBondDesc)).EndObj();
                j.EndArr();
            }

            j.Num("skillSlots", h.SkillSlots);
            j.Key("skills").Arr();
            foreach (SheetSkill k in h.Skills)
            {
                if (k == null || string.IsNullOrEmpty(k.Id)) continue;
                j.Obj().Str("id", k.Id).Str("name", TextClean.Plain(k.Name, k.Id)).Bool("equipped", k.Equipped).Bool("mastered", k.Mastered)
                 .Bool("locked", k.Locked).Str("desc", trim >= TrimSpareSkills && !k.Equipped ? "" : TextClean.Capped(k.Description, MaxDesc));
                SkillFacts(j, k);
                Icon(j, icons, IconStore.Skill, k.Id);
                j.EndObj();
            }
            j.EndArr();

            // Always exactly trinketSlots entries, null for an empty slot.
            j.Num("trinketSlots", h.TrinketSlots);
            j.Key("trinkets").Arr();
            for (int i = 0; i < h.TrinketSlots; i++) HeroItem(j, icons, i < h.Trinkets.Count ? h.Trinkets[i] : null);
            j.EndArr();

            j.Key("combatItem");
            HeroItem(j, icons, h.CombatItem);
            j.EndObj();
        }

        /// <summary>An item on a hero: the protocol's shape plus "qty", and "locked" when the game forbids taking it off.</summary>
        private static void HeroItem(JsonOut j, IIconIndex icons, ItemLine it)
        {
            if (it == null || string.IsNullOrEmpty(it.Id)) { j.Null(); return; }
            j.Obj().Str("key", it.Key ?? "").Str("id", it.Id).Str("name", TextClean.Plain(it.Name, it.Id))
             .Str("desc", TextClean.Lines(it.Description, MaxDesc)).Num("qty", Math.Max(1, it.Quantity));
            if (it.CannotUnequip) j.Bool("locked", true);
            Icon(j, icons, ItemIcon, it.Id);
            j.EndObj();
        }

        private static void Bag(JsonOut j, IIconIndex icons, BagSnapshot bag, int trim)
        {
            j.Key("bag").Obj().Num("slots", bag.Capacity).Num("used", bag.Used);

            j.Key("currencies").Arr();
            foreach (CurrencyLine c in bag.Currencies)
            {
                if (c == null || string.IsNullOrEmpty(c.Id)) continue;
                j.Obj().Str("id", c.Id).Str("name", TextClean.Plain(c.Name, c.Id)).Num("amount", c.Amount);
                Icon(j, icons, ItemIcon, c.Id);
                j.EndObj();
            }
            j.EndArr();

            j.Key("items").Arr();
            foreach (ItemLine it in bag.Items)
            {
                if (it == null || string.IsNullOrEmpty(it.Id) || string.IsNullOrEmpty(it.Key)) continue;
                string kind = it.Kind == "trinket" || it.Kind == "combat" || it.Kind == "inn" || it.Kind == "stagecoach" ? it.Kind : "other";
                j.Obj().Str("key", it.Key).Str("id", it.Id).Str("name", TextClean.Plain(it.Name, it.Id))
                 .Str("desc", trim >= TrimBag ? "" : TextClean.Lines(it.Description, MaxDesc)).Str("kind", kind).Num("qty", it.Quantity);
                Icon(j, icons, ItemIcon, it.Id);
                if (kind == "trinket" || kind == "combat")
                {
                    // Always an array for these two kinds; empty when no party hero can use the item.
                    j.Key("usableBy").Arr();
                    if (it.UsableBy != null) foreach (uint id in it.UsableBy) j.Val((long)id);
                    j.EndArr();
                }
                j.EndObj();
            }
            j.EndArr();
            j.EndObj();
        }
    }
}

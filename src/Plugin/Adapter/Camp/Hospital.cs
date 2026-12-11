using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Code.Actor;
using Assets.Code.Cost;
using Assets.Code.Game;
using Assets.Code.Item;
using Assets.Code.Quirk;
using Assets.Code.Rules;
using Assets.Code.UI.Screens;
using Assets.Code.Utils;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Camp
{
    /// <summary>
    /// Treatments at the field hospital, through the hospital screen's own buttons. Those act on the hero and quirk
    /// chosen on the screen, so both are set for the length of one call and then put back. May throw; GameInnApi guards it.
    /// </summary>
    internal static class Hospital
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type T = typeof(HospitalScreenBhv);
        private static readonly FieldInfo s_actor = T.GetField("m_selectedActor", Private), s_quirk = T.GetField("m_selectedQuirkToTreat", Private), s_disease = T.GetField("m_ActiveDiseaseQuirk", Private),
            s_lockButton = T.GetField("m_lockQuirksButton", Private), s_removeButton = T.GetField("m_removeQuirksButton", Private);
        private static readonly MethodInfo s_cost = T.GetMethod("CalculateActiveCost", Private), s_healCost = T.GetMethod("GetFullHealCost", Private), s_canWound = T.GetMethod("GetCanHealWound", Private),
            s_buttons = T.GetMethod("UpdateTreatQuirksButtons", Private), s_values = T.GetMethod("UpdateValues", Private);

        private static void With(HospitalScreenBhv screen, ActorInstance actor, QuirkInstance quirk, bool disease, Action work)
        {
            object a = s_actor.GetValue(screen), q = s_quirk.GetValue(screen), d = s_disease.GetValue(screen);
            try
            {
                s_actor.SetValue(screen, actor);
                s_quirk.SetValue(screen, disease ? null : quirk);
                s_disease.SetValue(screen, disease ? quirk : null);
                work();
            }
            finally
            {
                s_actor.SetValue(screen, a);
                s_quirk.SetValue(screen, q);
                s_disease.SetValue(screen, d);
            }
        }

        /// <summary>The screen's own price. Its TreatmentType is private: the value is found by name.</summary>
        private static int Price(HospitalScreenBhv screen, string word)
        {
            Type kind = s_cost.GetParameters()[0].ParameterType;
            foreach (string name in Enum.GetNames(kind))
                if (name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return (int)s_cost.Invoke(screen, new[] { Enum.Parse(kind, name) });
            throw new MissingMemberException("no treatment like " + word + " in " + string.Join(" ", Enum.GetNames(kind)));
        }

        private static IEnumerable<QuirkInstance> Quirks(ActorInstance a)
        {
            IReadOnlyList<QuirkInstance> all = a.HasEnabledQuirkContainer && a.QuirkContainer != null ? a.QuirkContainer.GetInstances() : null;
            for (int i = 0; all != null && i < all.Count; i++) if (all[i] != null && all[i].Definition != null && !all[i].IsHidden) yield return all[i];
        }

        public static void Read(HospitalScreenBhv screen, InnSnapshot s, Func<InnOffer, CostDefinition, float, bool> price)
        {
            var gold = new Gold();
            foreach (ActorInstance actor in Singleton<GameTypeMgr>.Instance.RosterManager.GetPartyActors())
            {
                ActorInstance a = actor;
                if (a == null || !a.IsLiving) continue;
                if (!a.IsCurrentHpAtMax || (bool)s_canWound.Invoke(screen, new object[] { a }))
                    With(screen, a, null, false, () =>
                    {
                        var cost = (CostDefinition)s_healCost.Invoke(screen, null);
                        var o = new InnOffer { Id = "heal:" + a.ActorGuid, Kind = "heal", Hero = a.ActorGuid, Name = "Heal", Desc = "Now " + a.HpRounded + " of " + a.CurrentHpMax + " health.", Qty = 1 };
                        if (cost != null && price(o, cost, screen.GetFullHealCostMultiplier(cost)) && o.Cost > 0) s.Offers.Add(o);
                    });
                HeroSheet sheet = GamePartyApi.ReadAnyHero(a);
                foreach (QuirkInstance quirk in Quirks(a))
                {
                    QuirkInstance q = quirk;
                    bool disease = q.Definition.IsDisease && !q.Definition.IsCurse;
                    if (q.Definition.IsCurse || !disease && q.Definition.IsPositive && q.IsLocked()) continue;
                    string verb = disease ? "cure" : q.Definition.IsPositive ? "lock" : "remove";
                    QuirkLine line = sheet.Quirks.Find(x => x.Id == q.Definition.Id);
                    With(screen, a, q, disease, () =>
                    {
                        var o = new InnOffer
                        {
                            Id = verb + ":" + a.ActorGuid + ":" + q.Definition.Id, Kind = "heal", Hero = a.ActorGuid, Qty = 1, Cost = Price(screen, verb),
                            Name = (disease ? "Cure " : verb == "lock" ? "Lock in " : "Remove ") + (line == null ? q.Definition.Id : line.Name), Desc = line == null ? "" : line.Description
                        };
                        if (o.Cost <= 0) return;
                        o.Currency = gold.Id;
                        if (!s.Money.ContainsKey(gold.Id))
                        {
                            s.Money[gold.Id] = gold.Qty;
                            s.MoneyNames[gold.Id] = GamePartyApi.ItemName(gold.Id);
                        }
                        s.Offers.Add(o);
                    });
                }
            }
        }

        /// <summary>Null = the button was pressed. The caller checks that money went down.</summary>
        public static string Treat(HospitalScreenBhv screen, InnOffer o)
        {
            ActorInstance a = null;
            foreach (ActorInstance x in Singleton<GameTypeMgr>.Instance.RosterManager.GetPartyActors()) if (x != null && x.ActorGuid == o.Hero) a = x;
            if (a == null) return "that hero is not in the party";
            string[] part = o.Id.Split(new[] { ':' }, 3);
            string problem = null;
            QuirkInstance quirk = null;
            if (part.Length == 3)
            {
                foreach (QuirkInstance q in Quirks(a)) if (q.Definition.Id == part[2]) quirk = q;
                if (quirk == null) return "that is already gone";
            }
            With(screen, a, quirk, part[0] == "cure", () =>
            {
                if (part[0] == "heal") { screen.HandleOnClickedFullHealButton(); return; }
                if (part[0] == "cure") { screen.HandleOnClickedDiseaseBuyButton(); return; }
                s_buttons.Invoke(screen, null); // the game decides whether its button is live for this quirk
                var button = (UnityEngine.UI.Button)(part[0] == "lock" ? s_lockButton : s_removeButton).GetValue(screen);
                if (button == null || !button.interactable) { problem = "the hospital does not offer that now"; return; }
                if (part[0] == "lock") screen.HandleOnClickedQuirksLockButton(); else screen.HandleOnClickedQuirksRemoveButton();
            });
            s_values.Invoke(screen, null); // back to the hero the host is looking at
            return problem;
        }

        /// <summary>The currency quirk treatments are paid in.</summary>
        private sealed class Gold
        {
            public readonly string Id;
            public readonly int Qty;

            public Gold()
            {
                Id = RulesManager.GetRules<InventoryRules>().GOLD.m_id;
                Qty = Singleton<GameTypeMgr>.Instance.PlayerInventory.GetGoldQty();
            }
        }
    }
}

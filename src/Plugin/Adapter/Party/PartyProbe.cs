using System;
using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Icons;
using UnityEngine;

namespace Dd2CouchCoopPlus.Plugin.Adapter.Party
{
    /// <summary>
    /// Experiment S15: read the party's character sheets and the shared bag, and prove one safe change of each kind.
    /// F4 log everything | Shift+F4 unequip then re-equip one skill on the first hero | Ctrl+F4 equip then unequip one bag trinket.
    /// See docs/experiments/s15-party-and-bag.md. No Harmony patches. Each round trip puts things back.
    /// </summary>
    public class PartyProbe : MonoBehaviour
    {
        private const string Prefix = GamePartyApi.Prefix;

        // ---------------------------------------------------------------- public surface for later layers

        public bool TryReadParty(out PartySnapshot snapshot, out string error) => GamePartyApi.TryReadParty(out snapshot, out error);

        public bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error) =>
            GamePartyApi.TrySetSkillEquipped(heroId, skillId, equipped, out error);

        public bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error) =>
            GamePartyApi.TryEquipFromBag(heroId, bagKey, slot, out error);

        public bool TryUnequipToBag(uint heroId, string what, int slot, out string error) =>
            GamePartyApi.TryUnequipToBag(heroId, what, slot, out error);

        // ---------------------------------------------------------------- Unity lifecycle

        private void Awake()
        {
            try { GamePartyApi.RunHookCheck(Say, Warn); }
            catch (Exception e) { Warn("hook check could not run: " + e.GetType().Name + ": " + e.Message); }
            Say("ready. Keys: F4 log party and bag | Shift+F4 skill round trip on the first hero | Ctrl+F4 trinket round trip from the bag");
        }

        private void Update()
        {
            try
            {
                if (!PartyInput.F4Down()) return;
                if (PartyInput.AltHeld()) return; // Alt+F4 belongs to Windows
                bool shift = PartyInput.ShiftHeld(), ctrl = PartyInput.CtrlHeld();
                if (shift && ctrl) { Say("Shift+Ctrl+F4 does nothing. Use F4, Shift+F4 or Ctrl+F4."); return; }
                if (shift) SkillRoundTrip();
                else if (ctrl) TrinketRoundTrip();
                else LogEverything();
            }
            catch (Exception e) { Warn("probe error (ignored): " + e.GetType().Name + ": " + e.Message); }
        }

        // ---------------------------------------------------------------- F4

        private void LogEverything()
        {
            Say("F4 pressed: full party and bag snapshot follows.");
            float started = Time.realtimeSinceStartup;
            if (!GamePartyApi.TryReadParty(out PartySnapshot snap, out string error)) { Warn("F4: READ FAILED: " + error); return; }
            float ms = (Time.realtimeSinceStartup - started) * 1000f;
            foreach (string line in snap.ToLines()) Say(line);
            Say($"F4: read took {ms:0.0} ms (the first read is slower: texts are looked up once and remembered). " +
                (snap.ManageOpen ? "ManageOpen=True: changes are allowed right now." : $"ManageOpen=False: \"{snap.ManageWhy}\"."));
            if (!IconHarvester.ReportItemsNow(Time.unscaledTime))
                Say("F4: no icon harvester yet (the co-op bridge has not started), so item pictures were not looked for.");
        }

        // ---------------------------------------------------------------- Shift+F4

        private void SkillRoundTrip()
        {
            Say("Shift+F4 pressed: skill round trip on the first party hero (unequip one skill, then equip it again).");
            if (!Read("Shift+F4", out PartySnapshot before)) return;
            if (!before.SkillsOpen) { Say($"Shift+F4: NOT DONE, skills are closed right now: \"{before.ManageWhy}\". Nothing was changed."); return; }
            if (before.Heroes.Count == 0) { Say("Shift+F4: NOT DONE, no party heroes found. Nothing was changed."); return; }
            HeroSheet hero = before.Heroes[0];
            SheetSkill pick = null;
            foreach (SheetSkill k in hero.Skills) if (k.Equipped && !k.Locked) pick = k; // the last one: least disruptive to the bar order
            if (pick == null) { Say($"Shift+F4: NOT DONE, hero {hero.Id} \"{hero.Name}\" has no equipped skill that may be changed. Nothing was changed."); return; }

            Say($"Shift+F4: hero {hero.Id} \"{hero.Name}\", skill id={pick.Id} name=\"{pick.Name}\"");
            Say("  BEFORE  " + SkillLine(hero));

            if (!GamePartyApi.TrySetSkillEquipped(hero.Id, pick.Id, false, out string error))
            {
                Warn("Shift+F4: UNEQUIP REFUSED, nothing was changed: " + error);
                return;
            }
            Say("  unequip accepted: " + GamePartyApi.LastActionNote);
            if (Read("Shift+F4", out PartySnapshot mid) && mid.FindHero(hero.Id) != null) Say("  MIDDLE  " + SkillLine(mid.FindHero(hero.Id)));

            if (!GamePartyApi.TrySetSkillEquipped(hero.Id, pick.Id, true, out error))
            {
                Warn($"Shift+F4: RE-EQUIP REFUSED: {error}. The skill \"{pick.Name}\" is now UNEQUIPPED on \"{hero.Name}\": put it back by hand on the character sheet.");
                return;
            }
            Say("  re-equip accepted: " + GamePartyApi.LastActionNote);
            if (!Read("Shift+F4", out PartySnapshot after)) return;
            HeroSheet end = after.FindHero(hero.Id);
            if (end == null) { Warn("Shift+F4: the hero was not found after the round trip"); return; }
            Say("  AFTER   " + SkillLine(end));
            bool same = EquippedSet(hero).SetEquals(EquippedSet(end));
            bool dipped = mid != null && mid.FindHero(hero.Id) != null && !EquippedSet(mid.FindHero(hero.Id)).Contains(pick.Id);
            if (same && dipped) Say("Shift+F4: SKILL ROUND TRIP OK. The same skills are equipped as before (the re-equipped skill may now sit last on the bar).");
            else Warn($"Shift+F4: SKILL ROUND TRIP MISMATCH. sameSetAsBefore={same} wasUnequippedInTheMiddle={dipped}. Compare the BEFORE and AFTER lines with the character sheet.");
        }

        private static HashSet<string> EquippedSet(HeroSheet h)
        {
            var set = new HashSet<string>();
            foreach (SheetSkill k in h.Skills) if (k.Equipped) set.Add(k.Id);
            return set;
        }

        private static string SkillLine(HeroSheet h)
        {
            var on = new List<string>();
            var off = new List<string>();
            foreach (SheetSkill k in h.Skills) (k.Equipped ? on : off).Add(k.Id + (k.Locked ? "(locked)" : ""));
            return $"equipped {h.SkillsEquipped}/{h.SkillSlots}: [{string.Join(", ", on)}] spare: [{string.Join(", ", off)}]";
        }

        // ---------------------------------------------------------------- Ctrl+F4

        private void TrinketRoundTrip()
        {
            Say("Ctrl+F4 pressed: trinket round trip (equip one bag trinket on a hero with a free slot, then put it back).");
            if (!Read("Ctrl+F4", out PartySnapshot before)) return;
            if (!before.ItemsOpen) { Say($"Ctrl+F4: NOT DONE, items are closed right now: \"{before.ItemsWhy ?? before.ManageWhy}\". Nothing was changed."); return; }

            ItemLine item = null;
            HeroSheet hero = null;
            foreach (ItemLine i in before.Bag.Items)
            {
                if (i.Kind != GamePartyApi.Trinket) continue;
                foreach (uint id in i.UsableBy)
                {
                    HeroSheet h = before.FindHero(id);
                    if (h == null || !h.Trinkets.Contains(null)) continue;
                    item = i;
                    hero = h;
                    break;
                }
                if (item != null) break;
            }
            if (item == null)
            {
                Say("Ctrl+F4: NOT DONE, the bag holds no trinket that a hero with a free trinket slot may use. Nothing was changed. " +
                    "(Take a trinket off a hero by hand first, then press Ctrl+F4 again.)");
                return;
            }

            Say($"Ctrl+F4: trinket key={item.Key} name=\"{item.Name}\" onto hero {hero.Id} \"{hero.Name}\"");
            Say("  BEFORE  " + TrinketLine(hero) + " | " + BagLine(before, item.Id));

            if (!GamePartyApi.TryEquipFromBag(hero.Id, item.Key, null, out string error))
            {
                Warn("Ctrl+F4: EQUIP REFUSED: " + error + (GamePartyApi.LastActionNote != null ? " (done so far: " + GamePartyApi.LastActionNote + ")" : " Nothing was changed."));
                return;
            }
            Say("  equip accepted: " + GamePartyApi.LastActionNote);
            if (!Read("Ctrl+F4", out PartySnapshot mid)) return;
            HeroSheet midHero = mid.FindHero(hero.Id);
            int slot = -1;
            for (int i = 0; midHero != null && i < midHero.Trinkets.Count; i++)
                if (midHero.Trinkets[i] != null && midHero.Trinkets[i].Id == item.Id) slot = i;
            if (midHero != null) Say("  MIDDLE  " + TrinketLine(midHero) + " | " + BagLine(mid, item.Id));
            if (slot < 0)
            {
                Warn($"Ctrl+F4: the game accepted the equip but \"{item.Name}\" is not in any of the hero's trinket slots. Check the hero and the bag on the Shared Screen.");
                return;
            }

            if (!GamePartyApi.TryUnequipToBag(hero.Id, GamePartyApi.Trinket, slot, out error))
            {
                Warn($"Ctrl+F4: UNEQUIP REFUSED: {error}. \"{item.Name}\" is now ON \"{hero.Name}\" (slot {slot}): take it off by hand if you want it back in the bag.");
                return;
            }
            Say("  unequip accepted: " + GamePartyApi.LastActionNote);
            if (!Read("Ctrl+F4", out PartySnapshot after)) return;
            HeroSheet end = after.FindHero(hero.Id);
            if (end == null) { Warn("Ctrl+F4: the hero was not found after the round trip"); return; }
            Say("  AFTER   " + TrinketLine(end) + " | " + BagLine(after, item.Id));
            bool heroSame = TrinketLine(hero) == TrinketLine(end);
            bool bagSame = CountInBag(before, item.Id) == CountInBag(after, item.Id) && before.Bag.Used == after.Bag.Used;
            if (heroSame && bagSame) Say("Ctrl+F4: TRINKET ROUND TRIP OK. The hero's trinkets and the bag count are as before (the trinket may sit in a different bag slot).");
            else Warn($"Ctrl+F4: TRINKET ROUND TRIP MISMATCH. heroSameAsBefore={heroSame} bagSameAsBefore={bagSame}. Compare the BEFORE and AFTER lines with the Shared Screen.");
        }

        private static string TrinketLine(HeroSheet h)
        {
            var parts = new List<string>();
            for (int i = 0; i < h.Trinkets.Count; i++) parts.Add(i + "=" + (h.Trinkets[i] == null ? "(empty)" : h.Trinkets[i].Id));
            return "hero trinkets [" + string.Join(", ", parts) + "]";
        }

        private static int CountInBag(PartySnapshot s, string itemId)
        {
            int n = 0;
            foreach (ItemLine i in s.Bag.Items) if (i.Id == itemId) n += i.Quantity;
            return n;
        }

        private static string BagLine(PartySnapshot s, string itemId) => $"bag used {s.Bag.Used}/{s.Bag.Capacity}, holds {CountInBag(s, itemId)} of '{itemId}'";

        // ---------------------------------------------------------------- helpers

        private static bool Read(string key, out PartySnapshot snap)
        {
            if (GamePartyApi.TryReadParty(out snap, out string error)) return true;
            Warn(key + ": READ FAILED: " + error);
            return false;
        }

        private static void Say(string message) => Plugin.Log?.LogInfo($"{Prefix} {message}");

        private static void Warn(string message) => Plugin.Log?.LogWarning($"{Prefix} {message}");
    }
}

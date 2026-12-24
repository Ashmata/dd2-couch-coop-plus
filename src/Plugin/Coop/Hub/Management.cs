using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>
    /// Management: hero sheets and the shared bag.
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ management (sheets and the bag)

        private void Manage(Conn c, Dictionary<string, string> m)
        {
            string id, verb, skill, item, what;
            m.TryGetValue("id", out id);
            m.TryGetValue("verb", out verb);
            m.TryGetValue("skill", out skill);
            m.TryGetValue("item", out item);
            m.TryGetValue("what", out what);
            if (string.IsNullOrEmpty(id) || id.Length > Session.MaxActionIdLength)
            {
                SendResult(c, id == null ? "" : id.Substring(0, Math.Min(id.Length, Session.MaxActionIdLength)), "badRequest", "Malformed request.", false);
                return;
            }
            if (c.Seat == 0)
            {
                SendResult(c, id, "notYours", "You are not seated.", false);
                return;
            }

            ManageVerb mv = ManageVerb.EquipSkill;
            bool known = true;
            switch (verb)
            {
                case "equipSkill": mv = ManageVerb.EquipSkill; break;
                case "unequipSkill": mv = ManageVerb.UnequipSkill; break;
                case "equipItem": mv = ManageVerb.EquipItem; break;
                case "unequipItem": mv = ManageVerb.UnequipItem; break;
                default: known = false; break;
            }
            ulong v, slotRaw = 0;
            uint hero;
            string rawSlot;
            bool hasSlot = m.TryGetValue("slot", out rawSlot) && rawSlot != "null";
            if (!known || !TryWhole(m, "v", out v) || !TryId(m, "hero", out hero) ||
                (hasSlot && (!TryWhole(m, "slot", out slotRaw) || slotRaw > 64)) ||
                (skill != null && skill.Length > 128) || (item != null && item.Length > 128))
            {
                SendResult(c, id, "badRequest", "Malformed request.", false);
                return;
            }

            ActionResult r = _session.Submit(new ActionRequest
            {
                Seat = c.Seat, ActionId = id, BasedOnVersion = v, Kind = ActionKind.HeroManage, HeroId = hero, ManageVerb = mv,
                SkillId = skill, ItemKey = item, Slot = hasSlot ? (int)slotRaw : (int?)null, SlotKind = what
            });
            string key = c.Seat + "|" + id;
            if (r.Code != ResultCode.Ok) SendResult(c, id, CodeName(r.Code), r.Message, r.Duplicate);
            else if (!r.Duplicate) _pendingManage.Add(key);                                   // the result follows when the game has done it
            else if (!_pendingManage.Contains(key)) SendResult(c, id, "ok", r.Message, true); // already done: repeat the outcome
            // else: a repeat of a request still waiting; its one result is on its way.
        }

        /// <summary>Reads the sheets and the bag. A failed read keeps the previous picture but closes management.</summary>
        private bool ReadParty(long now)
        {
            _partyPollRequested = false;
            _lastPartyPollMs = now;
            PartySnapshot snap;
            string error;
            bool ok;
            try { ok = _party.TryReadParty(out snap, out error); }
            catch (Exception e) { ok = false; snap = null; error = e.GetType().Name + " " + e.Message; }
            if (!ok || snap == null)
            {
                _partyOk = false;
                if (error != _partyErrorLogged)
                {
                    _partyErrorLogged = error;
                    _log("could not read the party: " + error);
                }
                return false;
            }
            _partyOk = true;
            _partyErrorLogged = null;
            _partySnap = snap;
            _session.NoteParty(LivingHeroIds(snap)); // every time: the core may have been told to forget the last party meanwhile
            string sig = string.Join("\n", snap.ToLines());
            if (sig != _partySig)
            {
                _partySig = sig;
                _partyRev++;
                _trimLevel = 0;
            }
            return true;
        }

        /// <summary>Opens or closes management in the core, only when the answer changed.</summary>
        private void DriveManagement()
        {
            if (_partyOk && _partySnap != null && _partySnap.ManageOpen)
            {
                string items = _partySnap.ItemsOpen ? "open" : "closed: " + _partySnap.ItemsWhy;
                if (items != _itemsLogged)
                {
                    _itemsLogged = items;
                    foreach (ItemLine it in _partySnap.Bag == null ? new List<ItemLine>() : _partySnap.Bag.Items) if (it.Kind == "combat") items += "; " + it.Id + " fits " + string.Join(",", it.UsableBy);
                    _log("items " + items);
                }
            }
            bool inCombat = _tracker.Snapshot.InCombat;
            PartySnapshot p = _partyOk ? _partySnap : null;
            bool open = p != null && p.ManageOpen && !inCombat;
            string why = open ? null
                : inCombat ? "In a fight"
                : p != null ? TextClean.Plain(p.ManageWhy, CoopView.ManageClosedDefault)
                : CoopView.ManageClosedDefault;
            if (_manageKnown && open == _manageOpen && why == _manageWhy) return;
            _manageKnown = true;
            _manageOpen = open;
            _manageWhy = why;
            if (open)
            {
                _session.OpenManagement();
                _log("management open");
                return;
            }
            // Requests still waiting are answered here, one by one, so each sender hears about it at once.
            ManageRequest q;
            while ((q = _session.NextManageRequest()) != null) Finish(q, false, inCombat ? FightStarted : why);
            _session.CloseManagement(why);
            _log("management closed: " + why);
        }

        /// <summary>Carries out one accepted change in the game, on the main thread, and reports it.</summary>
        private void RunManage(ManageRequest q, long now)
        {
            bool skillVerb = q.Verb == ManageVerb.EquipSkill || q.Verb == ManageVerb.UnequipSkill;
            string who = _session.NameOf(q.Seat);
            string fail = null, notice = null;
            bool called = false;

            // Belt and braces: never touch a loadout while an order is on its way or a fight is on.
            if (_tracker.Snapshot.InCombat || _tracker.InFlight || _tracker.OpenKey != null) fail = FightStarted;
            else if (!ReadParty(now)) fail = "The party cannot be read right now.";
            else
            {
                PartySnapshot fresh = _partySnap;
                HeroSheet sheet = fresh.FindHero(q.HeroId);
                string heroName = sheet == null ? "Hero " + q.HeroId : CoopView.HeroName(sheet);
                if (skillVerb && !fresh.SkillsOpen) fail = TextClean.Plain(fresh.ManageWhy, CoopView.ManageClosedDefault);
                else if (!skillVerb && !fresh.ItemsOpen)
                    fail = TextClean.Plain(fresh.ItemsWhy, TextClean.Plain(fresh.ManageWhy, CoopView.ManageClosedDefault));
                else
                {
                    string error = null;
                    bool ok = false;
                    try
                    {
                        if (skillVerb)
                        {
                            bool equip = q.Verb == ManageVerb.EquipSkill;
                            SheetSkill k = sheet == null ? null : sheet.Skills.Find(x => x != null && x.Id == q.SkillId);
                            notice = who + " switched " + heroName + "'s skills: " + (equip ? "+" : "-") + (k == null ? q.SkillId : TextClean.Plain(k.Name, q.SkillId));
                            called = true;
                            ok = _party.TrySetSkillEquipped(q.HeroId, q.SkillId, equip, out error);
                        }
                        else if (q.Verb == ManageVerb.EquipItem)
                        {
                            // The key is slot index + ":" + item id, so a moved or used-up stack no longer matches.
                            ItemLine it = fresh.Bag == null ? null : fresh.Bag.Find(q.ItemKey);
                            bool room = _session.CanManage(q.Seat, q.HeroId) || it == null || sheet != null && (it.Kind == "combat" ? sheet.CombatItem == null || sheet.CombatItem.Id == it.Id : sheet.Trinkets.Contains(null));
                            if (it == null) error = ItemGone;
                            else if (!room) error = heroName + " has no room for it. Ask " + _session.NameOf(_session.OwnerOf(q.HeroId)) + " to take something off.";
                            else
                            {
                                notice = who + " equipped " + TextClean.Plain(it.Name, it.Id) + " on " + heroName;
                                called = true;
                                // A combat item has one place to go; the slot number only means something for trinkets.
                                ok = _party.TryEquipFromBag(q.HeroId, q.ItemKey, it.Kind == "combat" ? null : _session.CanManage(q.Seat, q.HeroId) ? q.Slot : sheet.Trinkets.IndexOf(null), out error);
                            }
                        }
                        else
                        {
                            int slot = q.Slot ?? 0;
                            List<ItemLine> list = sheet == null ? null : q.SlotKind == "combat" ? sheet.CombatItems : sheet.Trinkets;
                            ItemLine it = list != null && slot < list.Count ? list[slot] : null;
                            notice = who + " returned " + (it == null ? "an item" : TextClean.Plain(it.Name, it.Id)) + " to the bag";
                            called = true;
                            ok = _party.TryUnequipToBag(q.HeroId, q.SlotKind, slot, out error);
                        }
                    }
                    catch (Exception e)
                    {
                        ok = false;
                        error = e.GetType().Name + " " + e.Message;
                    }
                    if (!ok)
                    {
                        if (string.IsNullOrEmpty(error)) error = "no reason given";
                        fail = called ? GameRefused + error : error;
                    }
                }
            }

            string what = q.Verb + " hero " + q.HeroId + " " + (q.SkillId ?? q.ItemKey ?? q.SlotKind) + (q.Slot.HasValue ? " slot " + q.Slot.Value : "");
            _log("seat " + q.Seat + " change (" + what + ") " + (fail == null ? "done" : "FAILED: " + fail));
            // Whatever the game did or did not do, show everyone the real state before the answer goes out.
            if (called) ReadParty(now);
            Finish(q, fail == null, fail ?? notice);
        }

        /// <summary>Closes the request in the core and queues its one result for the seat that asked.</summary>
        private void Finish(ManageRequest q, bool ok, string message)
        {
            _session.CompleteManage(ok, message);
            // A repeated id must report the same sentence, not "Change queued."
            if (ok) _session.AmendResult(q.Seat, q.ActionId, ResultCode.Ok, message);
            _pendingManage.Remove(q.Seat + "|" + q.ActionId);
            _outbox.Add(new Outcome { Seat = q.Seat, Id = q.ActionId, Code = ok ? "ok" : "failed", Message = message });
        }

        /// <summary>Views first, then the results, so the page already shows the new state when the answer arrives.</summary>
        private void FlushOutbox()
        {
            if (_outbox.Count == 0) return;
            BroadcastViews();
            foreach (Outcome o in _outbox)
                foreach (var c in _conns.Values)
                    if (c.Seat == o.Seat) SendResult(c, o.Id, o.Code, o.Message, false); // nobody connected: dropped
            _outbox.Clear();
        }

        private void SendResult(Conn c, string id, string code, string message, bool duplicate)
        {
            Send(c, new JsonOut().Obj().Str("type", "result").Str("id", id).Str("code", code)
                .Str("message", message ?? "").Bool("duplicate", duplicate).EndObj().ToString());
        }

        private static string CodeName(ResultCode c)
        {
            switch (c)
            {
                case ResultCode.Ok: return "ok";
                case ResultCode.Stale: return "stale";
                case ResultCode.NotYours: return "notYours";
                case ResultCode.NothingToDecide: return "nothingToDecide";
                case ResultCode.InvalidOption: return "invalidOption";
                case ResultCode.Busy: return "busy";
                case ResultCode.BadRequest: return "badRequest";
                case ResultCode.Failed: return "failed";
                default: return "failed";
            }
        }

        private static bool TryWhole(Dictionary<string, string> m, string key, out ulong value)
        {
            value = 0;
            string raw;
            double d;
            if (!m.TryGetValue(key, out raw) || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return false;
            if (d < 0 || d > 9007199254740992d || d != Math.Floor(d)) return false;
            value = (ulong)d;
            return true;
        }

        private static bool TryId(Dictionary<string, string> m, string key, out uint value)
        {
            value = 0;
            ulong v;
            if (!TryWhole(m, key, out v) || v > uint.MaxValue) return false;
            value = (uint)v;
            return true;
        }

        private static void Remember(HashSet<string> set, Queue<string> order, string value)
        {
            if (string.IsNullOrEmpty(value) || !set.Add(value)) return;
            order.Enqueue(value);
            if (order.Count > MaxRemembered) set.Remove(order.Dequeue());
        }
    }
}

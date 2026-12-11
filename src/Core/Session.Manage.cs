using System;
using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Core
{
    // Hero management: players change their own heroes' skills and equipment outside a fight.
    // The core checks ownership and runs the changes strictly one at a time; it knows nothing about items.
    public sealed partial class Session
    {
        public const int MaxManageQueue = 16;
        private const string ManageClosedDefault = "Heroes cannot be changed right now.";

        private string _manageWhy;
        private ManageRequest _manageInFlight;
        private readonly List<ManageRequest> _manageQueue = new List<ManageRequest>();

        public bool ManagementOpen { get; private set; }
        /// <summary>Session version at which management last opened. Requests based on an older version are Stale.</summary>
        public ulong ManageVersion { get; private set; }

        /// <summary>The game allows loadout and equipment changes from now on. No-op if already open.</summary>
        public void OpenManagement()
        {
            if (ManagementOpen) return;
            Bump();
            ManagementOpen = true;
            ManageVersion = Version;
            _manageWhy = null;
        }

        /// <summary>
        /// Changes are no longer allowed; why is the sentence players see ("In a fight"). Waiting requests are
        /// dropped; one already handed out stays until completed.
        /// </summary>
        public void CloseManagement(string why)
        {
            if (!ManagementOpen && _manageQueue.Count == 0 && _manageWhy == why) return;
            ManagementOpen = false;
            _manageWhy = why;
            foreach (var q in _manageQueue) AmendResult(q.Seat, q.ActionId, ResultCode.Failed, ClosedSentence());
            _manageQueue.Clear();
            Bump();
        }

        /// <summary>True if the seat may change that hero: its owner, or the host with takeover of the owner's seat.</summary>
        public bool CanManage(int seat, uint heroId) { return CanAct(seat, heroId); }

        /// <summary>
        /// Hands out the next change to perform, or null if none is waiting or one is still in flight.
        /// Call CompleteManage before asking again.
        /// </summary>
        public ManageRequest NextManageRequest()
        {
            if (_manageInFlight != null || _manageQueue.Count == 0) return null;
            _manageInFlight = _manageQueue[0];
            _manageQueue.RemoveAt(0);
            Bump();
            return _manageInFlight;
        }

        /// <summary>
        /// Report the result of the request handed out by NextManageRequest. On success message is the public
        /// notice ("Quinn equipped Sharpening Stone"). On failure nobody else is told; the sender gets Failed with
        /// the message when it repeats its actionId.
        /// </summary>
        public void CompleteManage(bool ok, string message = null)
        {
            var q = _manageInFlight;
            if (q == null) return;
            _manageInFlight = null;
            if (!ok) AmendResult(q.Seat, q.ActionId, ResultCode.Failed, string.IsNullOrEmpty(message) ? "The game refused that change." : message);
            if (ok && !string.IsNullOrEmpty(message)) AddNotice(message); else Bump();
        }

        private string ClosedSentence() { return string.IsNullOrEmpty(_manageWhy) ? ManageClosedDefault : _manageWhy; }

        private bool HasManageFor(uint heroId)
        {
            return (_manageInFlight != null && _manageInFlight.HeroId == heroId) || _manageQueue.Exists(q => q.HeroId == heroId);
        }

        /// <summary>Only the fields the verb needs are checked; the game decides whether the change is legal.</summary>
        private static bool ManageShapeOk(ActionRequest r)
        {
            if (r.Slot.HasValue && r.Slot.Value < 0) return false;
            switch (r.ManageVerb)
            {
                case ManageVerb.EquipSkill:
                case ManageVerb.UnequipSkill: return ShortText(r.SkillId, false);
                case ManageVerb.EquipItem: return ShortText(r.ItemKey, false);
                case ManageVerb.UnequipItem: return r.SlotKind == "trinket" || r.SlotKind == "combat";
                default: return false;
            }
        }

        private ActionResult DoManage(ActionRequest r)
        {
            if (!ManagementOpen) return Fail(ResultCode.NothingToDecide, ClosedSentence());
            if (IsStale(r, ManageVersion)) return Fail(ResultCode.Stale, "Too late, things have changed. Try again.");
            // The bag is shared: anyone may give a hero something from it (the adapter only lets it go where there is room). Everything else is the owner's.
            if (r.ManageVerb != ManageVerb.EquipItem && !CanAct(r.Seat, r.HeroId)) return Fail(ResultCode.NotYours, "That hero belongs to " + NameOf(OwnerOf(r.HeroId)) + ".");
            if (_hero != null) return Fail(ResultCode.Busy, "Wait for the current turn to finish");
            if (_manageQueue.Count >= MaxManageQueue) return Fail(ResultCode.Busy, "Too many changes are waiting.");

            bool skill = r.ManageVerb == ManageVerb.EquipSkill || r.ManageVerb == ManageVerb.UnequipSkill;
            _manageQueue.Add(new ManageRequest
            {
                Id = _nextId++, Seat = r.Seat, ActionId = r.ActionId, HeroId = r.HeroId, Verb = r.ManageVerb,
                SkillId = skill ? r.SkillId : null,
                ItemKey = r.ManageVerb == ManageVerb.EquipItem ? r.ItemKey : null,
                Slot = skill ? null : r.Slot,
                SlotKind = r.ManageVerb == ManageVerb.UnequipItem ? r.SlotKind : null
            });
            Bump();
            return Okay("Change queued.");
        }
    }
}

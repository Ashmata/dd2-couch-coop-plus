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
    /// Orders (skills, targets, pass) and group decisions (votes, ready checks).
    /// Part of <see cref="CoopHub"/> (Coop/CoopHub.cs).
    /// </summary>
    public sealed partial class CoopHub
    {
        // ------------------------------------------------------------ orders

        private void Act(Conn c, Dictionary<string, string> m)
        {
            string id, kind, skill;
            m.TryGetValue("id", out id);
            m.TryGetValue("kind", out kind);
            m.TryGetValue("skill", out skill);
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
            ulong v;
            uint hero, target = 0;
            bool hasTarget = m.ContainsKey("target") && m["target"] != "null";
            if (!TryWhole(m, "v", out v) || !TryId(m, "hero", out hero) || (kind != "skill" && kind != "pass") ||
                (kind == "skill" && (string.IsNullOrEmpty(skill) || skill.Length > 128 || (hasTarget && !TryId(m, "target", out target)))))
            {
                SendResult(c, id, "badRequest", "Malformed request.", false);
                return;
            }

            var req = new ActionRequest
            {
                Seat = c.Seat, ActionId = id, BasedOnVersion = v, HeroId = hero,
                Kind = kind == "pass" ? ActionKind.HeroPass : ActionKind.HeroSkill
            };
            if (kind == "skill") { req.SkillId = skill; req.TargetId = hasTarget ? target : (uint?)null; }

            ActionResult r = _session.Submit(req);
            string code = CodeName(r.Code), message = r.Message;
            if (!r.Ok && !r.Duplicate) _log("seat " + c.Seat + " order for " + hero + " (" + kind + ") not taken: " + code + ", " + message);

            // A repeated id needs no memory here: the core amends its stored answer when the game refuses.
            if (r.Instruction != null)
            {
                string refusal = Execute(r.Instruction);
                if (refusal != null)
                {
                    code = "failed";
                    message = "The game refused that order: " + refusal;
                }
            }
            SendResult(c, id, code, message, r.Duplicate);
        }

        /// <summary>Performs the instruction in the game, exactly once. Returns null on success, else why the game refused.</summary>
        private string Execute(Instruction ins)
        {
            string error = null;
            bool ok;
            ActorSnapshot hero = _tracker.Snapshot.FindActor(ins.HeroId);
            string heroName = hero == null ? "Hero " + ins.HeroId : CoopView.HeroName(hero);
            SkillMeta meta = ins.Pass ? null : _tracker.MetaOf(ins.SkillId);
            try
            {
                if (ins.Pass) ok = _game.TryPass(ins.HeroId, out error);
                else if (!ins.TargetId.HasValue) { ok = false; error = "no target given"; }
                else ok = _game.TryUseSkill(ins.HeroId, ins.SkillId, ins.TargetId.Value, out error);
            }
            catch (Exception e)
            {
                ok = false;
                error = e.GetType().Name + " " + e.Message;
            }

            string what = ins.Pass ? "pass" : "'" + ins.SkillId + "' -> " + ins.TargetId;
            if (!ok)
            {
                if (string.IsNullOrEmpty(error)) error = "no reason given";
                _log("seat " + ins.ActingSeat + " order for " + ins.HeroId + " (" + what + ") REFUSED by the game: " + error);
                _session.CompleteHeroAction(false, "The game refused that order: " + error);
                _pollRequested = true;
                return error;
            }
            _log("seat " + ins.ActingSeat + " order for " + ins.HeroId + " (" + what + ") sent to the game");
            if (ins.Pass || !HitsLogged) _session.AddNotice(ins.Pass ? heroName + " passed" : heroName + " used " + (meta == null ? ins.SkillId : meta.Name));
            _tracker.NoteExecuted(_clock.NowMs);
            _pollRequested = true;
            return null;
        }

        // ------------------------------------------------------------ group decisions

        /// <summary>vote / ready / decline / propose: one answer each, through the core so a re-sent id changes nothing.</summary>
        private void Decide(Conn c, string type, Dictionary<string, string> m)
        {
            string id, decision, option, kind, ready;
            m.TryGetValue("id", out id);
            m.TryGetValue("decision", out decision);
            m.TryGetValue("option", out option);
            m.TryGetValue("kind", out kind);
            m.TryGetValue("ready", out ready);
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
            if (_director == null)
            {
                SendResult(c, id, "nothingToDecide", "Nothing is being decided right now.", false);
                return;
            }
            ulong v = 0;
            bool shapeOk = type == "propose"
                ? kind != null && kind.Length <= 32
                : TryWhole(m, "v", out v) && decision != null && decision.Length <= 32 &&
                  (type != "vote" || (option != null && option.Length <= 64)) && (type != "ready" || ready == "true" || ready == "false");
            if (!shapeOk)
            {
                SendResult(c, id, "badRequest", "Malformed request.", false);
                return;
            }
            ActionResult r;
            switch (type)
            {
                case "vote": r = _director.OnVote(c.Seat, id, v, decision, option); break;
                case "ready": r = _director.OnReady(c.Seat, id, v, decision, ready == "true"); break;
                case "decline": r = _director.OnDecline(c.Seat, id, v, decision); break;
                default: r = _director.OnPropose(c.Seat, id, kind); break;
            }
            _log("seat " + c.Seat + " " + type + " " + (type == "propose" ? kind : decision + (type == "vote" ? " option " + option : type == "ready" ? " " + ready : "")) +
                 " -> " + CodeName(r.Code) + (r.Duplicate ? " (repeat)" : ""));
            // Everyone sees the new picks before the sender hears "ok", as with management.
            BroadcastViews();
            SendResult(c, id, CodeName(r.Code), r.Message, r.Duplicate);
        }
    }
}

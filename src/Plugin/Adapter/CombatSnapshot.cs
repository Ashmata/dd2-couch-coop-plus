using System.Collections.Generic;
using System.Text;

namespace Dd2CouchCoopPlus.Plugin.Adapter
{
    /// <summary>Plain read model of one fight at one moment. Holds no game types, so it is safe to hand to other layers.</summary>
    public sealed class CombatSnapshot
    {
        public bool InCombat;
        public string GameMode;
        public string BattleState;
        public bool IsSelectState;
        public int Round = -1;
        public int Turn = -1;
        public uint CurrentActorId;
        public bool CurrentActorIsPlayerControlled;
        /// <summary>Game says a skill animation is still playing (null = could not read).</summary>
        public bool? IsPresenting;
        public bool? IsInFreeAction;
        /// <summary>The game's own "battle running" flag, kept as evidence next to InCombat.</summary>
        public bool? IsBattleRunning;
        public List<ActorSnapshot> Actors = new List<ActorSnapshot>();
        public List<uint> TurnOrderIds = new List<uint>();
        /// <summary>Every skill entry the game lists for the current actor. Only filled on a player hero's select state.</summary>
        public List<SkillSnapshot> Skills = new List<SkillSnapshot>();
        /// <summary>Non-fatal problems hit while reading (a field left at its default).</summary>
        public List<string> Warnings = new List<string>();

        public ActorSnapshot FindActor(uint id)
        {
            for (int i = 0; i < Actors.Count; i++) if (Actors[i].Id == id) return Actors[i];
            return null;
        }

        public List<string> ToLines()
        {
            var lines = new List<string>();
            lines.Add($"snapshot inCombat={InCombat} gameMode={GameMode ?? "?"} state={BattleState ?? "?"} select={IsSelectState} round={Round} turn={Turn} " +
                      $"currentActor={CurrentActorId} playerControlled={CurrentActorIsPlayerControlled} presenting={Show(IsPresenting)} freeAction={Show(IsInFreeAction)} battleRunning={Show(IsBattleRunning)}");
            foreach (var a in Actors) lines.Add("  actor " + a);
            lines.Add("  turnOrder " + (TurnOrderIds.Count == 0 ? "(none)" : string.Join(",", TurnOrderIds)));
            if (Skills.Count == 0) lines.Add("  skills (none listed: not a player hero's select state, or the game listed nothing)");
            for (int i = 0; i < Skills.Count; i++) lines.Add($"  skill[{i}] {Skills[i]}");
            foreach (var w in Warnings) lines.Add("  warning " + w);
            return lines;
        }

        private static string Show(bool? b) => b.HasValue ? b.Value.ToString() : "?";
    }

    public sealed class ActorSnapshot
    {
        public uint Id;
        public string DataId;
        public string ClassName;
        public string Name;
        public int Team = -1;
        public int Position = -1;
        public int Rank = -1;
        /// <summary>How many ranks it stands on.</summary>
        public int Size = 1;
        public bool Alive;
        public float Hp;
        public float HpMax;
        /// <summary>Null when the actor has no stress bar (monsters).</summary>
        public float? Stress;
        public bool InParty;
        /// <summary>Game controller kind: INPUT means a human picks the action.</summary>
        public string Controller;

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append("id=").Append(Id).Append(" dataId=").Append(DataId ?? "?").Append(" class=\"").Append(ClassName ?? "?").Append('"');
            if (!string.IsNullOrEmpty(Name)) sb.Append(" name=\"").Append(Name).Append('"');
            sb.Append(" team=").Append(Team).Append(" pos=").Append(Position).Append(" rank=").Append(Rank)
              .Append(" alive=").Append(Alive).Append(" hp=").Append(Hp.ToString("0.#")).Append('/').Append(HpMax.ToString("0.#"));
            if (Stress.HasValue) sb.Append(" stress=").Append(Stress.Value.ToString("0.#"));
            sb.Append(" inParty=").Append(InParty).Append(" controller=").Append(Controller ?? "?");
            return sb.ToString();
        }
    }

    public sealed class SkillSnapshot
    {
        public string SkillId;
        public string DisplayName;
        /// <summary>The game marks this entry usable right now.</summary>
        public bool Valid;
        public string Validity;
        public bool Forced;
        public bool IsPass;
        public bool IsMove;
        public bool IsCombatItem;
        public List<uint> TargetIds = new List<uint>();

        /// <summary>Usable right now with at least one target.</summary>
        public bool IsLegal => Valid && TargetIds.Count > 0;

        public override string ToString()
        {
            string kind = IsPass ? "PASS" : IsMove ? "MOVE" : IsCombatItem ? "ITEM" : "skill";
            return $"id={SkillId} name=\"{DisplayName ?? "?"}\" kind={kind} valid={Valid} validity={Validity ?? "?"} forced={Forced} " +
                   $"targets=[{string.Join(",", TargetIds)}]";
        }
    }
}

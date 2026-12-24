using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.CombatDetail;
using Dd2CouchCoopPlus.Plugin.Icons;
using Dd2CouchCoopPlus.Plugin.InputGuard;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    /// <summary>The real game behind <see cref="IGameDetail"/>. Main thread only.</summary>
    internal sealed class GameDetailAdapter : IGameDetail
    {
        private int _slow;

        public bool TryReadAll(out List<ActorDetail> details)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool ok = GameCombatDetailApi.TryReadMarks(out details);
            double ms = watch.Elapsed.TotalMilliseconds;
            if (ms > 4.0 && _slow++ < 5) Plugin.Log?.LogWarning("[Dd2CouchCoopPlus][coop] SLOW token read " + ms.ToString("0.0") + " ms (warning " + _slow + " of 5)");
            if (!ok || details == null) return false;
            var wants = new List<string>();
            foreach (ActorDetail d in details)
            {
                foreach (TokenLine t in d.Tokens) wants.Add(CombatLook.IconId("token_" + t.Id));
                foreach (DotLine t in d.Dots) wants.Add(CombatLook.IconId("dot_" + t.Kind));
            }
            IconHarvester.RequestUi(wants);
            return true;
        }

        public bool TryReadOne(uint id, out ActorDetail detail)
        {
            string error;
            return GameCombatDetailApi.TryReadActorDetail(id, out detail, out error) && detail != null;
        }

        public bool TryPreview(uint actor, string skill, uint target, out SkillPreview preview)
        {
            string error;
            return GameCombatDetailApi.TryPreview(actor, skill, target, out preview, out error) && preview != null;
        }

        public bool TryMoveEffects(uint actor, List<string> skills, out List<MoveEffect> effects)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (!GameCombatDetailApi.TryReadMoveEffects(actor, skills, out effects)) return false;
            double ms = watch.Elapsed.TotalMilliseconds;
            if (ms > 8.0 && _slow++ < 5) Plugin.Log?.LogWarning("[Dd2CouchCoopPlus][coop] SLOW read of what the moves could add " + ms.ToString("0.0") + " ms (warning " + _slow + " of 5)");
            var wants = new List<string>();
            foreach (MoveEffect e in effects) wants.Add(CombatLook.IconId(e.Icon));
            IconHarvester.RequestUi(wants);
            return true;
        }

        public string Selected(uint actor) { return GameCombatApi.SelectedSkill(actor); }

        public bool TryHover(uint target, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameCombatApi.TryHoverActor(target, out error);
        }

        public bool TryHighlight(uint actor, string skill, out string error)
        {
            using (NativeInputGuard.Trusted()) return GameCombatApi.TryHighlightSkill(actor, skill, out error);
        }
    }
}

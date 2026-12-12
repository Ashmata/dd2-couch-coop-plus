using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.InputGuard
{
    /// <summary>
    /// Plain words for the group-vote controls the guard could not hook (a game update moved or renamed them).
    /// There the host's click goes straight to the game, past the vote, so the F8 panel has to say so.
    /// No game types: the tests compile this file too.
    /// </summary>
    public static class VoteGaps
    {
        public const string Start = "Group votes are off for: ";
        public const string End = ". The host's click decides there. Update the mod.";

        /// <param name="missing">Patch targets not found, as the guard lists them: "RoadIndicatorUIBhv.OnClick", with or without " (patch failed)".</param>
        /// <param name="unread">Controls that were hooked but whose option could not be read (the guard's NoOption names).</param>
        /// <returns>One sentence, or null when nothing is missing.</returns>
        public static string Line(IEnumerable<string> missing, IEnumerable<string> unread)
        {
            var what = new List<string>();
            if (missing != null) foreach (string m in missing) Add(what, Words(m));
            if (unread != null) foreach (string u in unread) Add(what, Words(u));
            return what.Count == 0 ? null : Start + string.Join(", ", what.ToArray()) + End;
        }

        private static void Add(List<string> list, string words)
        {
            if (words != null && !list.Contains(words)) list.Add(words);
        }

        private static string Words(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith("RoadIndicatorUIBhv") || name == "road sign") return "road forks";
            if (name.StartsWith("StoryChoiceButtonBhv")) return "choices at a stop";
            if (name.StartsWith("BiomeChoiceBhv") || name == "region card") return "the next region";
            if (name.StartsWith("InnPresentationBhv")) return "leaving the Inn";
            if (name.StartsWith("EmbarkUiBhv")) return "setting out";
            if (name.StartsWith("SelectBossOptionBhv") || name.StartsWith("BossSelectWidgetBhv") || name == "confession option") return "the expedition";
            if (name.StartsWith("DungeonConfirmationDialogBhv")) return "press on or leave in a Lair";
            if (name.StartsWith("ConfirmationDialogBhv")) return "the game's yes/no questions";
            if (name.StartsWith("BattleInfoUiBhv")) return "retreat";
            return "some of the game's buttons";
        }
    }
}

using System.Collections.Generic;
using Dd2CouchCoopPlus.Plugin.Coop;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>
    /// The game's own tutorial paragraphs (English, as its GetString hands them over: quotes and colours filled in),
    /// as a phone should read them. Reported 2026-12-15: stray square brackets on the phone around loot.
    /// </summary>
    public class TutorialTextTests
    {
        private const string Left = "<sprite name=\"icon-mouse-left\">", C = "<color=#EBC012>", E = "</color>";

        [Fact]
        public void Full_inventory_reads_without_scraps()
        {
            string game = "If the Stagecoach becomes full, you may wish to discard less important items. " + Left + C + "[DRAG]" + E +
                " the item off of the inventory window. Alternatively you can " + C + "[SHIFT-" + Left + "]" + E + " on the item.";
            Assert.Equal("If the Stagecoach becomes full, you may wish to discard less important items. “DRAG” the item off of the inventory window. " +
                "Alternatively you can “SHIFT-click” on the item.", TutorialText.ForPhones(game));
        }

        [Fact]
        public void A_key_hint_is_quoted_not_bracketed()
        {
            // The game has already put the key in: "[@{Inventory}]" arrives as "[I]".
            Assert.Equal("Your Stagecoach is limited in how many items it can carry. Press “I” to open the inventory.",
                TutorialText.ForPhones("Your Stagecoach is limited in how many items it can carry. Press " + C + "[I]" + E + " to open the inventory."));
            Assert.Equal("“MOUSE OVER” any stat to view a tooltip.", TutorialText.ForPhones(C + "[MOUSE OVER]" + E + " any stat to view a tooltip."));
            Assert.Equal("Press “Move” once", TutorialText.ForPhones("Press [@{Move:positive}] once"));
            Assert.Equal("“HOLD AcademicView_Hold” to look", TutorialText.ForPhones(C + "[HOLD @{AcademicView_Hold}]" + E + " to look"));
        }

        [Fact]
        public void The_mouse_picture_becomes_a_word()
        {
            Assert.Equal("“DRAG” or “DOUBLE click” hero portraits to assemble your party of four heroes.",
                TutorialText.ForPhones(Left + C + "[DRAG]" + E + " or " + C + "[DOUBLE " + Left + "]" + E + " hero portraits to assemble your party of four heroes."));
            Assert.Equal("Either way, click on the item/skill in the displayed skill bar. You may also use the number key “1-7”.",
                TutorialText.ForPhones("Either way, " + Left + " on the item/skill in the displayed skill bar. You may also use the number key " + C + "[1-7]" + E + "."));
            Assert.Equal("Click on a hero.", TutorialText.ForPhones(Left + " on a hero."));
            Assert.Equal("“HOLD Tab” or middle-click while “MOUSING OVER” heroes",
                TutorialText.ForPhones(C + "[HOLD Tab]" + E + " or <sprite name=\"icon-mouse-middle\">" + E + " while " + C + "[MOUSING OVER]" + E + " heroes"));
        }

        [Fact]
        public void A_real_game_picture_stays_a_picture_for_the_page()
        {
            var pictures = new List<string>();
            Assert.Equal("To upgrade, “HOLD” on the skill. This costs one mastery [icon_heropoints].",
                TutorialText.ForPhones("To upgrade, " + Left + C + "[HOLD]" + E + " on the skill. This costs one mastery <sprite name=\"icon_heropoints\">.", pictures));
            Assert.Equal(new[] { "icon_heropoints" }, pictures);
        }

        [Fact]
        public void A_controller_button_is_named_and_plain_text_is_untouched()
        {
            Assert.Equal("Press “buttonSouth” to open the inventory.", TutorialText.ForPhones("Press " + C + "[<sprite=\"Xbox\" name=\"buttonSouth\">]" + E + " to open the inventory."));
            Assert.Equal("Items cannot be sold anywhere, so throw away what you don't need.", TutorialText.ForPhones("Items cannot be sold anywhere, so throw away what you don't need."));
            Assert.Equal("", TutorialText.ForPhones(null));
        }
    }
}

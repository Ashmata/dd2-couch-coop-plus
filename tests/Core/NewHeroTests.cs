using Xunit;

namespace Dd2CouchCoopPlus.Core.Tests
{
    public class NewHeroTests
    {
        [Fact]
        public void First_look_at_the_party_changes_no_owner()
        {
            var t = new Table(withGuest: false);
            t.Join("Quinn");
            Assert.Empty(t.S.NoteParty(new uint[] { 1, 2, 3, 4 }));
            for (uint h = 1; h <= 4; h++) Assert.Equal(1, t.S.OwnerOf(h));
        }

        [Fact]
        public void Replacement_hero_goes_to_the_player_with_the_fewest_heroes()
        {
            var t = new Table();                               // Ash 10, 11; Quinn 20, 21
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.UnassignHero(21);                              // Quinn's hero died
            var given = t.S.NoteParty(new uint[] { 10, 11, 20, 30 });
            Assert.Equal(new uint[] { 30 }, given.ToArray());
            Assert.Equal(2, t.S.OwnerOf(30));
            Assert.Contains("A new hero goes to Quinn (fewest heroes)", t.S.GetViewFor(2).Notices.ConvertAll(n => n.Text));
        }

        [Fact]
        public void Tie_goes_to_the_host_as_before()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.UnassignHero(11);
            t.S.UnassignHero(21);                              // one hero each died: Ash 1, Quinn 1
            t.S.NoteParty(new uint[] { 10, 20, 31 });
            Assert.Equal(1, t.S.OwnerOf(31));
        }

        [Fact]
        public void Tie_between_guests_goes_to_the_lower_seat()
        {
            var t = new Table();
            t.Join("Mira");                                    // seat 3, no heroes
            t.Join("Rook");                                    // seat 4, no heroes
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.UnassignHero(11);
            t.S.NoteParty(new uint[] { 10, 20, 21, 40 });
            Assert.Equal(3, t.S.OwnerOf(40));
        }

        [Fact]
        public void Two_new_heroes_at_once_are_shared_out_one_at_a_time()
        {
            var t = new Table();
            t.Join("Mira");                                    // seat 3, no heroes
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.UnassignHero(11);
            t.S.UnassignHero(21);
            t.S.NoteParty(new uint[] { 10, 20, 50, 51 });      // Ash 1, Quinn 1, Mira 0
            Assert.Equal(3, t.S.OwnerOf(50));                  // Mira first
            Assert.Equal(1, t.S.OwnerOf(51));                  // then all tied at 1: host
        }

        [Fact]
        public void Away_guest_is_not_given_a_new_hero()
        {
            var t = new Table();
            t.S.UnassignHero(20);
            t.S.UnassignHero(21);                              // Quinn has none, but is away
            t.S.NoteParty(new uint[] { 10, 11 });
            t.S.MarkAway(2);
            t.S.NoteParty(new uint[] { 10, 11, 60 });
            Assert.Equal(1, t.S.OwnerOf(60));
        }

        [Fact]
        public void Hero_already_placed_keeps_its_owner_and_repeats_change_nothing()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.AssignHero(1, 70, 1);                          // the host placed it on purpose
            Assert.Empty(t.S.NoteParty(new uint[] { 10, 11, 20, 70 }));
            Assert.Equal(1, t.S.OwnerOf(70));
            var v = t.S.Version;
            Assert.Empty(t.S.NoteParty(new uint[] { 70, 20, 11, 10, 10 }));
            Assert.Equal(v, t.S.Version);
        }

        [Fact]
        public void A_whole_new_party_is_only_recorded()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            Assert.Empty(t.S.NoteParty(new uint[] { 90, 91, 92, 93 })); // new run: the hero pick decides, not this rule
            Assert.Equal(1, t.S.OwnerOf(90));
        }
    }
}

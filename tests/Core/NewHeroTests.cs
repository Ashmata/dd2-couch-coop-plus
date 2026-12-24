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
        public void Replacement_hero_goes_to_the_player_who_lost_one()
        {
            var t = new Table();                               // Ash 10, 11; Quinn 20, 21
            t.Join("Mira");                                    // seat 3, no heroes: the fewest, but she lost nobody
            t.S.HeroNames = h => h == 30 ? "Vann" : null;
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 11, 20 });          // Quinn's hero died
            Assert.Equal(new[] { 2 }, t.S.PickersFor(1).ToArray());
            var given = t.S.NoteParty(new uint[] { 10, 11, 20, 30 });
            Assert.Equal(new uint[] { 30 }, given.ToArray());
            Assert.Equal(2, t.S.OwnerOf(30));
            Assert.Contains("Vann joins Quinn", t.S.GetViewFor(2).Notices.ConvertAll(n => n.Text));
        }

        [Fact]
        public void Two_losses_are_made_up_for_oldest_first_and_a_pick_by_the_player_counts_first()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 20, 21 });          // Ash lost 11
            t.S.NoteParty(new uint[] { 10, 20 });              // then Quinn lost 21
            Assert.Equal(new[] { 1, 2 }, t.S.PickersFor(2).ToArray());
            t.S.PlaceNewHero(50, 2, "Odile");                      // Quinn was quicker
            Assert.Equal(new[] { 1 }, t.S.PickersFor(1).ToArray());
            Assert.Empty(t.S.NoteParty(new uint[] { 10, 20, 50 }));
            t.S.NoteParty(new uint[] { 10, 20, 50, 51 });      // picked on the PC
            Assert.Equal(2, t.S.OwnerOf(50));
            Assert.Equal(1, t.S.OwnerOf(51));
        }

        [Fact]
        public void The_host_picks_for_someone_away_who_can_ask_for_the_hero_later()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.MarkAway(2);
            Assert.Equal(new[] { 1 }, t.S.PickersFor(1).ToArray());
            t.S.PlaceNewHero(60, 1, "Odile");
            t.S.NoteParty(new uint[] { 10, 11, 20, 60 });
            Assert.Equal(1, t.S.OwnerOf(60));
            var before = Assert.Single(t.S.GetViewFor(2).HeroesBefore);
            Assert.Equal(60u, before.HeroId);
            Assert.Equal(2, before.Seat);
        }

        [Fact]
        public void A_loss_nobody_saw_is_for_anyone_and_an_old_one_does_not_count_twice()
        {
            var t = new Table();
            Assert.Equal(new[] { 0, 0 }, t.S.PickersFor(2).ToArray());
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });      // back: nothing was lost
            t.S.NoteParty(new uint[] { 10, 20, 21 });
            Assert.Equal(new[] { 1 }, t.S.PickersFor(1).ToArray());
        }

        [Fact]
        public void Someone_who_takes_an_open_place_leaves_the_known_loss_to_its_player()
        {
            var t = new Table();
            t.Join("Mira");                                    // seat 3
            t.S.NoteParty(new uint[] { 10, 11, 20 });          // one place was empty when the game started
            t.S.NoteParty(new uint[] { 10, 11 });              // then Quinn lost 20
            Assert.Equal(new[] { 2, 0 }, t.S.PickersFor(2).ToArray());
            t.S.NoteParty(new uint[] { 10, 11, 50 });          // seen in the party before the click is confirmed
            t.S.PlaceNewHero(50, 3, "Odile", 2);
            Assert.Equal(3, t.S.OwnerOf(50));
            Assert.Equal(new[] { 2 }, t.S.PickersFor(1).ToArray());
            t.S.PlaceNewHero(51, 2, "Junia", 1, 1);            // the host fills Quinn's place for Quinn
            Assert.Equal(2, t.S.OwnerOf(51));
            Assert.Contains("Ash chose Junia for Quinn", t.S.GetViewFor(1).Notices.ConvertAll(n => n.Text));
            Assert.Equal(new[] { 0 }, t.S.PickersFor(1).ToArray());
        }

        [Fact]
        public void With_nobody_to_make_up_for_the_fewest_heroes_decide()
        {
            var t = new Table();
            t.Join("Mira");                                    // seat 3, no heroes
            t.Join("Rook");                                    // seat 4, no heroes
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.NoteParty(new uint[] { 10, 11, 20, 40 });
            Assert.Equal(3, t.S.OwnerOf(40));
        }

        [Fact]
        public void A_chosen_hero_seen_in_the_party_first_still_makes_up_for_one_loss_only()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 20, 21 });          // Ash lost 11
            t.S.NoteParty(new uint[] { 10, 20 });              // then Quinn lost 21
            t.S.NoteParty(new uint[] { 10, 20, 50 });          // Quinn's choice is seen before the click is confirmed
            t.S.PlaceNewHero(50, 2, "Odile");
            Assert.Equal(2, t.S.OwnerOf(50));
            Assert.Equal(new[] { 1 }, t.S.PickersFor(1).ToArray());
            t.S.NoteParty(new uint[] { 10, 20, 50, 51 });
            t.S.PlaceNewHero(51, 1, "Junia");
            Assert.Equal(1, t.S.OwnerOf(51));
        }

        [Fact]
        public void A_hero_chosen_by_a_player_who_was_removed_meanwhile_is_the_hosts()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.FreeSeat(1, 2);
            t.S.PlaceNewHero(50, 2, "Odile");
            Assert.Equal(1, t.S.OwnerOf(50));
            Assert.True(t.S.CanAct(1, 50));
        }

        [Fact]
        public void A_new_expedition_starts_with_no_losses()
        {
            var t = new Table();
            t.S.NoteParty(new uint[] { 10, 11, 20, 21 });
            t.S.NoteParty(new uint[] { 10, 11, 20 });
            t.S.NewExpedition();
            t.S.NoteParty(new uint[] { 10, 11, 80, 81 });
            Assert.Equal(new[] { 0 }, t.S.PickersFor(1).ToArray());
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

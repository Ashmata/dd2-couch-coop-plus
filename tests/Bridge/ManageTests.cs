using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Icons;
using Xunit;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    /// <summary>Protocol version 2: character sheets, the shared bag and the "manage" message.</summary>
    public class ManageViewTests
    {
        private static Rig OnTheRoad() { return new Rig(party: new FakeParty()); }

        private static JsonElement Hero(JsonElement view, uint id)
        {
            return view.GetProperty("heroes").EnumerateArray().First(h => h.GetProperty("id").GetUInt32() == id);
        }

        [Fact]
        public void View_has_manage_bag_and_sheets_with_the_protocol_field_names()
        {
            var r = OnTheRoad();
            var v = r.View(Rig.GuestConn);

            var manage = v.GetProperty("manage");
            Assert.True(manage.GetProperty("open").GetBoolean());
            Assert.Equal(JsonValueKind.Null, manage.GetProperty("why").ValueKind);
            Assert.Equal(r.S.ManageVersion, manage.GetProperty("v").GetUInt64());
            Assert.True(manage.GetProperty("itemsOpen").GetBoolean());

            var bag = v.GetProperty("bag");
            Assert.Equal(12, bag.GetProperty("slots").GetInt32());
            Assert.Equal(3, bag.GetProperty("used").GetInt32());
            var cur = bag.GetProperty("currencies")[0];
            Assert.Equal("relics", cur.GetProperty("id").GetString());
            Assert.Equal("Relics", cur.GetProperty("name").GetString());
            Assert.Equal(34, cur.GetProperty("amount").GetInt32());

            var items = bag.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(3, items.Count);
            var stone = items[0];
            Assert.Equal(Road.StoneKey, stone.GetProperty("key").GetString());
            Assert.Equal("trinket_sharpening_stone", stone.GetProperty("id").GetString());
            Assert.Equal("Sharpening Stone", stone.GetProperty("name").GetString());
            Assert.Equal("+10% damage", stone.GetProperty("desc").GetString());
            Assert.Equal("trinket", stone.GetProperty("kind").GetString());
            Assert.Equal(1, stone.GetProperty("qty").GetInt32());
            Assert.Equal(new uint[] { 271, 274 }, stone.GetProperty("usableBy").EnumerateArray().Select(e => e.GetUInt32()).ToArray());
            // A combat item nobody can use still carries an (empty) array; other kinds carry none.
            Assert.Equal(0, items[1].GetProperty("usableBy").GetArrayLength());
            Assert.Equal("combat", items[1].GetProperty("kind").GetString());
            Assert.Equal(3, items[1].GetProperty("qty").GetInt32());
            Assert.False(items[2].TryGetProperty("usableBy", out _));
            Assert.Equal("inn", items[2].GetProperty("kind").GetString());

            var sheet = Hero(v, Fight.Vann).GetProperty("sheet");
            Assert.Equal("Sharpshot", sheet.GetProperty("path").GetString());
            Assert.Equal("Speed", sheet.GetProperty("stats")[0].GetProperty("label").GetString());
            Assert.Equal("5", sheet.GetProperty("stats")[0].GetProperty("value").GetString());
            var quirk = sheet.GetProperty("quirks")[0];
            Assert.Equal("Hard Noggin", quirk.GetProperty("name").GetString());
            Assert.True(quirk.GetProperty("good").GetBoolean());
            Assert.Equal("+10% stun resist", quirk.GetProperty("desc").GetString()); // markup stripped, spaces collapsed
            var bond = sheet.GetProperty("bonds")[0];                                 // the game's R page
            Assert.Equal(Fight.Dismas, bond.GetProperty("hero").GetUInt32());
            Assert.Equal("Friendly", bond.GetProperty("label").GetString());
            Assert.Equal("Friendly: Possible.\n33% Base", bond.GetProperty("desc").GetString());
            Assert.Equal((1, 15, 20, false), (bond.GetProperty("tone").GetInt32(), bond.GetProperty("score").GetInt32(), bond.GetProperty("max").GetInt32(), bond.GetProperty("formed").GetBoolean()));
            Assert.False(Hero(v, Fight.Dismas).GetProperty("sheet").TryGetProperty("bonds", out _)); // nothing known: nothing sent
            Assert.Equal(5, sheet.GetProperty("skillSlots").GetInt32());
            var skills = sheet.GetProperty("skills").EnumerateArray().ToList();
            Assert.Equal(new[] { "slice", "riposte", "fixed" }, skills.Select(s => s.GetProperty("id").GetString()).ToArray());
            Assert.Equal("Wicked Slice", skills[0].GetProperty("name").GetString());
            Assert.True(skills[0].GetProperty("equipped").GetBoolean());
            Assert.False(skills[0].GetProperty("mastered").GetBoolean());
            Assert.False(skills[0].GetProperty("locked").GetBoolean());
            Assert.Equal("Cuts deep", skills[0].GetProperty("desc").GetString());
            Assert.True(skills[1].GetProperty("mastered").GetBoolean());
            Assert.Equal(300, skills[1].GetProperty("desc").GetString().Length); // capped
            Assert.True(skills[2].GetProperty("locked").GetBoolean());
            Assert.Equal(2, sheet.GetProperty("trinketSlots").GetInt32());
            var trinkets = sheet.GetProperty("trinkets");
            Assert.Equal(2, trinkets.GetArrayLength());
            Assert.Equal("t0:trinket_old_ring", trinkets[0].GetProperty("key").GetString());
            Assert.Equal("trinket_old_ring", trinkets[0].GetProperty("id").GetString());
            Assert.Equal("Old Ring", trinkets[0].GetProperty("name").GetString());
            Assert.Equal("A ring", trinkets[0].GetProperty("desc").GetString());
            Assert.Equal(JsonValueKind.Null, trinkets[1].ValueKind);
            Assert.Equal(JsonValueKind.Null, sheet.GetProperty("combatItem").ValueKind);

            // Every seat gets every sheet.
            Assert.Equal(4, r.View(Rig.HostConn).GetProperty("heroes").EnumerateArray().Count(h => h.TryGetProperty("sheet", out _)));
        }

        [Fact]
        public void Heroes_appear_outside_a_fight_with_owners_hp_stress_and_rank()
        {
            var r = OnTheRoad();
            var v = r.View(Rig.GuestConn);
            Assert.False(v.GetProperty("inCombat").GetBoolean());
            Assert.Equal("idle", v.GetProperty("turn").GetProperty("phase").GetString());
            var heroes = v.GetProperty("heroes").EnumerateArray().ToList();
            Assert.Equal(new uint[] { 269, 271, 274, 276 }, heroes.Select(h => h.GetProperty("id").GetUInt32()).ToArray());
            Assert.Equal(new[] { 1, 2, 3, 4 }, heroes.Select(h => h.GetProperty("rank").GetInt32()).ToArray());
            var vann = heroes[1];
            Assert.Equal(2, vann.GetProperty("owner").GetInt32());
            Assert.Equal(1, heroes[0].GetProperty("owner").GetInt32());
            Assert.Equal("Vann", vann.GetProperty("name").GetString());
            Assert.Equal("Man-at-Arms", vann.GetProperty("cls").GetString());
            Assert.Equal(30, vann.GetProperty("hp").GetInt32());
            Assert.Equal(35, vann.GetProperty("hpMax").GetInt32());
            Assert.Equal(2, vann.GetProperty("stress").GetInt32());
            Assert.True(vann.GetProperty("alive").GetBoolean());
        }

        [Fact]
        public void In_a_fight_the_fight_wins_for_hp_and_rank_and_the_sheet_rides_along()
        {
            var r = OnTheRoad();
            var fight = Fight.Select(Fight.Dismas);
            fight.FindActor(Fight.Vann).Hp = 11;
            r.Show(fight);
            var v = r.View(Rig.GuestConn);
            var heroes = v.GetProperty("heroes").EnumerateArray().ToList();
            Assert.Equal(4, heroes.Count); // one row per hero id, not two
            var vann = Hero(v, Fight.Vann);
            Assert.Equal(11, vann.GetProperty("hp").GetInt32());
            Assert.Equal(0, vann.GetProperty("stress").GetInt32());
            Assert.Equal("slice", vann.GetProperty("sheet").GetProperty("skills")[0].GetProperty("id").GetString());
            var manage = v.GetProperty("manage");
            Assert.False(manage.GetProperty("open").GetBoolean());
            Assert.Equal("In a fight", manage.GetProperty("why").GetString());
        }

        [Fact]
        public void A_dead_hero_still_has_a_sheet()
        {
            var party = new FakeParty();
            party.Snap.FindHero(Fight.Vann).Alive = false;
            var r = new Rig(party: party);
            var vann = Hero(r.View(Rig.GuestConn), Fight.Vann);
            Assert.False(vann.GetProperty("alive").GetBoolean());
            Assert.True(vann.TryGetProperty("sheet", out _));
        }

        [Fact]
        public void Without_party_access_the_view_is_plain_version_1()
        {
            var r = new Rig();
            r.Show(Fight.Select(Fight.Vann));
            var v = r.View(Rig.GuestConn);
            Assert.False(v.TryGetProperty("manage", out _));
            Assert.False(v.TryGetProperty("bag", out _));
            Assert.All(v.GetProperty("heroes").EnumerateArray(), h => Assert.False(h.TryGetProperty("sheet", out _)));
        }

        [Fact]
        public void Management_does_not_flap_and_manage_v_changes_only_when_it_opens()
        {
            var r = OnTheRoad();
            ulong version = r.S.Version, mv = r.ManageV(Rig.GuestConn);
            int reads = r.Party.Reads;
            r.Net.Clear();
            for (int i = 0; i < 5; i++) r.Step(1000);
            Assert.Equal(version, r.S.Version);
            Assert.Equal(reads + 5, r.Party.Reads); // once a second outside a fight
            Assert.Empty(r.Net.For(Rig.GuestConn, "view"));

            r.Show(Fight.Busy(Fight.EnemyA));
            Assert.Equal(mv, r.ManageV(Rig.GuestConn));
            reads = r.Party.Reads;
            for (int i = 0; i < 30; i++) r.Step(200); // 6 s of fight
            Assert.Equal(reads + 2, r.Party.Reads);   // every 3 s in a fight

            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            Assert.True(r.View(Rig.GuestConn).GetProperty("manage").GetProperty("open").GetBoolean());
            Assert.True(r.ManageV(Rig.GuestConn) > mv);
        }

        [Fact]
        public void The_game_saying_closed_closes_management_with_its_sentence()
        {
            var party = new FakeParty();
            party.Snap.ManageOpen = party.Snap.SkillsOpen = party.Snap.ItemsOpen = false;
            party.Snap.ManageWhy = "Not available right now (game mode LOOT)";
            var r = new Rig(party: party);
            var manage = r.View(Rig.GuestConn).GetProperty("manage");
            Assert.False(manage.GetProperty("open").GetBoolean());
            Assert.Equal("Not available right now (game mode LOOT)", manage.GetProperty("why").GetString());
            var res = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte");
            Assert.Equal("nothingToDecide", Rig.Code(res));
            Assert.Equal("Not available right now (game mode LOOT)", res.GetProperty("message").GetString());
        }

        [Fact]
        public void A_failed_party_read_keeps_the_picture_but_closes_management()
        {
            var r = OnTheRoad();
            r.Party.ReadFails = true;
            r.Step(1000);
            var v = r.View(Rig.GuestConn);
            Assert.False(v.GetProperty("manage").GetProperty("open").GetBoolean());
            Assert.Equal(4, v.GetProperty("heroes").GetArrayLength());
            r.Party.ReadFails = false;
            r.Step(1000);
            Assert.True(r.View(Rig.GuestConn).GetProperty("manage").GetProperty("open").GetBoolean());
        }

        [Fact]
        public void A_change_made_on_the_hosts_own_screen_reaches_the_controllers()
        {
            var r = OnTheRoad();
            ulong v0 = r.View(Rig.GuestConn).GetProperty("v").GetUInt64();
            r.Net.Clear();
            r.Party.Snap.FindHero(Fight.Dismas).Skills[1].Equipped = true; // the host clicked in the native sheet
            r.Step(1000);
            var v = r.View(Rig.GuestConn);
            Assert.True(v.GetProperty("v").GetUInt64() > v0);
            Assert.True(Hero(v, Fight.Dismas).GetProperty("sheet").GetProperty("skills")[1].GetProperty("equipped").GetBoolean());
        }

        [Fact]
        public void Icons_are_present_only_when_the_store_has_them()
        {
            var r = OnTheRoad();
            var store = new IconStore();
            r.Hub.Icons = store;
            r.Step(1000);
            var v = r.View(Rig.GuestConn);
            Assert.False(v.GetProperty("bag").GetProperty("items")[0].TryGetProperty("icon", out _));
            Assert.False(v.GetProperty("bag").GetProperty("currencies")[0].TryGetProperty("icon", out _));
            Assert.False(Hero(v, Fight.Vann).GetProperty("sheet").GetProperty("skills")[0].TryGetProperty("icon", out _));

            var png = new byte[] { 1, 2, 3 };
            Assert.True(store.Put("item/trinket_sharpening_stone", png));
            Assert.True(store.Put("item/relics", png));
            Assert.True(store.Put("item/trinket_old_ring", png));
            Assert.True(store.Put("skill/slice", png));
            Assert.True(store.Put("hero/highwayman", png)); // data id "Highwayman" is lowercased like every icon name
            r.Net.Clear();
            r.Hub.Pump();
            v = r.View(Rig.GuestConn); // a new icon alone makes a new view
            var items = v.GetProperty("bag").GetProperty("items");
            Assert.Equal("/icon/item/trinket_sharpening_stone.png", items[0].GetProperty("icon").GetString());
            Assert.False(items[1].TryGetProperty("icon", out _));
            Assert.Equal("/icon/item/relics.png", v.GetProperty("bag").GetProperty("currencies")[0].GetProperty("icon").GetString());
            var sheet = Hero(v, Fight.Vann).GetProperty("sheet");
            Assert.Equal("/icon/skill/slice.png", sheet.GetProperty("skills")[0].GetProperty("icon").GetString());
            Assert.False(sheet.GetProperty("skills")[1].TryGetProperty("icon", out _));
            Assert.Equal("/icon/item/trinket_old_ring.png", sheet.GetProperty("trinkets")[0].GetProperty("icon").GetString());
            Assert.Equal("/icon/hero/highwayman.png", Hero(v, Fight.Dismas).GetProperty("icon").GetString());
        }

        [Fact]
        public void Icon_feed_outside_a_fight_lists_one_heros_sheet_skills_until_they_are_all_stored()
        {
            var r = OnTheRoad();
            Assert.Same(r.Hub.Tracker.Snapshot, r.Hub.IconFeed()); // no icon store: nothing to collect

            var store = new IconStore();
            r.Hub.Icons = store;
            var feed = r.Hub.IconFeed();
            Assert.True(feed.InCombat && feed.IsSelectState && feed.CurrentActorIsPlayerControlled);
            Assert.Equal(new[] { "slice", "riposte", "fixed" }, feed.Skills.Select(s => s.SkillId).ToArray());
            Assert.Equal(4, feed.Actors.Count);
            Assert.Contains(feed.Actors, a => a.Id == feed.CurrentActorId && a.DataId != null);
            Assert.Same(feed, r.Hub.IconFeed()); // same object until something changes
            Assert.False(r.Hub.Tracker.Snapshot.InCombat); // the made-up picture never reaches the turn tracker

            foreach (string id in new[] { "slice", "riposte", "fixed" }) store.Put("skill/" + id, new byte[] { 1 });
            Assert.Same(r.Hub.Tracker.Snapshot, r.Hub.IconFeed());

            store = new IconStore();
            r.Hub.Icons = store;
            r.Show(Fight.Select(Fight.Vann));
            Assert.Same(r.Hub.Tracker.Snapshot, r.Hub.IconFeed()); // in a fight: the fight itself
        }

        private static FakeParty Heavy(int spareSkills, int bagItems)
        {
            var party = new FakeParty();
            string longText = new string('d', 300);
            foreach (HeroSheet h in party.Snap.Heroes)
                for (int i = 0; i < spareSkills; i++)
                    h.Skills.Add(new SheetSkill { Id = "spare" + i, Name = "Spare " + i, Equipped = false, Description = longText });
            for (int i = 0; i < bagItems; i++)
                party.Snap.Bag.Items.Add(new ItemLine { Key = (10 + i) + ":junk" + i, Slot = 10 + i, Id = "junk" + i, Name = "Junk " + i, Description = longText, Kind = "other", Quantity = 1 });
            return party;
        }

        [Fact]
        public void An_oversized_view_first_loses_spare_skill_descriptions()
        {
            var r = new Rig(party: Heavy(spareSkills: 45, bagItems: 10));
            string json = r.Hub.BuildViewJson(2);
            Assert.True(Encoding.UTF8.GetByteCount(json) <= CoopHub.MaxViewBytes);
            var v = JsonDocument.Parse(json).RootElement;
            var skills = Hero(v, Fight.Vann).GetProperty("sheet").GetProperty("skills").EnumerateArray().ToList();
            Assert.Equal("Cuts deep", skills[0].GetProperty("desc").GetString());         // equipped: kept
            Assert.Equal("", skills.Last().GetProperty("desc").GetString());              // spare: emptied
            Assert.Equal(48, skills.Count);                                               // nothing else removed
            Assert.Equal(300, v.GetProperty("bag").GetProperty("items").EnumerateArray().Last().GetProperty("desc").GetString().Length);
            Assert.Single(r.Log.Where(l => l.Contains("left out")));
            r.Step(1000);
            r.Hub.BuildViewJson(1);
            Assert.Single(r.Log.Where(l => l.Contains("left out"))); // logged once
        }

        [Fact]
        public void A_still_oversized_view_then_loses_bag_descriptions()
        {
            var r = new Rig(party: Heavy(spareSkills: 2, bagItems: 220));
            string json = r.Hub.BuildViewJson(2);
            Assert.True(Encoding.UTF8.GetByteCount(json) <= CoopHub.MaxViewBytes);
            var v = JsonDocument.Parse(json).RootElement;
            var items = v.GetProperty("bag").GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(223, items.Count);
            Assert.All(items, i => Assert.Equal("", i.GetProperty("desc").GetString()));
            Assert.Equal("Cuts deep", Hero(v, Fight.Vann).GetProperty("sheet").GetProperty("skills")[0].GetProperty("desc").GetString());
        }

        [Fact]
        public void A_normal_view_keeps_every_description()
        {
            var r = OnTheRoad();
            Assert.Equal(300, Hero(r.View(Rig.GuestConn), Fight.Vann).GetProperty("sheet").GetProperty("skills")[1].GetProperty("desc").GetString().Length);
            Assert.DoesNotContain(r.Log, l => l.Contains("left out"));
        }

        [Fact]
        public void Host_panel_shows_the_party_before_any_fight_and_the_management_line()
        {
            var r = OnTheRoad();
            var p = r.Hub.Panel;
            Assert.Equal(4, p.Party.Count);
            Assert.Equal("2/5 skills · Old Ring", p.Party[1].Detail);
            Assert.Equal("Quinn", p.Party[1].OwnerName);
            Assert.Equal("Management: open", p.ManageLine);
            r.Show(Fight.Busy(Fight.EnemyA));
            Assert.Equal("Management: closed (In a fight)", r.Hub.Panel.ManageLine);
            Assert.Null(new Rig().Hub.Panel.ManageLine);
        }
    }

    public class ManageRequestTests
    {
        private static Rig OnTheRoad() { return new Rig(party: new FakeParty()); }

        /// <summary>Position of the newest message of that type for the connection in everything sent.</summary>
        private static int LastIndex(Rig r, int conn, string type)
        {
            for (int i = r.Net.Sent.Count - 1; i >= 0; i--)
                if (r.Net.Sent[i].Key == conn && JsonDocument.Parse(r.Net.Sent[i].Value).RootElement.GetProperty("type").GetString() == type) return i;
            return -1;
        }

        [Fact]
        public void Equip_skill_calls_the_game_once_then_view_then_ok_and_a_notice()
        {
            var r = OnTheRoad();
            r.Party.OnChange = c => r.Party.Snap.FindHero(Fight.Vann).Skills[1].Equipped = true;
            var res = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "e1");

            Assert.Equal(new[] { "skill 271 riposte on" }, r.Party.Calls.ToArray());
            Assert.Equal("ok", Rig.Code(res));
            Assert.False(res.GetProperty("duplicate").GetBoolean());
            Assert.Equal(1, r.ResultCount(Rig.GuestConn, "e1"));
            const string notice = "Quinn switched Vann's skills: +Duelist's Advance";
            Assert.Equal(notice, res.GetProperty("message").GetString());
            Assert.True(r.HasNotice(Rig.GuestConn, notice));
            Assert.True(r.HasNotice(Rig.HostConn, notice));
            var vann = r.View(Rig.GuestConn).GetProperty("heroes").EnumerateArray().First(h => h.GetProperty("id").GetUInt32() == Fight.Vann);
            Assert.True(vann.GetProperty("sheet").GetProperty("skills")[1].GetProperty("equipped").GetBoolean());
            // The new state is on the page before the answer.
            Assert.True(LastIndex(r, Rig.GuestConn, "view") < LastIndex(r, Rig.GuestConn, "result"));
            Assert.Empty(r.Net.For(Rig.HostConn, "result"));
            Assert.Null(r.S.GetViewFor(1).Manage.InFlight);
        }

        [Fact]
        public void Unequip_skill_calls_the_game_with_off()
        {
            var r = OnTheRoad();
            var res = r.Manage(Rig.GuestConn, "unequipSkill", Fight.Vann, skill: "slice");
            Assert.Equal("ok", Rig.Code(res));
            Assert.Equal(new[] { "skill 271 slice off" }, r.Party.Calls.ToArray());
            Assert.True(r.HasNotice(Rig.HostConn, "Quinn switched Vann's skills: -Wicked Slice"));
        }

        [Fact]
        public void Equip_item_passes_the_bag_key_and_the_trinket_slot()
        {
            var r = OnTheRoad();
            var res = r.Manage(Rig.GuestConn, "equipItem", Fight.Vann, item: Road.StoneKey, slot: 1);
            Assert.Equal("ok", Rig.Code(res));
            Assert.Equal(new[] { "equip 271 " + Road.StoneKey + " 1" }, r.Party.Calls.ToArray());
            Assert.True(r.HasNotice(Rig.HostConn, "Quinn equipped Sharpening Stone on Vann"));
        }

        [Fact]
        public void Equip_combat_item_ignores_the_slot_number()
        {
            var r = OnTheRoad();
            var res = r.Manage(Rig.GuestConn, "equipItem", Fight.Vann, item: Road.SalveKey, slot: 0);
            Assert.Equal("ok", Rig.Code(res));
            Assert.Equal(new[] { "equip 271 " + Road.SalveKey + " -" }, r.Party.Calls.ToArray());
            Assert.True(r.HasNotice(Rig.HostConn, "Quinn equipped Healing Salve on Vann"));
        }

        [Fact]
        public void Unequip_item_names_what_went_back_to_the_bag()
        {
            var r = OnTheRoad();
            var res = r.Manage(Rig.GuestConn, "unequipItem", Fight.Vann, slot: 0, what: "trinket");
            Assert.Equal("ok", Rig.Code(res));
            Assert.Equal(new[] { "unequip 271 trinket 0" }, r.Party.Calls.ToArray());
            Assert.True(r.HasNotice(Rig.HostConn, "Quinn returned Old Ring to the bag"));

            r.Party.Snap.FindHero(Fight.Vann).CombatItems[0] = new ItemLine { Key = "c0:combat_salve", Id = "combat_salve", Name = "Healing Salve", Kind = "combat", Quantity = 2 };
            r.Step(1000);
            Assert.Equal(2, r.View(Rig.GuestConn).GetProperty("heroes")[1].GetProperty("sheet").GetProperty("combatItem").GetProperty("qty").GetInt32());
            Assert.Equal("ok", Rig.Code(r.Manage(Rig.GuestConn, "unequipItem", Fight.Vann, slot: 0, what: "combat")));
            Assert.Equal("unequip 271 combat 0", r.Party.Calls.Last());
            Assert.True(r.HasNotice(Rig.HostConn, "Quinn returned Healing Salve to the bag"));
        }

        [Fact]
        public void Another_seats_hero_is_refused_at_once_without_a_game_call()
        {
            var r = OnTheRoad();
            var res = r.Manage(Rig.GuestConn, "equipSkill", Fight.Dismas, skill: "riposte");
            Assert.Equal("notYours", Rig.Code(res));
            Assert.Contains("Ash", res.GetProperty("message").GetString());
            r.Step();
            Assert.Empty(r.Party.Calls);

            Assert.Equal("notYours", Rig.Code(r.Manage(Rig.HostConn, "equipSkill", Fight.Vann, skill: "riposte")));
            Assert.Empty(r.Party.Calls);
        }

        [Fact]
        public void Host_with_takeover_may_manage_a_guests_hero()
        {
            var r = OnTheRoad();
            Assert.True(r.Hub.SetTakeover(2, true).Ok);
            r.Hub.Pump();
            var res = r.Manage(Rig.HostConn, "equipSkill", Fight.Vann, skill: "riposte");
            Assert.Equal("ok", Rig.Code(res));
            Assert.Equal(new[] { "skill 271 riposte on" }, r.Party.Calls.ToArray());
            Assert.True(r.HasNotice(Rig.GuestConn, "Ash switched Vann's skills: +Duelist's Advance"));
            Assert.Empty(r.Net.For(Rig.GuestConn, "result")); // the answer goes to who asked
        }

        [Fact]
        public void In_a_fight_management_is_closed_with_the_reason()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            r.Show(Fight.Busy(Fight.EnemyA));
            var res = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", v: v);
            Assert.Equal("nothingToDecide", Rig.Code(res));
            Assert.Equal("In a fight", res.GetProperty("message").GetString());
            r.Step();
            Assert.Empty(r.Party.Calls);
        }

        [Fact]
        public void A_request_based_on_an_earlier_opening_is_stale()
        {
            var r = OnTheRoad();
            ulong old = r.ManageV(Rig.GuestConn);
            r.Show(Fight.Busy(Fight.EnemyA));
            r.Show(new Dd2CouchCoopPlus.Plugin.Adapter.CombatSnapshot());
            Assert.True(r.ManageV(Rig.GuestConn) > old);
            Assert.Equal("stale", Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", v: old)));
            Assert.Empty(r.Party.Calls);
            Assert.Equal("ok", Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte")));
        }

        [Fact]
        public void A_repeated_id_runs_once_and_repeats_the_ok()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            var first = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "d1", v: v);
            var again = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "d1", v: v);
            Assert.Equal("ok", Rig.Code(again));
            Assert.True(again.GetProperty("duplicate").GetBoolean());
            Assert.Equal(first.GetProperty("message").GetString(), again.GetProperty("message").GetString());
            r.Step();
            Assert.Single(r.Party.Calls);
        }

        [Fact]
        public void A_repeat_that_arrives_before_the_work_is_done_gets_one_answer_not_two()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            r.SayManage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "q1", v: v);
            r.SayManage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "q1", v: v);
            r.Hub.Pump();
            r.Step();
            Assert.Equal(1, r.ResultCount(Rig.GuestConn, "q1"));
            Assert.Equal("ok", Rig.Code(r.ResultFor(Rig.GuestConn, "q1")));
            Assert.Single(r.Party.Calls);
        }

        [Fact]
        public void A_game_refusal_is_failed_with_the_reason_no_notice_and_a_repeat_says_failed_too()
        {
            var r = OnTheRoad();
            r.Party.Accept = false;
            ulong v = r.ManageV(Rig.GuestConn);
            var res = r.Manage(Rig.GuestConn, "unequipItem", Fight.Vann, slot: 0, what: "trinket", id: "f1", v: v);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("The game refused: The bag is full", res.GetProperty("message").GetString());
            Assert.Equal(1, r.ResultCount(Rig.GuestConn, "f1")); // never an ok first
            Assert.DoesNotContain(r.View(Rig.HostConn).GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString().Contains("Old Ring"));
            Assert.DoesNotContain(r.View(Rig.HostConn).GetProperty("notices").EnumerateArray(), n => n.GetProperty("text").GetString().Contains("refused"));

            var again = r.Manage(Rig.GuestConn, "unequipItem", Fight.Vann, slot: 0, what: "trinket", id: "f1", v: v);
            Assert.Equal("failed", Rig.Code(again));
            Assert.True(again.GetProperty("duplicate").GetBoolean());
            Assert.Equal("The game refused: The bag is full", again.GetProperty("message").GetString());
            Assert.Single(r.Party.Calls);
            Assert.True(r.View(Rig.GuestConn).GetProperty("manage").GetProperty("open").GetBoolean()); // still open for the next try
        }

        [Fact]
        public void Two_seats_changes_run_one_after_the_other_in_arrival_order()
        {
            var r = OnTheRoad();
            string a = r.SayManage(Rig.GuestConn, "equipItem", Fight.Vann, item: Road.StoneKey, slot: 1);
            string b = r.SayManage(Rig.HostConn, "equipSkill", Fight.Dismas, skill: "riposte");
            string c = r.SayManage(Rig.GuestConn, "unequipSkill", Fight.Vann, skill: "slice");
            r.Hub.Pump();
            Assert.Equal(new[] { "equip 271 " + Road.StoneKey + " 1" }, r.Party.Calls.ToArray());
            Assert.Equal("ok", Rig.Code(r.ResultFor(Rig.GuestConn, a)));
            Assert.Empty(r.Net.For(Rig.HostConn, "result"));
            r.Hub.Pump();
            Assert.Equal(2, r.Party.Calls.Count);
            Assert.Equal("skill 269 riposte on", r.Party.Calls[1]);
            Assert.Equal("ok", Rig.Code(r.ResultFor(Rig.HostConn, b)));
            r.Hub.Pump();
            Assert.Equal("skill 271 slice off", r.Party.Calls[2]);
            Assert.Equal("ok", Rig.Code(r.ResultFor(Rig.GuestConn, c)));
            r.Hub.Pump();
            Assert.Equal(3, r.Party.Calls.Count);
        }

        [Fact]
        public void A_bag_key_that_no_longer_matches_fails_without_a_game_call()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            // Between the view and the tap the host moved the stone to another slot.
            ItemLine stone = r.Party.Snap.Bag.Items[0];
            stone.Slot = 7;
            stone.Key = "7:trinket_sharpening_stone";
            var res = r.Manage(Rig.GuestConn, "equipItem", Fight.Vann, item: Road.StoneKey, slot: 1, v: v);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("That item is no longer in the bag", res.GetProperty("message").GetString());
            Assert.Empty(r.Party.Calls);
            // The view sent before the answer already carries the new key.
            Assert.Equal("7:trinket_sharpening_stone", r.View(Rig.GuestConn).GetProperty("bag").GetProperty("items")[0].GetProperty("key").GetString());
        }

        [Fact]
        public void A_fight_starting_while_a_request_waits_fails_it()
        {
            var r = OnTheRoad();
            string id = r.SayManage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte");
            r.Game.Snap = Fight.Select(Fight.Dismas);
            r.Hub.RequestPoll();
            r.Hub.Pump();
            var res = r.ResultFor(Rig.GuestConn, id);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("A fight started", res.GetProperty("message").GetString());
            Assert.Empty(r.Party.Calls);
            Assert.Equal(1, r.ResultCount(Rig.GuestConn, id));
            Assert.False(r.View(Rig.GuestConn).GetProperty("manage").GetProperty("open").GetBoolean());

            var again = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: id, v: 0);
            Assert.Equal("failed", Rig.Code(again));
            Assert.True(again.GetProperty("duplicate").GetBoolean());
            Assert.Equal("A fight started", again.GetProperty("message").GetString());
        }

        [Fact]
        public void The_game_reporting_a_fight_the_combat_read_missed_fails_the_change_with_that_sentence()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            r.Party.Snap.ManageOpen = r.Party.Snap.SkillsOpen = r.Party.Snap.ItemsOpen = false;
            r.Party.Snap.ManageWhy = "In a fight";
            var res = r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", v: v);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("In a fight", res.GetProperty("message").GetString());
            Assert.Empty(r.Party.Calls);
        }

        [Fact]
        public void Skills_may_change_while_items_are_locked_but_items_may_not()
        {
            var party = new FakeParty();
            party.Snap.ItemsOpen = false;
            party.Snap.ItemsWhy = party.Snap.ManageWhy = "Items are locked during an encounter";
            var r = new Rig(party: party);
            var manage = r.View(Rig.GuestConn).GetProperty("manage");
            Assert.True(manage.GetProperty("open").GetBoolean());
            Assert.False(manage.GetProperty("itemsOpen").GetBoolean());
            Assert.Equal("Items are locked during an encounter", manage.GetProperty("itemsWhy").GetString());

            Assert.Equal("ok", Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte")));
            Assert.Single(r.Party.Calls);

            var res = r.Manage(Rig.GuestConn, "equipItem", Fight.Vann, item: Road.StoneKey, slot: 1);
            Assert.Equal("failed", Rig.Code(res));
            Assert.Equal("Items are locked during an encounter", res.GetProperty("message").GetString());
            Assert.Equal("failed", Rig.Code(r.Manage(Rig.GuestConn, "unequipItem", Fight.Vann, slot: 0, what: "trinket")));
            Assert.Single(r.Party.Calls);
        }

        [Fact]
        public void A_result_for_a_seat_with_no_controller_is_dropped_and_a_resend_gets_the_outcome()
        {
            var r = OnTheRoad();
            r.Party.Accept = false;
            ulong v = r.ManageV(Rig.GuestConn);
            r.SayManage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", id: "gone", v: v);
            r.Hub.NetClosed(Rig.GuestConn); // the phone locked right after the tap
            r.Hub.Pump();
            Assert.Single(r.Party.Calls);
            Assert.Equal(0, r.ResultCount(Rig.GuestConn, "gone"));

            r.Connect(9, r.GuestToken, "Quinn");
            var res = r.Manage(9, "equipSkill", Fight.Vann, skill: "riposte", id: "gone", v: v);
            Assert.Equal("failed", Rig.Code(res));
            Assert.True(res.GetProperty("duplicate").GetBoolean());
            Assert.Single(r.Party.Calls);
        }

        [Fact]
        public void Malformed_and_unseated_manage_messages_do_no_harm()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            r.Hub.NetConnected(7);
            r.Hub.NetText(7, "{\"type\":\"manage\",\"id\":\"u\",\"v\":1,\"hero\":271,\"verb\":\"equipSkill\",\"skill\":\"riposte\"}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"manage\",\"id\":\"a\",\"v\":" + v + ",\"hero\":271,\"verb\":\"steal\"}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"manage\",\"id\":\"b\",\"v\":" + v + ",\"hero\":271,\"verb\":\"equipSkill\"}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"manage\",\"id\":\"c\",\"v\":" + v + ",\"hero\":271,\"verb\":\"unequipItem\",\"slot\":0,\"what\":\"hat\"}");
            r.Hub.NetText(Rig.GuestConn, "{\"type\":\"manage\",\"id\":\"d\",\"v\":" + v + ",\"hero\":271,\"verb\":\"equipItem\",\"item\":\"3:x\",\"slot\":-1}");
            r.Hub.Pump();
            r.Step();
            Assert.Equal("notYours", Rig.Code(r.Net.Last(7, "result")));
            var bad = r.Net.For(Rig.GuestConn, "result");
            Assert.Equal(4, bad.Count);
            Assert.All(bad, b => Assert.Equal("badRequest", Rig.Code(b)));
            Assert.Empty(r.Party.Calls);
        }

        [Fact]
        public void A_change_asked_for_during_a_heros_turn_is_busy_or_closed_and_never_reaches_the_game()
        {
            var r = OnTheRoad();
            ulong v = r.ManageV(Rig.GuestConn);
            r.Show(Fight.Select(Fight.Vann));
            string code = Rig.Code(r.Manage(Rig.GuestConn, "equipSkill", Fight.Vann, skill: "riposte", v: v));
            Assert.Equal("nothingToDecide", code);
            Assert.Equal("ok", Rig.Code(r.Act(Rig.GuestConn, "skill", Fight.Vann, "slice", Fight.EnemyA)));
            Assert.Empty(r.Party.Calls);
        }
    }
}

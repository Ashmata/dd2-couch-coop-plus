using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Adapter;
using Dd2CouchCoopPlus.Plugin.Adapter.Party;
using Dd2CouchCoopPlus.Plugin.Coop;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Adapter.Journey;
using Dd2CouchCoopPlus.Plugin.Crypto;
using Dd2CouchCoopPlus.Plugin.Web;

namespace Dd2CouchCoopPlus.Bridge.Tests
{
    public sealed class FakeRandom : IRandom
    {
        private byte _next = 1;
        /// <summary>Scripted dice for group decisions; when empty every roll is 1.</summary>
        public readonly Queue<int> Rolls = new Queue<int>();
        public int Roll(int sides) { return Rolls.Count > 0 ? Rolls.Dequeue() : 1; }
        public void NextBytes(byte[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++) buffer[i] = _next;
            _next++;
        }
    }

    public sealed class FakeClock : IClock
    {
        public long NowMs { get; set; }
    }

    /// <summary>Captures everything the hub sends.</summary>
    public sealed class FakeTransport : ICoopTransport
    {
        public readonly List<KeyValuePair<int, string>> Sent = new List<KeyValuePair<int, string>>();
        public readonly List<int> Closed = new List<int>();
        public readonly Dictionary<int, int> CloseCodes = new Dictionary<int, int>();

        /// <summary>Newest view per connection; survives <see cref="Clear"/>, like the page's own memory of it.</summary>
        public readonly Dictionary<int, string> Views = new Dictionary<int, string>();

        public bool Send(int connId, string text)
        {
            Sent.Add(new KeyValuePair<int, string>(connId, text));
            if (text.StartsWith("{\"type\":\"view\"")) Views[connId] = text;
            return true;
        }
        public void Close(int connId, int code, string reason) { Closed.Add(connId); CloseCodes[connId] = code; }

        public List<JsonElement> For(int connId, string type = null)
        {
            return Sent.Where(s => s.Key == connId).Select(s => JsonDocument.Parse(s.Value).RootElement)
                       .Where(e => type == null || e.GetProperty("type").GetString() == type).ToList();
        }

        public JsonElement Last(int connId, string type) { return For(connId, type).Last(); }
        public void Clear() { Sent.Clear(); }
    }

    /// <summary>
    /// The page's end of the sealed channel, for tests: sits between the hub and a <see cref="FakeTransport"/>.
    /// Frames the hub sends to a sealed connection are opened here (a frame that does not open fails the test)
    /// and land in <see cref="Plain"/> as the JSON they carried, so the same assertions work for sealed and
    /// plain connections. <see cref="Seal"/> does the other direction.
    /// </summary>
    public sealed class SealedLink : ICoopTransport
    {
        public readonly FakeTransport Plain;
        public byte[] Key;
        private readonly Dictionary<int, SealedChannel> _clients = new Dictionary<int, SealedChannel>();
        /// <summary>Frames exactly as they went on the wire, per connection.</summary>
        public readonly List<KeyValuePair<int, string>> Wire = new List<KeyValuePair<int, string>>();

        public SealedLink(FakeTransport plain) { Plain = plain; }

        public SealedChannel Open(int connId) { return _clients[connId] = SealedChannel.ForClient(Key); }
        /// <summary>A connection sealed with another key (the screen share page's).</summary>
        public SealedChannel OpenWith(int connId, byte[] key) { return _clients[connId] = new SealedChannel(key, true, 48 * 1024, 0); }
        public bool IsSealed(int connId) { return _clients.ContainsKey(connId); }
        public SealedChannel Client(int connId) { return _clients[connId]; }
        public string Seal(int connId, string json) { return _clients.TryGetValue(connId, out var ch) ? ch.Seal(json) : json; }

        public bool Send(int connId, string text)
        {
            Wire.Add(new KeyValuePair<int, string>(connId, text));
            if (!_clients.TryGetValue(connId, out var ch)) return Plain.Send(connId, text);
            if (!ch.TryOpen(text, out string json, out string error))
                throw new InvalidOperationException("the hub sent conn " + connId + " a frame its page could not open: " + error);
            return Plain.Send(connId, json);
        }

        public void Close(int connId, int code, string reason) { Plain.Close(connId, code, reason); }
    }

    /// <summary>Scripted journey: the test sets the snapshot, sees every call, and decides whether the game accepts.</summary>
    public sealed class FakeJourney : IGameJourney
    {
        public JourneySnapshot Snap = new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Road } };
        public bool ReadFails;
        public bool Accept = true;
        public string Refusal = "The road is blocked.";
        public int Reads;
        public readonly List<string> Calls = new List<string>();
        /// <summary>Every SetHold call, in order: true = hold, false = release.</summary>
        public readonly List<bool> Holds = new List<bool>();
        /// <summary>Runs after an accepted call, so a test can make the "game" move on.</summary>
        public Action<string> OnCall;

        public int ChangeTick { get; set; }
        public bool IsReplaying { get; set; }

        public bool TryReadJourney(out JourneySnapshot snap, out string error)
        {
            Reads++;
            snap = ReadFails ? null : Snap;
            error = ReadFails ? "read failed" : null;
            return !ReadFails;
        }

        public bool SetHold(HoldKind kind, bool on, string reason) { Holds.Add(on); return true; }

        private bool Do(string call, out string error)
        {
            Calls.Add(call);
            error = Accept ? null : Refusal;
            if (Accept && OnCall != null) OnCall(call);
            return Accept;
        }

        public bool TryChooseFork(string optionId, out string error) { return Do("fork " + optionId, out error); }
        public bool TryChooseNodeOption(string optionId, out string error) { return Do("node " + optionId, out error); }
        public bool TrySelectRegion(int index, out string error) { return Do("region " + index, out error); }
        public bool TryOpenRegionSelect(out string error) { return Do("openRegions", out error); }
        public bool TryRevealRelationships(out string error) { return Do("reveal", out error); }
        public bool TryAdvanceInn(out string error) { return Do("advanceInn", out error); }
        public bool TryEmbark(out string error) { return Do("embark", out error); }
        public bool TryChooseConfession(string id, out string error) { return Do("confession " + id, out error); }
        public bool TryConfirmConfession(out string error) { return Do("confirmConfession", out error); }
        public bool TryConfirmDialog(bool yes, out string error) { return Do("dialog " + (yes ? "yes" : "no"), out error); }
        public bool TryRetreat(out string error) { return Do("retreat", out error); }
        public bool TryCloseBag(out string error) { return Do("closeBag", out error); }
        public readonly System.Collections.Generic.List<string> Highlights = new System.Collections.Generic.List<string>();
        public bool Highlight(string moment, string optionId, out string error) { error = null; Highlights.Add(optionId == null ? "off" : moment + " " + optionId); return true; }

        public int Count(string call) { return Calls.Count(c => c == call); }

        // ---- ready-made moments ----

        public static JourneySnapshot Road() { return new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Road } }; }

        public static JourneySnapshot AtFork(string id = "f1", bool three = true)
        {
            var s = new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Fork }, Moment = MomentKinds.Fork, Fork = new ForkInfo { Id = id, State = "ENTER", Open = true } };
            s.Fork.Options.Add(new ForkOption { Id = "0", Direction = "left", Selectable = true, RoadRevealed = true, RoadType = "rough_patch", RoadText = "Rough road: wheel damage", RoadIcon = "road_rough_patch", NodeRevealed = true, NodeType = "hospital", NodeName = "<b>Hospital</b>" });
            if (three) s.Fork.Options.Add(new ForkOption { Id = "1", Direction = "middle", Selectable = true });
            s.Fork.Options.Add(new ForkOption { Id = "2", Direction = "right", Selectable = true, RoadRevealed = true, RoadType = "combat", RoadText = "", NodeRevealed = true, NodeType = "resistance_encounter", NodeName = "" });
            s.Fork.Options.Add(new ForkOption { Id = "3", Direction = "unknown", Selectable = false });
            return s;
        }

        public static JourneySnapshot AtNode(string id = "n1")
        {
            var s = new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Node, Title = "A wrecked cart" }, Moment = MomentKinds.NodeChoice,
                NodeChoice = new NodeChoiceInfo { Id = id, Title = "A <i>wrecked</i> cart", State = "CHOOSE", Selectable = true } };
            s.NodeChoice.Options.Add(new NodeOption { Id = "271", HeroId = 271, HeroName = "Vann", Label = "Search the wreck", Selectable = true, PartyLines = { "Loot 2", "Stress 1" }, FoeLines = { "Flee" } });
            s.NodeChoice.Options.Add(new NodeOption { Id = "269", HeroId = 269, HeroName = "Dismas", Label = "", Selectable = true });
            s.NodeChoice.Options.Add(new NodeOption { Id = "274", HeroId = 274, HeroName = "Reynauld", Label = "Pray", Selectable = false });
            return s;
        }

        public static JourneySnapshot AtInn(bool regionChosen = false, bool regionScreen = false, params string[] reminders)
        {
            var s = new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Inn, Lines = { "The party is resting." } },
                Moment = regionScreen ? MomentKinds.RegionChoice : MomentKinds.InnPhase,
                Inn = new InnInfo { State = "WAIT_ON_PLAYER", WaitingOnPlayer = true, RegionChosen = regionChosen, CanEmbark = regionChosen },
                Region = new RegionChoiceInfo { ScreenOpen = regionScreen, Highlighted = regionChosen ? 1 : -1, CanEmbark = regionChosen } };
            s.Inn.ExitReminders.AddRange(reminders);
            s.Region.Options.Add(new RegionOption { Index = 0, TypeId = "sprawl", Name = "The Sprawl", GoalText = "Reach the Inn with 3 torches", ModifierText = "Scorched roads", Icon = "region_sprawl" });
            s.Region.Options.Add(new RegionOption { Index = 1, TypeId = "foetor", Name = "", GoalText = "", ModifierText = "" });
            return s;
        }

        public static JourneySnapshot WithDialog(JourneySnapshot s, string kind = "confirm")
        {
            s.Moment = kind == "lair" ? MomentKinds.Lair : MomentKinds.Dialog;
            s.Dialog = new DialogInfo { Kind = kind, Title = "Leave?", Body = "The lair goes deeper.", ConfirmLabel = "Continue", DeclineLabel = "Leave", HasDecline = true };
            return s;
        }

        public static JourneySnapshot AtEmbark()
        {
            return new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.Embark }, Moment = MomentKinds.Embark, Embark = new EmbarkInfo { ScreenUp = true, CanConfirm = true } };
        }

        public static JourneySnapshot AtConfession()
        {
            var s = new JourneySnapshot { Place = new PlaceInfo { Kind = PlaceKinds.BossSelect }, Moment = MomentKinds.Confession, Confession = new ConfessionInfo() };
            s.Confession.Options.Add(new ConfessionOption { Id = "denial", Name = "Denial", Lines = { "Denial", "A shorter road." } });
            s.Confession.Options.Add(new ConfessionOption { Id = "resentment", Name = "Resentment", Lines = { "Resentment", "Longer." } });
            s.Confession.Options.Add(new ConfessionOption { Id = "obsession", Name = "Obsession", Locked = true });
            return s;
        }
    }

    /// <summary>Scripted game: the test sets the snapshot and decides whether orders are accepted.</summary>
    public sealed class FakeGame : IGameCombat
    {
        public CombatSnapshot Snap = new CombatSnapshot();
        public bool ReadFails;
        public bool Accept = true;
        public string Refusal = "the game said no";
        public int Reads;
        public readonly List<string> Calls = new List<string>();

        public bool TryReadSnapshot(out CombatSnapshot snap, out string error)
        {
            Reads++;
            snap = ReadFails ? null : Snap;
            error = ReadFails ? "read failed" : null;
            return !ReadFails;
        }

        public bool TryUseSkill(uint actor, string skill, uint target, out string error)
        {
            Calls.Add("skill " + actor + " " + skill + " " + target);
            error = Accept ? null : Refusal;
            return Accept;
        }

        public bool TryPass(uint actor, out string error)
        {
            Calls.Add("pass " + actor);
            error = Accept ? null : Refusal;
            return Accept;
        }
    }

    /// <summary>Scripted sheets and bag: the test sets the snapshot and decides whether changes are accepted.</summary>
    public sealed class FakeParty : IGameParty
    {
        public PartySnapshot Snap = Road.Party();
        public bool ReadFails;
        public bool Accept = true;
        public string Refusal = "The bag is full";
        public int Reads;
        public readonly List<string> Calls = new List<string>();
        /// <summary>Runs after an accepted change, so a test can make the "game" show its effect.</summary>
        public Action<string> OnChange;

        public bool TryReadParty(out PartySnapshot snap, out string error)
        {
            Reads++;
            snap = ReadFails ? null : Snap;
            error = ReadFails ? "read failed" : null;
            return !ReadFails;
        }

        private bool Do(string call, out string error)
        {
            Calls.Add(call);
            error = Accept ? null : Refusal;
            if (Accept && OnChange != null) OnChange(call);
            return Accept;
        }

        public bool TrySetSkillEquipped(uint heroId, string skillId, bool equipped, out string error)
        {
            return Do("skill " + heroId + " " + skillId + " " + (equipped ? "on" : "off"), out error);
        }

        public bool TryEquipFromBag(uint heroId, string bagKey, int? slot, out string error)
        {
            return Do("equip " + heroId + " " + bagKey + " " + (slot.HasValue ? slot.Value.ToString() : "-"), out error);
        }

        public bool TryUnequipToBag(uint heroId, string what, int slot, out string error)
        {
            return Do("unequip " + heroId + " " + what + " " + slot, out error);
        }
    }

    /// <summary>On the road, no fight: the same four heroes as <see cref="Fight"/>, with sheets, and a bag.</summary>
    public static class Road
    {
        public const string StoneKey = "3:trinket_sharpening_stone", SalveKey = "4:combat_salve";

        public static HeroSheet Hero(uint id, string name, string cls, int pos, string dataId)
        {
            var h = new HeroSheet
            {
                Id = id, Name = name, ClassName = cls, DataId = dataId, PathName = "Sharpshot", Position = pos, Hp = 30, HpMax = 35, Stress = 2,
                SkillSlots = 5, TrinketSlots = 2, CombatSlots = 1
            };
            h.Stats.Add(new StatLine { Key = "speed", Label = "Speed", Value = "5", Raw = "5" });
            h.Quirks.Add(new QuirkLine { Id = "hard_noggin", Name = "Hard Noggin", Good = true, Description = "<b>+10%</b> stun   resist" });
            h.Skills.Add(new SheetSkill { Id = "slice", Name = "<color=#f00>Wicked Slice</color>", Equipped = true, Description = "Cuts <sprite name=\"bleed\"> deep" });
            h.Skills.Add(new SheetSkill { Id = "riposte", Name = "Duelist's Advance", Equipped = false, Mastered = true, Description = new string('x', 400) });
            h.Skills.Add(new SheetSkill { Id = "fixed", Name = "Fixed", Equipped = true, Locked = true, Description = "" });
            h.SkillsEquipped = 2;
            h.Trinkets.Add(new ItemLine { Key = "t0:trinket_old_ring", Slot = 0, Id = "trinket_old_ring", Name = "Old Ring", Description = "A ring", Kind = "trinket", Quantity = 1 });
            h.Trinkets.Add(null);
            h.CombatItems.Add(null);
            return h;
        }

        public static PartySnapshot Party()
        {
            var p = new PartySnapshot { ManageOpen = true, SkillsOpen = true, ItemsOpen = true, GameMode = "DRIVING", GameType = "RUN" };
            p.Heroes.Add(Hero(Fight.Dismas, "Dismas", "Highwayman", 0, "Highwayman"));
            p.Heroes.Add(Hero(Fight.Vann, "Vann", "Man-at-Arms", 1, "man_at_arms"));
            p.Heroes.Add(Hero(274, "Reynauld", "Crusader", 2, "crusader"));
            p.Heroes.Add(Hero(276, "Paracelsus", "Plague Doctor", 3, "plague_doctor"));
            p.Heroes[1].Bonds.Add(new BondLine { Hero = Fight.Dismas, Label = "<b>Friendly</b>", Tone = 1, Score = 15, Max = 20, Description = "<color=#fff>Friendly:</color> Possible.\n33% Base" });
            p.Bag.Capacity = 12;
            p.Bag.Used = 3;
            p.Bag.Currencies.Add(new CurrencyLine { Id = "relics", Name = "Relics", Amount = 34 });
            p.Bag.Items.Add(new ItemLine { Key = StoneKey, Slot = 3, Id = "trinket_sharpening_stone", Name = "Sharpening Stone", Description = "+10% damage", Kind = "trinket", Quantity = 1, UsableBy = { Fight.Vann, 274 } });
            p.Bag.Items.Add(new ItemLine { Key = SalveKey, Slot = 4, Id = "combat_salve", Name = "Healing Salve", Description = "Heals", Kind = "combat", Quantity = 3 });
            p.Bag.Items.Add(new ItemLine { Key = "5:inn_food", Slot = 5, Id = "inn_food", Name = "Roast", Description = "Tasty", Kind = "inn", Quantity = 1 });
            return p;
        }
    }

    /// <summary>
    /// A fight: heroes 271 Vann (guest), 269 Dismas, 274, 276 (host); enemies 279 "Lost Soul", 280; corpse 281.
    /// </summary>
    public static class Fight
    {
        public const uint Vann = 271, Dismas = 269, EnemyA = 279, EnemyB = 280, Corpse = 281;

        public static ActorSnapshot Hero(uint id, string name, string cls, int rank, float hp = 35)
        {
            return new ActorSnapshot { Id = id, Name = name, ClassName = cls, Team = 0, Position = rank, Rank = rank, Alive = true, Hp = hp, HpMax = 35, Stress = 0, InParty = true, Controller = "INPUT" };
        }

        public static ActorSnapshot Enemy(uint id, string name, int rank, float hp = 13)
        {
            return new ActorSnapshot { Id = id, Name = name, ClassName = name, Team = 1, Position = rank, Rank = rank, Alive = true, Hp = hp, HpMax = 13, Controller = "AI" };
        }

        public static CombatSnapshot Base()
        {
            var s = new CombatSnapshot { InCombat = true, BattleState = "X", Round = 1, Turn = 1 };
            s.Actors.Add(Hero(Dismas, "Dismas", "Highwayman", 0));
            s.Actors.Add(Hero(Vann, "Vann", "<color=#fff>Man-at-Arms</color>", 1));
            s.Actors.Add(Hero(274, "Reynauld", "Crusader", 2));
            s.Actors.Add(Hero(276, "Paracelsus", "Plague Doctor", 3));
            s.Actors.Add(Enemy(EnemyA, "Lost Soul", 0));
            s.Actors.Add(Enemy(EnemyB, "Cultist", 1));
            s.Actors.Add(new ActorSnapshot { Id = Corpse, Name = "Corpse", ClassName = "Corpse", Team = -1, Position = 2, Rank = 2, Alive = true, Hp = 4, HpMax = 4, Controller = "none" });
            s.TurnOrderIds.AddRange(new uint[] { Vann, EnemyA, Dismas, Corpse, EnemyB });
            return s;
        }

        /// <summary>The hero is waiting for an order.</summary>
        public static CombatSnapshot Select(uint hero, int turn = 1, bool withPass = true)
        {
            var s = Base();
            s.BattleState = "IN_TURN_SELECT";
            s.IsSelectState = true;
            s.Turn = turn;
            s.CurrentActorId = hero;
            s.CurrentActorIsPlayerControlled = true;
            s.Skills.Add(new SkillSnapshot { SkillId = "slice", DisplayName = "<color=#ff0000>Wicked</color>   Slice <sprite name=\"blight\">", Valid = true, TargetIds = { EnemyA, EnemyB } });
            s.Skills.Add(new SkillSnapshot { SkillId = "move", DisplayName = "<color=#ffffff>Move</color>", Valid = true, IsMove = true, TargetIds = { 274, Dismas } });
            s.Skills.Add(new SkillSnapshot { SkillId = "locked", DisplayName = "Locked", Valid = false, TargetIds = { EnemyA } });
            if (withPass) s.Skills.Add(new SkillSnapshot { SkillId = "pass", DisplayName = "Pass", Valid = true, IsPass = true, TargetIds = { hero } });
            return s;
        }

        /// <summary>An animation is playing / an enemy is acting.</summary>
        public static CombatSnapshot Busy(uint actor, bool playerControlled = false)
        {
            var s = Base();
            s.BattleState = "IN_TURN_ACTION";
            s.CurrentActorId = actor;
            s.CurrentActorIsPlayerControlled = playerControlled;
            return s;
        }
    }

    /// <summary>Host seat 1 "Ash" (with a controller on conn 1), guest "Quinn" seat 2 on conn 2 owning Vann.</summary>
    public sealed class Rig
    {
        public readonly FakeClock Clock = new FakeClock();
        public readonly FakeTransport Net = new FakeTransport();
        /// <summary>What the hub really talks to: <see cref="Net"/> behind the page's end of the sealed channel.</summary>
        public readonly SealedLink Link;
        /// <summary>True = every connection made by <see cref="Connect"/> is a sealed (version 3) one.</summary>
        public readonly bool Sealed;
        public readonly FakeGame Game = new FakeGame();
        /// <summary>Null in the combat-only tests: the hub then has no party access, exactly as before.</summary>
        public readonly FakeParty Party;
        public readonly FakeRandom Dice = new FakeRandom();
        public readonly Session S;
        public readonly CoopHub Hub;
        public readonly string HostToken;
        public string GuestToken;
        public bool GuardBlocked;
        public string GuardReason;
        public readonly List<bool> GuardHistory = new List<bool>();
        public readonly List<string> Log = new List<string>();
        private int _n;

        public const int HostConn = 1, GuestConn = 2;

        public readonly FakeJourney Journey;

        public Rig(bool seatEveryone = true, FakeParty party = null, bool sealedLinks = false, FakeJourney journey = null)
        {
            Journey = journey;
            Party = party;
            Sealed = sealedLinks;
            Link = new SealedLink(Net);
            S = new Session(Dice, Clock);
            HostToken = S.CreateHostSeat("Ash").Token;
            Hub = new CoopHub(S, Clock, Game, Link, Log.Add, (b, r) =>
            {
                GuardBlocked = b; GuardReason = r;
                if (GuardHistory.Count == 0 || GuardHistory[GuardHistory.Count - 1] != b) GuardHistory.Add(b);
            }, party, journey);
            SealedChannel.TryParseKey(Hub.KeyText, out Link.Key);
            if (!seatEveryone) return;
            Connect(HostConn, HostToken, "Ash");
            Connect(GuestConn, "", "Quinn");
            int pending = S.PendingJoins()[0].PendingId;
            Hub.ApprovePending(pending);
            GuestToken = Net.Last(GuestConn, "welcome").GetProperty("token").GetString();
            S.AssignHero(1, Fight.Vann, 2);
            Step();
            Net.Clear();
        }

        public void Connect(int conn, string token, string name, string address = "192.168.1.50")
        {
            if (!Sealed)
            {
                Hub.NetConnected(conn);
                Say(conn, new { type = "hello", token, name });
                Hub.Pump();
                return;
            }
            string sid = OpenSealed(conn, address);
            Say(conn, new { type = "hello", token, name, peer = sid });
            Hub.Pump();
        }

        /// <summary>Opens a sealed connection as the server would report it and returns the "sid" of the hub's hi.</summary>
        public string OpenSealed(int conn, string peerAddress = "192.168.1.50", bool viaProxy = false, string displayRemote = null, string host = null)
        {
            Link.Open(conn);
            Hub.NetOpened(new ClientInfo { Id = conn, Sealed = true, PeerAddress = peerAddress, ViaProxy = viaProxy, DisplayRemote = displayRemote ?? peerAddress, Host = host });
            Hub.Pump();
            return Net.Last(conn, "hi").GetProperty("sid").GetString();
        }

        /// <summary>Sends one message the way that connection speaks: sealed if it is a sealed one, plain otherwise.</summary>
        public void Say(int conn, object message) { SayRaw(conn, JsonSerializer.Serialize(message)); }
        public void SayRaw(int conn, string json) { Hub.NetText(conn, Link.Seal(conn, json)); }

        /// <summary>Advance time and pump once (default: one combat poll interval).</summary>
        public void Step(long ms = 200)
        {
            Clock.NowMs += ms;
            Hub.Pump();
        }

        public void Show(CombatSnapshot snap)
        {
            Game.Snap = snap;
            Hub.RequestPoll(); // in game a battle event asks for an immediate read
            Step();
        }

        /// <summary>The newest view that connection was sent (also one from before the last Net.Clear()).</summary>
        public JsonElement View(int conn)
        {
            var sent = Net.For(conn, "view");
            return sent.Count > 0 ? sent[sent.Count - 1] : JsonDocument.Parse(Net.Views[conn]).RootElement;
        }

        public ulong TurnV(int conn) { return View(conn).GetProperty("turn").GetProperty("v").GetUInt64(); }

        public JsonElement Act(int conn, string kind, uint hero, string skill = null, uint? target = null, string id = null, ulong? v = null)
        {
            id = id ?? "t" + (++_n);
            ulong version = v ?? TurnV(conn);
            if (kind == "pass") Say(conn, new { type = "act", id, v = version, kind, hero });
            else Say(conn, new { type = "act", id, v = version, kind, hero, skill, target });
            Hub.Pump();
            return Net.For(conn, "result").Last(r => r.GetProperty("id").GetString() == id);
        }

        public ulong ManageV(int conn) { return View(conn).GetProperty("manage").GetProperty("v").GetUInt64(); }

        /// <summary>Queues a "manage" message without pumping. Null-valued fields are left out, as the page does.</summary>
        public string SayManage(int conn, string verb, uint hero, string skill = null, string item = null, int? slot = null, string what = null,
                                string id = null, ulong? v = null)
        {
            id = id ?? "m" + (++_n);
            var msg = new Dictionary<string, object> { { "type", "manage" }, { "id", id }, { "v", v ?? ManageV(conn) }, { "hero", hero }, { "verb", verb } };
            if (skill != null) msg["skill"] = skill;
            if (item != null) msg["item"] = item;
            if (slot.HasValue) msg["slot"] = slot.Value;
            if (what != null) msg["what"] = what;
            SayRaw(conn, JsonSerializer.Serialize(msg));
            return id;
        }

        /// <summary>Sends a "manage" message, pumps once and returns the newest result for that id.</summary>
        public JsonElement Manage(int conn, string verb, uint hero, string skill = null, string item = null, int? slot = null, string what = null,
                                  string id = null, ulong? v = null)
        {
            id = SayManage(conn, verb, hero, skill, item, slot, what, id, v);
            Hub.Pump();
            return ResultFor(conn, id);
        }

        public JsonElement ResultFor(int conn, string id) { return Net.For(conn, "result").Last(r => r.GetProperty("id").GetString() == id); }
        public int ResultCount(int conn, string id) { return Net.For(conn, "result").Count(r => r.GetProperty("id").GetString() == id); }

        public bool HasNotice(int conn, string text)
        {
            return View(conn).GetProperty("notices").EnumerateArray().Any(n => n.GetProperty("text").GetString() == text);
        }

        public static string Code(JsonElement result) { return result.GetProperty("code").GetString(); }
    }
}

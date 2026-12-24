using System;
using System.Collections.Generic;
using System.Linq;
using Dd2CouchCoopPlus.Core;
using Dd2CouchCoopPlus.Plugin.Coop.Decisions;
using Dd2CouchCoopPlus.Plugin.Icons;

namespace Dd2CouchCoopPlus.Plugin.Coop
{
    public sealed class InnOffer
    {
        /// <summary>Kind: "item" (Provisioner), "coach" (a stagecoach item), "repair" or "heal" (a treatment for <see cref="Hero"/>).</summary>
        public string Id, Kind, Name, Desc, ItemId, Currency;
        public int Qty, Cost;
        public uint Hero;
        /// <summary>trinket, combat, inn, stagecoach or other: the shop's tabs.</summary>
        public string Sort;
    }

    public sealed class InnSkill { public uint Hero; public string Id, Name, Desc; public int Cost; }

    /// <summary>An Inn item in the bag. Targets: how many heroes are picked for it (0 = everyone).</summary>
    public sealed class InnRest { public string Key, ItemId, Name, Desc; public int Qty, Targets; }

    /// <summary>A place on the stagecoach (Key "slot:...") or a coach item waiting in the bag (Key "bag:..."). ItemId null = empty.</summary>
    public sealed class InnCoach { public string Key, Kind, ItemId, Name, Desc; public bool Fixed, Locked; }

    /// <summary>A hero in reserve who can take the place of one who died.</summary>
    public sealed class InnRecruit { public uint Id; public string DataId, Name, ClassName; }

    public sealed class InnSnapshot
    {
        /// <summary>Empty places in the party, and who can fill them; nobody while the party is whole.</summary>
        public int Places;
        public List<InnRecruit> Recruits = new List<InnRecruit>();
        public List<InnRest> Rest = new List<InnRest>();
        public List<InnCoach> Coach = new List<InnCoach>();
        public int Armor, ArmorMax, Wheels, WheelsMax;
        public List<InnOffer> Offers = new List<InnOffer>();
        /// <summary>What the party holds of every currency the offers ask for, and its name.</summary>
        public Dictionary<string, int> Money = new Dictionary<string, int>();
        public Dictionary<string, string> MoneyNames = new Dictionary<string, string>();
        /// <summary>Mastery points nobody has put on a skill yet, and the skills that could take one.</summary>
        public int Points;
        public List<InnSkill> Skills = new List<InnSkill>();
        public Dictionary<uint, string> Heroes = new Dictionary<uint, string>();
    }

    public enum InnBuy { Done, Wait, Failed }

    /// <summary>The Inn's shops. Main thread only; nothing throws. The real one is GameInnApi.</summary>
    public interface IGameInn
    {
        /// <summary>"inn", "shop" (Hoarder and other sellers on the road), "hospital", or null. Called often, so it must be cheap.</summary>
        string Place();
        /// <summary>Presses the road shop's own exit.</summary>
        void Leave();
        bool TryRead(out InnSnapshot snap);
        /// <summary>Wait = the shop is being opened on the Shared Screen; ask again shortly.</summary>
        InnBuy Buy(string offer, int cost, out string error);
        bool TryMaster(uint hero, string skill, out string error);
        /// <summary>Uses an Inn item on these heroes. Wait = the Shared Screen is being cleared for it; ask again shortly.</summary>
        InnBuy Rest(string key, List<uint> heroes, out string error);
        /// <summary>The sheet and paths of a hero in reserve.</summary>
        bool TryReadRecruit(uint hero, out Adapter.Party.HeroSheet sheet, out List<PickPath> paths);
        /// <summary>Takes a hero from the reserve into the first empty place. Wait = the game's own choice is opening on the Shared Screen; ask again shortly.</summary>
        InnBuy Recruit(uint hero, out string error);
        /// <summary>Closes the open room on the Shared Screen. True = nothing is open; a problem = it must not be closed, and why.</summary>
        bool Clear(out string problem);
        /// <summary>Puts a coach item from the bag on the coach ("bag:..."), or takes one off ("slot:...").</summary>
        bool TryCoach(string key, out string error);
    }

    /// <summary>
    /// The Inn and the road shops for the phones. One purse and one shopping cart: anyone puts things in or takes them
    /// out, then the table votes to check out (more than half). Any change to the cart starts the vote again.
    /// Mastery points are still split between the players. Game-free.
    /// </summary>
    public sealed class InnFeed
    {
        public const int PollMs = 700, WaitMs = 20000, RestWaitMs = 8000, RestRetryMs = 250, MaxLines = 40;
        private const string PointsKey = "*points";

        /// <summary>One line of the cart: N pieces of an offer.</summary>
        public sealed class Line { public InnOffer Offer; public int N; }

        /// <summary>The cart for the Shared Screen and the F8 panel.</summary>
        public sealed class CartView
        {
            public int Stamp;
            /// <summary>Status: who wants to check out, or who is still to say so; null = no vote yet.</summary>
            public string Status, Total, Short;
            /// <summary>What is left of each currency once the cart is paid for.</summary>
            public List<Purse> Left;
            public bool HostVoted, AnyVote, Busy;
            public List<Line> Lines;
        }

        /// <summary>The currency of an offer that costs nothing (pets: the game data gives them no buy cost). Never a purse.</summary>
        public const string Free = "free";

        public enum ShopPrice { Free, Items, Unsupported }

        /// <summary>How a shop item is paid for, from its cost definition: nothing at all, items (gold, baubles...), or something phones cannot buy with.</summary>
        public static ShopPrice PriceKind(bool itemCost, bool runValueCost, bool profileValueCost)
        {
            if (runValueCost || profileValueCost) return ShopPrice.Unsupported;
            return itemCost ? ShopPrice.Items : ShopPrice.Free;
        }

        /// <summary>One currency: its picture (an icon key), and how much. Kind: "relic", "mastery", "bauble" or "".</summary>
        public sealed class Purse { public string Kind, Icon; public int N; }

        /// <summary>The game's own small picture for a currency, and which of its three it is.</summary>
        public static string Symbol(string currency, out string kind)
        {
            kind = currency == "gold" ? "relic" : currency == PointsKey ? "mastery" : currency.StartsWith("tag ", StringComparison.Ordinal) || currency.EndsWith("_baubles", StringComparison.Ordinal) ? "bauble" : "";
            return kind == "relic" ? IconStore.Key("ui", "icon_relic") : kind == "mastery" ? IconStore.Key("ui", "icon_heropoints") : kind == "bauble" ? IconStore.Key("ui", "cost_faction") : IconStore.Key(CoopView.ItemIcon, currency);
        }

        /// <summary>One piece being bought, at the price everyone agreed to.</summary>
        private sealed class Order { public string Id; public int Cost; public long Until; }

        /// <summary>An Inn item someone pressed Use on, while the Shared Screen is being cleared for it.</summary>
        private sealed class Meal { public int Seat; public InnRest Item; public List<uint> Heroes; public long Until, Next; }
        private Meal _meal;

        /// <summary>A new hero someone chose, while the game's own choice opens on the Shared Screen.</summary>
        private sealed class Newcomer { public int Seat, By, Places; public InnRecruit Hero; public long Until, Next; }
        private Newcomer _newcomer;
        private IIconIndex _icons;
        private long _leftAt; // when the road shop's exit was pressed for the party; 0 = not waiting for it to close

        private readonly IGameInn _game;
        private readonly Session _session;
        private readonly Func<int> _d20;
        /// <summary>Set by the bridge: the log line of a roll, so a play session's dice can be checked afterwards.</summary>
        public Action<string> Log;
        // "*points" -> seat -> share. The sum always equals what the game says the party holds.
        private readonly Dictionary<string, SortedDictionary<int, int>> _shares = new Dictionary<string, SortedDictionary<int, int>>();
        private readonly List<Line> _cart = new List<Line>();
        private readonly HashSet<int> _votes = new HashSet<int>();
        private readonly List<string> _got = new List<string>(), _missed = new List<string>();
        private string _why;
        private int _stamp = 1; // goes up with every change to the cart: a vote names the cart it saw
        private readonly Queue<Order> _orders = new Queue<Order>();
        private InnSnapshot _snap;
        private List<int> _seats = new List<int>();
        private string _place;
        private readonly HashSet<int> _done = new HashSet<int>(); // finished at this road shop
        private bool _open { get { return _place != null; } }
        private long _next, _diceUntil, _now;
        private readonly Stack<int> _put = new Stack<int>(); // whose mastery points were spent on the PC, newest last
        /// <summary>Whose click on the PC it was, within the last so many ms (a guest can use the PC's mouse from a phone). Null = the host's.</summary>
        public Func<int, int> Clicker;

        public string Json { get; private set; }
        public int Rev { get; private set; }
        /// <summary>The roll for an odd mastery point, for the Shared Screen; else null.</summary>
        public HostDice Dice { get; private set; }

        /// <summary>Why the last piece at checkout was not bought, or null.</summary>
        public string LastRefusal { get; private set; }

        public InnFeed(IGameInn game, Session session, Func<int> d20) { _game = game; _session = session; _d20 = d20; }

        /// <summary>What a pointer name ("sale:shop:3:salve") stands for, and its picture; for the Shared Screen.</summary>
        public bool Describe(string pointer, out string name, out string detail, out string icon)
        {
            name = detail = icon = null;
            if (_snap == null || pointer == null) return false;
            string id = pointer.Substring(pointer.IndexOf(':') + 1);
            InnOffer o = _snap.Offers.Find(x => x.Id == id);
            InnSkill k = _snap.Skills.Find(x => x.Hero + ":" + x.Id == id);
            string who;
            if (o != null) { name = o.Name; detail = (o.Currency == Free ? "Free" : o.Cost + " " + (_snap.MoneyNames.TryGetValue(o.Currency, out who) ? who : "")) + ". " + o.Desc; icon = o.ItemId == null ? null : IconStore.Key(CoopView.ItemIcon, o.ItemId); }
            else if (k != null) { name = k.Name + (_snap.Heroes.TryGetValue(k.Hero, out who) ? " (" + who + ")" : ""); detail = k.Desc; icon = IconStore.Key(IconStore.Skill, k.Id); }
            else return false;
            name = TextClean.Plain(name);
            detail = TextClean.Capped(detail, 160);
            return true;
        }

        public string Label(InnOffer o)
        {
            string who;
            return TextClean.Plain(o.Name) + (o.Hero != 0 && _snap != null && _snap.Heroes.TryGetValue(o.Hero, out who) ? " (" + TextClean.Plain(who) + ")" : "");
        }

        public int ShareOf(string currency, int seat)
        {
            SortedDictionary<int, int> s;
            int n;
            if (!_shares.TryGetValue(currency, out s) || !s.TryGetValue(seat, out n)) return 0;
            return currency == PointsKey && _odd.Contains(seat) ? Math.Max(0, n - 1) : n; // the dice have not said so yet
        }

        public int PointsOf(int seat) { return ShareOf(PointsKey, seat); }

        public void Update(long now, IIconIndex icons)
        {
            string place = _game.Place();
            _now = now;
            _icons = icons;
            if (Dice != null && Dice.Waiting && (now >= _diceUntil || !_session.AnyGuestCounted)) Throw(now);
            if (Dice != null && (place != _place || !Dice.Waiting && now >= _diceUntil)) Landed();
            if (place != _place)
            {
                // The shares stay: a mastery point saved at one Inn is still yours at the next.
                TellBought();
                _place = place;
                _next = 0;
                _cart.Clear();
                _orders.Clear();
                _meal = null;
                _newcomer = null;
                Changed();
                _done.Clear();
                _put.Clear();
                _snap = null;
                if (place == null) Publish(icons);
            }
            _done.RemoveWhere(seat => !_session.SeatExists(seat)); // the next player to get that seat starts clean
            _votes.RemoveWhere(seat => !_session.SeatExists(seat));
            if (_meal != null && now >= _meal.Next && _snap != null)
            {
                string problem = Eat();
                if (problem != null) _session.AddNotice(TextClean.Plain(problem));
            }
            if (_newcomer != null && now >= _newcomer.Next && _snap != null)
            {
                string problem = Welcome();
                if (problem != null) _session.AddNotice(problem);
            }
            if (place == null || now < _next) return;
            // The host too, also when their own phone dropped off: the shop's exit on the PC says "done" for them.
            if (place != "inn" && _done.Contains(Session.HostSeat) && _orders.Count == 0 && StillShopping().Count == 0)
            {
                if (_leftAt == 0) { _leftAt = now; _game.Leave(); }
                else if (now - _leftAt > 3000)
                {
                    _leftAt = 0;
                    _done.Clear();
                    _session.AddNotice("The shop did not close. Press its exit on the Shared Screen, or get ready again");
                }
                return;
            }
            _leftAt = 0;
            _next = now + PollMs;
            if (!Read(now)) return;
            if (_orders.Count > 0 && _meal == null && _newcomer == null) // one at a time: the item needs the shop closed, the purchase needs it open
            {
                RunOrder(now);
                _next = now + 250;
            }
            Publish(icons);
        }

        private bool Read(long now)
        {
            InnSnapshot s;
            if (!_game.TryRead(out s)) return false;
            _snap = s;
            var seats = new List<int>();
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (_session.SeatExists(i) && (i == Session.HostSeat || _session.StateOf(i) == SeatState.Connected || _seats.Contains(i))) seats.Add(i);
            if (!seats.SequenceEqual(_seats))
            {
                // Someone new sat down: everything still unspent is shared out again.
                _seats = seats;
                _shares.Clear();
            }
            if (_place == "inn") Settle(PointsKey, s.Points, now);
            foreach (Line l in _cart.ToArray())
            {
                InnOffer o = s.Offers.Find(x => x.Id == l.Offer.Id);
                int n = o == null ? 0 : Math.Min(l.N, Stock(o));
                if (n != l.N || o.Cost != l.Offer.Cost || o.Currency != l.Offer.Currency) Changed(); // sold on the PC, or another price: look again
                if (n == 0) { _cart.Remove(l); continue; }
                l.Offer = o;
                l.N = n;
            }
            TryCheckout(); // someone left: the votes that are in may be enough now
            TellPlaces();
            return true;
        }

        /// <summary>Makes the shares add up to what the party holds: new points are split; what is spent on the PC comes off the share of whoever clicked first.</summary>
        private void Settle(string key, int total, long now)
        {
            SortedDictionary<int, int> s;
            if (!_shares.TryGetValue(key, out s)) _shares[key] = s = new SortedDictionary<int, int>();
            foreach (int seat in _seats) if (!s.ContainsKey(seat)) s[seat] = 0;
            int change = total - s.Values.Sum();
            // A point taken off a skill again on the trainer's screen is not new money.
            for (; key == PointsKey && change > 0 && _put.Count > 0; change--) s[_put.Pop()]++;
            if (change > 0)
            {
                foreach (int seat in _seats) s[seat] += change / _seats.Count;
                int odd = change % _seats.Count;
                if (odd > 0) foreach (int seat in Roll(odd, now)) s[seat]++;
            }
            else if (change < 0)
            {
                int payer = Clicker == null ? Session.HostSeat : Clicker(1500);
                if (!s.ContainsKey(payer)) payer = Session.HostSeat;
                int take = Math.Min(s[payer], -change);
                s[payer] -= take;
                if (key == PointsKey) for (int i = 0; i < take; i++) _put.Push(payer);
                for (int left = -change - take; left > 0 && s.Values.Any(v => v > 0); left--) s[s.OrderByDescending(kv => kv.Value).First().Key]--;
            }
        }

        private List<int> _odd = new List<int>(); // who gets the odd points once the dice have landed

        /// <summary>Someone pressed Roll.</summary>
        public bool RollNow(long now)
        {
            if (Dice == null || !Dice.Waiting) return false;
            Throw(now);
            return true;
        }

        private void Throw(long now)
        {
            Dice.Waiting = false;
            Dice.StartMs = now;
            _diceUntil = now + HostDice.TotalMs(1);
            _next = 0;
        }

        private void Landed()
        {
            _session.AddNotice("Dice: " + string.Join(", ", Dice.Rounds[0].Select(d => d.Name + " " + d.Value).ToArray()) + ". " + Dice.WinnerText);
            Dice = null;
            _odd = new List<int>();
            _next = 0;
        }

        /// <summary>Everyone rolls; the highest get the odd points. Equal numbers are rolled again unseen, so there is always an order.</summary>
        private List<int> Roll(int n, long now)
        {
            if (Dice != null) Landed();
            var rolls = new Dictionary<int, int>();
            foreach (int seat in _seats)
            {
                int r;
                do r = _d20(); while (rolls.ContainsValue(r));
                rolls[seat] = r;
            }
            List<int> won = _seats.OrderByDescending(x => rolls[x]).Take(n).ToList();
            string text = string.Join(" and ", won.Select(x => _session.NameOf(x)).ToArray()) + (n == 1 ? " gets the odd mastery point" : " get the odd mastery points");
            var round = _seats.Select(x => new HostDice.Die { Seat = x, Name = _session.NameOf(x), Value = rolls[x] }).ToList();
            Dice = new HostDice { Key = "inn", Title = "The odd mastery point", StartMs = now, Waiting = true, WinnerSeat = won[0], WinnerText = text, Rounds = { round } };
            _diceUntil = now + HostDice.AutoRollMs;
            _odd = won;
            Log?.Invoke("odd mastery point, dice:" + string.Concat(_seats.Select(x => " seat " + x + "=" + rolls[x])) + "; to seat " + string.Join(", ", won));
            return won;
        }

        /// <summary>A new expedition: nobody owns anything yet.</summary>
        public void NewRun() { Dice = null; _odd = new List<int>(); _shares.Clear(); _seats = new List<int>(); }

        // ---------------------------------------------------------------- leaving a road shop

        /// <summary>Guests who have not said they are done, away or not (the same rule as a vote). Someone the host plays for does not hold up the table.</summary>
        private List<int> StillShopping()
        {
            var list = new List<int>();
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (i != Session.HostSeat && !_done.Contains(i) && _session.SeatExists(i) && !_session.IsTakenOver(i)) list.Add(i);
            return list;
        }

        /// <summary>"The shop waits for Quinn, who is away. ..." for F8 and the Shared Screen, once someone is done; else null.</summary>
        public string AwayLine(bool corner)
        {
            if (_place == null || _place == "inn" || _done.Count == 0) return null;
            return Decisions.DecisionDirector.HeldLine("The shop waits for ", StillShopping().FindAll(i => _session.StateOf(i) != SeatState.Connected).ConvertAll(i => _session.NameOf(i)), corner);
        }

        /// <summary>A checkout waits for a screen on the PC to be closed.</summary>
        public bool CheckoutStuck { get { return _orders.Count > 0 && _orders.Peek().Until != 0 && _now > _orders.Peek().Until - WaitMs + 1500; } }

        /// <summary>Who a road shop is kept open for, as one line for the Shared Screen; else null.</summary>
        public string Waiting
        {
            get
            {
                if (CheckoutStuck) return "Checking out: close the open screen to go on";
                if (_place == null || _place == "inn" || !_done.Contains(Session.HostSeat)) return null;
                List<int> left = StillShopping();
                return left.Count == 0 ? null : "Still shopping: " + string.Join(", ", left.Select(x => _session.NameOf(x) + (_session.StateOf(x) != SeatState.Connected ? " (away)" : "")).ToArray());
            }
        }

        /// <summary>Someone pressed the shop's exit on the PC. True = let it close.</summary>
        public bool HostLeaves()
        {
            int seat = Clicker == null ? Session.HostSeat : Clicker(PcRemote.ClickMs);
            if (_place == null || _place == "inn" || seat == Session.HostSeat && StillShopping().Count == 0 && _orders.Count == 0) return true;
            if (_done.Add(seat)) _session.AddNotice(_session.NameOf(seat) + " is done shopping");
            _next = 0;
            return false;
        }

        // ---------------------------------------------------------------- shopping

        private static int Stock(InnOffer o) { return o.Kind == "repair" || o.Kind == "heal" ? 1 : Math.Max(1, o.Qty); }

        private void Changed() { _stamp++; _votes.Clear(); }

        /// <summary>Who has a say: the host and every connected guest the host is not playing for.</summary>
        private List<int> Voters() { return Voters(_session); }

        /// <summary>The same for everything the table votes on like a cart (Hub/Dropping.cs).</summary>
        internal static List<int> Voters(Session _session)
        {
            var list = new List<int> { Session.HostSeat };
            for (int i = 1; i <= Session.MaxSeats; i++)
                if (i != Session.HostSeat && _session.SeatExists(i) && _session.StateOf(i) == SeatState.Connected && !_session.IsTakenOver(i)) list.Add(i);
            return list;
        }

        internal static int Need(int voters) { return voters / 2 + 1; }

        private int Total(string currency) { return _cart.Where(l => l.Offer.Currency == currency).Sum(l => l.N * l.Offer.Cost); }

        private string MoneyName(string currency) { string n; return _snap != null && _snap.MoneyNames.TryGetValue(currency, out n) ? TextClean.Plain(n) : ""; }

        /// <summary>"5 Relics short" while the cart costs more than the party has; else null.</summary>
        private string Short()
        {
            foreach (string c in _cart.Select(l => l.Offer.Currency).Distinct())
            {
                int have;
                _snap.Money.TryGetValue(c, out have);
                if (Total(c) > have) return (Total(c) - have) + " " + MoneyName(c) + " short";
            }
            return null;
        }

        private string Add(string id)
        {
            InnOffer o = _snap.Offers.Find(x => x.Id == id);
            Line l = _cart.Find(x => x.Offer.Id == id);
            if (_orders.Count > 0) return "Checking out. One moment";
            if (o == null) return "That is no longer for sale";
            if (l != null && l.N >= Stock(o)) return "That is all there is";
            if (l == null && _cart.Count >= MaxLines) return "The cart is full";
            if (l == null) _cart.Add(l = new Line { Offer = o });
            l.N++;
            Changed();
            return null;
        }

        public string Take(string id)
        {
            Line l = _cart.Find(x => x.Offer.Id == id);
            if (_orders.Count > 0) return "Checking out. One moment";
            if (l == null) return null;
            if (--l.N <= 0) _cart.Remove(l);
            Changed();
            _next = 0;
            return null;
        }

        /// <summary>Someone clicked something on the game's own shelf. True = it went in the cart; false = let the game sell it (nobody to shop with).</summary>
        public bool ShelfClick(string id)
        {
            if (!_open || _snap == null || Voters().Count < 2 || !_snap.Offers.Any(x => x.Id == id)) return false;
            string problem = Add(id);
            if (problem != null) _session.AddNotice(problem);
            _next = 0;
            return true;
        }

        /// <summary>A vote to check out the cart with this stamp. Null = counted.</summary>
        public string Vote(int seat, int stamp)
        {
            if (!_open || _snap == null) return "The shop is closed";
            if (_orders.Count > 0) return null;
            if (_cart.Count == 0) return "The cart is empty";
            if (stamp != _stamp) return "The cart just changed. Have another look";
            string problem = Short();
            if (problem != null) return problem + ". Take something out";
            if (_votes.Add(seat)) TryCheckout();
            if (_votes.Count == 1) _session.AddNotice(_session.NameOf(seat) + " wants to check out");
            _next = 0;
            return null;
        }

        /// <summary>Not yet: the vote starts over.</summary>
        public void KeepShopping(int seat)
        {
            if (_orders.Count > 0 || _votes.Count == 0) return;
            _votes.Clear();
            _session.AddNotice(_session.NameOf(seat) + " wants to keep shopping");
            _next = 0;
        }

        private void TryCheckout()
        {
            if (_orders.Count > 0 || _cart.Count == 0 || _votes.Count == 0) return;
            List<int> voters = Voters();
            if (voters.Count(_votes.Contains) < Need(voters.Count) || Short() != null) return;
            _votes.Clear();
            // Last on the shelf first: a place that empties can then never move what is still to be bought.
            foreach (Line l in _cart.OrderByDescending(x => _snap.Offers.FindIndex(o => o.Id == x.Offer.Id)))
                for (int i = 0; i < l.N; i++) _orders.Enqueue(new Order { Id = l.Offer.Id, Cost = l.Offer.Cost });
        }

        /// <summary>The cart for the Shared Screen, also while it is empty; null away from the shops or with nobody to shop with.</summary>
        public CartView Cart()
        {
            if (!_open || _snap == null) return null;
            List<int> voters = Voters();
            if (voters.Count < 2 && _cart.Count == 0) return null;
            var purses = new List<Purse>();
            foreach (string c in _snap.Money.Keys.Concat(_place == "inn" ? new[] { PointsKey } : new string[0]))
            {
                string kind, icon = Symbol(c, out kind);
                purses.Add(new Purse { Kind = kind, Icon = icon, N = c == PointsKey ? _snap.Points : _snap.Money[c] - Total(c) });
            }
            bool host = _votes.Contains(Session.HostSeat);
            string[] left = voters.Where(x => !_votes.Contains(x)).Select(x => _session.NameOf(x)).ToArray(), yes = voters.Where(_votes.Contains).Select(x => _session.NameOf(x)).ToArray();
            return new CartView
            {
                Stamp = _stamp, Lines = _cart, HostVoted = host, AnyVote = _votes.Count > 0, Busy = _orders.Count > 0, Short = Short(),
                Left = purses.OrderBy(p => Array.IndexOf(new[] { "relic", "mastery", "bauble" }, p.Kind) & 7).ToList(), // the game's order, anything else last
                Status = _orders.Count > 0 ? "Checking out" : host ? "Waiting for " + string.Join(", ", left) : yes.Length > 0 ? string.Join(", ", yes) + (yes.Length == 1 ? " wants" : " want") + " to check out" : null,
                Total = string.Join(", ", _cart.Select(l => l.Offer.Currency).Where(c => c != Free).Distinct().Select(c => Total(c) + " " + MoneyName(c)).ToArray()),
            };
        }

        private void RunOrder(long now)
        {
            Order o = _orders.Peek();
            Line l = _cart.Find(x => x.Offer.Id == o.Id);
            if (l == null) _orders.Dequeue(); // gone meanwhile
            else
            {
                if (o.Until == 0) o.Until = now + WaitMs;
                string error;
                InnBuy r = _game.Buy(o.Id, o.Cost, out error);
                if (r == InnBuy.Wait && now < o.Until) return;
                _orders.Dequeue();
                string label = Label(l.Offer);
                if (r == InnBuy.Done)
                {
                    _got.Add(label);
                    if (--l.N <= 0) _cart.Remove(l);
                    Changed();
                    Read(now);
                }
                else
                {
                    _missed.Add(label);
                    _why = r == InnBuy.Wait ? "another screen was open" : error ?? "the game refused";
                    LastRefusal = _why;
                    if (r == InnBuy.Wait) _orders.Clear(); // the rest would wait just as long; it stays in the cart
                }
            }
            if (_orders.Count == 0) TellBought();
        }

        private static string Names(List<string> list) { return string.Join(", ", list.GroupBy(x => x).Select(g => g.Key + (g.Count() > 1 ? " x" + g.Count() : "")).ToArray()); }

        private void TellBought()
        {
            if (_got.Count > 0) _session.AddNotice("Bought: " + Names(_got));
            if (_missed.Count > 0) _session.AddNotice("Not bought: " + Names(_missed) + " (" + _why + ")");
            _got.Clear();
            _missed.Clear();
        }

        private static string Get(Dictionary<string, string> m, string key)
        {
            string v;
            return m.TryGetValue(key, out v) && v != null && v.Length <= 128 ? v : "";
        }

        /// <summary>The party wants to leave: waits for what is being bought or used, then clears the Shared Screen.</summary>
        public bool Clear(out string problem)
        {
            problem = null;
            return _orders.Count == 0 && _meal == null && _newcomer == null && _game.Clear(out problem);
        }

        /// <summary>One try at the waiting Inn item. Null = used, or still waiting.</summary>
        private string Eat()
        {
            Meal e = _meal;
            string error;
            InnBuy r = _game.Rest(e.Item.Key, e.Heroes, out error);
            if (r == InnBuy.Wait && _now < e.Until) { e.Next = _now + RestRetryMs; return null; }
            _meal = null;
            _next = 0;
            if (r != InnBuy.Done) return TextClean.Plain(e.Item.Name) + " was not used: " + (error ?? "something is open on the Shared Screen. Close it with Esc on the Drive page");
            _snap.Rest.RemoveAll(x => x.Key == e.Item.Key); // back with the next read, if any are left: a double tap uses one
            _session.AddNotice(_session.NameOf(e.Seat) + " used " + TextClean.Plain(e.Item.Name) + (e.Heroes.Count == 0 ? "" : " on " + string.Join(" and ", e.Heroes.Select(x => { string who; return _snap.Heroes.TryGetValue(x, out who) ? TextClean.Plain(who) : "a hero"; }).ToArray())));
            return null;
        }

        /// <summary>Who chooses for each empty place: whoever lost the hero, the host while that player is away, anyone (0) when nobody saw the loss.</summary>
        private List<int> Pickers() { return _snap == null || _snap.Places <= 0 ? new List<int>() : _session.PickersFor(_snap.Places); }

        /// <summary>The player who gets a hero this seat chooses, or a problem. The host fills any place, for whom they like.</summary>
        private int PlaysNew(int seat, int wanted, List<int> pickers, out string problem)
        {
            problem = null;
            bool own = pickers.Contains(seat) || pickers.Contains(Session.AnySeat);
            if (seat != Session.HostSeat)
            {
                if (!own) problem = "This place is for " + _session.NameOf(pickers[0]) + " to fill";
                return seat;
            }
            if (wanted != 0 && !_session.SeatExists(wanted)) problem = "That player is not here any more";
            return wanted != 0 ? wanted : own ? seat : pickers[0];
        }

        private string _placesTold;
        private readonly Dictionary<int, long> _suggested = new Dictionary<int, long>();
        public const int SuggestRestMs = 5000;

        /// <summary>One log line whenever the empty places, their pickers or the number of heroes who can join change.</summary>
        private void TellPlaces()
        {
            string line = _place != "inn" || _snap == null ? null : _snap.Places + " empty, chosen by " + (_snap.Places == 0 ? "nobody" : string.Join(", ", Pickers().Select(x => x == 0 ? "anyone" : "seat " + x).ToArray())) + ", " + _snap.Recruits.Count + " heroes can join";
            if (line == _placesTold) return;
            _placesTold = line;
            if (line != null) Log?.Invoke("party places: " + line);
        }

        /// <summary>One try at the chosen hero. Null = they are in the party, or still waiting.</summary>
        private string Welcome()
        {
            Newcomer w = _newcomer;
            string error, name = TextClean.Plain(w.Hero.Name), cls = TextClean.Plain(w.Hero.ClassName);
            InnBuy r = _game.Recruit(w.Hero.Id, out error);
            if (r == InnBuy.Wait && _now < w.Until) { w.Next = _now + RestRetryMs; return null; }
            _newcomer = null;
            _next = 0;
            Log?.Invoke("new hero " + w.Hero.DataId + " for seat " + w.Seat + ", chosen by seat " + w.By + ": " + (r == InnBuy.Done ? "joined" : "not joined, " + (error ?? "the choice did not open")));
            if (r != InnBuy.Done) return name + " did not join: " + (error ?? "the choice did not open. Choose the new hero on the Shared Screen");
            _session.PlaceNewHero(w.Hero.Id, w.Seat, cls.Length == 0 || cls == name ? name : name + " (" + cls + ")", w.Places, w.By);
            _snap.Places--;
            _snap.Recruits.RemoveAll(x => x.Id == w.Hero.Id);
            return null;
        }

        /// <summary>Dressed up as a fight because the icon harvester only takes fight pictures; null when no face is missing.</summary>
        public Adapter.CombatSnapshot IconFeed(IIconIndex icons)
        {
            if (_snap == null || _snap.Places == 0) return null;
            var want = _snap.Recruits.FindAll(x => { string key = IconStore.Key(IconStore.Hero, x.DataId); return key != null && !icons.Has(key); });
            string sig = string.Join(" ", want.Select(x => x.DataId).ToArray());
            if (want.Count == 0) return null;
            if (sig == _facesFor) return _faces;
            _facesFor = sig;
            _faces = new Adapter.CombatSnapshot { InCombat = true, BattleState = "ICON_FEED" };
            foreach (InnRecruit x in want) _faces.Actors.Add(new Adapter.ActorSnapshot { Id = x.Id, DataId = x.DataId, Name = x.Name, ClassName = x.ClassName, Team = 0, Alive = true, InParty = true, Controller = "INPUT" });
            return _faces;
        }
        private Adapter.CombatSnapshot _faces;
        private string _facesFor;

        public string Handle(int seat, Dictionary<string, string> m)
        {
            string verb = Get(m, "verb"), id = Get(m, "offer"), error = null, said = null;
            uint hero;
            uint.TryParse(Get(m, "hero"), out hero);
            if (!_open || _snap == null) error = "The shop is closed";
            else if (verb == "about")
            {
                Adapter.Party.HeroSheet sheet;
                List<PickPath> paths;
                return _snap.Recruits.Exists(x => x.Id == hero) && _game.TryReadRecruit(hero, out sheet, out paths) ? CampFeed.HeroInfo(hero, sheet, paths, _icons) : null;
            }
            else if (verb == "master" && !_seats.Contains(seat)) error = "One moment";
            else
            {
                switch (verb)
                {
                    case "add": error = Add(id); break;
                    case "take": error = Take(id); break;
                    case "vote":
                        int stamp;
                        int.TryParse(Get(m, "cart"), out stamp);
                        error = Vote(seat, stamp);
                        break;
                    case "wait": KeepShopping(seat); break;
                    case "done":
                        if (_place == "inn") break;
                        if (_done.Remove(seat)) _session.AddNotice(_session.NameOf(seat) + " is still shopping");
                        else if (_done.Add(seat)) _session.AddNotice(_session.NameOf(seat) + " is done shopping");
                        break;
                    case "master":
                        string skill = Get(m, "skill");
                        InnSkill k = _snap.Skills.Find(x => x.Hero == hero && x.Id == skill);
                        if (k == null) error = "That skill cannot be mastered now";
                        else if (PointsOf(seat) < k.Cost) error = "You have no mastery points left";
                        else if (_game.TryMaster(hero, k.Id, out error))
                        {
                            _shares[PointsKey][seat] -= k.Cost;
                            _snap.Skills.Remove(k); // a second tap before the next read finds nothing
                            string who;
                            _snap.Heroes.TryGetValue(hero, out who);
                            _session.AddNotice(_session.NameOf(seat) + " mastered " + TextClean.Plain(k.Name) + " for " + TextClean.Plain(who));
                        }
                        break;
                    case "rest":
                        InnRest r = _snap.Rest.Find(x => x.Key == id);
                        var heroes = new List<uint>();
                        foreach (string part in Get(m, "heroes").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) if (uint.TryParse(part, out hero) && _snap.Heroes.ContainsKey(hero) && !heroes.Contains(hero)) heroes.Add(hero);
                        if (r == null) error = "That is used up";
                        else if (heroes.Count != r.Targets) error = "Pick " + r.Targets + (r.Targets == 1 ? " hero" : " heroes");
                        else if (_orders.Count > 0 || _newcomer != null) error = _newcomer != null ? "A new hero is joining. One moment" : "Checking out. One moment"; // that needs the shop open
                        else if (_meal != null) error = _meal.Seat == seat && _meal.Item.Key == id ? null : "Another item is being used. One moment";
                        else
                        {
                            _meal = new Meal { Seat = seat, Item = r, Heroes = heroes, Until = _now + RestWaitMs };
                            error = Eat();
                        }
                        break;
                    case "recruit":
                        InnRecruit n = _snap.Recruits.Find(x => x.Id == hero);
                        List<int> pickers = Pickers();
                        int wanted;
                        int.TryParse(Get(m, "seat"), out wanted);
                        string refusal = null;
                        int plays = pickers.Count == 0 ? 0 : PlaysNew(seat, wanted, pickers, out refusal);
                        if (_newcomer != null) error = _newcomer.Seat == seat && _newcomer.Hero.Id == hero ? null : "Another hero is joining. One moment";
                        else if (n == null) error = "That hero is not free any more";
                        else if (pickers.Count == 0) error = "The party is complete";
                        else if (refusal != null) error = refusal;
                        else if (_orders.Count > 0 || _meal != null) error = "Something else is going on. One moment";
                        else
                        {
                            _newcomer = new Newcomer { Seat = plays, By = seat, Places = _snap.Places, Hero = n, Until = _now + RestWaitMs };
                            error = Welcome();
                        }
                        break;
                    case "suggest":
                        InnRecruit idea = _snap.Recruits.Find(x => x.Id == hero);
                        long last;
                        if (idea == null || _snap.Places <= 0) error = "That hero is not free any more";
                        else if (_suggested.TryGetValue(seat, out last) && _now - last < SuggestRestMs) error = "One moment before you suggest another";
                        else
                        {
                            _suggested[seat] = _now;
                            said = "Everyone can see your suggestion";
                            _session.AddNotice(_session.NameOf(seat) + " would like " + TextClean.Plain(idea.Name) + (string.IsNullOrEmpty(idea.ClassName) || idea.ClassName == idea.Name ? "" : " (" + TextClean.Plain(idea.ClassName) + ")") + " to join");
                        }
                        break;
                    case "coach":
                        InnCoach c = _snap.Coach.Find(x => x.Key == id && x.ItemId != null);
                        if (c == null) error = "That is no longer there";
                        else if (_game.TryCoach(id, out error))
                        {
                            _snap.Coach.Remove(c);
                            _session.AddNotice(_session.NameOf(seat) + (id.StartsWith("bag:", StringComparison.Ordinal) ? " fitted " : " took off ") + TextClean.Plain(c.Name));
                        }
                        break;
                    default: return null;
                }
            }
            _next = 0;
            return new JsonOut().Obj().Str("type", "innnote").Bool("ok", error == null).Str("text", error ?? said ?? "").EndObj().ToString();
        }

        // ---------------------------------------------------------------- message

        private static void Icon(JsonOut j, IIconIndex icons, string kind, string id)
        {
            string key = icons == null || id == null ? null : IconStore.Key(kind, id);
            if (key != null && icons.Has(key)) j.Str("icon", IconStore.Url(key));
        }

        private void Publish(IIconIndex icons)
        {
            var j = new JsonOut();
            bool open = _open && _snap != null;
            j.Obj().Str("type", "inn").Bool("open", open).Str("place", _place ?? "").Bool("roll", Dice != null && Dice.Waiting);
            if (open)
            {
                j.Key("done").Arr();
                foreach (int seat in _done) j.Val((long)seat);
                List<int> voters = Voters();
                j.EndArr().Key("cart").Obj().Num("stamp", _stamp).Num("need", Need(voters.Count)).Num("of", voters.Count).Bool("busy", _orders.Count > 0).Str("short", Short() ?? "").Key("votes").Arr();
                foreach (int seat in voters) if (_votes.Contains(seat)) j.Val((long)seat);
                j.EndArr().EndObj().Key("money").Arr();
                foreach (var kv in _snap.MoneyNames)
                {
                    int have;
                    _snap.Money.TryGetValue(kv.Key, out have);
                    string kind;
                    j.Obj().Str("id", kv.Key).Str("name", TextClean.Plain(kv.Value)).Str("icon", IconStore.Url(Symbol(kv.Key, out kind)) ?? "").Num("have", have).Num("cart", Total(kv.Key)).EndObj();
                }
                j.EndArr().Key("points").Obj();
                Shares(j, PointsKey);
                j.EndObj().Key("offers").Arr();
                foreach (InnOffer o in _snap.Offers)
                {
                    Line l = _cart.Find(x => x.Offer.Id == o.Id);
                    j.Obj().Str("id", o.Id).Str("kind", o.Kind).Str("sort", o.Sort ?? "").Str("name", TextClean.Plain(o.Name)).Str("desc", TextClean.Lines(o.Desc, 300))
                     .Num("hero", o.Hero).Num("qty", Stock(o)).Num("cost", o.Cost).Str("cur", o.Currency).Num("n", l == null ? 0 : l.N);
                    if (!string.IsNullOrEmpty(o.ItemId)) j.Str("itemId", o.ItemId);   // the wishlist matches shop offers by this (docs/page-addons.md)
                    Icon(j, icons, CoopView.ItemIcon, o.ItemId);
                    j.EndObj();
                }
                j.EndArr().Key("rest").Arr();
                foreach (InnRest r in _snap.Rest)
                {
                    j.Obj().Str("key", r.Key).Str("name", TextClean.Plain(r.Name)).Str("desc", TextClean.Lines(r.Desc, 400)).Num("qty", r.Qty).Num("targets", r.Targets);
                    Icon(j, icons, CoopView.ItemIcon, r.ItemId);
                    j.EndObj();
                }
                j.EndArr().Num("armor", _snap.Armor).Num("armorMax", _snap.ArmorMax).Num("wheels", _snap.Wheels).Num("wheelsMax", _snap.WheelsMax).Key("coach").Arr();
                foreach (InnCoach c in _snap.Coach)
                {
                    j.Obj().Str("key", c.Key).Str("kind", c.Kind).Str("name", TextClean.Plain(c.Name)).Str("desc", TextClean.Lines(c.Desc, 400)).Bool("fixed", c.Fixed).Bool("locked", c.Locked);
                    Icon(j, icons, CoopView.ItemIcon, c.ItemId);
                    j.EndObj();
                }
                j.EndArr().Key("pickers").Arr();
                foreach (int seat in Pickers()) j.Val((long)seat);
                j.EndArr().Num("joining", _newcomer == null ? 0 : _newcomer.Hero.Id).Key("recruits").Arr();
                if (_snap.Places > 0)
                    foreach (InnRecruit x in _snap.Recruits)
                    {
                        j.Obj().Num("id", x.Id).Str("name", TextClean.Plain(x.Name)).Str("cls", TextClean.Plain(x.ClassName));
                        Icon(j, icons, IconStore.Hero, x.DataId);
                        j.EndObj();
                    }
                j.EndArr().Key("heroes").Arr();
                foreach (var kv in _snap.Heroes) j.Obj().Num("id", kv.Key).Str("name", TextClean.Plain(kv.Value)).EndObj();
                j.EndArr().Key("skills").Arr();
                foreach (InnSkill k in _snap.Skills)
                {
                    j.Obj().Num("hero", k.Hero).Str("id", k.Id).Str("name", TextClean.Plain(k.Name)).Str("desc", TextClean.Capped(k.Desc, 300)).Num("cost", k.Cost);
                    Icon(j, icons, IconStore.Skill, k.Id);
                    j.EndObj();
                }
                j.EndArr();
            }
            string json = j.EndObj().ToString();
            if (json == Json) return;
            Json = json;
            Rev++;
        }

        private void Shares(JsonOut j, string key)
        {
            j.Key("shares").Arr();
            foreach (int seat in _seats) if (_shares.ContainsKey(key)) j.Obj().Num("seat", seat).Num("n", ShareOf(key, seat)).EndObj();
            j.EndArr();
        }
    }
}

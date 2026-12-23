// The town's money, goods and prices (docs/economy.md). Its people already go to
// work and to the shops; here the work is paid, the shopping bought, and the
// goods brought in by the vans that were on the streets anyway:
//
//   wages      paid as someone gets in to work, by what the place is
//   spending   a household sets aside its shopping money each night, and whoever
//              goes to the shops spends it there
//   stock      a shop sells what it has, and orders more at its reorder point
//   deliveries an order is a van's next call: from a workshop here, or brought in
//              from beyond the gates
//   prices     each shop's looked at once a week, a small step at a time, and
//              dearer shops draw fewer people (People.cs Shop)
//   the draw   a shop that does better than the rest grows on people, slowly
//
// Money is whole cents, and only ever moves (Pay): from one account to another, so
// everyone's (the households', the businesses', the town's and that of everywhere
// beyond the gates) always adds up to nothing. Nothing is worked out per tick: it's
// done as someone arrives, as a van calls, or once a night (Close).
//
// The ideas are from published models (Lengnick 2013, Gualdi et al. 2015, Delli
// Gatti et al. 2011, Caiani et al. 2016, Harris & Wilson 1978, Harris 1913), and
// none of their code: docs/economy.md says which is which, and what's our own. Pure.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;

namespace Porchlight.Life
{
    /// <summary>A place of work and its books: money in cents, goods in units (Economy.UNIT_COST each to a shop).</summary>
    public sealed class Business
    {
        /// <summary>Its building, and its place in Economy.businesses.</summary>
        public int building, index;
        public Zone zone;
        public BuildingKind kind;
        /// <summary>Its place in the town's shops (-1: not a shop).</summary>
        public int shop = -1;
        public long cash;
        /// <summary>A working day's pay for all its staff.</summary>
        public long payroll;

        // A shop's -----------------------------------------------------------------------------
        /// <summary>What it asks for a unit, and what it asked as the books were opened.</summary>
        public long price, openingPrice;
        public int stock, onOrder;
        /// <summary>The units a day it reckons on selling, and the share of the town's trade it was opened with.</summary>
        public double forecast, openingShare;
        /// <summary>Orders at or below `reorder` (what it has and what's coming), up to `upTo`.</summary>
        public int reorder, upTo;
        /// <summary>How much it's grown on people since the books were opened (1: not at all).</summary>
        public double draw = 1;
        /// <summary>Where its local orders come from (-1: all of them from beyond the gates).</summary>
        public int supplier = -1;
        /// <summary>What visitors spend here a day on things that aren't stock (a haircut, a repair).</summary>
        public long visitors;

        // This week's, till its review; and the day's -------------------------------------------
        public int weekSold, weekMissed;
        public long daySales, yesterdaySales, dayPaid, dayGoods;
    }

    /// <summary>Goods on their way to a shop: made up at `ready`, then a van's to take.</summary>
    public sealed class GoodsOrder
    {
        public Business shop;
        /// <summary>The workshop to collect them from, or null: they came in from beyond the gates, and are on the van.</summary>
        public Business from;
        public int units;
        public long placed, ready;
        /// <summary>On a van (and, from a workshop, collected).</summary>
        public bool taken, collected;
        public int NextCall => from != null && !collected ? from.building : shop.building;
    }

    /// <summary>A town's books: every account, order and price. Kept when its life is started again (TownLife.KeepBooks).</summary>
    public sealed class Economy
    {
        // --- What people earn and spend -----------------------------------------------------------

        /// <summary>
        /// A year's pay (dollars): BLS, Occupational Employment and Wages, May 2025, mean annual wages: retail salespersons;
        /// cashiers (the supermarket's and petrol station's); office and administrative support, and business and financial
        /// (a third of an office); production; education; protective service; and all occupations (the rest, and beyond the gates).
        /// </summary>
        public const double RETAIL_PAY = 37_310, CASHIER_PAY = 33_220, OFFICE_PAY = 51_560, FINANCE_PAY = 95_230, PRODUCTION_PAY = 51_600, SCHOOL_PAY = 67_540, FIRE_PAY = 60_720, ALL_PAY = 69_770;
        /// <summary>Working days a year, and how far a person's pay may be either side of their trade's.</summary>
        const double WORKDAYS = 260, PAY_SPREAD = 0.2;
        /// <summary>A retired worker's benefit, dollars a month (Social Security Administration, Monthly Statistical Snapshot, November 2026).</summary>
        const double PENSION = 2_093;
        /// <summary>The share of grown-ups at home in the day who work from there, for someone beyond the gates (ours: CROWD gives a town far more people than jobs).</summary>
        const double HOME_WORKERS = 0.6;
        /// <summary>A household with nobody earning gets this a day (cents) from beyond the gates (ours).</summary>
        const long SUPPORT = 4_000;
        /// <summary>The share of pay that's tax, to the town (ours).</summary>
        const double TAX = 0.12;
        /// <summary>
        /// Shares of a household's spending: housing (BLS, Consumer Expenditures 2025: 33.9%), and what's bought in the town's
        /// shops (food at home 7.9%, food away 5.1%, apparel 2.5%, and ours for the rest: household goods and the like, 4.5%).
        /// What's left (transport, health, things sent for) is spent beyond the gates.
        /// </summary>
        const double HOUSING = 0.339, SHOPS = 0.2;
        /// <summary>The days of income a household likes to have put by, and how far its spending bends to get there: half to one and a half of its income (ours).</summary>
        const double PUT_BY_DAYS = 30, SPEND_LEAST = 0.5, SPEND_MOST = 1.5;
        /// <summary>A trip to the shops spends this much of the shopping money, and it's never more than this many days' (ours).</summary>
        const double SPENT_A_TRIP = 0.5, SHOPPING_DAYS = 14;
        /// <summary>Lunch, or something while out seeing people (cents; ours).</summary>
        const long LUNCH = 1_400;

        // --- What shops do -----------------------------------------------------------------------

        /// <summary>What a unit of goods costs a shop (cents).</summary>
        public const long UNIT_COST = 500;
        /// <summary>The mark-up the books are opened with (Caiani et al. 2016's initial one for consumer goods), give or take; and as low and high as it goes (ours).</summary>
        const double MARKUP = 0.319, MARKUP_SPREAD = 0.04, MARKUP_LEAST = 0.1, MARKUP_MOST = 0.6;
        /// <summary>At a review a price moves by up to this much, and this often when it might (Lengnick 2013: ϑ = 0.02, θ = 0.75).</summary>
        const double PRICE_STEP = 0.02, PRICE_CHANCE = 0.75;
        /// <summary>A week's trade this far off what was reckoned on is worth doing something about (ours).</summary>
        const double NOTICED = 0.05;
        /// <summary>How fast what a shop reckons on follows what it sells, a week (Caiani et al. 2016's adaptive expectations: 0.25).</summary>
        const double LEARNING = 0.25;
        /// <summary>How much dearer shops put people off: pull × e^(−β(p/p̄ − 1)) (Gualdi et al. 2015's intensity of choice, β = 2).</summary>
        const double PRICE_SENSE = 2;
        /// <summary>
        /// How fast a shop's draw follows its share of the town's trade, a week, and how far it goes (ours; the form is
        /// Harris &amp; Wilson 1978's dW/dt = ε(D − κW)). Its pull goes by draw^0.95: at a power of 1 or more a shop that's
        /// ahead can run away with the town (Dearden et al. 2019).
        /// </summary>
        const double DRAW_SPEED = 0.05, DRAW_LEAST = 0.6, DRAW_MOST = 1.6, DRAW_POWER = 0.95;
        /// <summary>A delivery costs a shop this (cents), and a unit on its shelf this a day (a hundredth of its cost: room and spoiling; ours). The order's √(2 × units a day × one / the other) (Harris 1913).</summary>
        const double DELIVERY_COST = 2_500, HOLDING_COST = 5;
        /// <summary>Days an order takes, at the most; how surely a shop means to have enough till then (z: 95%); and units a customer takes (for how bunched its sales are).</summary>
        const double LEAD_DAYS = 2, SURE = 1.64, BASKET = 6;
        /// <summary>As many units as a van holds.</summary>
        const int VANLOAD = 1_500;
        /// <summary>The share of shops a workshop in town supplies, and how much of what it's paid goes on materials from beyond the gates (ours).</summary>
        const double LOCAL_SUPPLY = 0.3, MATERIALS = 0.6;
        /// <summary>Weeks' pay a business keeps; what's over goes to its owners. As far in debt, and it's sold on (ours).</summary>
        const double KEEPS_WEEKS = 4;
        /// <summary>An order no van's brought this long after it was ready comes by itself.</summary>
        const long OVERDUE = TownClock.DAY;

        // --- The books --------------------------------------------------------------------------

        public readonly List<Business> businesses = new List<Business>();
        /// <summary>The town's shops, in the order of its people's list of them.</summary>
        public readonly List<Business> shops = new List<Business>();
        readonly Dictionary<int, Business> at = new Dictionary<int, Business>();
        /// <summary>Each household's money, its shopping money of that, and what it expects to have coming in a day (after tax).</summary>
        public readonly long[] purse, shopping;
        readonly long[] income;
        /// <summary>Each person's day's pay (or pension); 0: none. And the last day they were paid.</summary>
        readonly long[] pay, paid;
        /// <summary>The town's own money, and everywhere beyond the gates' (what it's owed, less what it's sent).</summary>
        public long town, beyond;
        /// <summary>What owners are due tonight, shared among the households.</summary>
        long owners;
        readonly string seed;

        /// <summary>Orders not on a van, oldest first.</summary>
        public readonly List<GoodsOrder> waiting = new List<GoodsOrder>();
        /// <summary>And those that are.</summary>
        public readonly List<GoodsOrder> carried = new List<GoodsOrder>();

        /// <summary>
        /// Each shop's pull for its price and its draw, a sheet a day: four days' (yesterday's to the day after tomorrow's).
        /// A day's is settled two nights before, and people plan a day no sooner than the midnight after that: so a plan
        /// drawn up again (TownLife.PlanOf) comes out as it did.
        /// </summary>
        readonly double[][] sheets = new double[4][];
        readonly long[] sheetDay = { -1, -1, -1, -1 };

        /// <summary>The day's figures (yesterday's whole ones in `last`).</summary>
        public sealed class Day
        {
            public long wages, sales, visitors, taxes, market, exports, grant, goodsIn, dividends;
            public int purchases, wentWithout, deliveries, byVan, orders, dearer, cheaper, soldOn;
        }
        public Day today = new Day(), last;

        /// <summary>The weighted mean price of a unit, and as the books were opened.</summary>
        public double meanPrice { get; private set; }
        double openingMean;
        public double PriceIndex => openingMean > 0 ? 100 * meanPrice / openingMean : 100;

        /// <summary>Every account in one sum: always 0.</summary>
        public long Sum
        {
            get
            {
                long s = town + beyond + owners;
                foreach (long c in purse) s += c;
                foreach (var b in businesses) s += b.cash;
                return s;
            }
        }

        static long Cents(double c) => (long)Math.Floor(c + 0.5);

        static double Exp(double x) => DetMath.Expm1(x) + 1;

        static void Pay(ref long from, ref long to, long cents)
        {
            from -= cents;
            to += cents;
        }

        public Business Of(int building) => at.TryGetValue(building, out var b) ? b : null;

        /// <summary>
        /// The books as they're opened on day `day`: every purse, till and shelf as if the town had been going a while.
        /// `shareOut`: from what each household spends, each shop's share of it by where it stands (0-1).
        /// </summary>
        public Economy(TownLife life, IReadOnlyList<int> shopBuildings, Func<double[], double[]> shareOut, long day)
        {
            seed = life.seed;
            foreach (var z in life.zoning?.buildings ?? new List<ZonedBuilding>())
            {
                if (z.jobs <= 0 || !life.net.access.ContainsKey(z.buildingId)) continue;
                var b = new Business { building = z.buildingId, index = businesses.Count, zone = z.zone, kind = z.kind };
                businesses.Add(b);
                at[z.buildingId] = b;
            }
            foreach (int s in shopBuildings)
            {
                var b = at[s];
                b.shop = shops.Count;
                shops.Add(b);
            }

            // Who earns what. Each person's own draw, so it's the same whoever else is here.
            int n = life.people.Count, h = life.households.Count;
            pay = new long[n];
            paid = new long[n];
            purse = new long[h];
            shopping = new long[h];
            income = new long[h];
            spendFactor = new double[h];
            for (int i = 0; i < h; i++) spendFactor[i] = 1;
            foreach (var p in life.people)
            {
                paid[p.id] = -1;
                double spread = 1 + PAY_SPREAD * (2 * Layout.Hash(p.id + 401, 53) - 1);
                double year = 0;
                bool works = p.kind == PersonKind.Worker || p.kind == PersonKind.CommuterIn;
                if (works)
                {
                    var b = p.work.border ? null : Of(p.work.id);
                    year = YearsPay(b, p.id) * spread;
                    if (b != null) b.payroll += Cents(year * 100 / WORKDAYS);
                }
                else if (p.kind == PersonKind.AtHome && p.role == Role.Adult && Layout.Hash(p.id + 409, 59) < HOME_WORKERS) year = ALL_PAY * spread;
                pay[p.id] = Cents(p.role == Role.Retiree ? PENSION * 1200 / 365 : year * 100 / WORKDAYS);
                if (p.household < 0) continue;
                // Over the week: a working day's pay is five days' in seven, less tax; a pension's every day's.
                income[p.household] += p.role == Role.Retiree ? pay[p.id] : Cents(pay[p.id] * (1 - TAX) * 5 / 7);
            }
            double budget = 0;
            // (Four days' shopping at most as they open: some have just been, some are about to go.)
            for (int i = 0; i < h; i++)
            {
                if (income[i] < SUPPORT) income[i] = SUPPORT;
                Pay(ref beyond, ref purse[i], Cents(income[i] * PUT_BY_DAYS * (0.5 + Layout.Hash(i + 419, 61))));
                shopping[i] = Cents(income[i] * SHOPS * 4 * Layout.Hash(i + 421, 67));
                budget += income[i] * SHOPS;
            }

            // The shops: what each can count on by where it stands, shelves part full, and the visitors it's here for.
            var share = shops.Count > 0 ? shareOut(Array.ConvertAll(income, c => (double)c)) : new double[0];
            double usual = UNIT_COST * (1 + MARKUP);
            var workshops = businesses.FindAll(b => b.zone == Zone.Industrial && b.shop < 0);
            foreach (var b in shops)
            {
                b.price = b.openingPrice = Cents(usual * (1 + MARKUP_SPREAD * (2 * Layout.Hash(b.building + 431, 71) - 1)));
                b.openingShare = share[b.shop];
                b.forecast = Math.Max(0.5, budget * share[b.shop] / usual);
                SetLevels(b);
                b.stock = b.reorder + 1 + (int)((b.upTo - b.reorder) * Layout.Hash(b.building + 433, 73));
                if (workshops.Count > 0 && Layout.Hash(b.building + 439, 79) < LOCAL_SUPPLY)
                {
                    double best = double.PositiveInfinity;
                    var door = life.Door(Place.Building(b.building));
                    foreach (var w in workshops)
                    {
                        double d = Geo.Dist(door, life.Door(Place.Building(w.building)));
                        if (d >= best) continue;
                        best = d;
                        b.supplier = w.index;
                    }
                }
                // A shop has more staff than its neighbours' groceries pay for: the rest of its trade is visitors'.
                double costs = b.payroll * 5.0 / 7 * 1.05 + DELIVERY_COST * b.forecast / Math.Max(1, b.upTo - b.reorder);
                b.visitors = Cents(Math.Max(0, costs - b.forecast * (b.price - UNIT_COST)));
            }
            foreach (var b in businesses) if (b.zone != Zone.Civic) Pay(ref beyond, ref b.cash, Keeps(b) / 2);
            meanPrice = openingMean = Mean();
            var sheet = Sheet();
            for (long d = day - 1; d <= day + 2; d++) Post(d, sheet);
        }

        static double YearsPay(Business b, int person)
        {
            if (b == null) return ALL_PAY;
            if (b.kind == BuildingKind.Supermarket || b.kind == BuildingKind.PetrolStation) return CASHIER_PAY;
            if (b.kind == BuildingKind.School) return SCHOOL_PAY;
            if (b.kind == BuildingKind.FireStation) return FIRE_PAY;
            switch (b.zone)
            {
                case Zone.Retail: case Zone.MixedUse: return RETAIL_PAY;
                case Zone.Office: return Layout.Hash(person + 443, 83) < 1.0 / 3 ? FINANCE_PAY : OFFICE_PAY;
                case Zone.Industrial: return PRODUCTION_PAY;
                default: return ALL_PAY;
            }
        }

        // --- As the day goes ----------------------------------------------------------------------

        /// <summary>`p`'s got in to work on day `day`: paid for it, the once.</summary>
        public void Worked(Person p, long day)
        {
            if (p.kind != PersonKind.Worker && p.kind != PersonKind.CommuterIn) return;
            if (p.id >= pay.Length || paid[p.id] == day) return;
            paid[p.id] = day;
            var b = p.work.border ? null : Of(p.work.id);
            // (Civic staff are the town's.)
            if (b == null) PayPerson(p, ref beyond);
            else if (b.zone == Zone.Civic && b.shop < 0) PayPerson(p, ref town);
            else PayPerson(p, ref b.cash);
            if (b != null) b.dayPaid += pay[p.id];
        }

        void PayPerson(Person p, ref long from)
        {
            long cents = pay[p.id];
            today.wages += cents;
            if (p.household < 0)
            {
                // Home with it, beyond the gates.
                Pay(ref from, ref beyond, cents);
                return;
            }
            long tax = Cents(cents * TAX);
            Pay(ref from, ref town, tax);
            Pay(ref from, ref purse[p.household], cents - tax);
            today.taxes += tax;
        }

        /// <summary>`p`'s got to a building (or the market), to shop, for lunch, or seeing people: what they buy there.</summary>
        public void Arrived(Person p, int building, Purpose why, long now)
        {
            bool market = building == TownLife.MARKET;
            var b = market ? null : Of(building);
            if (!market && (b == null || b.shop < 0)) return;
            if (why != Purpose.Shop && why != Purpose.Lunch && why != Purpose.Visit && why != Purpose.Market) return;
            int h = p.household;
            bool week = why == Purpose.Shop || why == Purpose.Market;
            if (h < 0 && week) return;
            long want = week ? Cents(shopping[h] * SPENT_A_TRIP) : LUNCH;
            if (h >= 0) want = Math.Min(want, purse[h]);
            if (want <= 0) return;
            if (market)
            {
                // The stallholders are from beyond the gates, and so's what they sell.
                Pay(ref purse[h], ref beyond, want);
                shopping[h] -= want;
                today.market += want;
                return;
            }
            int units = (int)(want / b.price);
            if (units <= 0) return;
            int sold = Math.Min(units, b.stock);
            b.weekSold += sold;
            b.weekMissed += units - sold;
            if (sold < units) today.wentWithout++;
            if (sold == 0) return;
            long cost = sold * b.price;
            b.stock -= sold;
            if (h >= 0)
            {
                Pay(ref purse[h], ref b.cash, cost);
                shopping[h] = Math.Max(0, shopping[h] - cost);
            }
            else Pay(ref beyond, ref b.cash, cost);
            b.daySales += cost;
            today.sales += cost;
            today.purchases++;
            Restock(b, now);
        }

        /// <summary>At or below its reorder point, what's coming counted (or it would order the same again): orders, up to its level.</summary>
        void Restock(Business b, long now)
        {
            if (b.stock + b.onOrder > b.reorder) return;
            int need = b.upTo - b.stock - b.onOrder;
            while (need > 0)
            {
                int units = Math.Min(need, VANLOAD);
                need -= units;
                b.onOrder += units;
                today.orders++;
                // From a workshop here in a couple of hours; from beyond the gates in most of a day.
                double r = Layout.Hash(b.building + 449, (int)(now / TownClock.MINUTE % 1_000_003) + units);
                long wait = b.supplier >= 0 ? (long)((1 + 2 * r) * TownClock.HOUR) : (long)((14 + 10 * r) * TownClock.HOUR);
                waiting.Add(new GoodsOrder { shop = b, from = b.supplier >= 0 ? businesses[b.supplier] : null, units = units, placed = now, ready = now + wait });
            }
        }

        // --- The vans' part (Rounds.cs) --------------------------------------------------------------

        /// <summary>How many of the oldest orders ready a van picks between.</summary>
        const int ORDER_CHOICES = 8;

        /// <summary>The order for a van to take next: of the oldest few ready, the one nearest by `dist` (from its next call's building), or null.</summary>
        public GoodsOrder Next(long now, Func<int, double> dist)
        {
            GoodsOrder best = null;
            double bestD = double.PositiveInfinity;
            int seen = 0;
            foreach (var o in waiting)
            {
                if (o.ready > now) continue;
                double d = dist(o.NextCall);
                if (d < bestD)
                {
                    bestD = d;
                    best = o;
                }
                if (++seen >= ORDER_CHOICES) break;
            }
            return best;
        }

        public void Take(GoodsOrder o)
        {
            o.taken = true;
            waiting.Remove(o);
            carried.Add(o);
        }

        /// <summary>The van's gone (its shift over, or a player's taken it): the order waits for another, to be made up again.</summary>
        public void PutBack(GoodsOrder o)
        {
            if (!o.taken) return;
            o.taken = o.collected = false;
            carried.Remove(o);
            waiting.Insert(0, o);
        }

        /// <summary>The van's at the order's next call. True: that was the shop, and it's done.</summary>
        public bool Called(GoodsOrder o, long now)
        {
            if (o.from != null && !o.collected)
            {
                o.collected = true;
                return false;
            }
            carried.Remove(o);
            today.byVan++;
            Deliver(o, now);
            return true;
        }

        /// <summary>The goods are in, and paid for.</summary>
        void Deliver(GoodsOrder o, long now)
        {
            var b = o.shop;
            b.stock += o.units;
            b.onOrder -= o.units;
            long cost = o.units * UNIT_COST;
            if (o.from != null)
            {
                Pay(ref b.cash, ref o.from.cash, cost);
                Pay(ref o.from.cash, ref beyond, Cents(cost * MATERIALS));
                o.from.dayGoods += cost - Cents(cost * MATERIALS);
            }
            else
            {
                Pay(ref b.cash, ref beyond, cost);
                today.goodsIn += cost;
            }
            Pay(ref b.cash, ref beyond, (long)DELIVERY_COST);
            today.deliveries++;
            // (A shop that sold a lot while it waited may need more already.)
            Restock(b, now);
        }

        /// <summary>
        /// The town's life started again on day `day` (it fell behind its clock): what was on its vans waits for others, and
        /// the days it missed aren't made up.
        /// </summary>
        public void Resume(long day)
        {
            while (carried.Count > 0) PutBack(carried[carried.Count - 1]);
            for (long d = day - 1; d <= day + 2; d++) if (SheetFor(d) == null) Post(d, Sheet());
        }

        // --- The night's work ------------------------------------------------------------------------

        /// <summary>The end of day `td.day`: what's owed is paid, a seventh of the shops look at their prices, and the sheet for two days on is posted.</summary>
        public void Close(TownLife life, TownDay td, long now)
        {
            long day = td.day;
            Homes(life, td);
            foreach (var b in businesses)
            {
                if (b.shop >= 0)
                {
                    if (td.shopsOpen)
                    {
                        Pay(ref beyond, ref b.cash, b.visitors);
                        today.visitors += b.visitors;
                    }
                }
                else if (b.zone != Zone.Civic)
                {
                    // What it did today is sold beyond the gates: its pay, and a little over, less what the shops here bought.
                    long sold = Math.Max(0, Cents(b.dayPaid * 1.05) - b.dayGoods);
                    Pay(ref beyond, ref b.cash, sold);
                    today.exports += sold;
                    // (Its owners are beyond the gates too.)
                    if (b.cash > Keeps(b)) Pay(ref b.cash, ref beyond, b.cash - Keeps(b));
                }
                b.yesterdaySales = b.daySales;
                b.daySales = b.dayPaid = b.dayGoods = 0;
            }
            // Overdue, or no vans to bring them: they come by themselves.
            bool vans = life.options.vans && life.vans.Count > 0;
            for (int i = 0; i < waiting.Count; i++)
            {
                var o = waiting[i];
                if (o.ready > now - (vans ? OVERDUE : 0)) continue;
                waiting.RemoveAt(i--);
                Deliver(o, now);
            }
            double all = 0, shares = 0;
            foreach (var b in shops)
            {
                all += b.forecast;
                shares += b.openingShare;
            }
            foreach (var b in shops) if ((day + b.shop) % 7 == 0) Review(b, day, all, shares);
            foreach (var b in shops) Restock(b, now);
            meanPrice = Mean();
            Share();
            // The town's books balance: what taxes don't cover comes from beyond the gates (and what's over goes there).
            today.grant = -town;
            Pay(ref beyond, ref town, -town);
            Post(day + 2, Sheet());
            last = today;
            today = new Day();
        }

        /// <summary>Each household's night: pensions and pay from home in, housing and the rest out, tomorrow's shopping money set aside.</summary>
        void Homes(TownLife life, TownDay td)
        {
            foreach (var p in life.people)
            {
                if (p.household < 0 || p.id >= pay.Length || pay[p.id] == 0) continue;
                if (p.role == Role.Retiree) Pay(ref beyond, ref purse[p.household], pay[p.id]);
                else if (p.kind == PersonKind.AtHome && td.officesOpen) PayPerson(p, ref beyond);
            }
            for (int h = 0; h < purse.Length; h++)
            {
                // Nobody earning: helped. (Its income's what it was reckoned as, so it's exactly these.)
                if (income[h] <= SUPPORT) Pay(ref beyond, ref purse[h], SUPPORT);
                // What comes in goes out again, more of it the more they've put by over what they like to have.
                double spend = income[h] * spendFactor[h] * Math.Max(SPEND_LEAST, Math.Min(SPEND_MOST, purse[h] / (income[h] * PUT_BY_DAYS)));
                long out_ = Cents(income[h] * HOUSING + spend * (1 - HOUSING - SHOPS));
                Pay(ref purse[h], ref beyond, Math.Max(0, Math.Min(purse[h], out_)));
                shopping[h] = Math.Min(shopping[h] + Cents(spend * SHOPS), Cents(income[h] * SHOPS * SHOPPING_DAYS));
            }
        }

        // --- Partners (Minds.cs): what an awake townsperson and their player change ---------------

        /// <summary>How much of its usual a household spends (1; saving harder, less). Its purse grows by the rest.</summary>
        public readonly double[] spendFactor;

        /// <summary>`person`'s pay for a working day (or a day's pension), in cents; 0: none.</summary>
        public long PayOf(int person) => person >= 0 && person < pay.Length ? pay[person] : 0;

        /// <summary>What household `h` reckons on having coming in a day, after tax (cents).</summary>
        public long IncomeOf(int h) => h >= 0 && h < income.Length ? income[h] : 0;

        /// <summary>A working day's pay at `building` for `person`, as the books would have set it (cents).</summary>
        public long DayPayAt(int building, int person) =>
            Cents(YearsPay(Of(building), person) * (1 + PAY_SPREAD * (2 * Layout.Hash(person + 401, 53) - 1)) * 100 / WORKDAYS);

        /// <summary>Working days a year.</summary>
        public static double WorkDays => WORKDAYS;

        /// <summary>
        /// `p`'s pay for a working day is now `cents` (longer hours, a raise, another job): the payroll of the business
        /// they leave (`from`) and join (`to`) and their household's reckoned income follow. No money moves now: it's
        /// paid as before, day by day, so the books still sum to nothing.
        /// </summary>
        public void SetPay(Person p, long cents, Business from, Business to)
        {
            if (p.id < 0 || p.id >= pay.Length) return;
            long old = pay[p.id];
            if (from != null) from.payroll = Math.Max(0, from.payroll - old);
            if (to != null) to.payroll += cents;
            pay[p.id] = cents;
            if (p.household >= 0) income[p.household] = Math.Max(SUPPORT, income[p.household] + Cents((cents - old) * (1 - TAX) * 5 / 7));
        }

        /// <summary>Weeks of pay and a full shelf's worth.</summary>
        long Keeps(Business b) => Cents(b.payroll * 5 * KEEPS_WEEKS) + b.upTo * UNIT_COST;

        /// <summary>
        /// A shop's week looked over. Busier than it reckoned on (or sold out) and no dearer than the rest: a little dearer.
        /// Quieter, and no cheaper than the rest: a little cheaper. Otherwise it only orders more, or less: price or
        /// quantity, never both (Delli Gatti et al. 2011).
        /// </summary>
        void Review(Business b, long day, double all, double shares)
        {
            int asked = b.weekSold + b.weekMissed;
            double reckoned = Math.Max(1, b.forecast * 7);
            var rng = new Rng($"{seed}::prices::{day}::{b.building}");
            bool moves = rng.Chance(PRICE_CHANCE);
            double step = rng.Next() * PRICE_STEP;
            if (moves && (b.weekMissed > 0 || asked > reckoned * (1 + NOTICED)) && b.price <= meanPrice)
            {
                long to = Math.Min(Cents(UNIT_COST * (1 + MARKUP_MOST)), Math.Max(b.price + 1, Cents(b.price * (1 + step))));
                if (to > b.price) today.dearer++;
                b.price = to;
            }
            else if (moves && b.weekMissed == 0 && asked < reckoned * (1 - NOTICED) && b.price >= meanPrice)
            {
                long to = Math.Max(Cents(UNIT_COST * (1 + MARKUP_LEAST)), Math.Min(b.price - 1, Cents(b.price * (1 - step))));
                if (to < b.price) today.cheaper++;
                b.price = to;
            }
            b.forecast = Math.Max(0.5, b.forecast + LEARNING * (asked / 7.0 - b.forecast));
            SetLevels(b);
            // Its draw, towards how its share of the town's trade compares with the one it was opened with.
            if (all > 0 && b.openingShare > 0)
            {
                double doing = b.forecast / all / (b.openingShare / shares);
                b.draw = Math.Max(DRAW_LEAST, Math.Min(DRAW_MOST, b.draw + DRAW_SPEED * (doing - b.draw)));
            }
            long keeps = Keeps(b);
            if (b.cash > keeps)
            {
                today.dividends += b.cash - keeps;
                Pay(ref b.cash, ref owners, b.cash - keeps);
            }
            else if (b.cash < -keeps)
            {
                // Sold on: a new owner from beyond the gates pays what it owes and starts at the usual price.
                Pay(ref beyond, ref b.cash, keeps / 2 - b.cash);
                b.price = Cents(UNIT_COST * (1 + MARKUP));
                today.soldOn++;
            }
            b.weekSold = b.weekMissed = 0;
        }

        /// <summary>When it orders and up to what: enough to last till an order's in, however the days fall, and then the cheapest order there is.</summary>
        static void SetLevels(Business b)
        {
            double till = b.forecast * LEAD_DAYS;
            b.reorder = (int)Math.Ceiling(till + SURE * Math.Sqrt(till * BASKET));
            b.upTo = b.reorder + Math.Max((int)BASKET, (int)Math.Ceiling(Math.Sqrt(2 * b.forecast * DELIVERY_COST / HOLDING_COST)));
        }

        /// <summary>What the shops' owners are due, to the households by what each has (Lengnick 2013: who has money owns the shops).</summary>
        void Share()
        {
            long all = 0;
            foreach (long c in purse) all += Math.Max(0, c);
            if (owners <= 0 || all <= 0) return;
            long due = owners;
            for (int h = 0; h < purse.Length; h++)
            {
                if (purse[h] <= 0) continue;
                // (Each cut rounded down: the odd cents are there tomorrow.)
                Pay(ref owners, ref purse[h], (long)((double)due * purse[h] / all));
            }
        }

        double Mean()
        {
            double sum = 0, w = 0;
            foreach (var b in shops)
            {
                sum += b.price * b.openingShare;
                w += b.openingShare;
            }
            return w > 0 ? sum / w : 0;
        }

        double[] Sheet()
        {
            var o = new double[shops.Count];
            foreach (var b in shops) o[b.shop] = Exp(-PRICE_SENSE * (b.price / Math.Max(1, meanPrice) - 1)) * Math.Pow(b.draw, DRAW_POWER);
            return o;
        }

        void Post(long day, double[] sheet)
        {
            sheets[day & 3] = sheet;
            sheetDay[day & 3] = day;
        }

        /// <summary>Each shop's pull on day `day` for its price and its draw (to multiply its size and nearness by), or null if it's long gone.</summary>
        public double[] SheetFor(long day) => sheetDay[day & 3] == day ? sheets[day & 3] : null;

        // --- For Manage ------------------------------------------------------------------------------

        static double Dollars(long cents) => Math.Round(cents / 100.0, 2);

        /// <summary>The town's figures (TownLife.Summary): dollars.</summary>
        public Dictionary<string, object> Summary()
        {
            int empty = 0;
            foreach (var b in shops) if (b.stock == 0) empty++;
            var sorted = (long[])purse.Clone();
            Array.Sort(sorted);
            return new Dictionary<string, object>
            {
                ["priceIndex"] = Math.Round(PriceIndex, 1),
                ["householdMoney"] = sorted.Length > 0 ? Dollars(sorted[sorted.Length / 2]) : 0,
                ["shops"] = shops.Count,
                ["emptyShelves"] = empty,
                ["ordersWaiting"] = waiting.Count,
                ["ordersOnVans"] = carried.Count,
                ["today"] = Figures(today),
                ["yesterday"] = last == null ? null : Figures(last),
            };
        }

        static Dictionary<string, object> Figures(Day d) => new Dictionary<string, object>
        {
            ["wages"] = Dollars(d.wages),
            ["sales"] = Dollars(d.sales),
            ["purchases"] = d.purchases,
            ["wentWithout"] = d.wentWithout,
            ["deliveries"] = d.deliveries,
            ["taxes"] = Dollars(d.taxes),
        };

        /// <summary>A business's own figures (TownLife.AboutBuilding), or null: nobody works there.</summary>
        public Dictionary<string, object> About(int building)
        {
            var b = Of(building);
            if (b == null) return null;
            var o = new Dictionary<string, object> { ["payroll"] = Dollars(b.payroll) };
            if (b.shop < 0) return o;
            o["price"] = Dollars(b.price);
            o["againstTown"] = Math.Round(100 * (b.price / Math.Max(1, meanPrice) - 1), 1);
            o["stock"] = b.stock;
            o["fullShelf"] = b.upTo;
            o["onOrder"] = b.onOrder;
            o["salesToday"] = Dollars(b.daySales);
            o["salesYesterday"] = Dollars(b.yesterdaySales);
            o["draw"] = Math.Round(b.draw, 2);
            o["local"] = b.supplier >= 0;
            return o;
        }
    }
}

// Possession (docs/possession.md, docs/possession-contract.md): what the sim knows
// about a townsperson for a player looking for someone to possess, or playing one;
// and the commands they give, done as the sim does anything (a trip at the front of
// their day, a pay rise on the books).
//
// The sim decides; a language model, on the game server, only narrates it. Every
// fact the narrator says comes from here, and every command is checked here before
// it happens: someone at the school gate can't go to the shops, a retired man can't
// take a job.
//
//   People(query)       the town's residents, filtered, sorted and paged (finding someone)
//   Mind(id)            one person: who, their day, their money, how happy, the shops
//                       near them and the jobs going, and what they could do now
//   Order(id, act, …)   do one act: go_home, go_to, go_work, go_near (to a spot: where a
//                       player is), walk, visit, skip_next, extra_hours, normal_hours,
//                       ask_raise, change_job, save_more, spend_normally (`value.drive`:
//                       the trip by car); restore (the server's saved standing, after the
//                       sim restarts)

using System;
using System.Collections.Generic;
using System.Linq;
using Porchlight.Core;
using Porchlight.Explore;
using Porchlight.Model;

namespace Porchlight.Life
{
    /// <summary>A search of the town's people (GET /mp/minds/people). Unset: anything.</summary>
    public sealed class PeopleQuery
    {
        public string q { get; set; }
        public string gender { get; set; }
        public int ageMin { get; set; } = -1;
        public int ageMax { get; set; } = -1;
        public string household { get; set; }
        public string work { get; set; }
        public string money { get; set; }
        public string sort { get; set; }
        public int offset { get; set; }
        public int limit { get; set; } = 50;
        /// <summary>Only these people (the server's partners, for the awake list).</summary>
        public List<int> ids { get; set; }
    }

    public sealed partial class TownLife
    {
        /// <summary>What a partner and their player have changed about someone, kept till they're released.</summary>
        public sealed class Standing
        {
            /// <summary>Their working day's pay before any of it (cents).</summary>
            public long basePay = -1;
            /// <summary>Hours against their usual (1.25: ten more a week).</summary>
            public double hours = 1;
            /// <summary>Raises won, multiplied together.</summary>
            public double raise = 1;
            /// <summary>The job they moved to (a building id), or -1.</summary>
            public int job = -1;
            /// <summary>How they've felt about how things have gone: added to their mood.</summary>
            public int mood;
        }

        readonly Dictionary<int, Standing> standings = new Dictionary<int, Standing>();

        Standing StandingOf(int id)
        {
            if (!standings.TryGetValue(id, out var s)) standings[id] = s = new Standing();
            return s;
        }

        /// <summary>Days of income `money` is, for a household reckoning on `income` a day.</summary>
        static int DaysOf(long money, long income) => income > 0 ? (int)Math.Min(9999, money / income) : 9999;

        static string GenderWord(char g) => g == 'f' ? "woman" : g == 'm' ? "man" : "nonbinary";

        /// <summary>A household's kind, as the search filters say it.</summary>
        static string HouseholdKind(string kind) =>
            kind == "single" || kind == "single retiree" ? "alone" :
            kind == "couple" ? "couple" : kind == "retired couple" ? "retired" :
            kind == "sharers" ? "sharers" : "family";

        string HouseholdWords(Person p)
        {
            if (p.household < 0 || p.household >= households.Count) return "Lives out of town";
            var (kind, members) = households[p.household];
            int children = members.Count(m => people[m].role == Role.Child);
            int others = members.Count - 1;
            if (others == 0) return "Lives alone";
            if (kind == "sharers") return $"Shares a home with {(others == 1 ? "a housemate" : $"{others} housemates")}";
            if (p.role == Role.Child) return $"Lives with {(members.Count - 1 - (children - 1) == 1 ? "a parent" : "their parents")}{(children > 1 ? $" and {(children == 2 ? "a brother or sister" : $"{children - 1} brothers and sisters")}" : "")}";
            int adults = members.Count - children;
            string partner = adults >= 2 ? "a partner" : null;
            string kids = children == 0 ? null : children == 1 ? "a child" : $"{children} children";
            return "Lives with " + (partner != null && kids != null ? $"{partner} and {kids}" : partner ?? kids);
        }

        /// <summary>What they do for a living, as the filters say it: working, home, none, retired, student.</summary>
        string WorkKind(Person p)
        {
            if (p.role == Role.Child || p.kind == PersonKind.Student) return "student";
            if (p.role == Role.Retiree) return "retired";
            if (p.kind == PersonKind.Worker || p.kind == PersonKind.CommuterIn) return "working";
            return economy != null && economy.PayOf(p.id) > 0 ? "home" : "none";
        }

        /// <summary>Their job: where, what kind of place, and its pay a year (dollars); null if none.</summary>
        Dictionary<string, object> JobOf(Person p, Func<int, int> building)
        {
            string kind = WorkKind(p);
            long day = economy?.PayOf(p.id) ?? 0;
            if (kind == "home") return new Dictionary<string, object> { ["place"] = "Home", ["kind"] = "Works from home", ["pay"] = YearOf(day) };
            if (kind != "working") return null;
            string place = p.work.border ? "Out of town" : PlaceText(p.work, building);
            string what = p.work.border ? "Commutes out" : WorkplaceKind(p.work.id);
            return new Dictionary<string, object> { ["place"] = place, ["kind"] = what, ["pay"] = YearOf(day), ["building"] = p.work.border ? -1 : building != null ? building(p.work.id) : p.work.id };
        }

        static long YearOf(long dayCents) => (long)Math.Round(dayCents * Economy.WorkDays / 100.0);

        string WorkplaceKind(int b)
        {
            if (economy?.Of(b) is Business biz)
            {
                if (biz.kind == BuildingKind.School) return "School";
                if (biz.kind == BuildingKind.FireStation) return "Fire station";
                if (biz.kind == BuildingKind.Supermarket) return "Supermarket";
                if (biz.kind == BuildingKind.PetrolStation) return "Petrol station";
                switch (biz.zone)
                {
                    case Zone.Retail: case Zone.MixedUse: return "Shop";
                    case Zone.Office: return "Office";
                    case Zone.Industrial: return "Workshop";
                    case Zone.Civic: return "The town";
                }
            }
            return "Workplace";
        }

        /// <summary>One person as a search shows them (a Person in the contract, less the server's taken/mine).</summary>
        public Dictionary<string, object> PersonCard(int id, Func<int, int> building)
        {
            if (id < 0 || id >= people.Count) return null;
            var p = people[id];
            string name = NameOf(id);
            char g = PersonNames.GenderOf(seed, id);
            long income = p.household >= 0 ? economy?.IncomeOf(p.household) ?? 0 : 0;
            long money = p.household >= 0 && economy != null ? economy.purse[p.household] : 0;
            Vec2 at = p.slot >= 0 && personSlots[p.slot].shown ? new Vec2(personSlots[p.slot].x, personSlots[p.slot].y) : Door(p.at);
            return new Dictionary<string, object>
            {
                ["id"] = id,
                ["name"] = name,
                ["first"] = name.Split(' ')[0],
                ["gender"] = GenderWord(g),
                ["age"] = p.age,
                ["role"] = p.role == Role.Child ? "child" : p.role == Role.Retiree ? "retiree" : "adult",
                ["household"] = HouseholdWords(p),
                ["householdKind"] = p.household >= 0 ? HouseholdKind(households[p.household].kind) : null,
                ["work"] = JobOf(p, building),
                ["workKind"] = WorkKind(p),
                ["money"] = money / 100,
                ["moneyDays"] = DaysOf(money, income),
                ["doing"] = DoingWords(p, building),
                ["at"] = new[] { Round(at.x), Round(at.y) },
            };
        }

        /// <summary>What they're doing, in a sentence: "Walking to Rosa's Café for lunch", "At work at Mill Street Books".</summary>
        string DoingWords(Person p, Func<int, int> building)
        {
            string held = HeldText(p.id);
            if (held != null) return held;
            if (p.trip != null)
            {
                string how = p.trip.mode == Mode.Drive ? "Driving" : p.trip.mode == Mode.Bus ? "On the bus" : "Walking";
                string to = PlaceText(p.trip.to, building);
                switch (p.trip.purpose)
                {
                    case Purpose.Home: return $"{how} home";
                    case Purpose.Work: return $"{how} to work at {to}";
                    case Purpose.School: return $"{how} to school";
                    case Purpose.Lunch: return $"{how} to {to} for lunch";
                    case Purpose.Shop: return $"{how} to {to} to shop";
                    case Purpose.Walk: return "Out for a walk";
                    default: return $"{how} to {to}";
                }
            }
            if (p.where == Where.OffMap) return "Out of town";
            if (!p.at.border && p.at.id == MARKET) return p.kind == PersonKind.Stallholder ? "At their stall at the market" : "At the market";
            if (p.at.Same(p.home)) return "At home";
            if (p.at.Same(p.work)) return p.kind == PersonKind.Student ? "At school" : $"At work at {PlaceText(p.work, building)}";
            return $"At {PlaceText(p.at, building)}";
        }

        /// <summary>The town's residents who match `q`: { total, people } (a page of PersonCards).</summary>
        public Dictionary<string, object> People(PeopleQuery q, Func<int, int> building)
        {
            var match = new List<(Person p, string name, long money, long pay, int days)>();
            string text = string.IsNullOrWhiteSpace(q.q) ? null : q.q.Trim();
            HashSet<int> only = q.ids != null ? new HashSet<int>(q.ids) : null;
            foreach (var p in people)
            {
                if (p.household < 0) continue;
                if (only != null && !only.Contains(p.id)) continue;
                if (q.ageMin >= 0 && p.age < q.ageMin) continue;
                if (q.ageMax >= 0 && p.age > q.ageMax) continue;
                if (!string.IsNullOrEmpty(q.gender) && GenderWord(PersonNames.GenderOf(seed, p.id)) != q.gender) continue;
                if (!string.IsNullOrEmpty(q.household) && HouseholdKind(households[p.household].kind) != q.household) continue;
                if (!string.IsNullOrEmpty(q.work) && WorkKind(p) != q.work) continue;
                long income = economy?.IncomeOf(p.household) ?? 0;
                long money = economy != null ? economy.purse[p.household] : 0;
                int days = DaysOf(money, income);
                if (q.money == "short" && days >= 14) continue;
                if (q.money == "ok" && (days < 14 || days > 60)) continue;
                if (q.money == "comfortable" && days <= 60) continue;
                string name = NameOf(p.id);
                if (text != null && name.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                match.Add((p, name, money, economy?.PayOf(p.id) ?? 0, days));
            }
            IEnumerable<(Person p, string name, long money, long pay, int days)> sorted = q.sort switch
            {
                "age" => match.OrderBy(m => m.p.age).ThenBy(m => m.name, StringComparer.Ordinal),
                "pay" => match.OrderByDescending(m => m.pay).ThenBy(m => m.name, StringComparer.Ordinal),
                "money" => match.OrderBy(m => m.days).ThenBy(m => m.name, StringComparer.Ordinal),
                _ => match.OrderBy(m => m.name, StringComparer.Ordinal),
            };
            int limit = Math.Max(1, Math.Min(200, q.limit));
            var page = sorted.Skip(Math.Max(0, q.offset)).Take(limit).Select(m => PersonCard(m.p.id, building)).ToList();
            return new Dictionary<string, object> { ["total"] = match.Count, ["people"] = page };
        }

        // --- One mind ---------------------------------------------------------------------------

        /// <summary>How happy they are, part by part (0-100 each): money, security, work, time, people, mood.</summary>
        List<Dictionary<string, object>> Happiness(Person p, Func<int, int> building)
        {
            var parts = new List<Dictionary<string, object>>();
            void Part(string key, string label, double score, string note) => parts.Add(new Dictionary<string, object>
            {
                ["key"] = key, ["label"] = label, ["score"] = (int)Math.Round(Math.Max(0, Math.Min(100, score))), ["note"] = note,
            });
            var st = standings.TryGetValue(p.id, out var s) ? s : null;
            long income = p.household >= 0 ? economy?.IncomeOf(p.household) ?? 0 : 0;
            long money = p.household >= 0 && economy != null ? economy.purse[p.household] : 0;
            int size = p.household >= 0 ? households[p.household].members.Count : 1;
            // Money: the log of the household's income a head (Kahneman & Deaton 2010; Killingsworth 2021): each doubling the same.
            double yearHead = income * 365.0 / 100 / Math.Max(1, size);
            Part("money", "Money", 55 + 22 * Math.Log(Math.Max(1000, yearHead) / 25000, 2), $"${income * 365 / 100:N0} a year coming in at home");
            // Security: days they could live on what's put by (ours: rich but a week from ruin doesn't score well).
            int days = DaysOf(money, income);
            Part("security", "Security", days * 100.0 / 60, days >= 9999 ? "Nothing coming in to measure it by" : $"{days} days' income put by");
            // Work: a job if they want one; retirement and school are their own.
            string wk = WorkKind(p);
            double work = wk == "working" || wk == "home" ? 68 + 10 * Math.Log(st?.raise ?? 1, 1.05) : wk == "none" ? 25 : 70;
            Part("work", "Work", work, wk == "working" ? $"Works at {PlaceText(p.work, building)}" : wk == "home" ? "Works from home" : wk == "none" ? "Looking for work" : wk == "retired" ? "Retired" : "At school");
            // Time: free hours and the commute (Stutzer & Frey 2008: a long commute isn't made up for).
            double commute = wk == "working" && !p.work.border ? Geo.Dist(Door(p.home), Door(p.work)) : wk == "working" ? 160 : 0;
            double hours = st?.hours ?? 1;
            Part("time", "Time", 78 - Math.Min(28, commute / 6) - (hours - 1) * 120, (hours > 1 ? "Working longer hours; " : "") + (commute > 0 ? $"a {Math.Max(2, (int)Math.Round(commute / 8))}-minute commute" : "no commute"));
            // People: who they live with, and who they see (Holt-Lunstad et al. 2010).
            int seen = p.recent?.Count(t => t.purpose == Purpose.Visit) ?? 0;
            Part("people", "People", (size == 1 ? 38 : size == 2 ? 62 : 72) + 8 * seen, size == 1 ? "Lives alone" : $"Lives with {size - 1} other{(size == 2 ? "" : "s")}");
            // Mood: their own, drifting, plus how things have gone with their partner.
            double mood = 40 + 35 * new Rng($"{seed}::mood::{p.id}::{TownClock.DayOf(Now)}").Next() + (st?.mood ?? 0);
            Part("mood", "Mood", mood, mood >= 65 ? "In good spirits" : mood >= 45 ? "Even" : "Low");
            return parts;
        }

        /// <summary>
        /// Everything a mind can draw on: who they are, today, money, happiness, the shops near home (with their prices
        /// against the town's), the jobs going that pay more, and the places they could go now.
        /// </summary>
        public Dictionary<string, object> Mind(int id, Func<int, int> building)
        {
            var o = PersonCard(id, building);
            if (o == null) return null;
            var p = people[id];
            o["clock"] = TownClock.Format(Now);
            o["weekday"] = TownClock.DayOf(Now);
            o["pay"] = YearOf(economy?.PayOf(p.id) ?? 0);
            o["income"] = p.household >= 0 ? (economy?.IncomeOf(p.household) ?? 0) * 365 / 100 : 0;
            o["home"] = PlaceText(p.home, building);
            o["homeBuilding"] = p.home.border ? -1 : building != null ? building(p.home.id) : p.home.id;
            o["happiness"] = Happiness(p, building);
            o["today"] = Day(p, building)["entries"];
            o["atHome"] = p.trip == null && p.at.Same(p.home);
            o["onTrip"] = p.trip != null;
            var st = standings.TryGetValue(p.id, out var s) ? s : null;
            o["standing"] = st == null ? null : new Dictionary<string, object> { ["hours"] = st.hours, ["raise"] = st.raise, ["job"] = st.job >= 0 && building != null ? building(st.job) : st.job };
            o["spend"] = p.household >= 0 && economy != null ? economy.spendFactor[p.household] : 1;
            // When they first set off for work or school on a working day: what they'd recognise as their routine.
            for (int k = 0; k < p.plan.Count; k++)
                if (p.plan[k].depart >= 0 && (p.plan[k].purpose == Purpose.Work || p.plan[k].purpose == Purpose.School))
                {
                    o["leaves"] = TownClock.Format(DayStart(p.day) + p.plan[k].depart);
                    break;
                }
            if (p.next < p.plan.Count && p.plan[p.next].depart >= 0)
            {
                var n = p.plan[p.next];
                o["next"] = new Dictionary<string, object> { ["clock"] = TownClock.Format(DayStart(p.day) + n.depart), ["what"] = $"{PurposeText(n.purpose)}: {PlaceText(n.to, building)}", ["purpose"] = n.purpose.ToString(), ["with"] = n.with > 0 };
            }
            // Household: the others' first names.
            if (p.household >= 0)
                o["family"] = households[p.household].members.Where(m => m != id).Select(m => new Dictionary<string, object>
                {
                    ["name"] = NameOf(m).Split(' ')[0], ["age"] = people[m].age, ["role"] = people[m].role == Role.Child ? "child" : people[m].role == Role.Retiree ? "retiree" : "adult",
                }).ToList();
            // The shops near home, with their prices against the town's.
            var near = new List<Dictionary<string, object>>();
            if (economy != null && !p.home.border)
            {
                var home = Door(p.home);
                foreach (var b in economy.shops.OrderBy(b => Geo.Dist(Door(Place.Building(b.building)), home)).Take(5))
                    near.Add(new Dictionary<string, object>
                    {
                        ["building"] = building != null ? building(b.building) : b.building,
                        ["name"] = PlaceText(Place.Building(b.building), building),
                        ["minutes"] = Math.Max(1, (int)Math.Round(Geo.Dist(Door(Place.Building(b.building)), home) / 8)),
                        ["againstTown"] = economy.meanPrice > 0 ? (int)Math.Round(100 * (b.price / economy.meanPrice - 1)) : 0,
                        ["stock"] = b.stock > 0,
                    });
            }
            o["shops"] = near;
            // Jobs going that pay them more (working-age adults only), nearest home first.
            var jobs = new List<Dictionary<string, object>>();
            if (economy != null && p.role == Role.Adult && !p.home.border)
            {
                long now = economy.PayOf(p.id);
                var home = Door(p.home);
                foreach (var b in economy.businesses.Where(b => b.zone != Zone.Civic && (p.work.border || b.building != p.work.id))
                    .OrderBy(b => Geo.Dist(Door(Place.Building(b.building)), home)))
                {
                    long pay = economy.DayPayAt(b.building, p.id);
                    if (pay <= now * 1.04) continue;
                    jobs.Add(new Dictionary<string, object>
                    {
                        ["building"] = building != null ? building(b.building) : b.building,
                        ["name"] = PlaceText(Place.Building(b.building), building),
                        ["kind"] = WorkplaceKind(b.building),
                        ["pay"] = YearOf(pay),
                        ["minutes"] = Math.Max(1, (int)Math.Round(Geo.Dist(Door(Place.Building(b.building)), home) / 8)),
                    });
                    if (jobs.Count == 3) break;
                }
            }
            o["openings"] = jobs;
            // Everywhere in town with a name, to be sent to by it ("go to the town hall"): its businesses, civic ones too.
            var places = new List<Dictionary<string, object>>();
            if (economy != null)
                foreach (var b in economy.businesses)
                    places.Add(new Dictionary<string, object>
                    {
                        ["building"] = building != null ? building(b.building) : b.building,
                        ["name"] = PlaceText(Place.Building(b.building), building),
                        ["kind"] = WorkplaceKind(b.building),
                        ["minutes"] = Math.Max(1, (int)Math.Round(Geo.Dist(Door(Place.Building(b.building)), Door(p.home)) / 8)),
                    });
            o["places"] = places;
            return o;
        }

        // --- Acts -------------------------------------------------------------------------------

        static Dictionary<string, object> Done(string what, string town = null) => new Dictionary<string, object> { ["ok"] = true, ["what"] = what, ["town"] = town };
        static Dictionary<string, object> Refused(string why) => new Dictionary<string, object> { ["ok"] = false, ["reason"] = why };

        /// <summary>
        /// Person `id` does `act` (`place`: a building id where it needs one; `value`: restore's hours, raise, mood and
        /// spend, its `place` the job they moved to). The answer: { ok,
        /// what (what happened, in a sentence), town (a line for the chat's town notices) } or { ok: false, reason }.
        /// </summary>
        public Dictionary<string, object> Order(int id, string act, int place, Func<int, int> building, Dictionary<string, double> value = null)
        {
            if (id < 0 || id >= people.Count) return Refused("There's nobody by that id.");
            var p = people[id];
            string first = NameOf(id).Split(' ')[0];
            if (p.role == Role.Child) return Refused("Children don't take orders from anyone.");
            if (p.household < 0) return Refused($"{first} doesn't live in town.");
            var st = StandingOf(id);
            if (st.basePay < 0) st.basePay = economy?.PayOf(id) ?? 0;
            long tod = TownClock.TimeOfDay(Now);
            switch (act)
            {
                case "go_home":
                {
                    if (p.trip == null && p.at.Same(p.home)) return Refused($"{first}'s already home.");
                    if (Duty(p) is string duty) return Refused(duty);
                    if (ByCar(p, value) is string noCar) return Refused(noCar);
                    Insert(p, new Planned { depart = tod, to = p.home, purpose = Purpose.Home });
                    return Done((p.trip != null ? "Heading home once this trip's done" : "Heading home now") + (driveNext.Contains(p.id) ? ", by car." : "."), $"{first} set off home.");
                }
                case "go_to":
                {
                    if (place < 0) return Refused("Go where?");
                    var to = Place.Building(place);
                    if (!net.access.ContainsKey(place)) return Refused("There's no way in to there.");
                    if (Duty(p) is string duty) return Refused(duty);
                    // Their day's done and tomorrow's drawn up: they've turned in.
                    if (tod > 23 * TownClock.HOUR) return Refused($"It's late: {first}'s turned in for the night.");
                    bool shop = economy?.Of(place)?.shop >= 0;
                    if (ByCar(p, value) is string noCar) return Refused(noCar);
                    Insert(p, new Planned { depart = tod, to = to, purpose = shop ? Purpose.Shop : Purpose.Visit });
                    // A while there, then home, unless their day has them off somewhere before that.
                    long back = tod + 45 * TownClock.MINUTE;
                    bool soon = p.next + 1 < p.plan.Count && p.plan[p.next + 1].depart >= 0 && p.plan[p.next + 1].depart < back + 15 * TownClock.MINUTE;
                    if (!soon && back < TownClock.DAY) p.plan.Insert(p.next + 1, new Planned { depart = back, to = p.home, purpose = Purpose.Home });
                    string name = PlaceText(to, building);
                    return Done($"Off to {name}{(driveNext.Contains(p.id) ? " by car" : "")}{(p.trip != null ? " once this trip's done" : "")}.", $"{first} set off for {name}.");
                }
                case "walk":
                {
                    // A walk round the neighbourhood, as the town's own walks go (People.cs Walk): on foot to a turning
                    // point a few minutes from home, a shop to look in or a street of houses, and straight back.
                    if (Duty(p) is string duty) return Refused(duty);
                    if (tod > 23 * TownClock.HOUR) return Refused($"It's late: {first}'s turned in for the night.");
                    if (p.home.border || homesList.Count == 0) return Refused($"{first} lives out of town.");
                    var rng = new Rng($"{seed}::walk::{id}::{Now}");
                    var home = Door(p.home);
                    int turn = -1;
                    for (int k = 0; k < 40 && turn < 0; k++)
                    {
                        int b = shops.Count > 0 && rng.Chance(0.4) ? rng.Pick(shops) : rng.Pick(homesList);
                        double d = Geo.Dist(home, Door(Place.Building(b)));
                        if (b != p.home.id && d >= WALK_MIN && d <= WALK_MAX && net.access.ContainsKey(b)) turn = b;
                    }
                    if (turn < 0) return Refused($"There's nowhere to walk to from {first}'s door.");
                    Insert(p, new Planned { depart = tod, to = Place.Building(turn), purpose = Purpose.Walk });
                    // Back as soon as they're there.
                    if (tod + 10 * TownClock.MINUTE < TownClock.DAY) p.plan.Insert(p.next + 1, new Planned { depart = tod + 10 * TownClock.MINUTE, to = p.home, purpose = Purpose.Home });
                    string past = economy?.Of(turn)?.shop >= 0 ? $", as far as {PlaceText(Place.Building(turn), building)}" : " round the neighbourhood";
                    return Done($"Out for a walk{past}{(p.trip != null ? ", once this trip's done" : "")}, then home.", $"{first} went out for a walk.");
                }
                case "visit":
                {
                    // Round to the nearest neighbour's for an hour, then home.
                    if (Duty(p) is string duty) return Refused(duty);
                    if (tod > 22 * TownClock.HOUR) return Refused($"It's too late to call on anyone.");
                    if (p.home.border || homesList.Count < 2) return Refused($"{first} lives out of town.");
                    var from = Door(p.home);
                    int near = -1;
                    double best = double.PositiveInfinity;
                    foreach (int b in homesList)
                    {
                        if (b == p.home.id || !net.access.ContainsKey(b)) continue;
                        double d = Geo.Dist(Door(Place.Building(b)), from);
                        if (d < best) { best = d; near = b; }
                    }
                    if (near < 0) return Refused($"{first} has no neighbours to call on.");
                    Insert(p, new Planned { depart = tod, to = Place.Building(near), purpose = Purpose.Visit });
                    long back = tod + TownClock.HOUR;
                    if (back < TownClock.DAY) p.plan.Insert(p.next + 1, new Planned { depart = back, to = p.home, purpose = Purpose.Home });
                    return Done($"Round to the neighbours' for an hour{(p.trip != null ? ", once this trip's done" : "")}.", $"{first} called on the neighbours.");
                }
                case "go_work":
                {
                    if (p.work.border) return Refused($"{first} works out of town: that's a trip for the morning.");
                    if (WorkKind(p) != "working") return Refused($"{first} hasn't a job to go to.");
                    if (p.at.Same(p.work) && p.trip == null) return Refused($"{first}'s at work already.");
                    if (Duty(p) is string duty) return Refused(duty);
                    if (tod > 23 * TownClock.HOUR) return Refused($"It's late: {first}'s turned in for the night.");
                    if (ByCar(p, value) is string noCar) return Refused(noCar);
                    Insert(p, new Planned { depart = tod, to = p.work, purpose = Purpose.Work });
                    long back = tod + 2 * TownClock.HOUR;
                    if (back < TownClock.DAY) p.plan.Insert(p.next + 1, new Planned { depart = back, to = p.home, purpose = Purpose.Home });
                    return Done($"Off to work at {PlaceText(p.work, building)}{(driveNext.Contains(p.id) ? " by car" : "")}{(p.trip != null ? " once this trip's done" : "")}.", $"{first} went in to work.");
                }
                case "go_near":
                {
                    // To wherever someone is (a player, in the game): the nearest door to that spot, for a while.
                    if (value == null || !value.TryGetValue("x", out double x) || !value.TryGetValue("y", out double y)) return Refused("Go where?");
                    if (Duty(p) is string duty) return Refused(duty);
                    if (tod > 23 * TownClock.HOUR) return Refused($"It's late: {first}'s turned in for the night.");
                    var spot = new Vec2(x, y);
                    int near = -1;
                    double best = double.PositiveInfinity;
                    foreach (int b in net.access.Keys)
                    {
                        double d = Geo.Dist(Door(Place.Building(b)), spot);
                        if (d < best) { best = d; near = b; }
                    }
                    if (near < 0) return Refused("There's nowhere near there to go.");
                    if (p.at.Same(Place.Building(near)) && p.trip == null) return Refused($"{first}'s right there already.");
                    bool shop = economy?.Of(near)?.shop >= 0;
                    if (ByCar(p, value) is string noCar) return Refused(noCar);
                    Insert(p, new Planned { depart = tod, to = Place.Building(near), purpose = shop ? Purpose.Shop : Purpose.Visit });
                    long back = tod + 45 * TownClock.MINUTE;
                    if (back < TownClock.DAY) p.plan.Insert(p.next + 1, new Planned { depart = back, to = p.home, purpose = Purpose.Home });
                    return Done($"Off towards {PlaceText(Place.Building(near), building)}{(driveNext.Contains(p.id) ? " by car" : "")}{(p.trip != null ? " once this trip's done" : "")}.", $"{first} set off across town.");
                }
                case "skip_next":
                {
                    if (p.next >= p.plan.Count || p.plan[p.next].depart < 0) return Refused($"{first} has nothing else planned today.");
                    var n = p.plan[p.next];
                    if (n.with > 0 || n.purpose == Purpose.DropOff || n.purpose == Purpose.PickUp) return Refused($"Someone's counting on {first} for that one.");
                    if (n.to.Same(p.home)) return Refused($"That's {first} going home: skip it and they'd never get there.");
                    p.plan.RemoveAt(p.next);
                    ScheduleNext(p);
                    return Done($"Skipped: {Lower(PurposeText(n.purpose))} ({PlaceText(n.to, building)}).");
                }
                case "extra_hours":
                case "normal_hours":
                {
                    if (WorkKind(p) != "working" && WorkKind(p) != "home") return Refused($"{first} hasn't a job to work longer at.");
                    double h = act == "extra_hours" ? 1.25 : 1;
                    if (Math.Abs(st.hours - h) < 1e-9) return Refused(act == "extra_hours" ? $"{first}'s already working longer hours." : $"{first}'s on usual hours.");
                    st.hours = h;
                    Repay(p, st);
                    return Done(act == "extra_hours" ? "Ten more hours a week, paid." : "Back to usual hours.");
                }
                case "ask_raise":
                {
                    if (WorkKind(p) != "working") return Refused($"{first} hasn't an employer to ask.");
                    var b = p.work.border ? null : economy?.Of(p.work.id);
                    double chance = b == null ? 0.35 : b.cash > b.payroll * 30 ? 0.65 : b.cash > b.payroll * 10 ? 0.4 : 0.15;
                    bool yes = new Rng($"{seed}::raise::{TownClock.DayOf(Now)}::{id}::{st.raise:F4}").Chance(chance);
                    if (!yes)
                    {
                        st.mood -= 3;
                        return Refused(b != null && b.cash <= b.payroll * 10 ? "They said business is too slow for raises right now." : "They said not this time.");
                    }
                    st.raise *= 1.05;
                    st.mood += 4;
                    Repay(p, st);
                    return Done("A 5% raise, from the next working day.");
                }
                case "change_job":
                {
                    if (p.role != Role.Adult) return Refused($"{first}'s retired.");
                    var to = economy?.Of(place);
                    if (to == null || to.zone == Zone.Civic) return Refused("They aren't hiring.");
                    if (!p.work.border && p.work.id == place) return Refused($"{first} already works there.");
                    long newPay = economy.DayPayAt(place, id);
                    var from = p.work.border || p.kind != PersonKind.Worker ? null : economy.Of(p.work.id);
                    // The sim decides who gets the job: the better the pay, the more go for it.
                    double chance = Math.Max(0.3, 0.9 - 0.6 * Math.Max(0, (double)newPay / Math.Max(1, economy.PayOf(id)) - 1));
                    if (!new Rng($"{seed}::hired::{TownClock.DayOf(Now)}::{id}::{place}").Chance(chance)) { st.mood -= 4; return Refused($"{PlaceText(Place.Building(place), building)} took someone else."); }
                    p.work = Place.Building(place);
                    if (p.kind == PersonKind.AtHome) p.kind = PersonKind.Worker;
                    Rostered(p);
                    st.job = place;
                    st.basePay = newPay;
                    st.mood += 6;
                    economy.SetPay(p, Cents(newPay * st.hours * st.raise), from, to);
                    return Done($"Hired at {PlaceText(p.work, building)}, starting tomorrow.", $"{first} got a job at {PlaceText(p.work, building)}.");
                }
                case "save_more":
                case "spend_normally":
                {
                    if (economy == null) return Refused("The town has no economy running.");
                    double f = act == "save_more" ? 0.8 : 1;
                    if (Math.Abs(economy.spendFactor[p.household] - f) < 1e-9) return Refused(act == "save_more" ? "They're already saving hard." : "They're spending as usual.");
                    economy.spendFactor[p.household] = f;
                    return Done(act == "save_more" ? "The household spends a fifth less, and puts it by." : "Spending as usual again.");
                }
                case "restore":
                {
                    // The server's saved standing, after the sim started again (the books aren't saved: docs/economy.md).
                    if (value == null) return Refused("Nothing to restore.");
                    // The job they moved to: `place`, like every act's building.
                    if (place >= 0 && economy?.Of(place) is Business to && (p.work.border || p.work.id != place))
                    {
                        var from = p.work.border || p.kind != PersonKind.Worker ? null : economy.Of(p.work.id);
                        p.work = Place.Building(place);
                        if (p.kind == PersonKind.AtHome) p.kind = PersonKind.Worker;
                        Rostered(p);
                        st.job = place;
                        st.basePay = economy.DayPayAt(place, id);
                        economy.SetPay(p, st.basePay, from, to);
                    }
                    if (value.TryGetValue("hours", out double hh)) st.hours = hh;
                    if (value.TryGetValue("raise", out double r)) st.raise = r;
                    if (value.TryGetValue("mood", out double m)) st.mood = (int)m;
                    Repay(p, st);
                    if (value.TryGetValue("spend", out double sp) && economy != null) economy.spendFactor[p.household] = sp;
                    return Done("Restored.");
                }
                case "release":
                {
                    // Back to sleep: the plans they agreed run their course, the money and job stay theirs.
                    standings.Remove(id);
                    return Done("Asleep again.");
                }
            }
            return Refused($"There's no such act as {act}.");
        }

        static long Cents(double c) => (long)Math.Floor(c + 0.5);

        void Repay(Person p, Standing st)
        {
            if (economy == null || st.basePay <= 0) return;
            var b = p.work.border || p.kind != PersonKind.Worker ? null : economy.Of(p.work.id);
            economy.SetPay(p, Cents(st.basePay * st.hours * st.raise), b, b);
        }

        /// <summary>Something they can't drop now (null: nothing): a child waiting to be taken or fetched.</summary>
        string Duty(Person p)
        {
            if (p.trip != null && (p.trip.purpose == Purpose.DropOff || p.trip.purpose == Purpose.PickUp))
                return $"{NameOf(p.id).Split(' ')[0]}'s taking a child to or from school.";
            if (p.waiters != null && p.waiters.Count > 0) return $"Someone's waiting for {NameOf(p.id).Split(' ')[0]} to take them.";
            return null;
        }

        /// <summary>`trip` goes next in their day, now (or the moment the trip they're on is done).</summary>
        /// <summary>People told to take the car on their next trip (People.cs WouldDrive).</summary>
        readonly HashSet<int> driveNext = new HashSet<int>();

        /// <summary>`value.drive` set: the next trip by car. Null, or why not.</summary>
        string ByCar(Person p, Dictionary<string, double> value)
        {
            if (value == null || !value.TryGetValue("drive", out double d) || d <= 0) return null;
            string first = NameOf(p.id).Split(' ')[0];
            if (p.car < 0) return $"{first} hasn't got a car.";
            var c = cars[p.car];
            if (c.offMap || (p.trip == null && c.parkedBy != p.at.id)) return $"{first}'s car isn't here.";
            driveNext.Add(p.id);
            return null;
        }

        void Insert(Person p, Planned trip)
        {
            // Their day was done and tomorrow's drawn up: back to today, for this and whatever follows it (home after);
            // tomorrow's drawn again once they're home, and comes out the same (EconomyCheck: drawn twice, the same).
            long today = TownClock.DayOf(Now);
            if (p.day > today)
            {
                p.day = today;
                p.plan.Clear();
                p.next = 0;
            }
            if (p.next < p.plan.Count && p.plan[p.next].depart < 0)
            {
                p.plan.Clear();
                p.next = 0;
            }
            if (p.next > p.plan.Count) p.next = p.plan.Count;
            p.plan.Insert(p.next, trip);
            Schedule(K_TRIP, p.id, Now);
        }
    }
}

// An editor's buildings (Skeleton.buildings; docs/street-editor.md §14).
//
// - Apply (BuildingsStage, once the town has picked its hall, schools and services): a house, shop or workshop
//   taken away is gone, and one made another of those is that. The town's own (a church, a school, the fire
//   station, a corner store) are the town's to place: an edit at one does nothing, and the edit screen doesn't
//   offer it.
// - Match (the sim, the game, the draft worker): which building each name, trade and favourite is on now. At the
//   building where it was made, if there's still one of the same kind there; else, for a named building or a
//   favourite, the nearest building of that kind no other edit has. So a favourite lasts through a regeneration,
//   perhaps a few doors along. A plain kind change or removal stays where it was made (or is no more).
//
// - SkateShop: which shop is the town's skate shop (one of the high street's, from the town's seed).
//
// Pure: the skate shop's pick from its own stream, else no random numbers. `Checks buildingedits` tests it.

using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Gen
{
    public static class BuildingEdits
    {
        /// <summary>The kinds an editor may take away or change, and change to.</summary>
        public static bool Everyday(BuildingKind k) => k == BuildingKind.House || k == BuildingKind.Shop || k == BuildingKind.Workshop;

        /// <summary>How far (tiles) a name or favourite goes looking for its building once it's gone from where it was made.</summary>
        public const double REMATCH_REACH = 40;

        static Vec2 Middle(Building b) => Geo.PolygonCentroid(b.footprint);

        /// <summary>
        /// The buildings with the editor's removals and kind changes made, the town's last word on them (its hall,
        /// schools and services picked): only a house, shop or workshop is touched, a corner store made something else
        /// is no longer one, and if any went the ids are numbered again (and every list of them with them).
        /// </summary>
        public static List<Building> Apply(Skeleton sk, List<Building> list, List<Neighbourhood> hoods, TownServices services)
        {
            if (sk == null || sk.buildings.Count == 0) return list;
            var corner = new HashSet<int>(services?.cornerStores ?? new List<int>());
            bool gone = false;
            var kept = new List<Building>(list.Count);
            foreach (var b in list)
            {
                // A corner store is the neighbourhood's: it can be renamed, not changed or taken away.
                var o = Everyday(b.kind) && !corner.Contains(b.id) ? sk.BuildingAt(Middle(b)) : null;
                if (o != null && o.removed)
                {
                    gone = true;
                    continue;
                }
                if (o?.kind != null) b.kind = o.kind.Value;
                kept.Add(b);
            }
            if (!gone) return kept;
            var newId = new Dictionary<int, int>();
            for (int i = 0; i < kept.Count; i++)
            {
                newId[kept[i].id] = i;
                kept[i].id = i;
            }
            int Id(int old) => old >= 0 && newId.TryGetValue(old, out int n) ? n : -1;
            List<int> Ids(List<int> l) => l.ConvertAll(Id).FindAll(x => x >= 0);
            if (hoods != null)
                foreach (var h in hoods)
                {
                    h.schoolBuildingId = Id(h.schoolBuildingId);
                    h.cornerShopIds = Ids(h.cornerShopIds);
                }
            if (services != null)
            {
                services.fireStation = Id(services.fireStation);
                services.clinic = Id(services.clinic);
                services.petrolStation = Id(services.petrolStation);
                services.supermarkets = Ids(services.supermarkets);
                services.cornerStores = Ids(services.cornerStores);
                services.highStreet = Ids(services.highStreet);
            }
            return kept;
        }

        /// <summary>
        /// The names and trades an editor gave the town's buildings, by building id (TownLife.buildingOverrides); and the
        /// town's skate shop (SkateShop), unless an editor gave its building a trade of its own.
        /// </summary>
        public static Dictionary<int, (string name, Explore.Trade? trade)> NamesOf(TownModel model)
        {
            var o = new Dictionary<int, (string, Explore.Trade?)>();
            var edits = Match(model.@params?.skeleton, model.buildings);
            foreach (var kv in edits)
            {
                Explore.Trade? trade = kv.Value.trade != null && System.Enum.TryParse<Explore.Trade>(kv.Value.trade, out var t) ? t : (Explore.Trade?)null;
                if (kv.Value.name != null || trade != null) o[kv.Key] = (kv.Value.name, trade);
            }
            int skate = SkateShop(model, edits);
            if (skate >= 0) o[skate] = (o.TryGetValue(skate, out var named) ? named.Item1 : null, Explore.Trade.Skate);
            return o;
        }

        /// <summary>
        /// The town's skate shop (where Drop in starts): a shop on the high street (any shop, without one), picked from
        /// the town's seed, that an editor hasn't given a trade; or -1 for a town with no shop. Its building id.
        /// </summary>
        public static int SkateShop(TownModel model, Dictionary<int, BuildingOverride> edits = null)
        {
            edits ??= Match(model.@params?.skeleton, model.buildings);
            bool Free(int id) => id >= 0 && id < model.buildings.Count && model.buildings[id].kind == BuildingKind.Shop
                && !(edits.TryGetValue(id, out var e) && e.trade != null);
            // An editor's own skate shop is the town's.
            foreach (var kv in edits)
                if (kv.Value.trade == nameof(Explore.Trade.Skate) && kv.Key >= 0 && kv.Key < model.buildings.Count) return kv.Key;
            var pool = new List<int>();
            foreach (int id in model.services.highStreet) if (Free(id)) pool.Add(id);
            if (pool.Count == 0)
                for (int id = 0; id < model.buildings.Count; id++) if (Free(id)) pool.Add(id);
            if (pool.Count == 0) return -1;
            pool.Sort();
            return pool[(int)(new Rng($"{model.seed}::skate-shop").Next() * pool.Count)];
        }

        /// <summary>The town's favourites (an editor's, Skeleton.buildings), by building id, with their names.</summary>
        public static List<(int building, string name)> Favorites(TownModel model)
        {
            var o = new List<(int, string)>();
            foreach (var kv in Match(model.@params?.skeleton, model.buildings))
            {
                if (!kv.Value.favorite) continue;
                var b = model.buildings[kv.Key];
                Explore.Trade? trade = kv.Value.trade != null && System.Enum.TryParse<Explore.Trade>(kv.Value.trade, out var t) ? t : (Explore.Trade?)null;
                string name = kv.Value.name ?? Explore.Storefronts.Of(model.seed, b.id, 0, b.kind, null, trade)?.name ?? $"{Names.Of(b.kind)} {b.id}";
                o.Add((kv.Key, name));
            }
            o.Sort((a, b) => string.CompareOrdinal(a.Item2, b.Item2));
            return o;
        }

        /// <summary>
        /// Each building's edit with a name, trade or favourite, by building id: where it was made, else (a name or a
        /// favourite) the nearest building of its kind within REMATCH_REACH that no other has. Removed ones, none.
        /// </summary>
        public static Dictionary<int, BuildingOverride> Match(Skeleton sk, IReadOnlyList<Building> buildings)
        {
            var o = new Dictionary<int, BuildingOverride>();
            if (sk == null || sk.buildings.Count == 0) return o;
            var wanted = sk.buildings.FindAll(b => !b.removed && (b.name != null || b.trade != null || b.favorite));
            if (wanted.Count == 0) return o;
            var mids = new Vec2[buildings.Count];
            for (int i = 0; i < buildings.Count; i++) mids[i] = Middle(buildings[i]);
            var lost = new List<BuildingOverride>();
            // Where they were made, first: the nearest building's middle within MATCH_BUILDING, if it's of the kind
            // edited (or any everyday kind when no kind was set).
            foreach (var w in wanted)
            {
                int at = -1;
                double best = Skeleton.MATCH_BUILDING;
                for (int i = 0; i < buildings.Count; i++)
                {
                    double d = Geo.Dist(mids[i], w.at);
                    if (d <= best && !o.ContainsKey(i)) { best = d; at = i; }
                }
                // Of the kind it was made, or a shop if it was given a trade.
                var want = w.kind ?? (w.trade != null ? BuildingKind.Shop : (BuildingKind?)null);
                if (at >= 0 && (want == null || buildings[at].kind == want)) o[at] = w;
                else lost.Add(w);
            }
            // Then the lost names and favourites, each to the nearest of its kind that's free (a shop if it had a trade).
            foreach (var w in lost)
            {
                if (w.name == null && !w.favorite) continue;
                var kind = w.kind ?? (w.trade != null ? BuildingKind.Shop : (BuildingKind?)null);
                int at = -1;
                double best = REMATCH_REACH;
                for (int i = 0; i < buildings.Count; i++)
                {
                    if (o.ContainsKey(i) || (kind != null ? buildings[i].kind != kind : !Everyday(buildings[i].kind))) continue;
                    double d = Geo.Dist(mids[i], w.at);
                    if (d < best) { best = d; at = i; }
                }
                if (at >= 0) o[at] = w;
            }
            return o;
        }
    }
}

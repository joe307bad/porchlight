// Stage 7b: buildings. Each lot (except the plaza and the parks) may get one
// rectangular building on whole tiles: the largest rectangle inside the lot
// whose whole front edge looks onto the road across a front yard (none in the
// urban transect zones), set back a little from the rear and sides when there's
// room. The building faces the road it fronts. What it is and how tall comes
// from its block's transect zone (TownPlan.Rules). The biggest lot near the
// center gets the church, and the building nearest the plaza becomes the hall.
// Each neighbourhood gets a school near its middle (Perry's neighbourhood unit).
// What a building is comes from the land's value (LandStage): shops where it's
// highest, a high street of shops along the main roads through the centre,
// workshops in the industrial wedge. Then the shops and services by threshold
// (Retail): a fire station, a clinic, supermarkets, the petrol station and the
// corner stores. The plaza is the market place.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Model;

namespace Porchlight.Gen
{
    public sealed class BuildingsStage : IStepwiseStage
    {
        const double INSET = 0.15;
        /// <summary>How far in from its tiles' edges a building is drawn (Rendering/WorldParts), ground floor and all.</summary>
        public const double DRAWN_INSET = 0.04;
        const double SMOOTHING_SLACK = 0.1;
        const double MIN_YARD = 0.5;
        /// <summary>The narrowest a building is, each way (tiles): nothing thinner is built (LotsStage.MIN_WIDTH keeps lots as wide).</summary>
        public const int MIN_SIDE = 2;
        const double CHURCH_REACH = 0.45;
        /// <summary>Lots built on between one share of the work and the next (Steps).</summary>
        const int LOTS_A_STEP = 8;

        sealed class Rect
        {
            public int x0, y0, x1, y1; // inclusive

            public Rect Copy() => new Rect { x0 = x0, y0 = y0, x1 = x1, y1 = y1 };
        }

        public string Name => "buildings";

        public TownModel Run(TownModel model, Rng rng) => Stepwise.Drain<TownModel>(done => Steps(model, rng, done));

        /// <summary>The buildings, a share of the lots at a time (Run, all at once).</summary>
        public IEnumerable<string> Steps(TownModel model, Rng rng, Action<TownModel> done)
        {
            int w = model.width, h = model.height;
            var p = model.@params;
            var C = model.center;
            var D = model.downtown;
            double R = model.townRadius;
            var g = Parcels.Ground(model);
            var plaza = new HashSet<int>();
            foreach (var l in model.landmarks) if (l.kind == LandmarkKind.Plaza) foreach (int id in l.lotIds) plaza.Add(id);

            int church = -1;
            double churchArea = 0;
            foreach (var lot in model.lots)
            {
                if (plaza.Contains(lot.id) || Geo.Dist(Geo.PolygonCentroid(lot.polygon), D) > R * CHURCH_REACH) continue;
                double a = Math.Abs(Geo.PolygonArea(lot.polygon));
                if (a > churchArea)
                {
                    churchArea = a;
                    church = lot.id;
                }
            }

            var parks = model.ParkBlockSet();
            var carParks = model.CarParkLots();
            bool Arterial(int e) => e >= 0 && e < model.roads.edges.Count && model.roads.edges[e].cls == RoadClass.Arterial;
            var list = new List<Building>();
            var landmarks = new List<Landmark>(model.landmarks);
            // Each lot's building (or none), a pure function of the lot: shared out over threads where there are some.
            Building Place(Lot lot)
            {
                if (plaza.Contains(lot.id) || parks.Contains(lot.blockId) || carParks.Contains(lot.id)) return null;
                bool isChurch = lot.id == church;
                var lotRng = Rng.Local(model.seed, Regions.Stream(model, "buildings", Geo.PolygonCentroid(lot.polygon)), Signature.OfPolygon(lot.polygon));
                double d = Math.Min(1, Geo.Dist(Geo.PolygonCentroid(lot.polygon), D) / R);
                var rule = TownPlan.Rules(model.blocks[lot.blockId].transect);
                if (!isChurch && !lotRng.Chance(p.buildingDensity * (0.7 + 0.3 * (1 - d)))) return null;
                // Some of the centre's lots are left open: courtyards among the towers.
                if (!isChurch && p.courtyards > 0 && rule.courtyards && lotRng.Chance(p.courtyards)) return null;
                var tiles = Parcels.TilesIn(lot.polygon, null, w, h);
                var counts = Parcels.FrontageCounts(tiles, g, w, h);
                int max = Math.Max(Math.Max(counts[0], counts[1]), Math.Max(counts[2], counts[3]));
                int facingIndex = Array.IndexOf(counts, max);
                double maxSide = Math.Max(p.maxBuildingSize, rule.buildingSide) + (isChurch ? 2 : 0);
                var lotTiles = new HashSet<int>(tiles);
                // The urban zones' buildings stand right on the sidewalk; only the
                // sub-urban houses further out get a front yard.
                double setback = rule.setback ? p.frontSetback : 0;
                var gaps = KerbGaps(model, tiles);
                Rect rect;
                double yard = setback;
                for (; ; yard -= 0.5)
                {
                    rect = BestRect(tiles, lotTiles, gaps, facingIndex, maxSide, yard, g, w, h);
                    if (rect != null || yard <= MIN_YARD) break;
                }
                if (rect == null) return null;
                SetBack(rect, facingIndex, lotTiles, ReachFor(yard), g, w, h, lotRng);

                var lotMid = Geo.PolygonCentroid(lot.polygon);
                bool highStreet = false;
                if (model.blocks[lot.blockId].transect >= Transect.T4 && d < p.downtown + HIGH_STREET_REACH)
                    foreach (var kv in Parcels.AdjacentRoadEdges(tiles, g, w, h)) if (Arterial(kv.Key)) highStreet = true;
                bool industrial = model.industry != null && model.industry.Contains(C, R, lotMid);
                var kind = isChurch ? BuildingKind.Church : PickKind(d, p, rule, LandStage.At(model, lotMid), highStreet, industrial, model.industry != null, lotRng);
                if (!isChurch) kind = Wanted(model, lot, kind);
                // With courtyards about, a lot with no room for a proper tower is one more.
                if (kind == BuildingKind.Shop && p.courtyards > 0 && rule.courtyards && (rect.x1 - rect.x0 + 1) * (rect.y1 - rect.y0 + 1) < 4) return null;
                var footprint = new List<Vec2>
                {
                    new Vec2(rect.x0 + INSET, rect.y0 + INSET),
                    new Vec2(rect.x1 + 1 - INSET, rect.y0 + INSET),
                    new Vec2(rect.x1 + 1 - INSET, rect.y1 + 1 - INSET),
                    new Vec2(rect.x0 + INSET, rect.y1 + 1 - INSET),
                };
                var covered = new List<TilePos>();
                for (int y = rect.y0; y <= rect.y1; y++)
                    for (int x = rect.x0; x <= rect.x1; x++)
                        covered.Add(new TilePos(x, y));
                var building = new Building
                {
                    lotId = lot.id,
                    footprint = footprint,
                    tiles = covered,
                    kind = kind,
                    floors = FloorsFor(kind, rule, lotRng),
                    facing = Parcels.FACINGS[facingIndex],
                };
                return building;
            }
            Regions.Count(model);
            if (model.lots.Count > 0) Regions.At(model, Geo.PolygonCentroid(model.lots[0].polygon));
            var placed = new Building[model.lots.Count];
            if (Work.ForEach != null)
            {
                Work.ForEach(placed.Length, i => placed[i] = Place(model.lots[i]));
                yield return "/lots";
            }
            else
            {
                for (int i = 0; i < placed.Length; i++)
                {
                    if ((i + 1) % LOTS_A_STEP == 0) yield return "/lots";
                    placed[i] = Place(model.lots[i]);
                }
            }
            foreach (var building in placed)
            {
                if (building == null) continue;
                building.id = list.Count;
                list.Add(building);
                if (building.kind == BuildingKind.Church) landmarks.Add(new Landmark { id = landmarks.Count, kind = LandmarkKind.Church, at = Geo.PolygonCentroid(building.footprint), lotIds = new List<int> { building.lotId } });
            }


            // Park land for the people now housed (LandStage.MoreParks): the blocks kept green lose their buildings.
            yield return "/parks";
            var planned = model.With();
            var keep = new HashSet<int>();
            foreach (var lot in model.lots) if (plaza.Contains(lot.id) || lot.id == church) keep.Add(lot.blockId);
            var more = LandStage.MoreParks(model, list, b => Retail.Households(model, b), keep);
            if (more.Count > 0)
            {
                var green = new HashSet<int>(more);
                list = list.FindAll(b => !green.Contains(model.lots[b.lotId].blockId));
                for (int i = 0; i < list.Count; i++) list[i].id = i;
                planned.parkBlocks = new List<int>(model.parkBlocks);
                planned.parkBlocks.AddRange(more);
                planned.landValue = LandStage.Value(planned, g, planned.industry, planned.ParkBlockSet());
            }
            Landmark plazaMark = null;
            foreach (var l in model.landmarks) if (l.kind == LandmarkKind.Plaza) { plazaMark = l; break; }
            if (plazaMark != null)
            {
                var plazaAt = plazaMark.at;
                Building hall = null;
                foreach (var b in list)
                {
                    if (b.kind == BuildingKind.Church || b.tiles.Count < 9) continue;
                    if (hall == null || Geo.Dist(Geo.PolygonCentroid(b.footprint), plazaAt) < Geo.Dist(Geo.PolygonCentroid(hall.footprint), plazaAt)) hall = b;
                }
                if (hall != null)
                {
                    hall.kind = BuildingKind.Hall;
                    hall.floors = 2;
                }
            }
            yield return "/schools";
            var hoods = Neighbourhoods(planned, list, g);
            yield return "/services";
            TownServices services = null;
            foreach (var part in Retail.PlaceSteps(planned, list, g, sv => services = sv)) yield return "/services" + part;
            // Each corner store is its neighbourhood's.
            foreach (int id in services.cornerStores)
            {
                int hood = model.blocks[model.lots[list[id].lotId].blockId].neighbourhood;
                if (hood >= 0 && hood < hoods.Count) hoods[hood].cornerShopIds.Add(id);
            }
            // The plaza is the market place (stalls on market day: docs/city-research.md §6).
            if (plazaMark != null) landmarks.Add(new Landmark { id = landmarks.Count, kind = LandmarkKind.Market, at = plazaMark.at, lotIds = new List<int>(plazaMark.lotIds) });
            // An editor's buildings (Skeleton.buildings): houses, shops and workshops taken away gone, or made
            // another of those (the town's own, a school or a supermarket, it places itself).
            list = BuildingEdits.Apply(model.@params.skeleton, list, hoods, services);
            var next = planned.With();
            next.buildings = list;
            next.landmarks = landmarks;
            next.neighbourhoods = hoods;
            next.services = services;
            done(next);
        }

        /// <summary>A school has at least this many tiles.</summary>
        const int SCHOOL_MIN_TILES = 6;
        /// <summary>The high street runs this far (a share of the radius) past the centre (downtown) along the main roads.</summary>
        const double HIGH_STREET_REACH = 0.2;
        /// <summary>Of the lots on the high street outside the centre, this share are shops; of the industrial wedge's, this share workshops.</summary>
        const double HIGH_STREET_SHOPS = 0.6, WEDGE_WORKSHOPS = 0.6;
        /// <summary>The high street's share of shops goes with the town's towerShare, HIGH_STREET_SHOPS at its default.</summary>
        const double DEFAULT_TOWER_SHARE = 0.6;
        /// <summary>Workshops outside the wedge, at the edge: a few (a garage, a yard) in a town with a wedge, a quarter without.</summary>
        const double STRAY_WORKSHOPS = 0.04, EDGE_WORKSHOPS = 0.25;

        /// <summary>
        /// Each neighbourhood with blocks enough: its school, the building nearest its middle (with room enough).
        /// The buildings are changed in place (they're this stage's own); the neighbourhoods are copied.
        /// </summary>
        static List<Neighbourhood> Neighbourhoods(TownModel model, List<Building> list, Ground g)
        {
            int w = model.width, h = model.height;
            var hoodOf = new int[list.Count];
            var mid = new Vec2[list.Count];
            var byHood = new Dictionary<int, List<int>>();
            for (int i = 0; i < list.Count; i++)
            {
                hoodOf[i] = model.blocks[model.lots[list[i].lotId].blockId].neighbourhood;
                mid[i] = Geo.PolygonCentroid(list[i].footprint);
                if (!byHood.TryGetValue(hoodOf[i], out var l)) byHood[hoodOf[i]] = l = new List<int>();
                l.Add(i);
            }
            bool Civic(Building b) => b.kind == BuildingKind.Church || b.kind == BuildingKind.Hall || b.kind == BuildingKind.School;
            var hoods = new List<Neighbourhood>();
            foreach (var old in model.neighbourhoods)
            {
                var hood = new Neighbourhood { id = old.id, blockIds = old.blockIds, middle = old.middle, area = old.area, parkBlockId = old.parkBlockId };
                hoods.Add(hood);
                if (!PlanStage.Served(old) || !byHood.TryGetValue(old.id, out var mine)) continue;
                int school = -1;
                foreach (int i in mine)
                    if (!Civic(list[i]) && list[i].tiles.Count >= SCHOOL_MIN_TILES && (school < 0 || Geo.Dist(mid[i], hood.middle) < Geo.Dist(mid[school], hood.middle))) school = i;
                if (school < 0) continue;
                list[school].kind = BuildingKind.School;
                list[school].floors = 2;
                hood.schoolBuildingId = list[school].id;
            }

            // A school wherever an editor wanted one (Skeleton.regions) and the area hasn't one: its building nearest
            // its middle with room enough.
            for (int r = 0; r < Regions.Count(model); r++)
            {
                if (!Regions.Get(model, r).want.school) continue;
                var middle = Regions.Middle(model, r);
                int school = -1;
                bool has = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (Regions.At(model, mid[i]) != r) continue;
                    if (list[i].kind == BuildingKind.School) has = true;
                    else if (!Civic(list[i]) && list[i].tiles.Count >= SCHOOL_MIN_TILES && (school < 0 || Geo.Dist(mid[i], middle) < Geo.Dist(mid[school], middle))) school = i;
                }
                if (has || school < 0) continue;
                list[school].kind = BuildingKind.School;
                list[school].floors = 2;
            }

            return hoods;
        }

        /// <summary>
        /// A building's kind as an editor wanted its area (Skeleton.regions, and PlanStage.Wanted for its block's zone):
        /// a shop on a block given to shops, a house on one given to houses.
        /// </summary>
        static BuildingKind Wanted(TownModel model, Lot lot, BuildingKind kind)
        {
            int r = Regions.At(model, Geo.PolygonCentroid(model.blocks[lot.blockId].polygon));
            if (r < 0) return kind;
            var want = Regions.Get(model, r).want;
            if (!want.shops && !want.houses) return kind;
            bool shops = want.shops && (!want.houses || model.blocks[lot.blockId].transect >= Transect.T5);
            if (shops) return kind == BuildingKind.House || kind == BuildingKind.Workshop ? BuildingKind.Shop : kind;
            return kind == BuildingKind.Shop || kind == BuildingKind.Workshop ? BuildingKind.House : kind;
        }

        public List<string> Check(TownModel model)
        {
            var errors = CheckBuildings(model, Parcels.Ground(model));
            var parks = model.ParkBlockSet();
            var carParks = model.CarParkLots();
            foreach (var b in model.buildings)
                if (carParks.Contains(b.lotId)) return new List<string> { $"building {b.id} stands in car park on lot {b.lotId}" };
            foreach (var b in model.buildings)
                if (parks.Contains(model.lots[b.lotId].blockId)) return new List<string> { $"building {b.id} stands in a park (block {model.lots[b.lotId].blockId})" };
            foreach (var hood in model.neighbourhoods)
            {
                if (hood.schoolBuildingId >= 0 && model.buildings[hood.schoolBuildingId].kind != BuildingKind.School) errors.Add($"neighbourhood {hood.id}'s school {hood.schoolBuildingId} is a {Names.Of(model.buildings[hood.schoolBuildingId].kind)}");
                foreach (int s in hood.cornerShopIds)
                    if (model.buildings[s].kind != BuildingKind.Shop) errors.Add($"neighbourhood {hood.id}'s corner shop {s} is a {Names.Of(model.buildings[s].kind)}");
            }
            var sv = model.services;
            void Is(int id, BuildingKind k, string what)
            {
                if (id >= 0 && model.buildings[id].kind != k) errors.Add($"the {what} {id} is a {Names.Of(model.buildings[id].kind)}");
            }
            Is(sv.fireStation, BuildingKind.FireStation, "fire station");
            Is(sv.clinic, BuildingKind.Clinic, "clinic");
            Is(sv.petrolStation, BuildingKind.PetrolStation, "petrol station");
            foreach (int id in sv.supermarkets) Is(id, BuildingKind.Supermarket, "supermarket");
            foreach (int id in sv.cornerStores) Is(id, BuildingKind.Shop, "corner store");
            foreach (var b in model.buildings)
            {
                bool listed = b.kind switch
                {
                    BuildingKind.FireStation => b.id == sv.fireStation,
                    BuildingKind.Clinic => b.id == sv.clinic,
                    BuildingKind.PetrolStation => b.id == sv.petrolStation,
                    BuildingKind.Supermarket => sv.supermarkets.Contains(b.id),
                    _ => true,
                };
                if (!listed) errors.Add($"building {b.id} is a {Names.Of(b.kind)} the town doesn't list");
            }
            return errors;
        }

        public static List<string> CheckBuildings(TownModel model, Ground g)
        {
            int w = model.width, h = model.height;
            var p = model.@params;
            var owner = new int[w * h];
            for (int i = 0; i < owner.Length; i++) owner[i] = -1;
            // Each road's reach and box, and the cul-de-sacs, worked out once: a building only looks at the roads near it.
            var reachOf = new double[model.roads.edges.Count];
            var boxOf = new (double x0, double y0, double x1, double y1)[model.roads.edges.Count];
            for (int k = 0; k < model.roads.edges.Count; k++)
            {
                var e = model.roads.edges[k];
                reachOf[k] = Raster.RoadReach(e.kind, p);
                var bb = Geo.PolygonBounds(e.points);
                boxOf[k] = (bb.x0 - reachOf[k], bb.y0 - reachOf[k], bb.x1 + reachOf[k], bb.y1 + reachOf[k]);
            }
            var bulbs = Raster.Bulbs(model.roads.edges);
            foreach (var b in model.buildings)
            {
                if (b.tiles.Count == 0) return new List<string> { $"building {b.id} has no tiles" };
                {
                    int sx0 = int.MaxValue, sy0 = int.MaxValue, sx1 = int.MinValue, sy1 = int.MinValue;
                    foreach (var t in b.tiles) { sx0 = Math.Min(sx0, t.x); sy0 = Math.Min(sy0, t.y); sx1 = Math.Max(sx1, t.x); sy1 = Math.Max(sy1, t.y); }
                    if (sx1 - sx0 + 1 < MIN_SIDE || sy1 - sy0 + 1 < MIN_SIDE) return new List<string> { $"building {b.id} is only {sx1 - sx0 + 1}x{sy1 - sy0 + 1} tiles (under {MIN_SIDE} a side)" };
                }
                foreach (var t in b.tiles)
                {
                    int i = Grid.Index(t.x, t.y, w);
                    if (owner[i] >= 0) return new List<string> { $"buildings {owner[i]} and {b.id} overlap" };
                    owner[i] = b.id;
                    if (g.water[i] != 0) return new List<string> { $"building {b.id} stands in water" };
                    if (g.road.kind[i] != 0) return new List<string> { $"building {b.id} stands on a road" };
                    if (!Geo.PointInPolygon(new Vec2(t.x + 0.5, t.y + 0.5), b.footprint)) return new List<string> { $"building {b.id}'s tiles don't match its footprint" };
                }
                // As drawn: out to its tiles' edges (less DRAWN_INSET), clear of every sidewalk.
                int bx0 = int.MaxValue, by0 = int.MaxValue, bx1 = int.MinValue, by1 = int.MinValue;
                foreach (var t in b.tiles)
                {
                    bx0 = Math.Min(bx0, t.x);
                    by0 = Math.Min(by0, t.y);
                    bx1 = Math.Max(bx1, t.x + 1);
                    by1 = Math.Max(by1, t.y + 1);
                }
                var ring = new List<Vec2>
                {
                    new Vec2(bx0 + DRAWN_INSET, by0 + DRAWN_INSET), new Vec2(bx1 - DRAWN_INSET, by0 + DRAWN_INSET), new Vec2(bx1 - DRAWN_INSET, by1 - DRAWN_INSET),
                    new Vec2(bx0 + DRAWN_INSET, by1 - DRAWN_INSET), new Vec2(bx0 + DRAWN_INSET, by0 + DRAWN_INSET),
                };
                for (int k = 0; k < model.roads.edges.Count; k++)
                {
                    var box = boxOf[k];
                    if (bx1 < box.x0 || bx0 > box.x1 || by1 < box.y0 || by0 > box.y1) continue;
                    var e = model.roads.edges[k];
                    if (Geo.PolylineDistance(ring, e.points) < reachOf[k] - 1e-6) return new List<string> { $"building {b.id} stands on road {e.id}'s sidewalk" };
                }
                foreach (var bulb in bulbs)
                    if (Geo.DistToPolyline(bulb.at, ring) < Raster.BulbReach(p) - 1e-6) return new List<string> { $"building {b.id} stands on the sidewalk round road {bulb.edge}'s cul-de-sac" };
                int d = (int)b.facing;
                var (dx, dy) = Grid.DIRS4[d];
                var own = new HashSet<int>();
                foreach (var t in b.tiles) own.Add(Grid.Index(t.x, t.y, w));
                foreach (var t in b.tiles)
                {
                    int nx = t.x + dx, ny = t.y + dy;
                    if (nx >= 0 && ny >= 0 && nx < w && ny < h && own.Contains(Grid.Index(nx, ny, w))) continue;
                    bool fronts = false;
                    for (int k = 1; k <= ReachFor(p.frontSetback); k++)
                    {
                        int x = t.x + dx * k, y = t.y + dy * k;
                        if (x < 0 || y < 0 || x >= w || y >= h) break;
                        int i = Grid.Index(x, y, w);
                        if (Parcels.IsStreetTile(g, i))
                        {
                            fronts = true;
                            break;
                        }
                        if (owner[i] >= 0 || g.water[i] != 0 || g.road.kind[i] != 0) break;
                    }
                    if (!fronts) return new List<string> { $"building {b.id}'s front at {t.x},{t.y} doesn't meet the road it faces ({b.facing})" };
                }
            }
            return new List<string>();
        }

        /// <summary>
        /// How far each lot tile, as a building on it is drawn, stands from
        /// the outside of the nearest drawn sidewalk (or footpath), in tiles: below
        /// zero, a building there would stand on it.
        /// </summary>
        /// <summary>The least yard (tiles clear of the sidewalk) a building on a lot of this zone can come down to (Place's loop).</summary>
        internal static double YardFloor(GenParams p, TransectRule rule) => rule.setback ? Math.Min(p.frontSetback, MIN_YARD) : 0;

        /// <summary>Each tile's clearance (tiles) from the sidewalks: a building may stand on it with a yard no deeper.</summary>
        internal static Dictionary<int, double> KerbGaps(TownModel model, List<int> tiles)
        {
            int w = model.width;
            var p = model.@params;
            var o = new Dictionary<int, double>();
            if (tiles.Count == 0) return o;
            double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
            foreach (int t in tiles)
            {
                int x = t % w;
                int y = (t - x) / w;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x + 1);
                y1 = Math.Max(y1, y + 1);
            }
            double near = p.frontSetback + 3;
            var box = new List<Vec2> { new Vec2(x0, y0), new Vec2(x1, y0), new Vec2(x1, y1), new Vec2(x0, y1), new Vec2(x0, y0) };
            var roads = new List<RoadEdge>();
            foreach (var e in model.roads.edges)
            {
                bool inside = false;
                foreach (var q in e.points) if (q.x > x0 - near && q.x < x1 + near && q.y > y0 - near && q.y < y1 + near) { inside = true; break; }
                if (inside || Geo.PolylineDistance(box, e.points) < near) roads.Add(e);
            }
            var bulbs = Raster.Bulbs(model.roads.edges);
            foreach (int t in tiles)
            {
                int x = t % w;
                int y = (t - x) / w;
                var square = new List<Vec2>
                {
                    new Vec2(x + DRAWN_INSET, y + DRAWN_INSET), new Vec2(x + 1 - DRAWN_INSET, y + DRAWN_INSET), new Vec2(x + 1 - DRAWN_INSET, y + 1 - DRAWN_INSET),
                    new Vec2(x + DRAWN_INSET, y + 1 - DRAWN_INSET), new Vec2(x + DRAWN_INSET, y + DRAWN_INSET),
                };
                double gap = double.PositiveInfinity;
                foreach (var e in roads) gap = Math.Min(gap, Geo.PolylineDistance(square, e.points) - Raster.RoadReach(e.kind, p) - SMOOTHING_SLACK);
                foreach (var bulb in bulbs) gap = Math.Min(gap, Geo.DistToPolyline(bulb.at, square) - Raster.BulbReach(p) - SMOOTHING_SLACK);
                o[t] = gap;
            }
            return o;
        }

        /// <summary>How many tiles ahead a building's front may look for its street, for a yard of `yard` tiles.</summary>
        static int ReachFor(double yard) => (int)Math.Ceiling(yard) + 2;

        static Rect BestRect(List<int> tiles, HashSet<int> lotTiles, Dictionary<int, double> gaps, int facing, double maxSide, double yard, Ground g, int w, int h)
        {
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (int t in tiles)
            {
                int x = t % w;
                int y = (t - x) / w;
                x0 = Math.Min(x0, x);
                y0 = Math.Min(y0, y);
                x1 = Math.Max(x1, x);
                y1 = Math.Max(y1, y);
            }
            int bw = x1 - x0 + 1;
            int bh = y1 - y0 + 1;
            var inLot = new byte[bw * bh];
            var front = new byte[bw * bh];
            var (fx, fy) = Grid.DIRS4[facing];
            foreach (int t in tiles)
            {
                int x = t % w;
                int y = (t - x) / w;
                int li = (y - y0) * bw + (x - x0);
                // Never over the sidewalk; further back than that by the yard.
                if (gaps != null && (gaps.TryGetValue(t, out var gap) ? gap : double.PositiveInfinity) < yard) continue;
                inLot[li] = 1;
                if (StreetAhead(x, y, fx, fy, ReachFor(yard), lotTiles, g, w, h)) front[li] = 1;
            }
            var sat = new int[(bw + 1) * (bh + 1)];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                    sat[(y + 1) * (bw + 1) + x + 1] = inLot[y * bw + x] + sat[y * (bw + 1) + x + 1] + sat[(y + 1) * (bw + 1) + x] - sat[y * (bw + 1) + x];
            bool Filled(int ax, int ay, int bx, int by) =>
                sat[(by + 1) * (bw + 1) + bx + 1] - sat[ay * (bw + 1) + bx + 1] - sat[(by + 1) * (bw + 1) + ax] + sat[ay * (bw + 1) + ax] == (bx - ax + 1) * (by - ay + 1);
            bool HasFront(int ax, int ay, int bx, int by)
            {
                if (facing == 0) for (int x = ax; x <= bx; x++) if (front[ay * bw + x] == 0) return false;
                if (facing == 2) for (int x = ax; x <= bx; x++) if (front[by * bw + x] == 0) return false;
                if (facing == 1) for (int y = ay; y <= by; y++) if (front[y * bw + bx] == 0) return false;
                if (facing == 3) for (int y = ay; y <= by; y++) if (front[y * bw + ax] == 0) return false;
                return true;
            }
            Rect best = null;
            int bestArea = 0;
            for (int ay = 0; ay < bh; ay++)
            {
                for (int ax = 0; ax < bw; ax++)
                {
                    if (inLot[ay * bw + ax] == 0) continue;
                    for (int by = ay; by < Math.Min(bh, ay + maxSide); by++)
                    {
                        if (!Filled(ax, ay, ax, by)) break;
                        for (int bx = ax; bx < Math.Min(bw, ax + maxSide); bx++)
                        {
                            if (!Filled(ax, ay, bx, by)) break;
                            int area = (bx - ax + 1) * (by - ay + 1);
                            // No sliver of a building: MIN_SIDE tiles each way at least (a lot with no room for one stays grass).
                            if (bx - ax + 1 < MIN_SIDE || by - ay + 1 < MIN_SIDE) continue;
                            if (area > bestArea && HasFront(ax, ay, bx, by))
                            {
                                bestArea = area;
                                best = new Rect { x0 = ax + x0, y0 = ay + y0, x1 = bx + x0, y1 = by + y0 };
                            }
                        }
                    }
                }
            }
            return best;
        }

        static void SetBack(Rect rect, int facing, HashSet<int> lotTiles, int reach, Ground g, int w, int h, Rng rng)
        {
            bool depthAlongY = facing == 0 || facing == 2;
            int depth = depthAlongY ? rect.y1 - rect.y0 + 1 : rect.x1 - rect.x0 + 1;
            int width = depthAlongY ? rect.x1 - rect.x0 + 1 : rect.y1 - rect.y0 + 1;
            if (depth >= 4 && rng.Chance(0.7))
            {
                if (facing == 0) rect.y1--;
                else if (facing == 2) rect.y0++;
                else if (facing == 1) rect.x0++;
                else rect.x1--;
            }
            if (width >= 5 && rng.Chance(0.5))
            {
                var trial = rect.Copy();
                bool low = rng.Chance(0.5);
                if (depthAlongY)
                {
                    if (low) trial.x0++;
                    else trial.x1--;
                }
                else if (low) trial.y0++;
                else trial.y1--;
                if (FrontsStreet(trial, facing, lotTiles, reach, g, w, h))
                {
                    rect.x0 = trial.x0;
                    rect.y0 = trial.y0;
                    rect.x1 = trial.x1;
                    rect.y1 = trial.y1;
                }
            }
        }

        static bool FrontsStreet(Rect r, int facing, HashSet<int> lotTiles, int reach, Ground g, int w, int h)
        {
            var (dx, dy) = Grid.DIRS4[facing];
            for (int y = r.y0; y <= r.y1; y++)
                for (int x = r.x0; x <= r.x1; x++)
                    if (StreetAhead(x, y, dx, dy, reach, lotTiles, g, w, h)) return true;
            return false;
        }

        static bool StreetAhead(int x, int y, int dx, int dy, int reach, HashSet<int> lotTiles, Ground g, int w, int h)
        {
            for (int k = 1; k <= reach; k++)
            {
                int nx = x + dx * k, ny = y + dy * k;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) return false;
                int i = Grid.Index(nx, ny, w);
                if (Parcels.IsStreetTile(g, i)) return true;
                if (!lotTiles.Contains(i) || g.water[i] != 0) return false;
            }
            return false;
        }

        /// <summary>In the city centre, `d` (a share of the town radius) from the middle; a centre of 1 is everywhere.</summary>
        public static bool InCentre(double d, double downtown) => downtown >= 1 || d < downtown;

        /// <summary>
        /// Shops (offices and towers, in the centre) in the urban centre and core, more where the land's worth more;
        /// shops along the high street; workshops in the industrial wedge (or, a town without one, out at the edge).
        /// </summary>
        static BuildingKind PickKind(double d, GenParams p, TransectRule rule, double value, bool highStreet, bool industrial, bool hasWedge, Rng rng)
        {
            if (rule.shopShare > 0 && rng.Chance(Math.Min(1, p.towerShare * rule.shopShare * (0.6 + 0.8 * value)))) return BuildingKind.Shop;
            if (highStreet && rule.shopShare == 0 && rng.Chance(Math.Min(1, HIGH_STREET_SHOPS * p.towerShare / DEFAULT_TOWER_SHARE))) return BuildingKind.Shop;
            if (industrial && rng.Chance(WEDGE_WORKSHOPS)) return BuildingKind.Workshop;
            if (d > 0.7 && rng.Chance(hasWedge ? STRAY_WORKSHOPS : EDGE_WORKSHOPS)) return BuildingKind.Workshop;
            return BuildingKind.House;
        }

        static int FloorsFor(BuildingKind kind, TransectRule rule, Rng rng)
        {
            switch (kind)
            {
                case BuildingKind.Shop: return rng.Int(2, 3);
                case BuildingKind.Church:
                case BuildingKind.Hall:
                case BuildingKind.School: return 2;
                case BuildingKind.Workshop: return 1;
                default: return rng.Int(rule.houseFloorsMin, rule.houseFloorsMax);
            }
        }
    }
}

// Picnics laid out in the town (Explore/Together.cs's Picnics; the room's
// CityState.picnics): a red-and-white checked blanket on the grass, a park's
// picnic table on it (Catalog.PARK_KIT's, its benches joined on), and on the
// table a pie and a few bowls, laid along it as Feast lays a dining table.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using UnityEngine;

namespace Porchlight.Rendering
{
    /// <summary>A picnic as the room has it: its id, where its table stands (map tiles), which way it faces, and who laid it.</summary>
    public struct PicnicSpot
    {
        public string key;
        public double x, y, heading;
        public string by;
    }

    public sealed class PicnicViews
    {
        const string TABLE = "props/picnic-table";
        /// <summary>The blanket: this much bigger than the table each way (tiles), and this many checks along it.</summary>
        const double BLANKET_MARGIN = 0.07;
        const int CHECKS = 8;
        const int RED = 0xC8423A, WHITE = 0xF4EEE2;
        /// <summary>What's on the table, along its middle (Catalog.FEAST's bowls and pie), and how wide each is against the table's depth.</summary>
        static readonly string[] FOOD = { "props/bowl-mash", "props/pumpkin-pie", "props/bowl-cranberry" };
        const double FOOD_ACROSS = 0.2;

        readonly Transform root;
        readonly ModelLibrary library;
        readonly Palette palette = new Palette();
        readonly Dictionary<string, (GameObject go, PicnicSpot spot)> shown = new Dictionary<string, (GameObject, PicnicSpot)>();

        public PicnicViews(Transform root, ModelLibrary library)
        {
            this.root = root;
            this.library = library;
        }

        /// <summary>Draw these picnics (and no others): new ones laid out, moved ones moved, gone ones packed away.</summary>
        public void Sync(IReadOnlyList<PicnicSpot> picnics)
        {
            var keep = new HashSet<string>();
            foreach (var p in picnics)
            {
                keep.Add(p.key);
                if (shown.TryGetValue(p.key, out var had))
                {
                    if (had.spot.x == p.x && had.spot.y == p.y && had.spot.heading == p.heading) continue;
                    Free(had.go);
                }
                shown[p.key] = (Lay(p), p);
            }
            foreach (var key in new List<string>(shown.Keys))
                if (!keep.Contains(key))
                {
                    Free(shown[key].go);
                    shown.Remove(key);
                }
        }

        public void Clear() => Sync(Array.Empty<PicnicSpot>());

        GameObject Lay(PicnicSpot p)
        {
            var holder = new GameObject("picnic " + p.key);
            var t = holder.transform;
            t.SetParent(root, false);
            t.localPosition = Coords.Map(p.x, p.y, TownWorld.GroundUnder(root, p.x, p.y));
            t.localRotation = Coords.Yaw(p.heading);
            Blanket(t);
            if (!library.Has(TABLE)) return holder;
            var m = library.Get(TABLE);
            double s = Picnics.LENGTH / Math.Max(1e-3, m.size.x);
            var table = Props.Place(m, t, 0, 0, 0, s, s, s, 0.004);
            // The food on its top, as drawn (Feast measures a table the same way), along its middle.
            var box = Props.MeshBox(table, t);
            if (box == null) return holder;
            var b = box.Value;
            double top = b.max.y, depth = Math.Min(b.size.x, b.size.z) * 0.5;
            for (int k = 0; k < FOOD.Length; k++)
            {
                if (!library.Has(FOOD[k])) continue;
                var f = library.Get(FOOD[k]);
                double across = depth * FOOD_ACROSS * (FOOD[k].EndsWith("pie") ? 1.3 : 1);
                double fs = across / Math.Max(1e-3, Math.Max(f.size.x, f.size.z));
                double along = (k - (FOOD.Length - 1) / 2.0) * Picnics.LENGTH * 0.26;
                Props.Place(f, t, along, 0, k * 1.3, fs, fs, fs, top, castShadows: false);
            }
            return holder;
        }

        /// <summary>The checked blanket, flat on the grass under the table (in the picnic's own terms).</summary>
        void Blanket(Transform parent)
        {
            var mb = new MeshBuilder(palette);
            double hx = Picnics.LENGTH / 2 + BLANKET_MARGIN, hy = Picnics.DEPTH / 2 + BLANKET_MARGIN;
            double step = hx * 2 / CHECKS;
            int rows = Math.Max(1, (int)Math.Round(hy * 2 / step));
            double stepY = hy * 2 / rows;
            for (int i = 0; i < CHECKS; i++)
                for (int j = 0; j < rows; j++)
                    mb.Rect(-hx + i * step, -hy + j * stepY, -hx + (i + 1) * step, -hy + (j + 1) * stepY, 0.003, (i + j) % 2 == 0 ? RED : WHITE);
            mb.Build("blanket", parent, castShadows: false);
        }

        static void Free(GameObject go)
        {
            if (go == null) return;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                if (MeshBuilder.Made(mf.sharedMesh)) MeshBuilder.Free(mf.sharedMesh);
            UnityEngine.Object.Destroy(go);
        }
    }
}

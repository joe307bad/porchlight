// Shop signs drawn from each shop's identity (Explore/Storefronts.cs): the board's shape as a fan of the lit
// sign mesh, its edge (an inset border, a double line, a drop shadow, a scalloped rim, a marquee of bulbs that
// glow at night), and the lettering in the shop's own face (TextMeshPro, a font asset made once a face from the
// TTFs in Resources/Porchlight/Fonts). Hung out on a bracket (both faces) or flat over the shop front (a fascia).
// See docs/streetscape.md#signs.

using System;
using System.Collections.Generic;
using Porchlight.Core;
using Porchlight.Explore;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Porchlight.Rendering
{
    /// <summary>The sign faces as TextMeshPro font assets, made the first time each is wanted (dynamic: glyphs as they're used).</summary>
    public static class SignFonts
    {
        static readonly Dictionary<int, TMP_FontAsset> made = new Dictionary<int, TMP_FontAsset>();

        /// <summary>Face `i` of Storefronts.FONTS, or `fallback` if it can't be loaded.</summary>
        public static TMP_FontAsset Get(int i, TMP_FontAsset fallback)
        {
            if (made.TryGetValue(i, out var f)) return f ?? fallback;
            TMP_FontAsset asset = null;
            if (i >= 0 && i < Storefronts.FONTS.Length)
            {
                var font = Resources.Load<Font>("Porchlight/Fonts/" + Storefronts.FONTS[i]);
                if (font != null)
                {
                    asset = TMP_FontAsset.CreateFontAsset(font);
                    if (asset != null)
                    {
                        asset.name = Storefronts.FONTS[i];
                        // Glyphs it hasn't got (an accent a script lacks) come from the game's own face.
                        if (fallback != null) asset.fallbackFontAssetTable = new List<TMP_FontAsset> { fallback };
                    }
                }
            }
            if (asset == null) Debug.LogWarning($"signs: no face {(i >= 0 && i < Storefronts.FONTS.Length ? Storefronts.FONTS[i] : i.ToString())}; using the game's own");
            made[i] = asset;
            return asset ?? fallback;
        }
    }

    public sealed partial class TownWorld
    {
        /// <summary>A marquee's bulbs: how far apart (a share of the board's height) and how big, and their glow.</summary>
        const double BULB_SPACING = 0.22, BULB_SIZE = 0.07;
        const int BULB = 0xfff2c4;

        /// <summary>
        /// A shop's board centred on `centre` at height `h`, its face looking along `normal` (and its back along
        /// -`normal` if `twoSided`, a bracket sign's), `w` by `ht`, each face `off` out from the middle, in the shop's
        /// style: its shape, edge and colours lit at night, and `text` in its face. `frame`: a rooftop sign's.
        /// </summary>
        void Board(MeshBuilder glow, Vec2 centre, Vec2 normal, double h, double w, double ht, double off, Storefront f, string text, bool twoSided,
            RoofFrame? frame = null, string under = null)
        {
            var s = f.style;
            var across = new Vec2(-normal.y, normal.x);
            var outline = Storefronts.Outline(s.shape, w, ht);
            double unit = Math.Min(w, ht);
            var edge = frame switch
            {
                RoofFrame.Bulbs => SignEdge.Bulbs,
                RoofFrame.Neon => SignEdge.Double,
                RoofFrame.Wood => SignEdge.Border,
                RoofFrame.Plain => SignEdge.Plain,
                _ => s.edge,
            };
            int trim = frame == RoofFrame.Wood ? 0x7a5230 : s.trim;
            int trimGlow = frame == RoofFrame.Neon ? s.ink : edge == SignEdge.Bulbs ? BULB : 0;
            foreach (int face in twoSided ? new[] { 1, -1 } : new[] { 1 })
            {
                var n = new V3(normal.x * face, 0, normal.y * face);
                // A point on the board (u across, v up), `lift` out in front of this face.
                V3 P(Vec2 q, double lift)
                {
                    double o = (off + lift) * face;
                    // Seen from behind, u runs the other way: the back face is a mirror of the front.
                    double u = q.x * face;
                    return new V3(centre.x + normal.x * o + across.x * u, h + q.y, centre.y + normal.y * o + across.y * u);
                }
                void Fan(List<Vec2> ring, Vec2 mid, double lift, int colour, int lit)
                {
                    var c = P(mid, lift);
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var a = P(ring[i], lift);
                        var b = P(ring[(i + 1) % ring.Count], lift);
                        glow.Quad(c, a, b, b, colour, n, lit);
                    }
                }
                void Ring(List<Vec2> outer, List<Vec2> inner, double lift, int colour, int lit)
                {
                    for (int i = 0; i < outer.Count; i++)
                    {
                        int j = (i + 1) % outer.Count;
                        glow.Quad(P(outer[i], lift), P(outer[j], lift), P(inner[j], lift), P(inner[i], lift), colour, n, lit);
                    }
                }
                void Dot(Vec2 at, double r, double lift, int colour, int lit)
                {
                    var ring = new List<Vec2>(8);
                    for (int k = 0; k < 8; k++) ring.Add(new Vec2(at.x + Math.Cos(k * Math.PI / 4) * r, at.y + Math.Sin(k * Math.PI / 4) * r));
                    Fan(ring, at, lift, colour, lit);
                }

                // Behind the board: a drop shadow, or a scalloped rim.
                if (edge == SignEdge.Shadow)
                {
                    var shadow = new List<Vec2>(outline.Count);
                    foreach (var q in outline) shadow.Add(new Vec2(q.x + unit * 0.06, q.y - unit * 0.06));
                    Fan(shadow, new Vec2(unit * 0.06, -unit * 0.06), -0.002, Darker(s.board), 0);
                }
                if (edge == SignEdge.Scalloped)
                    foreach (var q in Storefronts.Along(outline, unit * 0.18)) Dot(q, unit * 0.07, -0.001, s.board, s.board);
                // The board, lit in its own colour at night.
                Fan(outline, new Vec2(0, 0), 0, s.board, s.board);
                // In front of it: the trim.
                if (edge == SignEdge.Border || edge == SignEdge.Double)
                {
                    var a = Storefronts.Grow(outline, w, ht, -unit * 0.06);
                    var b = Storefronts.Grow(outline, w, ht, -unit * (frame == RoofFrame.Wood ? 0.13 : 0.09));
                    Ring(a, b, 0.001, trim, trimGlow);
                    if (edge == SignEdge.Double)
                        Ring(Storefronts.Grow(outline, w, ht, -unit * 0.13), Storefronts.Grow(outline, w, ht, -unit * 0.15), 0.001, trim, trimGlow);
                }
                if (edge == SignEdge.Bulbs)
                    foreach (var q in Storefronts.Along(Storefronts.Grow(outline, w, ht, -unit * 0.08), unit * BULB_SPACING)) Dot(q, unit * BULB_SIZE / 2, 0.0015, BULB, BULB);
                Lettering(centre, normal, across, h, face, off + 0.003, w, ht, f, text, under);
            }
        }

        static int Darker(int rgb)
        {
            int r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255;
            return ((r * 2 / 5) << 16) | ((g * 2 / 5) << 8) | (b * 2 / 5);
        }

        /// <summary>The words on one face of a board, in the shop's face and ink, sized to fit inside its edge.</summary>
        void Lettering(Vec2 centre, Vec2 normal, Vec2 across, double h, int face, double off, double w, double ht, Storefront f, string text, string under)
        {
            var go = new GameObject("lettering");
            go.transform.SetParent(props, false);
            go.transform.localPosition = Coords.Map(centre.x + normal.x * off * face, centre.y + normal.y * off * face, h);
            // TextMeshPro reads from its -z side: that side out along this face's normal.
            go.transform.localRotation = Quaternion.LookRotation(-(Coords.Map(normal.x * face, normal.y * face) - Coords.Map(0, 0)), Vector3.up);
            var t = go.AddComponent<TextMeshPro>();
            var s = f.style;
            t.font = SignFonts.Get(s.font, library.font);
            string words = s.caps ? text.ToUpperInvariant() : text;
            t.text = under == null ? words : $"{words}\n<size=55%>{(s.caps ? under.ToUpperInvariant() : under)}</size>";
            t.color = Coords.Hex(s.ink);
            t.fontStyle = s.caps && s.font == 0 ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = TextAlignmentOptions.Center;
            t.enableAutoSizing = true;
            t.fontSizeMin = 0.05f;
            t.fontSizeMax = 4f;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            // Inside the edge, and a little narrower on the round shapes (their sides curve in).
            bool round = s.shape == SignShape.Oval || s.shape == SignShape.Pill || s.shape == SignShape.Shield;
            t.rectTransform.sizeDelta = new Vector2((float)(w * (round ? 0.7 : 0.82)), (float)(ht * (under == null ? 0.6 : 0.72)));
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
    }
}

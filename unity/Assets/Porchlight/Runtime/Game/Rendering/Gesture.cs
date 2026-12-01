// A hug or a high five, posed over the Animator (the people's kit has neither).
// A hug: arms flung wide, then round the other (one over the shoulder, one round
// the middle), each stepped a little to their own left with the head turned and
// tipped aside, so the two heads go past each other onto the other's shoulder,
// with a lean in and a slow sway. A high five: the upper arm out to the side, the
// forearm up, bent square at the elbow, then swung in so the two hands meet
// halfway between them (mirrored: both use the hand on the same side of the
// pair). Directions come from the bones in world space, as ArmWave's do, so the
// armature's own axes don't matter.

using Porchlight.Explore;
using UnityEngine;

namespace Porchlight.Rendering
{
    /// <summary>
    /// In LateUpdate (after the Animator), poses a person for a hug or high five with someone stood at `toward` (a
    /// world position: their feet), easing in when `on` and back out after. `kind` stays what it was while it eases out.
    /// </summary>
    public sealed class Gesture : MonoBehaviour
    {
        /// <summary>Easing in and out (per second).</summary>
        const float IN = 5, OUT = 4;
        /// <summary>A high five: drawn back by this (s), the hands meet at this, and the arm's down again by the end.</summary>
        const float WIND = 0.28f, MEET = 0.42f, HOLD = 0.85f, DOWN = 1.35f;
        /// <summary>A hug's sway (radians either way, and how fast) and how far it leans in (radians).</summary>
        const float SWAY = 0.09f, SWAY_RATE = 2.2f, LEAN = 0.12f;
        /// <summary>A hug: arms flung wide this long (s) before they wrap; each steps this much of their shoulders' half-span to their own left; the head turned and tipped by these (a share of the way to sideways).</summary>
        const float OPEN = 0.3f, SHIFT = 0.75f, HEAD_TURN = 0.45f, HEAD_TIP = 0.3f;
        /// <summary>The hand beyond the wrist, as a share of the forearm (the kit's: 0.21 to 0.3).</summary>
        const float HAND = 0.6f;

        public ActKind kind;
        public bool on;
        public Vector3 toward;
        /// <summary>Just met hands (a high five): set for one frame, for whoever wants to show it.</summary>
        public bool clapped;

        /// <summary>While posed: the layers each part had before it went on the companion layer (null: not moved).</summary>
        System.Collections.Generic.List<(GameObject go, int layer)> layered;

        Transform root, hips, head, torso, armL, foreL, handL, armR, foreR, handR, shoulderL, shoulderR;
        float weight, since;

        public bool Bind(Transform root)
        {
            this.root = root;
            foreach (var b in root.GetComponentsInChildren<Transform>(true))
            {
                switch (b.name)
                {
                    case "Hips": hips = b; break;
                    case "Head": head = b; break;
                    case "Torso": torso = b; break;
                    case "Arm.L": armL = b; break;
                    case "ForeArm.L": foreL = b; break;
                    case "Hand.L": handL = b; break;
                    case "Arm.R": armR = b; break;
                    case "ForeArm.R": foreR = b; break;
                    case "Hand.R": handR = b; break;
                    case "Shoulder.L": shoulderL = b; break;
                    case "Shoulder.R": shoulderR = b; break;
                }
            }
            bool ok = armL != null && foreL != null && handL != null && armR != null && foreR != null && handR != null && shoulderL != null && shoulderR != null;
            enabled = ok;
            return ok;
        }

        /// <summary>Start (again) from the beginning: a new hug or high five.</summary>
        public void Restart() => since = 0;

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            clapped = false;
            weight = Mathf.MoveTowards(weight, on ? 1 : 0, dt * (on ? IN : OUT));
            if (weight <= 0)
            {
                since = 0;
                Layer(false);
                return;
            }
            Layer(true);
            float before = since;
            since += dt;
            float w = weight * weight * (3 - 2 * weight);
            var up = Vector3.up;
            var at = root.position;
            var forward = Vector3.ProjectOnPlane(toward - at, up);
            forward = forward.sqrMagnitude > 1e-8f ? forward.normalized : Vector3.ProjectOnPlane(root.forward, up).normalized;
            var left = Vector3.ProjectOnPlane(shoulderL.position - shoulderR.position, up);
            left = left.sqrMagnitude > 1e-10f ? left.normalized : Vector3.Cross(forward, up);
            float shoulders = Vector3.Dot((shoulderL.position + shoulderR.position) * 0.5f - at, up);
            if (kind == ActKind.Hug) Hug(at, forward, left, up, shoulders, w);
            else if (kind == ActKind.Five)
            {
                if (before < MEET && since >= MEET) clapped = true;
                Five(at, forward, left, up, w);
            }
        }

        void Hug(Vector3 at, Vector3 forward, Vector3 left, Vector3 up, float shoulders, float w)
        {
            float span = (armL.position - armR.position).magnitude * 0.5f;
            // Each steps a little to their own left, so their heads go past each other, over the other's right shoulder,
            // not face to face (the kit's heads are big).
            float shift = span * SHIFT;
            if (hips != null) hips.position += left * (shift * w);
            if (torso != null)
            {
                float sway = Mathf.Sin(since * SWAY_RATE) * SWAY;
                torso.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.AngleAxis(sway * Mathf.Rad2Deg, up) * Quaternion.AngleAxis(-LEAN * Mathf.Rad2Deg, left), w) * torso.rotation;
            }
            if (head != null)
            {
                // Turned off to the side, and tipped in onto the other's shoulder.
                var turn = Quaternion.FromToRotation(forward, (forward + left * HEAD_TURN).normalized);
                var tip = Quaternion.FromToRotation(up, (up - left * HEAD_TIP).normalized);
                head.rotation = Quaternion.Slerp(Quaternion.identity, tip * turn, w) * head.rotation;
            }
            // Arms flung wide first, then round the other: the left over their shoulder, the right round their middle,
            // the upper arms out to their sides and the forearms in behind their back.
            float wrap = Smooth(OPEN * 0.5f, OPEN + 0.35f, since);
            var chest = toward - left * shift + up * (shoulders * 0.85f);
            WrapArm(armL, foreL, handL, left, chest + up * (span * 0.15f), forward, up, span, wrap, w);
            WrapArm(armR, foreR, handR, -left, chest - up * (span * 0.4f), forward, up, span, wrap, w);
        }

        void WrapArm(Transform arm, Transform fore, Transform hand, Vector3 side, Vector3 chest, Vector3 forward, Vector3 up, float span, float wrap, float w)
        {
            var wideArm = (side * 0.85f + forward * 0.3f + up * 0.4f).normalized;
            var wideFore = (side * 0.55f + forward * 0.5f + up * 0.6f).normalized;
            var round = chest + side * (span * 1.1f) - forward * (span * 0.2f) - arm.position;
            round = round.sqrMagnitude > 1e-10f ? round.normalized : wideArm;
            Aim(arm, fore, Vector3.Slerp(wideArm, (round + side * 0.35f).normalized, wrap), w);
            var back = chest + forward * (span * 0.9f) - fore.position;
            back = back.sqrMagnitude > 1e-10f ? back.normalized : wideFore;
            Aim(fore, hand, Vector3.Slerp(wideFore, back, wrap), w);
        }

        void Five(Vector3 at, Vector3 forward, Vector3 left, Vector3 up, float w)
        {
            // How far into it: raised, swung in to meet, held a moment, then down.
            float raise = Smooth(0, WIND, since);
            float swing = Smooth(WIND, MEET, since);
            float down = Smooth(HOLD, DOWN, since);
            float k = w * raise * (1 - down);
            if (k <= 0) return;
            // The hand on the same side of the pair for both (the same rule from either end), so the two meet, mirrored.
            var line = toward - at;
            if (line.x < 0 || (line.x == 0 && line.z < 0)) line = -line;
            bool useLeft = Vector3.Dot(left, Vector3.Cross(up, line)) > 0;
            var side = useLeft ? left : -left;
            Transform arm = useLeft ? armL : armR, fore = useLeft ? foreL : foreR, hand = useLeft ? handL : handR;
            // The upper arm out to the side and a little forward, the elbow about shoulder high...
            Aim(arm, fore, (side * 0.6f + forward * 0.7f + up * 0.12f).normalized, k);
            // ...and the forearm up, bent at the elbow, leaning back while raised, then in to where the two hands meet:
            // halfway between them, as high over the elbow as the forearm and hand reach.
            float foreLen = (hand.position - fore.position).magnitude * (1 + HAND);
            var elbow = fore.position;
            var mid = (at + toward) * 0.5f;
            var flat = Vector3.ProjectOnPlane(mid - elbow, up);
            float h = Vector3.Dot(flat, forward);
            float v = Mathf.Sqrt(Mathf.Max(0, foreLen * foreLen - h * h));
            var meet = elbow + forward * h + up * v;
            var reach = (meet - elbow).normalized;
            var cocked = (up * 0.9f - forward * 0.35f).normalized;
            Aim(fore, hand, Vector3.Slerp(cocked, reach, swing), k);
        }

        /// <summary>
        /// Posed with someone, on the companion layer (Avatar.COMPANION_LAYER): pressed up against you, they'd otherwise
        /// hide you, and your x-ray would paint them orange. You keep yours (the player's layer: seen through walls).
        /// </summary>
        void Layer(bool on)
        {
            if (on == (layered != null)) return;
            if (on)
            {
                int companion = LayerMask.NameToLayer(Avatar.COMPANION_LAYER), player = LayerMask.NameToLayer(Avatar.PLAYER_LAYER);
                if (companion < 0 || root.gameObject.layer == player || root.gameObject.layer == companion) return;
                layered = new System.Collections.Generic.List<(GameObject, int)>();
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    layered.Add((t.gameObject, t.gameObject.layer));
                    t.gameObject.layer = companion;
                }
                return;
            }
            foreach (var (go, layer) in layered)
                if (go != null) go.layer = layer;
            layered = null;
        }

        void OnDisable() => Layer(false);

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        /// <summary>Turn `bone` so the way to `child` points along `want` (by `w`, 0 to 1).</summary>
        static void Aim(Transform bone, Transform child, Vector3 want, float w)
        {
            var now = child.position - bone.position;
            if (now.sqrMagnitude < 1e-10f || w <= 0) return;
            bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(now.normalized, want), w) * bone.rotation;
        }
    }
}

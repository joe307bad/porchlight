// A hug or a high five, posed over the Animator (the people's kit has neither):
// for a hug both arms go forward round the other's shoulders, the forearms
// wrapping in behind them, with a lean in and a slow sway; for a high five the
// right arm draws back, swings up to meet the other's hand halfway between them
// over their heads, and comes back down. Directions come from the bones in world
// space, as ArmWave's do, so the armature's own axes don't matter.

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
        const float SWAY = 0.09f, SWAY_RATE = 2.2f, LEAN = 0.16f;

        public ActKind kind;
        public bool on;
        public Vector3 toward;
        /// <summary>Just met hands (a high five): set for one frame, for whoever wants to show it.</summary>
        public bool clapped;

        Transform root, torso, armL, foreL, handL, armR, foreR, handR, shoulderL, shoulderR;
        float weight, since;

        public bool Bind(Transform root)
        {
            this.root = root;
            foreach (var b in root.GetComponentsInChildren<Transform>(true))
            {
                switch (b.name)
                {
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
                return;
            }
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
            if (kind == ActKind.Hug) Hug(forward, left, up, w);
            else if (kind == ActKind.Five)
            {
                if (before < MEET && since >= MEET) clapped = true;
                Five(forward, left, up, at, shoulders, w);
            }
        }

        void Hug(Vector3 forward, Vector3 left, Vector3 up, float w)
        {
            if (torso != null)
            {
                float sway = Mathf.Sin(since * SWAY_RATE) * SWAY;
                torso.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.AngleAxis(sway * Mathf.Rad2Deg, up) * Quaternion.AngleAxis(-LEAN * Mathf.Rad2Deg, left), w) * torso.rotation;
            }
            // Upper arms forward and a little out and up, round their shoulders; forearms in behind them.
            Aim(armL, foreL, (forward * 0.8f + left * 0.35f + up * 0.12f).normalized, w);
            Aim(foreL, handL, (forward * 0.35f - left * 0.92f + up * 0.05f).normalized, w);
            Aim(armR, foreR, (forward * 0.8f - left * 0.35f + up * 0.12f).normalized, w);
            Aim(foreR, handR, (forward * 0.35f + left * 0.92f + up * 0.05f).normalized, w);
        }

        void Five(Vector3 forward, Vector3 left, Vector3 up, Vector3 at, float shoulders, float w)
        {
            // How far into it: drawn back, swung up to meet, held a moment, then down.
            float raise = Smooth(0, WIND, since);
            float swing = Smooth(WIND, MEET, since);
            float down = Smooth(HOLD, DOWN, since);
            float k = w * raise * (1 - down);
            if (k <= 0) return;
            // Where the hands meet: halfway between, a little over their heads.
            var meet = (at + toward) * 0.5f + up * (shoulders * 1.45f);
            var reach = meet - armR.position;
            reach = reach.sqrMagnitude > 1e-10f ? reach.normalized : (forward + up).normalized;
            // Drawn back: the elbow up and out, the hand behind it.
            var backArm = (up * 0.7f - left * 0.55f - forward * 0.2f).normalized;
            var backFore = (up * 0.8f - forward * 0.6f).normalized;
            Aim(armR, foreR, Vector3.Slerp(backArm, reach, swing), k);
            Aim(foreR, handR, Vector3.Slerp(backFore, (reach + up * 0.25f).normalized, swing), k);
        }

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

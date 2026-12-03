// On a skateboard or a bike (Explore/Wheels.cs): the ride's model under the
// person (Models/rides, scaled as the people are), its wheels turning with the
// ground gone by, a board's deck rolling round in a kickflip, a bike's fork
// steering and its cranks going round; and, over the Animator's standing pose
// (the people's kit has no riding of its own), the rider bent onto it. On a
// board they stand side-on, feet over the trucks, knees bent, arms out, and
// a push puts the back foot down beside it and sweeps it back. On a bike the
// hips come down onto the saddle, the feet go round on the pedals, the hands
// hold the grips and the body leans to them. Each limb is a two-bone reach
// (Reach) to where the ride's nodes are (rides.py names them), so the pose
// fits every ride and every character.

using System;
using Porchlight.Explore;
using UnityEngine;

namespace Porchlight.Rendering
{
    /// <summary>What's drawn of someone's ride: yours from Wheels, another player's from what they sent.</summary>
    public struct RideState
    {
        public string model;
        public double speed, turning, pitch, flip, push, crank;
        public bool braking;

        public static RideState? Of(Wheels w) => w == null ? (RideState?)null : new RideState
        {
            model = w.model, speed = w.speed, turning = w.turning, pitch = w.pitch, flip = w.flip, push = w.push, crank = w.crank, braking = w.braking,
        };
    }

    public sealed class RidePose : MonoBehaviour
    {
        /// <summary>The ride's metres to tiles: as the people are scaled (1.72 m to PERSON_HEIGHT).</summary>
        public const float SCALE = (float)(Avatar.PERSON_HEIGHT / 1.72);
        /// <summary>A board's rider stands turned this far (degrees) from the way it goes: left foot forward.</summary>
        const float STANCE = 82;

        public string model;
        public bool IsBoard { get; private set; }
        /// <summary>The ride's state this frame (Wheels: the push, the crank, the flip).</summary>
        double push = -1, flip = -1, crank;
        bool braking;

        Transform root, figure, ride;
        Vector3 figureAt;
        Quaternion figureTurn;
        Transform hips, torso, head, upperL, legL, footL, upperR, legR, footR, armL, foreL, handL, armR, foreR, handR;
        // The ride's nodes.
        Transform deck, footFront, footBack, fork, crankT, pedalL, pedalR, saddle, gripL, gripR;
        Transform[] wheelNodes;
        float[] wheelRadius;
        float[] wheelTurn;
        Quaternion deckRest, forkRest, crankRest, pedalLRest, pedalRRest;
        Quaternion[] wheelRest;
        /// <summary>A board's deck top over the ground (the body's units).</summary>
        float deckTop;
        /// <summary>Where a board's feet last stood on it (the root's space), for while it flips.</summary>
        Vector3 frontRest, backRest;

        /// <summary>Put `model` under `body` and find the rider's bones in `figure` (the person's model). False if the rig won't do.</summary>
        public bool Bind(Transform root, Transform body, Transform figure, string model)
        {
            this.root = root;
            this.figure = figure;
            this.model = model;
            IsBoard = Catalog.IsBoard(model);
            figureAt = figure.localPosition;
            figureTurn = figure.localRotation;
            foreach (var b in figure.GetComponentsInChildren<Transform>(true))
            {
                switch (b.name)
                {
                    case "Hips": hips = b; break;
                    case "Torso": torso = b; break;
                    case "Head": head = b; break;
                    case "UpperLeg.L": upperL = b; break;
                    case "Leg.L": legL = b; break;
                    case "Foot.L": footL = b; break;
                    case "UpperLeg.R": upperR = b; break;
                    case "Leg.R": legR = b; break;
                    case "Foot.R": footR = b; break;
                    case "Arm.L": armL = b; break;
                    case "ForeArm.L": foreL = b; break;
                    case "Hand.L": handL = b; break;
                    case "Arm.R": armR = b; break;
                    case "ForeArm.R": foreR = b; break;
                    case "Hand.R": handR = b; break;
                }
            }
            if (hips == null || upperL == null || legL == null || footL == null || upperR == null || legR == null || footR == null) return false;

            var m = ModelLibrary.Instance.Get(model);
            var holder = new GameObject("ride " + model).transform;
            holder.SetParent(body, false);
            holder.localPosition = new Vector3(0, (float)-Avatar.FEET, 0);
            holder.localScale = Vector3.one * SCALE;
            UnityEngine.Object.Instantiate(m.prefab, holder, false);
            ride = holder;
            var wheels = new System.Collections.Generic.List<Transform>();
            foreach (var t in holder.GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "deck": deck = t; break;
                    case "foot-front": footFront = t; break;
                    case "foot-back": footBack = t; break;
                    case "fork": fork = t; break;
                    case "crank": crankT = t; break;
                    case "pedal-l": pedalL = t; break;
                    case "pedal-r": pedalR = t; break;
                    case "saddle": saddle = t; break;
                    case "grip-l": gripL = t; break;
                    case "grip-r": gripR = t; break;
                    case "wheel-fl": case "wheel-fr": case "wheel-bl": case "wheel-br": case "wheel-f": case "wheel-r": wheels.Add(t); break;
                }
            }
            wheelNodes = wheels.ToArray();
            wheelRest = new Quaternion[wheelNodes.Length];
            wheelRadius = new float[wheelNodes.Length];
            wheelTurn = new float[wheelNodes.Length];
            for (int i = 0; i < wheelNodes.Length; i++)
            {
                wheelRest[i] = wheelNodes[i].localRotation;
                // A wheel's hub stands its radius off the ground (at rest): in tiles.
                wheelRadius[i] = Mathf.Max(0.002f, holder.InverseTransformPoint(wheelNodes[i].position).y * SCALE);
            }
            if (deck != null) deckRest = deck.localRotation;
            if (fork != null) forkRest = fork.localRotation;
            if (crankT != null) crankRest = crankT.localRotation;
            if (pedalL != null) pedalLRest = pedalL.localRotation;
            if (pedalR != null) pedalRRest = pedalR.localRotation;
            deckTop = footFront != null ? body.InverseTransformPoint(footFront.position).y + (float)Avatar.FEET : 0;
            return IsBoard ? footFront != null && footBack != null : saddle != null && pedalL != null && pedalR != null;
        }

        /// <summary>Off it: the ride goes, the figure's as it was.</summary>
        public void Unbind()
        {
            if (ride != null) UnityEngine.Object.Destroy(ride.gameObject);
            ride = null;
            if (figure != null)
            {
                figure.localPosition = figureAt;
                figure.localRotation = figureTurn;
            }
        }

        /// <summary>
        /// The ride this frame: its wheels turned by the ground gone by (`speed` tiles a second), a board's flip and
        /// push, a bike's steering (`turning`, radians a second) and cranks. Before the Animator runs.
        /// </summary>
        public void Drive(double speed, double turning, double flip, double push, double crank, bool braking, double dt)
        {
            this.flip = flip;
            this.push = push;
            this.crank = crank;
            this.braking = braking;
            if (ride == null) return;
            for (int i = 0; i < wheelNodes.Length; i++)
            {
                wheelTurn[i] = (wheelTurn[i] + (float)(speed * dt / wheelRadius[i] * Mathf.Rad2Deg)) % 360;
                wheelNodes[i].localRotation = wheelRest[i] * Quaternion.Euler(wheelTurn[i], 0, 0);
            }
            if (IsBoard)
            {
                if (deck != null) deck.localRotation = deckRest * Quaternion.Euler(0, 0, flip >= 0 ? (float)(flip * 360) : 0);
                figure.localRotation = Quaternion.Euler(0, STANCE, 0) * figureTurn;
                figure.localPosition = figureAt + Vector3.up * deckTop;
            }
            else
            {
                // The bars turned as far as the turn needs at this speed (a wheelbase of about a third of a tile).
                double steer = Math.Abs(speed) > 0.2 ? Math.Atan(turning * 0.22 / Math.Abs(speed)) : 0;
                steer = Math.Max(-0.6, Math.Min(0.6, steer));
                if (fork != null) fork.localRotation = forkRest * Quaternion.Euler(0, (float)(-steer * Mathf.Rad2Deg), 0);
                float c = (float)(crank * Mathf.Rad2Deg);
                if (crankT != null) crankT.localRotation = crankRest * Quaternion.Euler(c, 0, 0);
                if (pedalL != null) pedalL.localRotation = pedalLRest * Quaternion.Euler(-c, 0, 0);
                if (pedalR != null) pedalR.localRotation = pedalRRest * Quaternion.Euler(-c, 0, 0);
                figure.localRotation = figureTurn;
                figure.localPosition = figureAt;
            }
        }

        void LateUpdate()
        {
            if (ride == null || root == null) return;
            Vector3 up = root.up, forward = root.forward;
            if (IsBoard) Board(up, forward);
            else Bike(up, forward);
        }

        void Board(Vector3 up, Vector3 forward)
        {
            // Side-on: the way they face is across the board.
            var face = Quaternion.AngleAxis(STANCE, up) * forward;
            float thigh = Vector3.Distance(upperL.position, legL.position);
            float shin = Vector3.Distance(legL.position, footL.position);
            // Knees bent, more when pushing (down on the front leg) or braking (heel down at the back).
            bool pushing = push >= 0;
            double bend = 0.12 + (pushing ? 0.22 * Math.Sin(Math.PI * push) : 0) + (braking ? 0.15 : 0);
            hips.position -= up * (float)((thigh + shin) * bend);
            // The left foot over the front truck, the right over the back (but mid-push, down beside the board and swept back).
            // Mid-kickflip the deck rolls under them: the feet keep where they stood on it, tucked up over it.
            Vector3 front, back;
            if (flip >= 0)
            {
                float tuck = (float)Math.Sin(Math.PI * flip) * thigh * 0.5f;
                front = root.TransformPoint(frontRest) + up * tuck;
                back = root.TransformPoint(backRest) + up * tuck;
            }
            else
            {
                front = footFront.position;
                back = footBack.position;
                frontRest = root.InverseTransformPoint(front);
                backRest = root.InverseTransformPoint(back);
            }
            if (pushing)
            {
                double t = push;
                float down = (float)Math.Sin(Math.PI * Math.Min(1, t / 0.75));
                var ground = root.position - up * (float)Avatar.FEET;
                float along = (float)(0.15 - 0.55 * t) * (thigh + shin);
                var foot = ground + forward * along + face * 0.12f * (thigh + shin);
                back = Vector3.Lerp(back, foot, down);
            }
            else if (braking)
            {
                // The back heel dragged on the ground behind the tail.
                var ground = root.position - up * (float)Avatar.FEET;
                back = Vector3.Lerp(back, ground - forward * 0.35f * (thigh + shin), 0.8f);
            }
            Reach(upperL, legL, footL, front, face, 1);
            Reach(upperR, legR, footR, back, face, 1);
            // Arms out for balance, the front one along the board ahead, the back one behind.
            if (armL != null && foreL != null && handL != null)
            {
                Aim(armL, foreL, (forward * 0.75f - up * 0.55f + face * 0.15f).normalized, 1);
                Aim(foreL, handL, (forward * 0.8f - up * 0.3f + face * 0.2f).normalized, 1);
            }
            if (armR != null && foreR != null && handR != null)
            {
                Aim(armR, foreR, (-forward * 0.75f - up * 0.55f + face * 0.15f).normalized, 1);
                Aim(foreR, handR, (-forward * 0.8f - up * 0.3f + face * 0.2f).normalized, 1);
            }
        }

        void Bike(Vector3 up, Vector3 forward)
        {
            float thigh = Vector3.Distance(upperL.position, legL.position);
            // The hips onto the saddle: the hip joints a little over its top.
            var hipMid = (upperL.position + upperR.position) * 0.5f;
            var want = saddle.position + up * (thigh * 0.18f);
            hips.position += want - hipMid;
            // Leaning to the bars.
            if (torso != null && head != null && gripL != null && gripR != null)
            {
                var grips = (gripL.position + gripR.position) * 0.5f;
                var toGrips = (grips - hips.position).normalized;
                Aim(torso, head, (up * 1.1f + toGrips).normalized, 1);
            }
            // Feet round on the pedals (a little out, so the knees clear the frame), knees forward.
            var side = Vector3.Cross(up, forward);
            Reach(upperL, legL, footL, pedalL.position, forward - side * 0.15f, 1);
            Reach(upperR, legR, footR, pedalR.position, forward + side * 0.15f, 1);
            // Hands on the grips, elbows down and out.
            if (gripL != null && armL != null && foreL != null && handL != null)
                Reach(armL, foreL, handL, gripL.position, -up - forward * 0.3f - side * 0.4f, 1);
            if (gripR != null && armR != null && foreR != null && handR != null)
                Reach(armR, foreR, handR, gripR.position, -up - forward * 0.3f + side * 0.4f, 1);
        }

        /// <summary>
        /// A two-bone reach: turn `upper` and `mid` so `end` comes to `target` (as near as the limb reaches), the middle
        /// joint bending towards `pole`.
        /// </summary>
        static void Reach(Transform upper, Transform mid, Transform end, Vector3 target, Vector3 pole, float w)
        {
            var a0 = upper.position;
            float a = Vector3.Distance(a0, mid.position), b = Vector3.Distance(mid.position, end.position);
            if (a < 1e-5f || b < 1e-5f) return;
            var to = target - a0;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 1e-4f, a + b - 1e-4f);
            var dir = to.sqrMagnitude > 1e-10f ? to.normalized : -Vector3.up;
            var bendWay = Vector3.ProjectOnPlane(pole, dir);
            if (bendWay.sqrMagnitude < 1e-8f) bendWay = Vector3.ProjectOnPlane(Vector3.forward, dir);
            bendWay.Normalize();
            float cos = Mathf.Clamp((a * a + d * d - b * b) / (2 * a * d), -1, 1);
            var joint = a0 + dir * (a * cos) + bendWay * (a * Mathf.Sqrt(1 - cos * cos));
            Aim(upper, mid, (joint - a0).normalized, w);
            Aim(mid, end, (a0 + dir * d - mid.position).normalized, w);
        }

        /// <summary>Turn `bone` (by `w` of the way) so the way to `child` points along `want`.</summary>
        static void Aim(Transform bone, Transform child, Vector3 want, float w)
        {
            var now = child.position - bone.position;
            if (now.sqrMagnitude < 1e-12f) return;
            var turned = Quaternion.FromToRotation(now.normalized, want) * bone.rotation;
            bone.rotation = Quaternion.Slerp(bone.rotation, turned, w);
        }
    }
}

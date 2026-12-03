// Townsfolk, other players and you, as RG Poly's rigged Cartoon City people
// (or animals, made and moved by Creature, at the zoo or when a mission makes
// you one: Avatar.Of picks).
// Each Avatar is an instance of a person prefab (ModelLibrary) whose Animator
// plays the shared controller: idle, walk and run blended by pace, played
// faster as they hurry, and jump, fall and land in the air. Around that, the
// body leans into speeding up and into turns, and squashes and stretches on
// take-off and landing. You're drawn on the Player layer, which the renderer
// shows through anything in front of you (the x-ray outline). The kit has no
// wave, so a townsperson waves by having their right arm raised over the
// Animator's pose (ArmWave, after the Animator has run).

using System;
using Porchlight.Explore;
using UnityEngine;

namespace Porchlight.Rendering
{
    public sealed class Avatar
    {
        public const double PERSON_HEIGHT = 0.36;
        /// <summary>The layer the renderer draws through walls (Editor/Setup.cs adds it).</summary>
        public const string PLAYER_LAYER = "Player";
        /// <summary>
        /// The layer for those working alongside you (a mission's people, and what they carry): drawn as
        /// anyone is, but marking where they're seen as you do, so your x-ray (the orange of you or your
        /// car behind something) is never drawn over them standing in front of you.
        /// </summary>
        public const string COMPANION_LAYER = "Companion";
        const double NATURAL_WALK = 0.53;
        const double NATURAL_RUN = 1.1;
        const double WALK_TOP = 1.7;
        const double RUN_FROM = 2.5;
        const double CADENCE = 0.55;
        const double RUN_LEAN = 0.12;
        const double ACCEL_LEAN = 0.012;
        const double BANK = 0.05;
        const double MAX_TILT = 0.3;
        /// <summary>How far above the ground a person's root stands (their feet's soles).</summary>
        public const double FEET = 0.035;
        /// <summary>Where the head starts, as a share of a person's height.</summary>
        const double HEAD_SHARE = 0.71;

        static readonly int Speed = Animator.StringToHash("Speed");
        static readonly int Cadence = Animator.StringToHash("Cadence");
        static readonly int Air = Animator.StringToHash("Air");
        static readonly int Falling = Animator.StringToHash("Falling");

        public readonly GameObject root;
        readonly Transform body;
        /// <summary>A person's Animator, or an animal (and its size: tiles to one of its own units).</summary>
        Animator animator;
        Creature creature;
        double creatureScale = 1;

        double rootYaw;
        double bodyX, bodyZ;
        bool wasAir;
        double lastRise;
        double sinceLanding = double.PositiveInfinity;
        double impact;
        double sinceTakeoff = double.PositiveInfinity;
        double lastSpeed;
        double? lastHeading;
        double accel, turn, moveWeight, airWeight;
        bool visible = true;
        /// <summary>Sat in a seat (SeatPose), or null with no seat to sit in (an animal, or a rig without the bones).</summary>
        SeatPose seatPose;
        /// <summary>The person's model (under the body), and on a skateboard or a bike, the ride and the rider's pose (RidePose).</summary>
        Transform figure;
        RidePose ridePose;
        double rideLean;
        bool noSeat;
        /// <summary>
        /// Where the root was last frame (a scene position), whether it was sat in a seat (Seated) then, and how far it's
        /// still off where it should be (easing away): going from one to the other, it carries on from just where it was.
        /// </summary>
        Vector3? lastAt;
        bool wasSeated;
        Vector3 carry;

        Avatar(string name, Transform parent)
        {
            root = new GameObject("person " + name);
            root.transform.SetParent(parent, false);
            body = new GameObject("body").transform;
            body.SetParent(root.transform, false);
        }

        /// <summary>Someone who looks like `look`: a character, or an animal (standing its own height, or `height` tiles if given).</summary>
        public static Avatar Of(string look, double phase, Transform parent, double? height = null)
        {
            if (!Catalog.IsAnimal(look)) return new Avatar(ModelLibrary.Instance.Character(look), height ?? PERSON_HEIGHT, phase, parent);
            var a = new Avatar(look, parent);
            var c = a.creature = Creatures.Build(look, phase);
            double k = (height ?? Catalog.AnimalHeight(look)) / Math.Max(1e-3, c.maxY - c.minY);
            a.creatureScale = k;
            var t = c.root.transform;
            t.SetParent(a.body, false);
            t.localScale = Vector3.one * (float)k;
            t.localPosition = new Vector3(0, (float)(-c.minY * k), 0);
            return a;
        }

        public Avatar(ModelLibrary.Person person, double height, double phase, Transform parent) : this(person.name, parent)
        {
            var model = UnityEngine.Object.Instantiate(person.prefab, body, false).transform;
            // Sized by where the head starts, so a tall hat or a quiff doesn't make anyone smaller
            // (an animal by how tall it stands); turned round as its file needs (the people face backwards).
            double h = !float.IsNaN(person.headY) ? person.headY / HEAD_SHARE : Math.Max(1e-3, person.maxY - person.minY);
            float k = (float)(height / h);
            model.localScale = Vector3.one * k;
            model.localPosition = new Vector3(0, -person.minY * k, 0);
            model.localRotation = Quaternion.Euler(0, person.turn, 0);
            figure = model;
            animator = model.GetComponent<Animator>();
            animator.Update((float)(phase * 2));
        }

        /// <summary>Everything in `go` on the named layer (if the project has it).</summary>
        public static void SetLayer(GameObject go, string name)
        {
            int layer = LayerMask.NameToLayer(name);
            if (layer < 0) return;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        /// <summary>Working alongside you: never covered by your x-ray (COMPANION_LAYER).</summary>
        public void Companion() => SetLayer(root, COMPANION_LAYER);

        /// <summary>Draw this one through walls (you).</summary>
        public void SeeThrough()
        {
            int layer = LayerMask.NameToLayer(PLAYER_LAYER);
            if (layer < 0) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        public bool Visible
        {
            get => visible;
            set
            {
                if (visible == value) return;
                visible = value;
                root.SetActive(value);
                if (!value) lastAt = null;
            }
        }

        static double Smoothstep(double a, double b, double x)
        {
            double t = Math.Min(1, Math.Max(0, (x - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }

        static double Ease(double from, double to, double rate, double dt) => from + (to - from) * (1 - Math.Exp(-rate * dt));

        /// <summary>Pose the model where the walker is.</summary>
        public void Update(Walker w, double dt, RideState? ride = null)
        {
            Mount(ride);
            double k = Math.Max(1e-3, dt);
            // Sat (or sitting down, or getting up) on a seat whose top is their floor: no lift for their feet's soles.
            // On the ground (floor 0: not up on a roof), its height under them: down a kerb on the road, easing over the kerb.
            double ground = w.floor == 0 ? TownWorld.GroundUnder(root.transform.parent, w.x, w.y) : 0;
            root.transform.localPosition = Coords.Map(w.x, w.y, (w.sit > 0 ? FEET * (1 - w.sit) : FEET) + w.floor + w.lift + ground);
            Carry(wasSeated, dt);
            wasSeated = false;
            root.transform.localScale = Vector3.one * (float)w.scale;
            rootYaw += Orbit.ShortestTurn(rootYaw, w.heading) * Math.Min(1, dt * (12 + w.speed * 2));
            root.transform.localRotation = Coords.Yaw(rootYaw);
            Sit(w.sit);

            double pace = w.speed / w.scale;
            accel = Ease(accel, (pace - lastSpeed) / k, 8, dt);
            lastSpeed = pace;
            double turned = lastHeading == null ? 0 : Orbit.ShortestTurn(lastHeading.Value, w.heading);
            lastHeading = w.heading;
            turn = Ease(turn, turned / k, 10, dt);

            bool air = w.lift > 0;
            if (air && !wasAir) sinceTakeoff = 0;
            if (!air && wasAir)
            {
                sinceLanding = 0;
                impact = Math.Min(1, -lastRise / 2.2);
            }
            wasAir = air;
            lastRise = w.rise;
            sinceLanding += dt;
            sinceTakeoff += dt;
            airWeight = Ease(airWeight, air ? 1 : 0, air ? 20 : 12, dt);

            bool moving = pace > 0.05;
            moveWeight = Ease(moveWeight, moving ? 1 : 0, moving ? 10 : 7, dt);
            double run = Smoothstep(WALK_TOP, RUN_FROM, pace);
            double walkRate = Math.Pow(Math.Max(0.05, pace) / NATURAL_WALK, CADENCE);
            double runRate = Math.Pow(Math.Max(0.05, pace) / NATURAL_RUN, CADENCE);
            if (ridePose != null)
            {
                // Riding: stood still on it as the Animator has them (RidePose bends them onto it), tipped with the
                // ground's slope and leaning into the turn.
                var r = ride.Value;
                ridePose.Drive(r.speed, r.turning, r.flip, r.push, r.crank, r.braking, dt);
                animator.SetFloat(Speed, 0);
                animator.SetFloat(Cadence, 1);
                animator.SetBool(Air, false);
                animator.SetBool(Falling, false);
                double leanTo = Math.Max(-0.6, Math.Min(0.6, Math.Atan(r.speed * r.turning / 9.8 * (ridePose.IsBoard ? 0.6 : 1))));
                rideLean = Ease(rideLean, air ? rideLean : leanTo, 8, dt);
                body.localRotation = Quaternion.Euler((float)(-r.pitch * Mathf.Rad2Deg), 0, (float)(-rideLean * Mathf.Rad2Deg));
                body.localScale = Vector3.one;
                return;
            }
            if (creature != null) creature.Update((float)(pace / creatureScale), air, (float)dt);
            else
            {
                animator.SetFloat(Speed, (float)(moving ? Math.Max(0.4, pace) : pace * moveWeight));
                animator.SetFloat(Cadence, moving ? (float)Math.Min(3, walkRate + (runRate - walkRate) * run) : 1);
                animator.SetBool(Air, air);
                animator.SetBool(Falling, air && w.rise < 0.2);
            }

            double runLean = moveWeight * Smoothstep(0.3, RUN_FROM, pace);
            double lean = Math.Max(-MAX_TILT, Math.Min(MAX_TILT, runLean * RUN_LEAN + accel * ACCEL_LEAN * (1 - airWeight)));
            double bank = Math.Max(-MAX_TILT, Math.Min(MAX_TILT, -turn * BANK * runLean * (1 - airWeight)));
            bodyX = Ease(bodyX, lean, 10, dt);
            bodyZ = Ease(bodyZ, bank, 10, dt);
            body.localRotation = Quaternion.Euler((float)(bodyX * Mathf.Rad2Deg), 0, (float)(-bodyZ * Mathf.Rad2Deg));
            double stretch = 0.12 * Math.Max(0, 1 - sinceTakeoff / 0.18);
            double squash = 0.2 * impact * Math.Sin(Math.PI * Math.Min(1, sinceLanding / 0.2));
            double sy = 1 + stretch - squash;
            float side = (float)(1 / Math.Sqrt(sy));
            body.localScale = new Vector3(side, (float)sy, side);
        }

        /// <summary>On `ride` (its model), or off (null): the ride and the pose come or go. An animal doesn't ride.</summary>
        void Mount(RideState? ride)
        {
            string want = ride?.model;
            if (ridePose != null && ridePose.model == want) return;
            if (ridePose != null)
            {
                ridePose.Unbind();
                UnityEngine.Object.Destroy(ridePose);
                ridePose = null;
            }
            if (want == null || figure == null || creature != null) return;
            ridePose = root.AddComponent<RidePose>();
            if (!ridePose.Bind(root.transform, body, figure, want))
            {
                ridePose.Unbind();
                UnityEngine.Object.Destroy(ridePose);
                ridePose = null;
                return;
            }
            Companion();
            if (root.layer == LayerMask.NameToLayer(PLAYER_LAYER)) SeeThrough();
        }

        /// <summary>How far sat down (0 stood, 1 sat): SeatPose, over the Animator.</summary>
        void Sit(double sit)
        {
            if (creature != null || noSeat || (sit <= 0 && seatPose == null)) return;
            if (seatPose == null)
            {
                seatPose = root.AddComponent<SeatPose>();
                if (!seatPose.Bind(root.transform))
                {
                    UnityEngine.Object.Destroy(seatPose);
                    seatPose = null;
                    noSeat = true;
                    return;
                }
            }
            seatPose.weight = (float)Math.Max(0, Math.Min(1, sit));
        }

        /// <summary>
        /// Just switched between sat in a seat and on their feet (`switched`): carry on from where they were, easing
        /// over to where they should be, not jumping there. Then remember where they are.
        /// </summary>
        void Carry(bool switched, double dt)
        {
            var at = root.transform.position;
            if (switched && lastAt != null)
            {
                carry = lastAt.Value - at;
                if (carry.sqrMagnitude > 0.25f) carry = Vector3.zero;
            }
            carry *= (float)Math.Exp(-10 * dt);
            if (carry.sqrMagnitude < 1e-10f) carry = Vector3.zero;
            root.transform.position = at + carry;
            lastAt = root.transform.position;
        }

        /// <summary>
        /// Sat in a seat (its top, `seat`: a sleigh's, say) facing `heading` (a walker's), tipped as the seat is (a
        /// sleigh banking into a turn), `scale` the size of an average townsperson: not walking, not in the air.
        /// </summary>
        public void Seated(Transform seat, double heading, double scale, double dt)
        {
            if (seat == null) return;
            root.transform.position = seat.position;
            Carry(!wasSeated, dt);
            wasSeated = true;
            root.transform.localScale = Vector3.one * (float)scale;
            rootYaw = heading;
            root.transform.localRotation = Coords.Yaw(heading);
            var parent = root.transform.parent;
            var level = parent != null ? parent.up : Vector3.up;
            root.transform.rotation = Quaternion.FromToRotation(level, seat.up) * root.transform.rotation;
            lastHeading = heading;
            lastSpeed = 0;
            accel = turn = moveWeight = airWeight = 0;
            wasAir = false;
            sinceLanding = sinceTakeoff = double.PositiveInfinity;
            if (creature != null) creature.Update(0, false, (float)dt);
            else
            {
                animator.SetFloat(Speed, 0);
                animator.SetFloat(Cadence, 1);
                animator.SetBool(Air, false);
                animator.SetBool(Falling, false);
            }
            bodyX = bodyZ = 0;
            body.localRotation = Quaternion.identity;
            body.localScale = Vector3.one;
            Sit(1);
        }

        ArmWave wave;

        /// <summary>Wave (a raised right hand, side to side) while `on`; the arm eases up and back down.</summary>
        public void SetWaving(bool on)
        {
            if (creature != null || (!on && wave == null)) return;
            if (wave == null)
            {
                wave = root.AddComponent<ArmWave>();
                if (!wave.Bind(root.transform)) return;
            }
            wave.on = on;
        }

        Gesture gesture;
        bool noGesture;

        /// <summary>
        /// A hug or high five (Gesture) with someone whose feet are at `toward` (a world position), while `kind` is one;
        /// ActKind.None eases out of it. A new one (another kind, or `restart`) starts from the beginning. An animal
        /// has no arms for it: it just turns to them, as it's turned.
        /// </summary>
        public void SetGesture(ActKind kind, Vector3 toward, bool restart = false)
        {
            bool on = kind == ActKind.Hug || kind == ActKind.Five;
            if (creature != null || noGesture || (!on && gesture == null)) return;
            if (gesture == null)
            {
                gesture = root.AddComponent<Gesture>();
                if (!gesture.Bind(root.transform))
                {
                    UnityEngine.Object.Destroy(gesture);
                    gesture = null;
                    noGesture = true;
                    return;
                }
            }
            if (on && (restart || !gesture.on || gesture.kind != kind)) gesture.Restart();
            if (on) gesture.kind = kind;
            gesture.on = on;
            gesture.toward = toward;
        }

        /// <summary>Hands just met in a high five (this frame).</summary>
        public bool Clapped => gesture != null && gesture.clapped;

        /// <summary>Hold a hose's branch in both hands, from now on; null if this one has no arms to (an animal).</summary>
        public HoseGrip GripHose()
        {
            if (creature != null) return null;
            var grip = root.AddComponent<HoseGrip>();
            return grip.Bind(root.transform) ? grip : null;
        }

        BinGrip binGrip;

        /// <summary>Hands on a bin's handle (its two grips) while `on`; null if this one has no arms to (an animal).</summary>
        public BinGrip GripBin()
        {
            if (creature != null) return null;
            if (binGrip == null)
            {
                binGrip = root.AddComponent<BinGrip>();
                if (!binGrip.Bind(root.transform)) return binGrip = null;
            }
            return binGrip;
        }

        public void SnapYaw(double yaw)
        {
            rootYaw = yaw;
            root.transform.localRotation = Coords.Yaw(yaw);
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
        }
    }
}

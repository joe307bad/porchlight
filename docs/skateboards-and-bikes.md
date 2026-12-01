# Skateboards and bikes

A research and design doc for a mission that unlocks skateboards and bikes. You walk into the town's skate shop, take a loaner board or bike out on a lesson and an errand, and come back to keep it. After that, a **Ride** box beside the Character and Car boxes lets you choose any board or bike, the way the car box lets you choose a car.

What was asked for:

1. Custom Blender models for the boards and bikes.
2. Faster than the fastest sprinter, slower than a car. That means speeding cars up (see [The speed ladder](#the-speed-ladder)).
3. Jumping on a skateboard does a kickflip.
4. The people push a skateboard and pedal a bike.
5. Once the mission's done, you choose your board or bike like a car. The mission starts with walking into a skate shop.

Nothing here is built yet. Each section says what exists today (with the files), what's proposed, and what it touches. [Phasing](#phasing) splits the work into PRs, and [Open questions](#open-questions) lists what's still to decide.

## What exists today

| Piece | Where | What it gives us |
| --- | --- | --- |
| On-foot movement | `Explore/Actors.cs` (`Player`) | Run 3.4 tiles/s (`PLAYER_SPEED`), sprint ×1.8 (`SPRINT`), ×2.4 once Marathon Runner's `sprint` is unlocked (`FAST_SPRINT`). A jump is `JUMP_SPEED` 1.5 plus `RUN_JUMP` 0.06 × speed, with `GRAVITY` 5.5 up and `FALL_GRAVITY` 8.5 down. |
| Cars | `Explore/Driving.cs` (`Vehicle`) | `TOP_SPEED` 5.2 tiles/s. Boost is `CAR_BOOST` ×3.4 = 17.7. `CarTurn(v)` scales with `√(TOP_SPEED / v)`. |
| Traffic | `Life/RoadNet.cs` | Speed limits `MAIN_SPEED` 4.3 and `STREET_SPEED` 2.6 tiles/s. |
| Chasers | `Explore/Chase.cs` | A chaser's flat-out speed is `Vehicle.TOP_SPEED × BOOST_SPEED`, so it's tied to the player's car. |
| Server speed cap | `server/src/multiplayer/movement.ts` | `MAX_SPEED` 18 tiles/s, budgeted over time. |
| People | `Models/people/*.glb`, `animations.glb` | RG Poly's Cartoon City characters, with one shared armature. The clips are idle, walk, run and jump, driven by `Speed`, `Cadence`, `Air` and `Falling` (`Rendering/Characters.cs`). There's no sitting, pushing or pedalling clip. |
| Poses over the Animator | `Rendering/SeatPose.cs`, `HoseGrip.cs`, `BinGrip.cs`, `ArmWave.cs` | LateUpdate components that bend named bones (`Hips`, `UpperLeg.L`, `Leg.L`, `Foot.L`, `Arm.L`, `ForeArm.L`, `Hand.L`, …) over whatever the Animator played. Santa sits in his sleigh this way. |
| Blender tooling | `unity/Tools~/christmas/christmas.py`, `thanksgiving/turkeys.py`, `bins/wheelie_bins.py`, `storefronts/displays.py` | Headless `blender --background --python …` scripts that build models in code, export glb into `Models/`, and print measurements for `Catalog` constants. The sleigh exports named nodes (`reindeer-1`, `leg-fl`, `knee-fl`, …) that the game animates (`SleighRig`). |
| Missions | `server/missions/*.ink`, `Missions/MissionScript.cs`, `App/MissionPlay.cs` | ink stories built from blocks (`place`, `spawn`, `your_car`, `course`, `countdown`, `unlock`, …) and waits (`@talk`, `@inside`, `@finished`, …). A new block needs a build. See `server/missions/README.md`. |
| Unlocks | `Catalog.UNLOCKS`, `server/src/multiplayer/protocol.ts` `UNLOCKS` | `animals`, `firefighter`, `sprint`, `feast`, `christmas`. `GarageCars(unlocks)` adds the fire engine to the car box. `lookAllowed` gates looks on the server. |
| Car box | `UI/ExploreOverlay.cs` (`carBox`), `App/PorchlightApp.cs` `ChooseCar` | `overlay.Choose(title, stills, names, current, pick, "car")` with portrait stills. A pick spawns the car beside you, or swaps it under you if you're driving. |
| Shops | `Explore/Storefronts.cs` (`Trade`) | There's already a `Trade.Bikes` ("Bike shop", "Repairs & rentals"). There's no skate shop. `Display` picks the window and interior dressing. |
| Interiors | `Explore/Interiors.cs` | Every building has a walkable ground-floor room, with furniture picked by kind. `@inside role` and `put_you(role, "inside")` already work for shops. |
| Animation codes | `Net/Protocol.cs` | `ANIM_IDLE` … `ANIM_RIDE` (5, sat in someone's vehicle). |

## The speed ladder

### The problem

| | Tiles/s |
| --- | --- |
| Walk | ~1.5 |
| Run | 3.4 |
| Main-road traffic | 4.3 |
| **Your car, no boost** | **5.2** |
| Sprint | 6.1 |
| Sprint, Marathon Runner | 8.2 |
| Your car, boost | 17.7 |
| Server cap | 18 |

A sprinter already outruns an un-boosted car. A board or bike must beat 8.2 and still lose to a car, but today the car's cruising speed is the slowest thing on the list. So the user's hunch is right: **cars need speeding up**.

### Proposal

| | Cruise | Flat out (Shift / RT) |
| --- | --- | --- |
| Sprint, Marathon Runner | | 8.2 |
| Skateboard | 7.0 (pushing now and then) | 9.0 (pushing hard) |
| Bike | 8.0 | 10.5 (standing on the pedals) |
| Your car | **11** (was 5.2) | 17.7 (unchanged) |

- **Cars.** Raise `Vehicle.TOP_SPEED` to 11 and lower `CAR_BOOST` to 1.61, so boost is still 17.7. The server cap, the boosted-camera thresholds in `Orbit.cs` and the boost brake stay as they are. Raise `ACCEL` (3.2 → ~5.5) so 0 to top speed still takes about two seconds rather than 3.4.
- **Steering.** `CarTurn` is written against `TOP_SPEED`. Scale `TURN_AT_TOP` by `√(5.2/11)` so the table in `docs/controls.md` holds at the same absolute speeds, then re-check `SteeringCheck.cs`. Only the "top" row's label moves.
- **Chasers.** `Chase.cs` takes `TOP_SPEED × BOOST_SPEED`. At 11 × 1.7 = 18.7 that's over the server cap and far faster than today's 8.84. Give chasers their own constant (`CHASER_TOP = 5.2`), so `chase.ink`'s balance doesn't change. Add a `chase_speed_ride` setting for when you're on wheels (default ~9.5: they can catch a board, and a bike can just outrun them).
- **Boats and planes.** Check whether they read `TOP_SPEED`. If they do, give them their own constant at 5.2.
- **Traffic.** No change. Townsfolk keep the speed limits. You overtake them at cruise now, which is what boost did before.
- **Missions that park.** `park_speed` (0.12) is absolute, so parking isn't affected. The firefighter, trash-day and turkey-run missions should get a play-through to check pulling up still feels right at the higher cruise.

Alternative, not recommended: leave cars alone and slow the sprint down. That takes back the Marathon Runner reward, and you still couldn't get a board under 5.2 without it being slower than a sprint.

Add a `RideCheck` that asserts the order: `FAST_SPRINT·PLAYER_SPEED < board flat out < bike flat out < TOP_SPEED < boost ≤ MAX_SPEED`.

## Riding: a mode of being on foot, not a vehicle

A board or bike belongs on pavements, paths, park lanes and plazas as much as roads. It also goes everywhere you can walk, and you hop off it at a door. So it's a **mode of `Player`**, not a `Vehicle`:

- **Same walkable area and collision as on foot.** No new nav or physics surface.
- **Momentum, not strafing.** Heading turns at a rate that falls with speed (the same shape as `CarTurn`, tighter: a board carves ~1 tile radius at cruise, a bike ~1.5). Letting go coasts with drag: a board slows from cruise in ~4 s, a bike in ~6 s. Back brakes: a foot drag on the board, the brakes on the bike.
- **Board pushing is impulses.** While forward is held and you're under cruise, each push adds about 1.2 tiles/s. Shift pushes more often and up to flat out. Pushes are discrete because the pose needs them to be (below).
- **Bike pedalling is smooth.** A torque up to cruise, more with Shift, and crank speed follows wheel speed.
- **Getting on and off.** Pressing a key on foot puts your ride under you. **R / Y** is proposed: G and B are the car's, so check `ExploreView`'s bindings. Walking through a door dismounts you. A board goes under your arm (the `BinGrip` style of hold, one hand), and a bike is left on its stand at the door. Back out, the same key gets back on.
- **The camera** uses the running follow (`Orbit.FootFollow`, `RUN_FOLLOW`), pulled back a little with speed.
- **Bumping walkers.** Townsfolk already step round each other (`Life/Walkways.cs`). A rider counts as a fast walker they make way for. You don't knock anyone over.

## The models (Blender)

There's one new script, `unity/Tools~/rides/rides.py`, in the shape of `christmas.py`:

```
blender --background --python unity/Tools~/rides/rides.py [-- previews-dir]
```

It writes `Models/rides/*.glb`, renders previews, and prints measurements for `Catalog.RIDE_*`. The style is low-poly and flat-shaded to match the Kenney cars and the RG Poly people, sized to the people's 1.72-tall armature.

| Model | Look |
| --- | --- |
| `rides/skateboard-classic` | Popsicle deck with kicked nose and tail, griptape top, printed bottom, white wheels |
| `rides/skateboard-cruiser` | Shorter, wider and flat, with big soft coloured wheels |
| `rides/skateboard-longboard` | Long drop-through deck with wide trucks |
| `rides/skateboard-mini` | Plastic mini board in a bright colour |
| `rides/bike-cruiser` | Beach cruiser with swept bars, a front basket and fenders |
| `rides/bike-bmx` | Small frame, pegs, knobbly tyres, seat slammed low |
| `rides/bike-road` | Drop bars, thin tyres, a tall frame |
| `rides/bike-city` | Upright step-through with a rack, a bell and a dynamo light |

There's also shop dressing for `storefronts/displays.py`: a wall rack of decks, a bike stand, a wheel and truck counter and a sticker wall, for the skate shop's window and room.

### Node contract

The game animates named nodes, as it does with the sleigh's `SleighRig`. Every pivot sits at its node's origin.

| Ride | Node | What the game does with it |
| --- | --- | --- |
| Board | `deck` | Rolls it for the kickflip and tilts it into a carve. It's the parent of everything else. |
| | `truck-f`, `truck-b` | Yaws a few degrees opposite each other in a carve |
| | `wheel-fl`, `wheel-fr`, `wheel-bl`, `wheel-br` | Spins by distance / wheel radius |
| | `foot-front`, `foot-back` (empties) | Where the feet stand. The board's printed measurements come from these. |
| Bike | `frame` | Leans into turns, and rocks side to side when standing on the pedals |
| | `fork` (with `handlebar` under it) | Steers by the turn rate |
| | `wheel-f`, `wheel-r` | Spins |
| | `crank`, with `pedal-l` and `pedal-r` under it | Turns the crank. Each pedal counter-rotates to stay level. |
| | `saddle`, `grip-l`, `grip-r` (empties) | Where the hips and hands go |

The measurements the script prints include the board's deck height and foot spacing, and the bike's saddle height, crank radius, wheel radius, wheelbase and grip width.

## The people: pushing and pedalling

The armature only has idle, walk, run and jump. There are two ways to add the rest:

- **A. Author new clips in Blender** (`push`, `ride-stance`, `pedal`, `kickflip`) on the shared armature and add them to `animations.glb` and the Animator.
- **B. Procedural poses over the Animator**, like `SeatPose`, `HoseGrip` and `BinGrip`.

**Recommendation: B.** The feet have to stay on things that move by the game's own numbers: the pedals follow the crank angle, and a planted pushing foot moves backwards at exactly the board's speed so it doesn't slide. Procedural IK gets that right by construction, while clips would drift and need speed-matching. It's also how the codebase already does every non-locomotion pose. A small shared two-bone IK helper (hip to knee to foot, shoulder to elbow to hand, with a pole hint) would replace the reach code each grip component carries today.

### `SkatePose`

- **Stance.** Regular or goofy, picked per character by a hash of their look, so it's stable. The hips are turned about 80° off the direction of travel. The front foot is over the front bolts (`foot-front`) and the back foot over the tail. The knees are soft, and the arms are a little out.
- **The push cycle** is driven by Ride's push impulses:
  1. The back foot lifts off the tail and plants beside the board, a bit ahead.
  2. While planted, it moves back relative to the body at the board's speed, so it's still on the ground.
  3. It lifts and comes back to the tail.

  The front knee bends during the plant. A push takes about 0.45 s.
- **Carving.** The body leans into the turn by `atan(v·ω / g)`. The deck tilts the same way, and the trucks yaw.
- **Coasting.** Both feet are on, there's a small sway, and you crouch a little at speed.
- **Braking** is a heel drag: the back foot comes off and drags on the ground behind.

### `PedalPose`

- This builds on `SeatPose`. The hips go on `saddle`, with a forward lean per bike: upright on the city and cruiser bikes, low on the road bike.
- **The feet** are IK'd to `pedal-l` and `pedal-r`. Crank angle comes from wheel speed: `θ̇ = v / (wheel radius × gear)`, so cadence follows speed, with a gear per bike. Coasting holds the pedals level.
- **Standing on the pedals** (Shift): the hips lift off the saddle, the frame rocks ±8° in step with the crank, and the shoulders go forward.
- **The hands** are IK'd to `grip-l` and `grip-r`. The fork turns, so the arms follow.
- **Getting on and off** eases in by weight, as `SeatPose` does.

### Other players

The protocol gets `ANIM_SKATE` (6) and `ANIM_BIKE` (7). It also gets a `wheels` field on the player's state (the ride's model), separate from `ride`, which already means "sat in someone's vehicle". Push and crank phases are worked out locally from speed on each client, so they don't need sending. The kickflip comes from `ANIM_SKATE` with `Air` set.

## The kickflip

Jump (Space / A) on a board is an **ollie with a kickflip**:

- **The pop.** `Jump()` as now, plus a little extra rise (`BOARD_POP` ~0.3). At 9 tiles/s that's about 0.7 s in the air and about 0.45 tiles up.
- **The flip.** `deck` rolls a full 360° about its long axis. It's eased so it's fast off the kick and slows into the catch, and it's done by 70% of the airtime. The board rises with the feet so it stays just under them.
- **The pose.** On the pop, the back foot snaps the tail down and the front foot flicks off the heel edge, out and up. Both knees tuck to the chest at the top. Then the feet come down onto the bolts to catch.
- **Landing** always lands. This is a town game, not a skate sim. There's a small crouch on landing and you keep your speed.
- **On a bike**, jump is a bunny hop: the front lifts and then the back, the frame pitches up and then levels, and there's no flip.
- **Later, maybe:** holding a direction picks a variant (heelflip, pop shove-it, 360 flip). The node contract already allows it.

## The skate shop

There's no skate shop today, so the plan is to add `Trade.Skate`:

- **Sign and name.** "Skate shop", with names like "Skate", "Boards", "Grind" and "Wheels & Decks". The taglines are "Decks, trucks & wheels" and "Bikes too". Signs come from the existing sign styles.
- **Display.** A new `Display.Skate`, with decks on a wall rack, a couple of bikes on stands, a counter and a sticker wall. This is the dressing from `rides.py`.
- **It always exists.** `Gen/Retail.cs` guarantees one in every town with a high street, preferring a lot near the park, so the mission always finds it. (`Trade.Bikes` stays as it is: the town's repair shop.)
- **Mission placement.** `place` learns a trade: a kind of `"shop:skate"` picks the town's skate shop. Today `place` takes only `"shop"`, which could be any shop.

## The mission: "Drop in"

```ink
# title: Drop in
# summary: The skate shop's lending out a board or a bike for the afternoon. Learn to ride it, run a set of wheels across town before closing, and it's yours to keep.
# unlocks: wheels
# least: 90
```

The beats:

1. **Find the shop.** `place("shop", "shop:skate", "", 0, 999, false)`, then `guide("shop", "door", "the skate shop on {street}")`. The objective is "Walk into the skate shop on {street}". Wait for `@inside shop`.
2. **Meet the owner.** `spawn` puts them behind the counter (needs `"counter"` as a `spawn` spot inside, or `put_you` plus a placed person). They have a light over their head. Wait for `@talk shop`.

   ```
   owner: First time? Everyone's first time. Loaners are on the wall.
   + [A skateboard.] -> board
   + [A bike.] -> bike
   ```

3. **Get your wheels.** `your_ride("rides/skateboard-classic")` or `your_ride("rides/bike-city")`: you're put on it at the door. The hint is "Hop on with R / Y".
4. **The lesson.** `course("lesson", …)` lays a short loop round the block and through the park, on wheels (see blocks below). Wait for `@finished lesson`. On a board you then land three kickflips (`@trick` × 3, with the owner calling them out). On a bike it's three bunny hops.

   ```
   owner: Pop the tail, flick the nose off the heel edge. Space.
   ```

5. **The errand.** A customer's new wheels need running across town before the shop shuts. `place("customer", "house", "shop", 30, 45, false)`, with a `countdown` set so a sprint can't make it and a ride can: distance / 8.5 + 10 s. Wait for `@talk customer`. If `@countdown` runs out first, the owner says "Close one. Again?" and you go back to the shop.
6. **Back to the shop.** Wait for `@inside shop`, then `@talk shop`.

   ```
   owner: Keep it. And if you want something else off the wall, it's yours.
   ~ unlock("wheels")
   ```

   The hint is "Choose a board or a bike any time: the Ride box by the minimap".

### New building blocks and waits

These need a build. Each one goes into `IMissionWorld`, `MissionScript`, `MissionPlay`, `Tools~/Checks/MissionCheck.cs`, `server/test/missions.test.ts` and the README.

| Block / wait | What it does |
| --- | --- |
| `your_ride(model)` | You're on a `model` board or bike, at the door if you're inside. When the mission's over (or with `your_ride("")`) it goes back to the ride you had, or none. |
| `place(role, "shop:<trade>", …)` | `place` learns a trade suffix |
| `course(role, …)` | The course gets a mode: `"foot"` (today) or `"wheels"`. `@finished` then needs you to be riding. |
| `@riding` | You're on your board or bike |
| `@trick role` | You've landed a kickflip (board) or a bunny hop (bike). Each counts afresh. |
| `hint("no_ride", …)` | Shown when you're not on wheels |
| `setting("ride_pace", 1.0)`, `setting("chase_speed_ride", 9.5)` | Tuning, like `your_pace` and `chase_speed` |

## Unlocking and choosing

- **`wheels`** joins `Catalog.UNLOCKS`, `protocol.ts` `UNLOCKS` and `UNLOCK_NAMES` ("Wheels: skateboards and bikes"). The Journal shows it as the reward for Drop in.
- **The Ride box.** A third box in `ExploreOverlay`'s garage, beside Character and Car, shown once `wheels` is unlocked. Clicking it calls `ChooseRide`, built like `ChooseCar`: `overlay.Choose("Choose your ride", stills, names, current, pick, "ride")`, with stills from a `portraits.RideStills()`. A pick puts you on it where you stand. No space is needed by a street, unlike a car.
- **Keeping it.** The chosen ride is kept per character, wherever `carModel` is kept today.
- **The server** checks the ride is allowed with `rideAllowed(model, unlocks)`, next to `lookAllowed`: any `rides/` model needs `wheels`. During the mission, the mission's loaner is allowed.

## Checks

- **`RideCheck`:** the speed ladder's order, and board and bike coast-down times and turn radii.
- **`SteeringCheck`:** the table again at the new `TOP_SPEED`.
- **Missions:** `drop-in` played through in `server/test/missions.test.ts` and `dotnet run --project unity/Tools~/Checks -- mission`.
- **A `drop-in-smoke.sh`** in the style of `turkey-smoke.sh`.
- **Model checks:** `rides.py` fails if any contract node is missing from a model.

## Phasing

1. **Speed ladder.** Faster cars, chasers decoupled, steering re-tuned, controls doc updated. This can ship on its own.
2. **Models.** `rides.py`, eight rides and the shop dressing, with previews.
3. **Riding.** The `Player` ride mode, mounting and dismounting, `SkatePose` and `PedalPose` with the shared IK helper, and the protocol's `ANIM_SKATE`, `ANIM_BIKE` and `wheels`.
4. **Kickflip and bunny hop.**
5. **Shop, mission, unlock and Ride box.** `Trade.Skate` and `Display.Skate`, guaranteed placement, the new blocks and waits, `drop-in.ink`, the `wheels` unlock, `ChooseRide`, and the server check.

## Open questions

- **Mount key.** R / Y is proposed. Is it free on both keyboard and pad?
- **Bikes on pavements.** Should a bike be allowed on pavements, or kept to roads and paths, with only boards on pavements?
- **Riding into walkers.** Proposed: they make way, and you never knock anyone over.
- **The skate shop.** A new skate shop that also sells bikes (proposed), or rename the existing bike shop "Bikes & Boards"?
- **Car cruise.** Is 11 right, or should cars go higher (12 to 13) to open a wider gap over the bike?
- **Chases.** Does getting caught in a chase knock you off your ride?
- **Townsfolk.** Should townsfolk ride too, as ambient life? Proposed: later, its own PR.

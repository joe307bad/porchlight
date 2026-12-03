# Controls: walking, running and driving

How the keys and the controller turn into movement, on foot and at the wheel. The rules are meant to be the same everywhere and easy for someone who has never held a controller.

## The rules

| | Keys | Controller |
| --- | --- | --- |
| Walk / run | W A S D, arrows (always a run) | Left stick: a little push walks, most of the way runs |
| Sprint (on foot) | Shift | RT (as far as it's pulled), or click the left stick (sprints until you stop) |
| Jump | Space | A |
| Steer | A / D | Left stick across |
| Gas / brake and reverse | W / S | RT / LT (analog), or the stick pushed up / pulled back while no trigger is touched |
| Boost (at the wheel) | Shift | Hold A |
| Close camera behind you (only ever in: V switches back out) | V | X |
| Hug (someone in reach), or yes to their ask | H | Hold X, or X to say yes |
| High five (likewise) | 5 | Y |
| Picnic: lay one and sit, sit at one, get up | P (G gets up too) | B, with no car in reach |
| On / off your skateboard or bike | R | Hold the right stick in |
| Push harder, pedal harder (riding) | Shift | RT |
| Kickflip (board), hop (bike) | Space | A |

**On foot, push where you want to go as the screen shows it, in either camera.** Overhead, the camera's heading is held from the moment you start moving, so a camera turn mid-walk doesn't turn you. In the close camera the frame is the camera's own. **Running** (2 tiles/s or more, which the arrows always are), the camera keeps behind you whichever way you go (`Orbit.FootFollow`, `RUN_FOLLOW`), so holding ← or → turns you round, about 145° a second, with no Q / E. Only running straight back at it (more than 120° round) leaves it put, so ↓ still runs at the camera. **Walking** (a light push of the stick), it comes round only as you walk away from it (`FOOT_FOLLOW`, scaled by how directly away you're walking), so a slow sideways push strafes. While auto-walking it follows wherever the walk goes. The right stick and Q / E turn it.

**Tab (or a click of the right stick) swings the camera round behind you** (held in a moment, the stick gets you on or off your ride instead), on foot, at the wheel or aboard a train (`ExploreView.CameraBehind`). Overhead it eases round to straight behind the way you face, not to the nearest of the twelve stops (F still turns it to the stop looking down the street); in the close camera it's the same swing behind you, or straight behind the car. While the big map is open, Tab is the map's: the town or the county.

**At the wheel, steering is car-relative in both cameras**: left turns the car left. A car's top speed is 11 tiles/s, and boost takes it to 17.7.

**Riding a skateboard or a bike** (once `wheels` is unlocked: `docs/skateboards-and-bikes.md`), push where you want to go as on foot. The ride turns toward that direction as fast as its speed allows, and pushing back against it brakes. A board cruises at 7 tiles/s and a bike at 8; Shift (or RT) pushes or pedals harder, to 9.4 and 10.5. Let go and you coast to a stop.

**X is the close camera behind you, always**: a tap zooms in (as V does, but never back out) and swings it straight behind you. Held a moment it's a hug, and while someone's asked you for one a tap says yes (`PadHold`, as the right stick's click). **High fives and picnics** borrow the pad's Y (night) and B (car) only while there's one to be had: someone in reach, an ask to answer, a picnic seat beside you or room to lay one, and no car in reach for B. Otherwise those buttons do what they always did.

**You come in at your front door stood out from it** (`ExploreView.ClearOfDoor`, `DOOR_CLEAR` 1.3 tiles, short of a fence or the kerb), so the close camera behind you isn't in the house's wall.

**R** gets you on or off your board or bike if you have one; with none it's still streets only. [interactions.md](interactions.md) has the rest.

## What it replaced

| Before | Now |
| --- | --- |
| Close camera on foot: tank controls (left / right turned you on the spot, `TURN_RATE`), overhead screen-relative, and a `screenKeys` flag patching the switch between them on leaving a room | One on-foot path for both cameras (`ExploreView.Tick`) |
| A swing of the close camera folded into your heading when you pressed forward | On foot the camera keeps its own yaw (`chaseSwing` eases in at `FOOT_SWING`) |
| RT past 30% turned boost on, so a controller driver was nearly always on boost (17.7 tiles/s) | RT is plain gas up to top speed (5.2 tiles/s); boost is A held, as on boats and planes |
| On foot, holding A ran into a sprint after 0.25 s (`A_SPRINT_AFTER`), so every sprint started with a jump | A only jumps; RT or a click of the left stick sprints |
| The stick as gas was its raw y, so steering with a little forward in it held the car at a crawl | `Controls.Throttle`: all of it from half-way up (about 30° off straight across); straight across coasts |
| The stick's push scaled your speed linearly, so there was barely a walk | `Controls.WalkShare`: a walking band up to `WALK_STICK`, eased into a run by `RUN_STICK` |
| Your steering (`gentle`) blended "calm" and "quick" wheels by speed, plus a centre curve, a slow-speed multiplier (`QUICK_TURN`), a boost dampener (`GENTLE_FAST`) and a snap onto the map's grid when you let go (`ALIGN_*`); the autopilot and chasers had another wheel | One model for everyone, below |

The grid snap is gone because it nudged the car towards the map's axes, not towards the road. On a diagonal or curved street it pulled you off the line you were holding.

## The steering model (`Vehicle.Drive`)

1. **Wheel.** It moves to where it's steered at `WHEEL_RATE` (5 full locks a second). It comes back to centre, or crosses to the other side, at `WHEEL_RETURN` (10). A key tap is a nudge, and letting go straightens up within a tenth of a second.
2. **Centre curve.** `Shape(w) = w · (CENTRE + (1 − CENTRE)·|w|)` with `CENTRE = 0.4`. A wheel just off straight gives 40% of its turn, and full lock is unchanged. This is fine control for a light push of the stick or a short tap.
3. **Turn rate by speed.** `CarTurn(v) = min(MAX_TURN, TURN_AT_TOP · √(TOP_SPEED / v)) · min(1, v / FULL_STEER_SPEED)`:

| Speed (tiles/s) | Turn at full lock (rad/s) | Tightest radius (tiles) |
| --- | --- | --- |
| 2.3 (slowed down) | 3.6 | 0.7 |
| 5.2 (top) | 2.6 | 2.0 |
| 17.7 (full boost) | 1.4 | 12.5 |

The turn falls with the square root of speed. The faster you go the wider you turn, so a straight line at boost speed holds itself and corners need braking for. Lateral grip still rises a little with speed, so a held turn at boost is still a turn. Reversing, the nose swings the opposite way to the steer.

Boats and planes keep their own turn rates (the rudder; a taxiing plane's turn capped at speed; banking in the air) but share the wheel and the centre curve.

## Checks

```sh
dotnet run --project "unity/Tools~/Checks" -- steering
```

`SteeringCheck.cs` covers:

- the size of a tap and of a held turn at three speeds
- turn radius growing with speed
- the wheel straightening when let go
- a light stick push giving a gentle curve
- reversing
- every `Controls.Throttle` / `Steer` / `WalkShare` case
- the player's walk, run, sprint and part-pulled-RT speeds

`camera` checks the close camera on foot: running with a side arrow held turns you (and a short press turns you a little), running back at it or walking across it leaves it put.

`chase` checks that police cars on the shared model still catch up (79/79).

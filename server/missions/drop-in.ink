# title: Drop in
# summary: The town's skate shop is looking for a new rider. Walk in, pick a board or a bike, land three tricks, run a parcel across town on it, and the skate park on the edge of town opens its gate to you. Skateboards and bikes are yours for good.
# unlocks: wheels
# least: 90

// Everything this mission is lives in this file: the skate shop and its owner,
// the board or bike they lend you, the tricks, the errand, and the park's gate.
// The game only knows the building blocks below (see README.md in this folder).
EXTERNAL objective(text)
EXTERNAL hint(when, role, text)
EXTERNAL clear_hints()
EXTERNAL setting(name, value)
EXTERNAL place(role, kind, near, min, max, parking)
EXTERNAL spawn(role, name, look)
EXTERNAL walk(role, to)
EXTERNAL hold(role, model, size)
EXTERNAL put_down(role)
EXTERNAL guide(role, to, label)
EXTERNAL countdown(seconds, label, when, role)
EXTERNAL your_ride(ride)
EXTERNAL tricks()
EXTERNAL unlock(what)

// What the owner lends you: a skateboard or a bike (Catalog.RIDES).
CONST BOARD = "rides/skateboard-classic"
CONST BIKE = "rides/bike-bmx"
// The tricks to land before the errand, and how long the errand may take (seconds).
CONST TRICKS = 3
CONST ERRAND_TIME = 150
// The parcel the customer's waiting on (tiles across: about 40 cm).
CONST PARCEL = "furniture/cardboardBoxClosed"
CONST PARCEL_SIZE = 0.1

VAR shop_street = ""
VAR owner = ""
VAR ride = ""
VAR ride_name = ""
VAR customer = ""
VAR customer_street = ""
VAR landed = 0

~ setting("talk_reach", 1.1)
~ setting("chase_speed_ride", 6.0)
~ shop_street = place("shop", "skate_shop", "", 0, 999, false)
~ owner = spawn("shop", "Dee", "")
~ walk("shop", "inside")
~ guide("shop", "door", "the skate shop")
~ objective("Walk into the skate shop on {shop_street}")
There's a skate shop on {shop_street} with a sign in the window: RIDERS WANTED.
-> go_in

=== go_in ===
+ [@inside shop] -> meet

=== meet ===
~ guide("", "", "")
~ objective("Talk to {owner}")
~ hint("always", "", "Go up to {owner} and press Enter (or A) to talk")
+ [@talk shop]
    ~ clear_hints()
    shop: Hey! You here about the sign?
    shop: I need someone to run deliveries on wheels. Faster than walking, and no parking.
    shop: Grab something off the wall. Board or bike?
    -> choose

= choose
+ [A skateboard.]
    you: A skateboard. I've always wanted to learn.
    ~ ride = BOARD
    ~ ride_name = "board"
    shop: Good choice. Space is an ollie, and on a board an ollie's a kickflip.
    -> lesson
+ [A bike.]
    you: A bike, please.
    ~ ride = BIKE
    ~ ride_name = "bike"
    shop: A BMX it is. Space hops it.
    -> lesson

=== lesson ===
~ your_ride(ride)
shop: Take it outside. Hold a direction to go, Shift (or RT) to push harder, and back the other way to brake.
shop: R (or holding the right stick in) gets you on and off. Show me {TRICKS} tricks out on the street and the job's yours.
~ objective("Outside, land {TRICKS} tricks on your {ride_name} (Space, or A)")
~ hint("always", "", "Outside, R (or hold the right stick in) gets you on · Space (or A) jumps: land it for a trick")
-> practise

=== practise ===
~ landed = tricks()
{ landed >= TRICKS:
    -> passed
}
~ objective("Land {TRICKS} tricks on your {ride_name}: {landed} so far")
+ [@wait 0.5] -> practise

=== passed ===
~ clear_hints()
~ objective("")
shop: Nice! You're a natural.
~ customer_street = place("customer", "house", "shop", 25, 70, false)
~ customer = spawn("customer", pick_name(), "")
shop: First delivery: a parcel for {customer} on {customer_street}. They're waiting outside.
shop: They want it in {ERRAND_TIME / 60} and a half minutes. Go!
~ guide("customer", "person", customer)
~ objective("Ride the parcel to {customer} on {customer_street}")
~ countdown(ERRAND_TIME, "Delivery", "always", "")
-> errand

=== errand ===
+ [@talk customer]
    ~ countdown(0, "", "", "")
    customer: My parcel! On a {ride_name}, too. Thank you!
    ~ hold("customer", PARCEL, PARCEL_SIZE)
    ~ walk("customer", "inside")
    -> back
+ [@countdown]
    ~ countdown(0, "", "", "")
    Out of time! {customer} has gone back in.
    shop: Don't worry, they'll still want it. Try again.
    ~ countdown(ERRAND_TIME, "Delivery", "always", "")
    -> errand

=== back ===
~ guide("shop", "door", "the skate shop")
~ objective("Ride back to the skate shop")
+ [@inside shop]
    ~ guide("", "", "")
    shop: Delivered and back in one piece. The job's yours.
    shop: And keep the wheels. Any board or bike you like, any time.
    ~ unlock("wheels")
    ~ your_ride("")
    shop: One more thing: the skate park out on the edge of town. They've just opened the gate for you.
    -> park

=== park ===
~ place("park", "skatepark", "", 0, 999, false)
~ guide("park", "door", "the skate park")
~ objective("Ride out to the skate park")
~ hint("always", "", "Choose your ride from the ride box, then R (or hold the right stick in) to get on")
+ [@inside park]
    ~ clear_hints()
    ~ guide("", "", "")
    ~ objective("")
    Ramps, a half pipe and a dirt track, all yours. Drop in!
    -> END

=== function pick_name() ===
~ return "{~Sam|Rae|Jules|Kit|Ash|Mo|Lou|Pat}"

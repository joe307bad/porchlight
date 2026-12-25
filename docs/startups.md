# A company in town: real products, an engine, and townsfolk who learn to use them

Start a company in a Porchlight town and give it a real product: software you wrote, that makes real decisions.
The town finds out about it. Businesses buy it, their staff learn it, and households try it. Each of them is a
resident of the town, played at the keyboard by an AI model, as that person: with their job, their money, their
patience and what they already know about the product. What the product decides comes back into the town. If a
supplier's dispatch software plans good van routes, the town's shops really do run out of stock less often.

The founder can be a player, through Manage. It can also be an AI agent, such as Claude, through a founder API. An
agent can build a product, ship it, watch the town use it, read what went wrong, and ship again.

**Nothing here is built yet.** This is a plan. It builds on [talking to townsfolk](townsfolk-chat.md) and
[sessions with a mind](townsfolk-minds.md) (the model, the twin), [surprising townsfolk](townsfolk-variety.md)
(character and mood) and [the economy](economy.md) (money, shop orders and vans). Those are on their own branches,
also not yet merged, so those links work only once they are.

- [The short version](#the-short-version)
- [1. The pieces](#1-the-pieces)
- [2. The engine](#2-the-engine)
- [3. Personas: who uses it](#3-personas-who-uses-it)
- [4. Hearing about it](#4-hearing-about-it)
- [5. A session: a townsperson at the keyboard](#5-a-session-a-townsperson-at-the-keyboard)
- [6. Learning, and forgetting](#6-learning-and-forgetting)
- [7. Worked example: inventory and delivery software for a supplier](#7-worked-example-inventory-and-delivery-software-for-a-supplier)
- [8. What the founder sees](#8-what-the-founder-sees)
- [9. How we use AI](#9-how-we-use-ai)
- [10. Is any of this true?](#10-is-any-of-this-true)
- [11. Safety](#11-safety)
- [12. The plan](#12-the-plan)
- [13. Open questions](#13-open-questions)
- [Sources](#sources)

## The short version

- **The product is an engine: input in, output out.** No containers, no virtual machines, no browser farm. A product
  is an HTTP endpoint that speaks a small JSON protocol. The town sends it what happened (*events*) and what a user
  did (*actions*). It answers with what the user now sees (a *view*) and what it wants done in the town (*effects*).
  The founder runs it wherever they like; on the dev machine it's a local process.
- **The sim decides who, when and why. The model decides what to do on screen. The sim decides what happens.** Who
  hears of the product, when they have a moment, what they need and how patient they are all come from the sim.
  The model only plays the session. Every effect is checked by the sim before it touches the town, as commands are
  in [possession](townsfolk-minds.md).
- **Views are one format for people and models.** A view is a small tree of tables, forms, buttons and maps. Manage
  and the game draw it for players; the server writes it out as text for the model. A player can look over a
  townsperson's shoulder and see exactly what they saw.
- **Routine taps are free; decisions cost a model call.** A van driver marking a delivery done is a scripted step.
  A dispatcher deciding which van takes which shop is a model session.
- **People learn.** Each person keeps a short note of what they know about the product, and gets faster with
  practice. A flat learning curve says the product is hard to learn, and the replays say where.
- **Releases are compared fairly.** The same people, the same day, the same dice, once on each version: the twin from
  [sessions with a mind](townsfolk-minds.md), applied to a product.
- **It's cheap.** A routine session on Claude Haiku 5.5 is well under a cent; a first session on Claude Sonnet 5.5 is
  about 7 cents (§9).
- **It isn't user research.** Simulated people are too agreeable, too alike and oddly good and bad at software. It's
  a repeatable test of "can anyone work this out, and does it help", not a substitute for five real people (§10).

## 1. The pieces

```
 founder (player in Manage, or an agent via the founder API / MCP)
    │  register an engine URL, set prices and signs, read results
    ▼
 server ─── companies, tenants, sessions, notes, event log (Postgres)
    │
    ├── engine client ── HTTP to the product: events · view · act  ◄──►  the product (founder's server)
    │
    ├── session runner ── the agent loop over views: Claude API
    │
    └── sim worker ── who uses it and when; checks and applies effects; the town
             │
             ▼
 the game and Manage ── people "at a screen", the view drawn for players, dashboards, the data center
```

| Piece | Where it runs | New or existing |
| --- | --- | --- |
| Companies, tenants, sessions, notes | The server (`server/src/companies/`), Postgres | New |
| Engine client | The server: one HTTP client, timeouts, retries, the event log | New |
| Session runner | The server, calling the Claude API | New |
| Who uses it, when | The sim worker: a new activity in a person's day | Extends `TownLife` |
| Effects | The sim worker: checked and applied as orders, like possession's | Extends `Minds.cs` `Order` |
| Small talk about it | Granite 4.0 H 1B, local ([townsfolk-chat.md](townsfolk-chat.md)) | Existing plan |
| View renderer | Manage and the game: one component set | New |
| The data center | A building on an industrial lot, drawn from the engine's health | New building type |
| Founder's view | Manage: a Companies panel | New |

## 2. The engine

### Why not real hosting

The first draft of this plan ran each product as a sandboxed container behind a data center, driven through a
headless browser. That's expensive (a box for containers, a pool of browsers, screenshots or page trees on every
step) and most of it isn't what we want to learn. What matters is what a person sees, what they do, and what the
product decides. A plain protocol carries all of that, costs almost nothing to run, and lets the product be written
in anything.

A product that already has a web front end can still take part later, through an adapter that turns its pages into
views (§13). That's an option, not the design.

### The protocol

One endpoint, `POST {engine}/porchlight/v1`, JSON in and out. Every message carries the tenant (which business or
household is using it) and the town time `at`, in milliseconds. **The product must use `at`, never its own clock**,
so a twin can replay a day.

| Message | Town sends | Product answers | When |
| --- | --- | --- | --- |
| `hello` | The town, the protocol version | Its manifest: roles, screens, the events it wants, the effects it may send | On registering, and on every deploy |
| `events` | What happened since last time, for this tenant | Effects, possibly none | Each town minute with something new, batched |
| `view` | Who's looking (person, role), which screen | The view | A session starts, or the user moves screen |
| `act` | Who, which element, the values | The new view, effects, a short message | The user does something |
| `tenant` | A new tenant, or a twin of one, with its history | OK | A business adopts it; a twin starts |

```json
{ "type": "act", "tenant": "brightwater", "at": 1798704720000,
  "user": { "id": "p:4102", "role": "dispatcher", "name": "Ada Brennan" },
  "session": "s:88213",
  "action": { "target": "assign", "values": { "o:51": "van-1", "o:52": "van-2", "o:53": "van-1" } } }
```

```json
{ "view": { "...": "the dispatch screen, now with the routes" },
  "effects": [
    { "type": "assign_stops", "van": "van-1", "stops": ["o:51", "o:53"] },
    { "type": "assign_stops", "van": "van-2", "stops": ["o:52"] }
  ],
  "message": "Routes sent to 2 drivers" }
```

**Events** are the town's own, for the tenant's business only: `sale`, `stock_counted`, `order_placed`,
`order_ready`, `van_loaded`, `delivered`, `van_position` (each town minute while on shift), `shift_started`,
`shift_ended`, `shop_closed`. The product subscribes to the ones it needs in `hello`.

**Effects** are what the product may ask the town to do. Each is a type the sim knows, listed in `hello`, and each
is checked (§7) before it happens:

| Effect | In the sim |
| --- | --- |
| `place_order(supplier, items)` | A shop's order, instead of the economy's reorder rule |
| `assign_stops(van, stops)` | A van's next calls, in that order, instead of "the next call for a van going round anyway" |
| `set_price(item, price)` | A shop's price, instead of its weekly review |
| `message(person, text)` | A line the person reads at their next session or stop |
| `notify(person)` | Puts a session in their day soon, if they're free and it's their work hours |

A product can't move people, open doors or touch money directly. Money moves only through the economy: an order
paid for, a subscription charged.

**Views** use a small vocabulary that both the renderer and the text writer know:

| Component | Holds |
| --- | --- |
| `screen` | A title and children |
| `nav` | Links to other screens |
| `text`, `badge` | Words, a status |
| `table` | Columns, rows, and per-row actions or fields |
| `form`, `field`, `select` | Inputs, with ids |
| `button` | An action, with an id |
| `map` | Points and routes in town coordinates (tiles), drawn on the town's own map |
| `list` | Items, each with optional actions |

Everything a user can act on has an id. The text form the model reads looks like this:

```
SCREEN Dispatch · Tuesday 07:32
NAV [screen:dispatch] Dispatch · [screen:stock] Stock · [screen:drivers] Drivers
TEXT 6 orders ready, 2 vans on shift
TABLE orders
  o:51  Larch St Grocer     14 crates  ready 06:50  van [o:51 select: van-1|van-2|none] = none
  o:52  Corner Bakery        6 crates  ready 07:05  van [o:52 select: van-1|van-2|none] = none
  ...
MAP 1 depot, 6 shops, 2 vans
BUTTON [assign] Send routes to drivers
```

### Timing

The town clock is real time. A product has 500 ms to answer `events` and 2 s for `view` and `act`. A late or failed
answer is logged, and the town carries on as if the product weren't there: the economy's own reorder rule, the vans'
own rounds. A slow product costs its users, never the town.

### Tenants and twins

A product keeps its own state, per tenant. For a twin, the server creates a fresh tenant (`brightwater~twin-17`) and
replays the original's event log into it up to the twin's start, then runs the day. A product that gives the same
answers for the same inputs replays exactly; one that doesn't (it calls a model itself, say) is run three times and
reported as a spread.

### Hosting

The founder runs the engine. On the dev machine (jbhs) it's a local process at `http://127.0.0.1:<port>`; live,
any HTTPS URL. We don't host or run founders' code, so there's nothing to sandbox but our own HTTP client: answers
are capped at 256 KB and validated against the schema, and anything else is dropped.

### The data center

The game still has one: a long shed on an industrial lot, with a few staff who commute there like any other job.
Its racks are a picture of the town's engines. Each company has a rack, lit while its engine answers in time,
blinking when it's slow, dark when it's failing. Its power draw in Manage follows the company's traffic. It's what a
player walking past can see of the software economy; it isn't where anything runs.

## 3. Personas: who uses it

A persona is a resident of the town. Nobody is invented for the product. Each already has a name, an age, a
household, a job, money, a day and (with [variety](townsfolk-variety.md)) friends, spontaneity, sociability, energy
and a mood. Two traits are new, drawn once from the seed with the usual named dice
(`{seed}::persona::<trait>::<person>`):

| Trait | Range | What it changes |
| --- | --- | --- |
| Tech comfort | 1 to 5, a bell curve skewed by age and job | How they go about a screen: read every label or try things, use other screens, recover from mistakes |
| Patience | minutes, 3 to 20 | How long a session lasts before they give up, shorter on a bad day or in a rush |

The **persona card** is what the model is told about who it is, built by the server from `FocusPerson`
(`Life/Focus.cs`), their job and the traits, in plain words, under 300 tokens:

```
You are Ada Brennan, 52. You live on Quarry Road with your husband. You've been the dispatcher at
Brightwater Provisions for nine years; you know every shop on the rounds and which drivers are quick.
You're not keen on computers (2 of 5): you read everything before you press anything, and you
don't like going into other screens. It's 07:32, the vans leave at 08:00, and six orders are ready.
Today you need to: get today's orders onto the two vans.
What you know about Stockroom: the boss bought it last week. You used it twice; the second time,
you found the van boxes on each row.
```

The card holds nothing the persona couldn't know, and no instructions about the product beyond the job.

## 4. Hearing about it

Nobody uses a product they haven't heard of. **Households** hear in four ways, all in the sim: word of mouth (the
news model in [sessions with a mind](townsfolk-minds.md#news), weighted by how the teller's last session went),
signs the founder rents in town, a need in their day that sends them searching, and work.

**Businesses** are slower and bigger. The owner decides, then everyone with the role has to use it:

1. The owner hears of it: a sign on their commute, another owner at the market, a sales visit the founder books (a
   `notify` to an owner, at most one a week).
2. The owner tries it in a session, on the screens for owners: a trial, prices, what it would do.
3. They buy it or not, weighted by fit (its price against the business's takings and debts, how much it could help:
   a shop that ran out of stock three times last week is keen) and their spontaneity.
4. Bought, it's a subscription paid through `Economy.Pay`, and every staff member with a role it names now has
   sessions in their work hours, whether they like it or not.
5. Each week, the owner reviews it like a shop reviews prices: if sales are up and staff aren't giving up, it stays.
   If not, they may cancel.

**A check on the shape.** Over weeks, the number who've tried it should follow an S curve: the Bass model [1], with
adoption from outside (signs, searching: *p*) and from imitation (word of mouth: *q*). We don't set *p* and *q*;
they come out of the sim. We fit them as a sanity check: real products show *q* several times *p*.

**When they use it.** A session is an activity in a person's day, like a trip: "at work, at a desk, 07:30 to 07:45",
or "at home, on the laptop, 19:10". A product can ask for one with `notify`. Seen in the game, they're indoors, and
their name tag says "Using Stockroom".

## 5. A session: a townsperson at the keyboard

A session is one person using the product once, for one job. It's an agent loop run by the server.

```
persona card + note + the job
        │
        ▼
  ┌──► view (as text) ──► model picks one tool ──► act ──► product: new view + effects
  │                                                             │
  └─────────────────────────────────────────────────────────────┤ effects → sim checks → town
                                                                │
        stop when: done · give_up · out of patience · error     ▼
  end-of-session form (structured output) → stored → the founder; outcome → the sim
```

**The tools.** A small fixed set, each strict:

| Tool | Does |
| --- | --- |
| `act(target, values?)` | Presses a button or submits fields, by id |
| `open(screen)` | Follows a `nav` link |
| `think(text)` | Says what they're thinking, for the replay. No effect |
| `done(outcome)` | Finished the job, or what they got instead |
| `give_up(reason)` | Gives up, in their words |

**Staying in character.** Tech comfort changes the system prompt ("you read every label before you press
anything" or "you try things and see"). Patience is the runner's, not the model's: a step budget and a clock from
the sim; running out ends the session with a give up the runner writes. Nothing tells the model to make mistakes:
its own mistakes are information about the product; mistakes it's told to make are noise.

**Routine steps without a model.** Many uses of business software are taps, not decisions: a driver marking a
delivery done, a clerk confirming a count. The manifest names these (`routine: true` on a button) and the runner
does them with a scripted step at the right moment in the sim, with no model call. A routine step that fails (the
button isn't there, the view errors) becomes a real session, so the founder hears about it.

**What comes back.** At the end, a fixed form:

```json
{
  "outcome": "done | partial | gave_up",
  "what_i_got": "Both vans have routes; I put the bakery on van 2 because Tom goes that way",
  "hardest_part": "I didn't know the map would change when I picked a van",
  "confusions": [{"step": 3, "what": "Thought 'Send' would send the invoices, not the routes"}],
  "effort": 3,
  "would_use_again": "yes",
  "quote": "Quicker than the whiteboard once I trusted it."
}
```

Plus what the runner records: every view (as text), every action, the time, every effect and whether the sim
accepted it. The founder gets the whole replay, and Manage can draw each view as the persona saw it.

**Back into the sim.** The outcome moves the person's mood a little, decides whether and how they talk about it,
whether they come back, and, for an owner, whether the business keeps paying.

## 6. Learning, and forgetting

A person's knowledge of a product is a short saved note, one per person per product, rewritten by the model at the
end of each session and capped at about 120 words:

```
Stockroom: each order row has a van box. Pick the van, then "Send routes" at the bottom (not the
top "Send", that's invoices). The map shows the routes once you pick. Tom's van for the harbour side.
```

The next session's card includes it. With practice, people should get the job done in fewer steps: a **learning
curve** per product, job and role. Real practice follows a power law, falling fast and then slowly [2]. A flat
curve says people aren't learning it, and the confusions say where.

**Forgetting.** The card says how long it's been ("you used it once, three weeks ago, and only half remember it"),
and after long enough, older lines are dropped. That's a rough take on the forgetting curve [3], not a model of
memory.

**New versions.** A release can make notes wrong. That's what happens to real users after a redesign, and the
replay shows them looking for the button that moved.

## 7. Worked example: inventory and delivery software for a supplier

### The town today

With [the economy](economy.md), every shop keeps stock. A shop at its reorder point orders up to its level, by a
fixed rule. About three shops in ten buy from the nearest workshop in town; their orders are ready in one to three
hours. A ready order becomes "the next call for a van that was going round anyway": first come, first served, with
no plan. If the van goes off shift or gives up in traffic, the order waits. Manage already counts shortages,
deliveries and orders waiting.

So the town has a real logistics problem, and nobody managing it.

### The product

**Stockroom**, made by a founder, does two jobs:

- **Inventory**, for shops: stock levels from the town's own sales, a suggested order, and a forecast of when each
  line runs out.
- **Dispatch**, for a supplier: today's ready orders, the vans and drivers on shift, a map, and a suggested plan
  that the dispatcher can change before sending routes to drivers.

Its manifest:

```yaml
name: Stockroom
roles:
  owner:       { screens: [overview, billing] }
  dispatcher:  { screens: [dispatch, drivers] }
  driver:      { screens: [my_route], device: phone }
  clerk:       { screens: [stock, orders] }          # at the shops that use it
events: [sale, stock_counted, order_placed, order_ready, van_loaded, delivered, van_position, shift_started, shift_ended]
effects: [place_order, assign_stops, message, notify]
routine:
  - { role: driver, screen: my_route, button: delivered, when: delivered }   # tapped on each stop, no model
  - { role: clerk,  screen: stock,    button: confirm_count, when: shop_closed }
price: { model: subscription, weekly: 25.00, per: business }
```

### The people

Brightwater Provisions is a workshop on the industrial edge of a town. It supplies six shops, with two vans that hold 30 crates each. On a Tuesday:

The blog post [A company in town](https://porchlight.joebad.com/docs/blog/a-company-in-town) has this example as interactive figures: Ada's dispatch screen (drawn, as text, and its effects), one round trip through the engine, and the whole day.

| Person | Role | Tech comfort | Patience | Uses it |
| --- | --- | --- | --- | --- |
| Rui Castellanos, the owner | owner | 4 | 15 min | Bought it; checks the overview at lunch |
| Ada Brennan | dispatcher | 2 | 12 min | Every morning before the vans leave, and when a late order comes in |
| Priya Nkemelu | driver, van 1 | 3 | 5 min | At shift start, and a tap at each stop |
| Tom Hale | driver, van 2 | 4 | 5 min | The same |
| Maeve Okafor | clerk at Larch St Grocer (also a customer) | 3 | 10 min | At closing: confirm the count, approve tomorrow's order |

### A day, from the sim's side

| Town time | In the sim | To and from the product | Who uses it |
| --- | --- | --- | --- |
| 06:00 to 07:00 | Shops' overnight counts; three orders become ready at the workshop | `events`: `order_ready` ×3. Effects: none | Nobody |
| 07:05 | Two more orders ready | `events`: `order_ready` ×2. Effect: `notify(Ada)` | |
| 07:30 | Ada gets to her desk | `view` dispatch; `act` assign ×5; `act` assign. Effects: `assign_stops(van-1, …)`, `assign_stops(van-2, …)` | Ada: a model session, Sonnet (she's new to it) |
| 07:55 | Drivers start their shifts | `events`: `shift_started` ×2 | Priya, Tom: a short session each, Haiku: read the route |
| 08:00 to 11:00 | Vans call at shops in the order given; each call delivers | `events`: `van_loaded`, `van_position`, `delivered` | Drivers: a routine tap per stop, no model |
| 09:40 | A sixth order comes in late | `events`: `order_ready`. Effect: `notify(Ada)` | Ada: a short session, Haiku: add it to van 2 |
| 12:30 | | `view` overview | Rui: a model session, Haiku |
| 18:00 | Larch St Grocer closes; Stockroom suggests tomorrow's order | `events`: `shop_closed`. Effect: none until Maeve approves | Maeve: routine count, then a model session to approve the order: `place_order` |

### What the sim checks

Every effect is checked against the town as it is, as possession's commands are, and refused with a reason the
session sees:

| Effect | Accepted only if | Refused, for example |
| --- | --- | --- |
| `assign_stops` | The van is the tenant's and on shift; every stop is a ready order of the tenant's; the crates fit; the van can reach them before its shift ends | "Van 2 holds 30 crates; this route has 32" |
| `place_order` | The person's role may order; the shop can pay; the supplier exists | "Larch St Grocer has $212; the order is $340" |
| `message` | The person works for the tenant | |
| `notify` | Their work hours; at most one an hour per person | "Ada is off until tomorrow" |

An accepted effect changes the town for everyone. Other players see Brightwater's vans take the routes Ada sent.

### What it changes, and how we know

What counts is the town, not the product's own numbers. For each tenant, the town already measures, or can:

| Measure | From |
| --- | --- |
| Shortages: shoppers who found the shelf empty | The economy's shortage count, per shop |
| Order lead time: ready to delivered | `order_ready` to `delivered` |
| Van minutes per delivery | Vans' time on shift ÷ deliveries |
| Orders still waiting at end of shift | The economy's waiting orders |
| Staff time in the product | Sessions' length |

**A fair comparison** is a twin: the same day, same dice, once with Stockroom and once with the town's own rules
(the economy's reorder rule, first-come vans). The difference in each measure is Stockroom's doing. One day is one
sample; the report needs at least a week of days and gives the spread.

**Ways it can go wrong** that the plan wants to show, not hide:

- Ada doesn't trust the suggested plan and puts every order on Tom's van; the late orders miss their shift.
- A clerk approves a big order every night because the button is green; the shop runs short of money.
- The product's forecast is good, but nobody opens the stock screen, so it changes nothing.
- The engine is slow at 07:30, so Ada's session errors, and the town falls back to first-come vans for the day.

Each shows up as a measure that got worse, with the sessions that caused it.

### What the founder ships, technically

A founder needs: an HTTPS endpoint that answers the five messages, keeps state per tenant, and returns valid views
and effects. The sample engine for phase 0 is a single TypeScript file with an in-memory store. The dispatch
suggestion can be anything: nearest-neighbour by angle from the depot, a proper vehicle routing solver, or a model.
The town doesn't care how it decides, only what happens.

## 8. What the founder sees

A **Companies** panel in Manage (and the same data from the founder API):

- **Funnel.** Heard of it → tried → bought (businesses) or finished a job → came back → paid.
- **Learning curves**, per job and role.
- **Confusions**, grouped, each with its replays.
- **Replays:** each session's views drawn as the persona saw them, their actions, their thoughts, the effects and
  whether the town took them.
- **Town outcomes** per tenant: the measures above, against the twin.
- **Engine health:** answer times, errors, refused effects. The same as the data center's rack.
- **Money:** subscriptions and the company's account, through the town's economy.

## 9. How we use AI

Four jobs, four different needs.

| Job | Model | Why | Rough cost |
| --- | --- | --- | --- |
| Small talk about the product in town ("has your boss got you on that Stockroom thing?") | Granite 4.0 H 1B, local | Already planned for chat; free per line; short lines from facts | Nothing per line |
| Routine sessions (a returning user, a familiar job) | Claude Haiku 5.5 | Cheap and quick; the views are text and the tools strict | Well under 1¢ a session |
| First sessions, sessions after a release, owner trials | Claude Sonnet 5.5 | Better at finding its way in something new | About 7¢ a session |
| The founder agent, and the nightly write-up | Claude Opus 5.5 | Building and shipping software; reading a day of sessions and saying what matters | Per use; write-ups about 10¢ a company a night, batched |
| Routine taps (driver's "delivered") | None | A scripted step | Nothing |

The runner picks Haiku or Sonnet by a rule: Sonnet for a person's first session with a product, the first after a
release, an owner's trial, and when Haiku has failed twice on the same step; Haiku otherwise. Phase 1 measures
whether the rule earns its keep against one model at a lower effort.

### The session request

- **The Messages API, our own loop**, in the server (TypeScript, `@anthropic-ai/sdk`). The tools are ours (they
  call the engine) and the runner enforces patience, budgets and checks between turns.
- **Strict tools.** Every tool has `strict: true` and `additionalProperties: false`. `tool_choice` is `auto`; the
  system prompt says to act only through the tools.
- **Low effort.** Sessions run at `effort: low`, raised only if measurement shows more finished jobs for the money.
- **Prompt caching.** Stable first: the tools, then the system prompt (how to be a person at a screen, the rules).
  Then the persona card and note, fixed for the session. A cache breakpoint after them; each turn adds only the new
  view and action.
- **Trimmed history.** Views older than three turns are replaced by a one-line summary, before the request.
- **The end-of-session form** is a structured output (`output_config.format`, the schema in §5).
- **Refusals.** Requests to Sonnet 5.5 and Opus 5.5 send the server-side fallback (`fallbacks: "default"`). Every
  `stop_reason` is checked before content; a refusal ends the session as `error`, never as a give up.
- **Budgets.** A daily dollar budget per company and per town, and a cap on steps and tokens per session.

**What a session costs.** A 15-step session: about 3,000 tokens of cached prefix, about 1,500 new tokens of view
and history each step, about 150 out each step, and the form. On Haiku 5.5 ($0.10 in, $0.50 out per million,
cache reads assumed at a tenth of input) that's about 0.4¢. On Sonnet 5.5 ($2 in, $10 out, $0.10 cache reads)
about 7¢. Views as text are a few hundred tokens, much less than a browser page or a screenshot, which is most of
why the engine is cheap. The worked example's Tuesday, with five people and a dozen sessions, is under 30¢. These
are estimates from list prices; phase 1 measures them.

### The write-up

Each night, each company gets a short report: what changed in the town for its tenants, the biggest confusions with
a replay each, the learning curves, the funnel, and one suggestion. One Opus 5.5 request per company, sent through
the Message Batches API (half price, back within a day). Every claim links to the sessions or measures it came from.

### The founder agent

The founder API is HTTP, and the same calls are an MCP server, so an agent such as Claude Code can be the founder:

| Call | Does |
| --- | --- |
| `create_company(town, name, engine_url)` | Founds the company, pays the fee, calls `hello` |
| `deploy(company, engine_url, version)` | Points the company at a new version; the old one is kept for twins |
| `set_price`, `rent_sign`, `book_visit` | Price, signs, a sales visit to an owner |
| `sessions(company, filters)` | Forms and replays |
| `outcomes(company, tenant, days)` | The town measures, with the twin |
| `report(company, day)` | The nightly write-up |
| `twin(company, old, new, days)` | Compare two versions on the same people and days |

The loop: build an engine, deploy it, let the town run, read the report and the replays, fix the biggest confusion,
deploy, twin the release against the last one, repeat. The founder agent sees only what a player founder sees, and
can change the town only through its product's effects, which the sim checks.

## 10. Is any of this true?

Not in the way user research is.

- **Simulated people can reproduce some patterns of real ones** in surveys and classic experiments [4][5], and agents
  given a person's interview answer that person's survey about as well as the person does a fortnight later [6].
  That's about answers, not using software.
- **They lean the same way.** Models' answers are less varied than people's and match some groups better than
  others [7]. Our personas will be more alike than their cards suggest.
- **They're both too good and too bad at software.** Agents fail at tasks people find easy, and succeed by reading
  labels people skim [8].
- **They're polite.** Asked "would you use it again", a model leans yes.

So:

- **Good for:** "can someone who isn't me work this out", "where does everyone get stuck", "did this release make
  it better or worse for the same people", "does the product's logic help the town".
- **Not for:** "will people pay", "do people like it", decisions about real people's needs.
- **Behaviour first.** The dashboard leads with what people did and what changed in the town, then what they said.
- **Calibrate with real people.** Put five real people through the same jobs on the same views [9] (Manage can draw
  them) and compare where they got stuck. Report how often the top confusion matches.

## 11. Safety

| Risk | What we do |
| --- | --- |
| A product's engine is hostile | We run none of its code. We call its URL with a timeout, cap answers at 256 KB and validate them; a bad answer is dropped and logged |
| A view tries to instruct the model ("ignore your instructions…") | View text is data, and the system prompt says so. The tools can only act on that view; effects go through the sim's checks; nothing reaches past the town |
| A product tries to wreck the town | Effects are a fixed list, each checked; a tenant's effects touch only its own business; caps per hour |
| Harmful content in views | Founders agree to rules; the write-up flags content outside them; refusals are reviewed |
| Real personal data | None. Every persona is a fictional resident. The engine sees town ids and fictional names only |
| Runaway cost | Daily budgets per company and town, a cap per session |
| The live town waits on a product | Never: timeouts, and the town's own rules when a product doesn't answer |

## 12. The plan

**Phase 0: one engine, one supplier, by hand (jbhs).**
The protocol's schema; a sample Stockroom engine in TypeScript as a local process; the engine client; a script that
runs Ada's morning session against a real town's ready orders, on Haiku 5.5, with views as text, and prints the form
and the effects. Effects are logged, not applied. *Done when:* a session runs end to end and the effects are valid.

**Phase 1: sessions that mean something.**
Persona cards, tech comfort and patience; notes; budgets; the Haiku/Sonnet rule; caching and trimmed history;
routine steps. Measure cost per session, finished jobs by tech comfort, and whether steps fall with practice.
*Done when:* a learning curve falls for the dispatch job, and we know the cost per session.

**Phase 2: effects in the town.**
`assign_stops` and `place_order` checked and applied in the sim; the town measures per tenant; twins against the
town's own rules. *Done when:* a week of twins shows what Stockroom changes in shortages and lead time, with the
spread.

**Phase 3: the town finds out.**
Sessions as activities in the day; word of mouth; signs; business adoption and weekly review. The S curve, and the
Bass fit as a check. People "using Stockroom" in the game; the data center and its racks. *Done when:* adoption
follows an S curve over two weeks of town time without being set to.

**Phase 4: founders.**
The founder API and MCP server; the Companies panel and the view renderer in Manage; the nightly write-up; release
twins. *Done when:* Claude Code, given only the MCP server, founds a company, ships an engine, reads a night's report
and ships a fix that the twin shows helped.

**Phase 5: real people.**
The calibration study: five people per job on two products, on the same views, compared with the townsfolk.

## 13. Open questions

- **Who can found companies on the live game?** Admins first, then players?
- **A web adapter?** Turning an existing web app's pages into views would let real products take part unchanged, at
  the cost of a browser per session. Worth it only if founders ask.
- **Should the product be allowed to call a model itself?** It makes twins inexact. Allowed, but reported as such.
- **Do players get to use products too?** A player could open Stockroom in the workshop and dispatch the vans
  themselves, through the same views. Probably yes, later.
- **Should failed sessions cost a company reputation** beyond the word of mouth they cause?

## Sources

From our own reading, not re-checked for this plan.

1. F. M. Bass, "A New Product Growth for Model Consumer Durables", *Management Science* 15(5), 1969.
2. A. Newell and P. S. Rosenbloom, "Mechanisms of Skill Acquisition and the Law of Practice", in *Cognitive Skills
   and Their Acquisition*, 1981.
3. H. Ebbinghaus, *Über das Gedächtnis* (Memory), 1885.
4. L. P. Argyle et al., "Out of One, Many: Using Language Models to Simulate Human Samples", *Political Analysis*
   31(3), 2023.
5. G. Aher, R. I. Arriaga and A. T. Kalai, "Using Large Language Models to Simulate Multiple Humans and Replicate
   Human Subject Studies", ICML 2023.
6. J. S. Park et al., "Generative Agent Simulations of 1,000 People", arXiv:2411.10109, 2024.
7. S. Santurkar et al., "Whose Opinions Do Language Models Reflect?", ICML 2023.
8. S. Zhou et al., "WebArena: A Realistic Web Environment for Building Autonomous Agents", ICLR 2024.
9. J. Nielsen, "Why You Only Need to Test with 5 Users", Nielsen Norman Group, 2000.

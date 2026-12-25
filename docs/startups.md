# A company in town: real products, a data center, and townsfolk who learn to use them

Start a company in a Porchlight town. Its product is real software: a web app in a container. Deploy it to the town's
data center, a building on the industrial edge whose racks are real, sandboxed containers. Then the townsfolk find
out about it, try it, get stuck, come back and get better at it, or give up. Each of them is driven by an AI model,
working the real product through a real browser, as that person: with their job, their money, their patience and
what they already know about it.

The founder can be a player, through Manage. It can also be an AI agent, such as Claude, through a founder API. An
agent can build a product, ship it, watch the town use it, read what went wrong, and ship again.

**Nothing here is built yet.** This is a plan. It builds on [talking to townsfolk](townsfolk-chat.md) and
[sessions with a mind](townsfolk-minds.md) (the model, the twin), [surprising townsfolk](townsfolk-variety.md)
(character and mood) and [the economy](economy.md) (money). Those are on their own branches, also not yet merged.

- [The short version](#the-short-version)
- [1. The pieces](#1-the-pieces)
- [2. The company](#2-the-company)
- [3. The data center](#3-the-data-center)
- [4. Personas: who uses it](#4-personas-who-uses-it)
- [5. Hearing about it](#5-hearing-about-it)
- [6. A session: a townsperson at the keyboard](#6-a-session-a-townsperson-at-the-keyboard)
- [7. Learning, and forgetting](#7-learning-and-forgetting)
- [8. What the founder sees](#8-what-the-founder-sees)
- [9. How we use AI](#9-how-we-use-ai)
- [10. Is any of this true?](#10-is-any-of-this-true)
- [11. Safety](#11-safety)
- [12. The plan](#12-the-plan)
- [13. Open questions](#13-open-questions)
- [Sources](#sources)

## The short version

- **The product is real; the users are simulated.** A founder ships a container image. It runs, sandboxed, on a host
  behind the town's data center. Townsfolk use it through a headless browser, so every click hits the real code.
- **The sim decides who, when and why. The model decides what to click.** Who hears of the product, when they have a
  free half hour, what they need it for and how patient they are all come from the sim and the town's seed. The
  model only plays the session.
- **A session is a short agent loop.** The model sees the page as an accessibility tree, picks one action from a
  small set of tools, and stops when it's done, stuck or out of patience. At the end it fills in a fixed form: did it
  work, what was hard, would I come back.
- **People learn.** After each session a person keeps a short note of what they know about the product. The next
  session starts from it. Steps to get the job done should fall with practice. If they don't, the product is hard to
  learn, and the founder can see where.
- **Releases can be compared fairly.** The same people, on the same day, with the same dice, once on the old version
  and once on the new: the twin from [sessions with a mind](townsfolk-minds.md), applied to a product.
- **It's cheap enough to run every night.** A routine session on Claude Haiku 5.5 costs about a cent. A town's day
  of 200 sessions is a few dollars (§9).
- **It isn't user research.** Simulated people are known to be too agreeable, too alike and too good at computers.
  It's a fast, repeatable smoke test for "can anyone work this out", not a substitute for five real people (§10).

## 1. The pieces

```
 founder (player in Manage, or an agent via the founder API / MCP)
    │  create company, push image, deploy, read results
    ▼
 server  ── companies, deploys, sessions, memories (Postgres)
    │
    ├── colo host ── one sandboxed container per product (gVisor, no egress)
    │        ▲
    │        │ http, through the data center gateway only
    ├── terminal pool ── headless Chromium (Playwright), one page per session
    │        ▲
    │        │ accessibility tree / actions
    ├── session runner ── the agent loop: Claude API
    │
    └── sim worker ── who uses it and when: personas, days, news, money
             │
             ▼
 the game and Manage ── the data center building, people "at their laptop", dashboards
```

| Piece | Where it runs | New or existing |
| --- | --- | --- |
| Companies, deploys, sessions | The server (`server/src/companies/`), Postgres | New |
| Colo host | Docker on a second box; on jbhs for development | New |
| Terminal pool | Playwright and Chromium, next to the colo host | New |
| Session runner | The server, calling the Claude API | New |
| Who uses it, when | The sim worker: a new activity in a person's day | Extends `TownLife` |
| Small talk about it | Granite 4.0 H 1B, local ([townsfolk-chat.md](townsfolk-chat.md)) | Existing plan |
| The building | A data center on an industrial lot ([land-use.md](land-use.md)) | New building type |
| Founder's view | Manage: a Companies panel | New |

## 2. The company

A company has a name, a town, a product and a founder.

**The product** is an OCI image and a manifest:

```yaml
name: Pantry Pal
image: registry.porchlight.local/pantry-pal:0.3.1
port: 8080
health: /healthz
brief: >
  Plan a week of dinners and get one shopping list for them.
audience:            # who it's for: used to score fit, never shown to the persona as instructions
  households: [family, couple]
  money: [stretched, comfortable]
  tech_comfort: any
jobs_to_be_done:     # what a person might come to it for: the sim picks one that fits their life
  - Plan this week's dinners
  - Make a shopping list for the weekend
price: { model: subscription, monthly: 4.00 }   # in town dollars
events: optional      # the product may POST its own events to /dc/events
test_accounts: none   # or a seeded account per persona, created by the product's /dc/provision hook
```

The **jobs to be done** are the founder's guesses at why someone would use it. The sim picks one for each person
from what's true of them (a family of five that shops on Saturdays gets "shopping list for the weekend"). The
persona is told what they want, in their own terms, never which buttons to press.

**Founding a company** costs town money and rents rack space (below), paid through `Economy.Pay` like any other
business ([economy.md](economy.md)). Subscriptions come back the same way. A company that can't pay its rent is
switched off, its building's racks go dark, and its users notice.

## 3. The data center

A new building type: a long, low shed on an industrial lot, with a fenced yard, chillers on the roof and a few staff
who commute there like any other job. Every company's product runs in one of its racks.

**In the game:**

- Each rack is lit while its container is healthy and dark when it's down. A failed health check shows as a blinking
  rack, visible through the windows at night.
- The building's power draw (shown in Manage) follows the containers' CPU use.
- Staff on shift are townsfolk with jobs there. An outage while nobody's on shift lasts longer: a restart waits for
  the next shift. (Real containers restart at once; the *game* shows the wait, and sessions during it see a
  maintenance page.)

**Behind it**, each rack is a container on the colo host:

| | Rule |
| --- | --- |
| Runtime | gVisor (`runsc`), rootless, read-only image filesystem, a small writable volume per product |
| Size | One rack unit = 0.5 CPU, 512 MB, 1 GB disk. A company rents 1 to 4 |
| Network | Its own bridge. Ingress only from the gateway. No egress at all, except `/dc/events` on the gateway |
| Address | `https://dc.<town>.porchlight.local/<company>/`, reachable only from the terminal pool and the founder's preview |
| Lifecycle | Deploy = pull, start, wait for `health`, then swap. The old version stays for one day, for twins and rollback |
| Logs | stdout and stderr kept for 7 days, shown to the founder only |

The data center is the *only* way in. Nothing a founder ships is reachable from the internet, and nothing it runs
can reach out.

## 4. Personas: who uses it

A persona is a resident of the town. Nobody is invented for the product. Each already has a name, an age, a
household, a job, money, a day and (with [variety](townsfolk-variety.md)) friends, spontaneity, sociability, energy
and a mood. Two traits are new, drawn once from the seed with the usual named dice
(`{seed}::persona::<trait>::<person>`):

| Trait | Range | What it changes |
| --- | --- | --- |
| Tech comfort | 1 to 5, a bell curve skewed by age and job | How they explore: read labels or click about, use menus, try keyboard shortcuts, recover from errors |
| Patience | minutes, 3 to 20 | How long a session lasts before they give up, shortened by a bad mood or a busy day |

The **persona card** is what the model is told about who it is. It's built by the server from `FocusPerson`
(`Life/Focus.cs`) and the new traits, in plain words, under 300 tokens:

```
You are Maeve Okafor, 41. You live on Larch Street with your partner and three children.
You work at Hilpert & Gislason as a bookkeeper, 8:30 to 4:30. Money is a bit tight this month.
You're fairly comfortable with computers (3 of 5): you read labels before you click, and you
don't go into settings unless you have to. You have about 10 minutes before you need to start dinner.
Today you want to: make a shopping list for the weekend's dinners.
What you know about Pantry Pal: a friend at work mentioned it on Tuesday. You've never used it.
```

The card holds no instructions about the product beyond the job to be done, and nothing the persona couldn't know.

## 5. Hearing about it

Nobody uses a product they haven't heard of. A person hears of it in one of four ways, all of them in the sim:

1. **Word of mouth.** A user tells people they spend time with, using the news model in
   [sessions with a mind](townsfolk-minds.md#news). How likely they are to pass it on depends on how the last
   session went: a delighted user talks about it, a frustrated one complains (bad news travels too, and puts people
   off).
2. **Signs.** A founder can rent a billboard or a shop window in town. Anyone who walks or drives past it has a
   small chance to notice it, by their route that day.
3. **Work.** A product for businesses can be bought by a shop or office. Its staff then use it at work, in work
   hours, whether they like it or not.
4. **Searching.** Someone whose day gives them a need the product meets ("the weekly shop takes too long") may look
   for something, with a chance set by their tech comfort.

Whether they then try it is a roll weighted by **fit**: how well they match the product's audience, its price
against their money, and their spontaneity.

**A check on the shape.** Over weeks, the count of people who've tried it should follow an S curve: a few early,
then faster as word spreads, then flattening. That's the Bass model [1]: adoption driven by outside influence (signs,
searching: Bass's *p*) and by imitation (word of mouth: *q*). We don't set *p* and *q*; they come out of the sim. We
fit them to each product's curve, as a sanity check: products in the real world show *q* several times *p*. If ours
don't, the word of mouth model needs tuning, not the product.

**When they use it.** Trying or using the product becomes an activity in a person's day, like a trip: "at home, on
the laptop, 19:10 to 19:20", or "at work, at a desk" for a business product. The sim schedules it in their free time,
by their habits; the session runs when that time comes. Seen in the game, they're indoors, and their name tag says
"Using Pantry Pal".

## 6. A session: a townsperson at the keyboard

A session is one person using the product once, for one job. It's an agent loop, run by the server.

```
persona card + what they know + the job to be done
        │
        ▼
  ┌──────────────► observe: the page as an accessibility tree (refs, roles, names, values)
  │                     │
  │                     ▼
  │                 model picks one tool call
  │                     │
  │                     ▼
  └── act: Playwright clicks, types, scrolls, follows a link; the product does whatever it does
        │
        stop when: done · give_up · out of patience (steps or minutes) · error
        ▼
  end-of-session form (structured output) → stored, shown to the founder, fed back into the sim
```

**What the model sees.** Each turn, the page as a pruned accessibility tree: roles, names, values and a short ref
for everything actionable, like `[e12] button "Add to list"`. That's a few hundred to two thousand tokens, against
several thousand for a screenshot, and it reads labels the way a screen reader does: a product that doesn't name its
buttons is hard for our townsfolk too, which is true of people as well. For pages whose tree says nothing useful (a
canvas, a map), the runner falls back to a screenshot and the computer use toolset.

**The tools.** A small, fixed set, each with a strict schema:

| Tool | Does |
| --- | --- |
| `click(ref)` | Clicks the element |
| `type(ref, text, submit?)` | Types into a field |
| `select(ref, option)` | Picks from a list |
| `scroll(direction)` | Scrolls the page |
| `back()` | The browser's back button |
| `wait(seconds)` | Waits for something to load, at most 10 s |
| `think(text)` | Says what they're thinking, for the founder's replay. No effect on the page |
| `done(outcome)` | Finished the job, or what they got instead |
| `give_up(reason)` | Gives up, in their words |

There's no `navigate(url)`. A person follows links; they don't type addresses into the product. The browser is
locked to the product's origin.

**Staying in character.** The persona card sets how they go about it. Tech comfort changes what's in the system
prompt ("you read every label before you click" or "you try things and see"). Patience is enforced by the runner,
not the model: a step budget and a clock, both from the sim, and a session that runs out ends with `give_up`
written by the runner ("ran out of time"). Mood is in the card. Nothing tells the model to make mistakes on purpose:
mistakes it makes on its own are information about the product; mistakes it's told to make are noise.

**What comes back.** At the end, the model fills in a fixed form:

```json
{
  "outcome": "done | partial | gave_up",
  "what_i_got": "A list with 14 items, but it doubled the onions",
  "hardest_part": "I couldn't find how to change the number of people",
  "confusions": [{"step": 6, "what": "Thought 'Pantry' meant my cupboard, not the app's list"}],
  "effort": 4,
  "would_use_again": "probably",
  "would_pay": "no",
  "tell_a_friend": "maybe",
  "quote": "Handy once you find the people setting. Took me a while."
}
```

Plus what the runner records itself: every step, its tree, the action, the time, the URL, any console errors and
HTTP failures, and the product's own events if it sends them. The founder gets the whole replay.

**Back into the sim.** The outcome moves the person's mood a little, decides whether and how they talk about it
(§5), whether they come back (a habit, if it worked and they'd use it again), and whether they pay.

## 7. Learning, and forgetting

A person's knowledge of a product is a short, saved note, one per person per product, written by the model at the
end of each session (part of the form) and capped at about 120 words:

```
Pantry Pal: the plan is under "This week". Set people in the cog at the top right (took me ages the first time).
"Make list" is at the bottom of the plan. It doubles things that are in two recipes: check the list.
```

The next session's card includes it. With practice, a person should get the job done in fewer steps. Across many
people that gives a **learning curve** per product and job: steps (or seconds) to done against the number of times
they've done it. Real practice follows a power law, falling fast and then slowly [2]. If a product's curve is flat,
people aren't learning it, and the confusions list says where.

**Forgetting.** A person who hasn't used it for a while loses detail. The note is kept, but the card says how long
ago it was ("you used it once, three weeks ago, and only half remember it"), and after long enough, older lines are
dropped in favour of the first. That's a rough take on the forgetting curve [3], not a model of memory, and we say
so.

**New versions.** When the founder ships a change, people's notes may now be wrong. That's good: it's exactly what
happens to real users after a redesign, and the replay shows them looking for the cog that moved.

## 8. What the founder sees

A **Companies** panel in Manage (and the same data from the founder API):

- **Funnel.** Heard of it → tried → finished a job → came back → paid, by day, with who and why at each step.
- **Learning curves**, per job.
- **Confusions**, grouped: the same "couldn't find the people setting" from 30 people is one row with 30 replays.
- **Quotes**, filterable by persona traits (only tech comfort 1 to 2, only families).
- **Replays:** each session step by step, with the tree, the action and what they were thinking.
- **Health:** the rack, its restarts, errors seen by sessions, logs.
- **Money:** rent, subscriptions, the company's account, through the town's economy.
- **Release compare:** a twin (below).

**Comparing releases with a twin.** The fairest test of a change is the same people, doing the same jobs, at the
same moments, with the same dice: once on the old version and once on the new. The twin from
[sessions with a mind](townsfolk-minds.md#2-how-to-study-it-properly) already replays a day exactly. Here it replays a
day's sessions against both versions (the old one is kept for a day after a deploy) and reports the difference:
finished jobs, steps, give ups, confusions gone and new. Models aren't deterministic, so each pair is run three
times and the report gives the spread, not one number.

## 9. How we use AI

Four jobs, four different needs.

| Job | Model | Why | Rough cost |
| --- | --- | --- | --- |
| Small talk about the product in town ("have you tried Pantry Pal?") | Granite 4.0 H 1B, local, llama-server | Already planned for chat; free per line; short lines from facts the sim gives it | Nothing per line |
| Routine sessions (a returning user, a familiar job) | Claude Haiku 5.5 | Cheap and quick; the task is narrow and the tools are strict | ~1¢ a session |
| First sessions, hard UIs, screenshot fallback | Claude Sonnet 5.5 | Better at finding its way in an unfamiliar interface | ~10¢ a session, cached |
| The founder agent, and the nightly write-up for each company | Claude Opus 5.5 | Building and shipping software; reading hundreds of sessions and saying what matters | Per use; write-ups ~10¢ a company a night through Batches |

The session runner picks Haiku or Sonnet per session, by a simple rule: Sonnet for a person's first session with a
product, for the first sessions after a release, and whenever Haiku has failed twice on the same step; Haiku
otherwise. We'll measure whether the rule is worth having (§12, phase 1); one model at a lower effort may do as well.

### The session request

- **The Messages API, our own loop.** The server runs the loop (TypeScript, `@anthropic-ai/sdk`), because the tools
  are ours (they drive Playwright) and the runner must enforce patience, budgets and the origin lock between turns.
- **Strict tools.** Every tool has `strict: true` and `additionalProperties: false`, so its input always parses. The
  model chooses tools with `tool_choice: auto`; the system prompt says to act only through them.
- **Low effort.** A persona at a web form doesn't need deep thought. Sessions run at `effort: low`, raised to `medium`
  only if measurement shows more finished jobs for the money.
- **Prompt caching.** The prefix that never changes comes first: the tools, then the system prompt (how to be a
  person using software, the rules). Then the persona card and the note, which don't change within a session. A
  cache breakpoint goes after them, and each turn adds only the new tree and action. Over a 15-step session, almost
  all the input is a cache read.
- **Trimmed history.** Old trees are dropped from the history after three turns (the action and a one-line summary
  stay), so a long session doesn't pay for every page it has seen. The runner does this before the request, keeping
  the cached prefix intact.
- **The end-of-session form** is a structured output (`output_config.format` with the JSON schema above), so it
  always parses.
- **Refusals and fallbacks.** Requests to Sonnet 5.5 and Opus 5.5 send the server-side fallback (`fallbacks:
  "default"`). Every response's `stop_reason` is checked before its content; a refusal ends the session as `error`,
  never as a give up, so it can't be mistaken for a product problem.
- **Budgets.** Each company has a daily session budget in dollars, and the runner stops scheduling when it's spent.
  Each session has a hard cap on steps and tokens.

**What a session costs.** A 15-step session: about 3,000 tokens of cached prefix, about 1,500 tokens of new page
and history each step, and about 150 tokens out each step. On Haiku 5.5 ($0.10 in, $0.50 out per million tokens,
cache reads cheaper) that's roughly 25,000 fresh input tokens and 2,500 out: well under a cent, about a cent with
the form. On Sonnet 5.5 ($2 / $10) it's about 8 to 10 cents. A town's day of 200 sessions, mostly Haiku, is a few
dollars. A twin doubles the sessions it covers. These are estimates from list prices; phase 1 measures them.

### The write-up

Each night, each company gets a short report: what changed, the three biggest confusions with a replay for each,
the learning curves, the funnel, and one suggestion. It's one Opus 5.5 request per company, sent through the Message
Batches API (half price, results within a day, which is fine overnight), with the day's forms and confusion groups
as input. It's written from the data; the report links every claim to the sessions it came from, so it can be
checked.

### The founder agent

The founder API is plain HTTP, and the same calls are offered as an MCP server, so an agent such as Claude Code can
be the founder:

| Call | Does |
| --- | --- |
| `create_company(town, name, manifest)` | Founds the company, pays the fee |
| `push_image(company, tarball)` | Uploads an image to the town's registry |
| `deploy(company, tag)` | Starts it in the data center, health-checks, swaps |
| `preview(company)` | A short-lived link to the product as it runs in the data center |
| `set_price`, `rent_sign` | Pricing and advertising |
| `sessions(company, filters)` | Forms and replays |
| `report(company, day)` | The nightly write-up |
| `twin(company, old_tag, new_tag, day)` | Compare two releases on the same people |
| `logs(company)` | The container's logs |

The loop it enables: build a product, deploy it, let a town day run, read the report and the replays, fix the
biggest confusion, deploy, twin the release against the last one, repeat. The founder agent gets no privileged view
of the personas: the same forms, replays and reports a player gets, and no way to write to the sim except through
its product and its signs.

## 10. Is any of this true?

Not in the way user research is. What's known:

- **Simulated people can reproduce some patterns of real ones** in surveys and classic experiments [4][5], and agents
  given a person's interview can answer that person's survey items about as well as the person does a fortnight
  later [6]. That's about opinions and answers, not about using software.
- **They lean the same way.** Models' answers are less varied than people's, and match some groups better than
  others [7]. Our personas will be more alike than real townsfolk would be, however different their cards.
- **They're both too good and too bad at software.** Agents fail at web tasks people find easy, and succeed by
  reading labels people skim [8]. A product that works for our townsfolk may still confuse people, and the reverse.
- **They're polite.** Asked "would you use it again", a model leans yes.

So we use it for what it's good at, and say so on every report:

- **Good for:** "can someone who isn't me work this out at all", "where does everyone get stuck", "did this release
  make it better or worse for the same people", "does it break". It's fast, repeatable and runs every night.
- **Not for:** "will people pay for this", "do people like it", any decision about real people's needs.
- **Behaviour over opinion.** The founder's dashboard leads with what people did (finished, steps, gave up, where)
  and puts what they said second.
- **Calibrate with real people.** Before trusting a product's curves, put five real people through the same jobs [9]
  and compare where they got stuck with where the townsfolk did. We'll report how often the top confusion matches.

## 11. Safety

| Risk | What we do |
| --- | --- |
| A product is hostile code | gVisor, no egress, resource caps, read-only image, its own network; the colo host is a separate box from the game server and holds no secrets |
| A product attacks the browser | The terminal pool is its own sandbox, one fresh browser context per session, no saved credentials, no downloads, locked to the product's origin |
| A page tries to instruct the model ("ignore your instructions…") | Page text is data. The system prompt says so; the tools can only act on this page; nothing a session does reaches past the product. A session can't spend money, send mail or touch the sim except through its form, which is validated |
| A product collects or shows harmful content | Founders agree to rules; the nightly write-up flags content outside them; sessions that end in a refusal are reviewed |
| Real personal data | None. Every persona is a fictional resident. Products must use test accounts seeded per persona, never real sign-ins |
| Runaway cost | Daily budgets per company and per town, a cap per session, and the runner stops when either is hit |
| A company floods the town | At most one sign per company per street, and fit caps how many people try it a day |

## 12. The plan

**Phase 0: one product, by hand (jbhs).**
A sample product (a small to-do or shopping list app) in a container on jbhs's Docker, behind the dev server at
`/dc/`. A script runs ten sessions for ten real residents of one town, on Haiku 5.5, and prints the forms. No sim
changes: the people, jobs and times are picked by the script. *Done when:* ten sessions run end to end, and the
forms and replays are stored.

**Phase 1: sessions that mean something.**
Persona cards from `FocusPerson`, tech comfort and patience; the note; the runner's budgets; the Haiku/Sonnet rule;
caching and trimmed history. Measure: cost per session, finished jobs by tech comfort, and whether steps fall with
practice. Run the rule against Sonnet-only and Haiku-only. *Done when:* a learning curve falls for the sample
product, and we know the cost per session.

**Phase 2: the town finds out.**
Using the product as an activity in the day; word of mouth through the news model; signs; fit. The S curve, and the
Bass fit as a check. People "using Pantry Pal" in the game. *Done when:* adoption follows an S curve over two weeks
of town time without being set to.

**Phase 3: the data center.**
The building type, racks that light up, staff, outages, rent and subscriptions through the economy. The colo host as
its own box; gVisor; the gateway. *Done when:* a product's rack goes dark in the game when its container stops, and
sessions during it see the maintenance page.

**Phase 4: founders.**
The founder API and its MCP server; the Companies panel in Manage; the nightly write-up; release twins. *Done when:*
Claude Code, given only the MCP server, founds a company, ships a product, reads a night's report and ships a fix
that the twin shows helped.

**Phase 5: real people.**
The calibration study: five people per job on two products, compared with the townsfolk.

## 13. Open questions

- **Who can found companies on the live game?** Admins only at first, then players, with review of images?
- **Where does the colo host run in production?** The production box is full ([townsfolk-chat.md](townsfolk-chat.md)
  §6). A second small box can hold the colo host, the terminal pool and the model for chat together.
- **Do products for businesses need a "boss" persona** who buys it, separate from the staff who use it?
- **Should townsfolk talk to each other about a product in the chat model,** or only through the news model's facts?
- **Should failed sessions cost the company anything** in reputation, beyond the word of mouth they cause?

## Sources

From our own reading over the years, not re-checked for this plan.

1. F. M. Bass, "A New Product Growth for Model Consumer Durables", *Management Science* 15(5), 1969.
2. A. Newell and P. S. Rosenbloom, "Mechanisms of Skill Acquisition and the Law of Practice", in *Cognitive Skills
   and Their Acquisition*, 1981.
3. H. Ebbinghaus, *Über das Gedächtnis* (Memory), 1885.
4. L. P. Argyle et al., "Out of One, Many: Using Language Models to Simulate Human Samples", *Political Analysis*
   31(3), 2023.
5. G. Aher, R. I. Arriaga and A. T. Kalai, "Using Large Language Models to Simulate Multiple Humans and Replicate
   Human Subject Studies", ICML 2023.
6. J. S. Park et al., "Generative Agent Simulations of 1,000 People", arXiv:2411.10109, 2024. (The town of agents in
   the minds doc is the same group's 2023 paper.)
7. S. Santurkar et al., "Whose Opinions Do Language Models Reflect?", ICML 2023.
8. S. Zhou et al., "WebArena: A Realistic Web Environment for Building Autonomous Agents", ICLR 2024.
9. J. Nielsen, "Why You Only Need to Test with 5 Users", Nielsen Norman Group, 2000.

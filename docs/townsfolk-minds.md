# Sessions with a mind, and the butterfly effect: research and plan

Open a session with anyone in town. Question them about their day and why they did what they did. Tell them to
do something else. Then watch what it changes for everyone else, and measure it.

This builds on [talking to townsfolk](townsfolk-chat.md) (the model) and
[surprising townsfolk](townsfolk-variety.md) (habits and whims). The API contract is in
[townsfolk-minds.openapi.yaml](townsfolk-minds.openapi.yaml).

**Nothing here is built yet.** This is research, two experiments run for this doc, a contract and a plan.
[extraction.md](extraction.md) builds a game on it: waking someone up and working with them, from the phone app.

## The short version

- **The town already has a butterfly effect, but only in its timing.** Stopping one person for ten minutes moved either
  nobody else's day by a minute, or over a third of the town's (§1). It changed *when* people arrived. It never
  changed *where* anyone else went, because nobody can react to anyone.
- **To make it matter, let people affect each other's choices.** Three ways: news passed on by word of mouth, plans
  that depend on other people, and memory that lasts past midnight (§3).
- **Measure it with a twin.** Run the same day twice, with and without your command, and compare. Our sim repeats
  exactly, so every difference is your doing (§2).
- **Questions never change the town; commands do.** They're separate calls. A command returns an id, and that id
  leads to everything it caused (§5).
- **The sim records why; the model only words it.** Models are known to make up their reasons.

## 1. What one nudge does today

We ran a weekday (13 October 2026) with the game's own code, then ran it again with one person nudged after 7 a.m.
Some were stopped for ten minutes while walking. Others were sent to a shop instead of work.

| | Juniper Falls (1,111 people) | Lanternport (3,681 people) |
| --- | --- | --- |
| Nudges | 24 | 7 |
| Faded: at most one person a minute or more off | 15 | 0 |
| Spread: people a minute or more off by midnight | 9 nudges, 74 to 286 people | 7 nudges, 105 to 1,380 people |
| Anyone else who went somewhere different | 0 | 0 |
| Control: no nudge | No difference | No difference |

An eighth Lanternport nudge didn't count: that person stayed home all day anyway.

- **In the small town it's all or nothing.** Most nudges fade at once. The rest spread all day, we think from car to car
  at junctions and parking spaces. (We measured the spread, not its route.)
- **You can't tell which from the nudge.** The same ten-minute stop did both.
- **In the busier town every nudge spread,** though seven is a small sample.
- **It lasts.** In the three spreading cases we ran for a second day, about 320 people in Juniper Falls were a minute or
  more off the next day too.
- **Nobody else went anywhere different.** The only changed destination was the person we redirected.
- **The control was exact.** Two runs with no nudge matched to the millisecond. So these differences are real
  effects, not noise.

## 2. How to study it properly

**The method is well known.** Physicists call it *damage spreading*: run two copies of a system under the same
random events, change one thing in one copy, and count what differs over time. The damage either heals or spreads [1].

**The random numbers must line up.** With one shared stream of dice, a single extra roll changes everyone's later rolls,
and the comparison means nothing. The fix is to give every decision its own dice, named by what the decision is [2][3].
We already do this for people's days (`{seed}::day::{day}::{id}`). Whims, news and moods must do the same:

```
{seed}::<what>::<day>::<person>::<other person, if any>::<nth time today>
```

Never put the time to the second, a list position or a running count of events in that name. Those shift when something
unrelated changes.

**We need both of these:**

| | The live trace | The twin |
| --- | --- | --- |
| Answers | "What did this lead to, step by step?" | "What would have happened without it?" |
| How | Each change records what caused it | The day is replayed without the command |
| Finds | News, changed plans, people stood up | Everything, traffic included |
| Misses | Knock-on traffic delays | Which step led to which |
| Cost | Next to nothing | A whole day's run |

**Rules for a fair twin**
1. Replay the day *with* the command first. If it doesn't match the real town, throw the result away (`control_ok`).
2. Count someone as affected only from a minute's difference. Seconds mean little.
3. One twin tells you about one command. To say "stopping people does X", nudge at least 30 people and give the
   spread, not the average: with all-or-nothing results, the average describes nobody.

**What a twin needs.** The sim can't copy a running town, so it replays from the start of the run. For that we must log
everything that came in from outside, each with its time: people being stopped and released by players, player cars in
the way, and commands. It runs in a separate, low-priority process, one at a time, so the live town never waits.

## 3. Making choices ripple

### News

Someone learns something: the café's shut, the band's playing, you were rude. They may tell people they're with.

- A fact is a small record: what, when, who from, and how many hands it's been through.
- People stop telling it once those they tell already know. In the classic rumour model that leaves about 20% never
  hearing it [4].
- News needs one telling; joining in with something costly needs two or three people [5]. So one friend can tell you
  the café's shut, but it takes more to get you to a protest.

**How fast would it travel here?** We put one piece of news into two towns, using everyone's real planned days for who
is in the same building each hour. Average of 30 starts:

| Chance of telling someone, each hour | Juniper Falls: day 1 | day 3 | day 7 | Lanternport: day 1 | day 3 | day 7 |
| --- | --- | --- | --- | --- | --- | --- |
| 5% | 2 people | 5 | 28 (3%) | 2 | 6 | 44 (1%) |
| 10% | 3 | 19 | 175 (17%) | 5 | 40 | 628 (18%) |
| 20% | 8 | 185 | 787 (74%) | 11 | 342 | 2,857 (81%) |
| 40% | 26 | 676 | 879 (83%) | 51 | 2,344 | 3,061 (87%) |

This one number decides everything: between 10% and 20%, news goes from a local story to the whole town.
We'd set it by how interesting the news is: 5% for small talk, 20% for a street party. (The model is a sketch. It
assumes people half give up when they tell someone who knows, and that strangers talk a quarter as often.)

In the best-known town of AI agents, word of a party went from 1 to 13 of 25 people in two days [6].

### Plans that depend on people

| Link | If it breaks |
| --- | --- |
| Lunch or a walk with a friend | They wait ten minutes, then go alone or go home |
| A shopkeeper opening up | The shop opens late, and people arriving go elsewhere |
| A lift in someone's car | They walk or take the bus |
| A visit | The host may have gone out |

A child is never left at school. If a parent can't come, the other one does, and if neither can, the command is refused.

### Memory that lasts

Today each day is drawn fresh from the seed, so nothing you do survives midnight except parked cars and traffic. A
small saved record per *changed* person fixes that: what they know, who they've fallen out with or befriended, and
their mood. It nudges the odds in tomorrow's plan. Untouched people need no record and keep the days they'd have had.

### Keeping it from running away

Each changed plan leads to R more on average. If R is below 1 it dies out by itself, after about 1 ÷ (1 − R) people
in all:

| R | People whose plans change, on average |
| --- | --- |
| 0.5 | 2 |
| 0.8 | 5 |
| 0.9 | 10 |
| 1 or more | No limit |

- **We aim for R of about 0.8.** Most commands touch a few people, and now and then one runs through the town.
- **News may spread freely.** It costs nothing until someone acts on it.
- **A hard stop:** one command changes the plans of at most 5% of the town. The trace says so when it's hit (`capped`).
- The ground rules for whims hold too: school runs, home by night, nothing harmful.

## 4. Questioning someone

**The answer rests on facts the sim picked.** Each mind holds a list: their own day, what they saw, what they were told
and by whom. For a question, the sim picks the few that bear on it, the model words them, and the API returns
both: what was said *and* the facts behind it.

- **"Why did you…?" is answered from the record.** Asked to explain themselves, language models often give a
  plausible reason that isn't the real one [7]. So the cause comes from the trace.
- **They can be wrong, like anyone.** They know what they heard, not what's true. If the café has reopened since, they'll
  still say it's shut. Admins and the town's owner see `true_now` beside each fact.
- **They don't lie or invent.** With no fact to go on, they say they don't know.
- **Ask it twice, get the same facts.** The wording may differ.

**How we'd test it.** Researchers interview simulated people and check each answer against memory. In that study 1.3% of
453 answers about knowing one another were made up [6]. Ours: 200 questions with known answers, in five kinds (who
are you, what did you do, what's next, who told you, why). Pass at 98% right, and no invented causes.

## 5. The API contract

The full contract is an OpenAPI 3.2 file, checked with Redocly's linter:
[townsfolk-minds.openapi.yaml](townsfolk-minds.openapi.yaml). It replaces the single `POST /mp/sim/chat` in the first doc.

| Call | What it does |
| --- | --- |
| `POST /mp/sim/minds` | Open a session with one person |
| `GET /mp/sim/minds` | Your open sessions |
| `GET /mp/sim/minds/{session}` | What they know, what they can do, what's been said |
| `DELETE /mp/sim/minds/{session}` | Close it |
| `POST …/{session}/questions` | Ask. Never changes the town |
| `POST …/{session}/commands` | Tell them to do something |
| `GET …/{session}/events` | Everything as it happens (server-sent events) |
| `GET /mp/sim/commands/{command}` | How it's going. `DELETE` calls it off |
| `GET /mp/sim/commands/{command}/ripples` | The live trace |
| `POST`, `GET /mp/sim/commands/{command}/twin` | Run the day without it, and compare |

**One session, start to finish**

```
POST /mp/sim/minds                     { "town": "…", "person": 812 }
201  { "id": "m_7", "name": "Nora Pell", "doing": "Walking to lunch",
       "can": { "ask": true, "order": true, "acts": ["go_to", …], "places": […] }, … }

POST /mp/sim/minds/m_7/questions       { "text": "Where are you off to?" }
200  { "say": "Rosa's café. I always go on Tuesdays.", "source": "model",
       "facts": [{ "id": "f3", "says": "Going to Rosa's café for lunch.", "how": "self", "at": … }] }

POST /mp/sim/minds/m_7/commands        { "text": "Go to the market instead.", "manner": "order" }
     Idempotency-Key: 8e03978e-40d5-43e8-bc93-6894a57f9324
202  { "id": "c_31", "state": "doing", "do": { "act": "go_to", "place": "building:41" },
       "say": "The market it is, then.", … }

GET  /mp/sim/commands/c_31/ripples
200  { "people": 3, "deepest": 2, "capped": false, "ripples": [
       { "id": "r1", "cause": "c_31", "depth": 1, "person": 440, "kind": "stood_up",
         "what": "Waited for Nora, then ate alone.", … },
       { "id": "r2", "cause": "r1", "depth": 2, "person": 97, "kind": "heard", … } ] }
```

**Why it's shaped this way**

- **Questions and commands are separate calls,** so a question can't move anyone, however it's worded.
- **`ask` or `order`.** Asked, they may say no. Ordered, they do it if it can be done. Only admins and the town's owner
  can order.
- **`text` or `do`.** Words go through the model. `do` names the act exactly, needs no model, and is what experiments
  should use.
- **Commands answer 202 at once,** with whether they agreed. The walk itself takes minutes, so the rest comes as events.
- **Every command carries an `Idempotency-Key`.** If the network drops and you send it again, they don't go twice. This
  follows an IETF draft, not yet a standard: a key reused for something else gets 422, and one still being worked on 409 [8].
- **Commands outlive their session** by up to seven days, because ripples do.
- **Events resume.** Browsers send `Last-Event-ID` after a drop [9], and we keep the last 200.
- **Errors keep our `{ "error": "…" }` shape,** plus a short `code` for programs. There's a standard format [10], but one
  shape across all our routes is worth more.

**Limits:** one session per person at a time, three per account, ten minutes idle. One command per person every ten minutes in
shared towns. One twin at a time on a server. Children can be asked simple things but take no commands.

## 6. Decisions

These settle every open question in the three docs. Any can be changed; the ones to look at are marked ●.

| Question | Decision |
| --- | --- |
| Should people ever say no? | Yes when asked, by character, mood and how busy they are. No to an `order`, unless it's impossible, harmful or leaves a child waiting |
| Who can tell people what to do in a shared town? | Anyone standing beside them can ask, once every 10 minutes per person. Only admins can order there |
| ● A second server at $53–58 a month? | Yes, but only when it goes live (phase 6). Nothing is spent before that, and you confirm it then |
| ● A line about AI in Settings? | Yes: "Townsfolk's conversations are AI-generated." |
| How odd should people get? | Gentle: 5–10% of outings. Town owners get a dial from none to double |
| Should happenings favour places with players? | Slightly: up to twice as likely near one. Never in a twin or an experiment, where it would spoil the comparison |
| What comes first? | Habits, then sessions. Ripples need friends and routines to travel along. Whims move after commands, as they share the code |

## 7. The plan

This replaces the order in the other two docs. Each phase can ship alone.

| Phase | What | Done when |
| --- | --- | --- |
| **1. Habits** | Usual times, friends, favourite shops ([variety, phase A](townsfolk-variety.md#5-the-plan)) | As set out there: the morning rush within 5% of today's |
| **2. Question anyone** | Sessions, questions, facts and events; a panel in Manage | 98% of 200 known-answer questions right, no invented causes, and a day with 100 questions asked matches one with none exactly |
| **3. Command anyone** | `Life/Orders.cs`, commands, the input log | 200 people sent off mid-trip at rush hour all arrive, pick their day back up and are home by midnight; a repeated key never acts twice |
| **4. The twin** | Replay and compare; a "What did this change?" view in Manage | A replay with the command matches the real day exactly, 20 times out of 20 |
| **5. Ripples** | News, plans that depend on people, saved memory, the trace; then whims and happenings | Over 200 commands, R is between 0.6 and 0.9, none passes the 5% cap, and every ripple traces back to its command |
| **6. In the game, and live** | Chat in the game, the second server, the text check and the Settings line | As in [the chat plan](townsfolk-chat.md#7-the-plan), phases 3 and 4 |

**The main risks**
- **A replay that drifts.** One missed input spoils a twin. That's why each checks itself first, and why the input log
  arrives with commands and not after.
- **Traffic drowns the story.** One nudge can shift hundreds of people by a minute. The twin reports late people and
  people who went elsewhere separately, so the interesting part isn't lost.
- **A big town's twin is slow.** Two whole Porchlight days, side by side, took 83 s on a busy
  desktop with the town built from scratch, and the control matched. A server with one or two cores will take longer, so it runs in the background and
  never holds up the live town.

## Sources

Read in December 2026.

1. Bagnoli, *On damage spreading transitions*. [arXiv cond-mat/9508106](https://arxiv.org/abs/cond-mat/9508106)
2. Klein et al., *Noise-free comparison of stochastic agent-based simulations using common random numbers* (2024). [arXiv 2409.02086](https://arxiv.org/abs/2409.02086)
3. Buffalo, Pearson and Klein, *Realizing Common Random Numbers: Event-Keyed Hashing for Causally Valid Stochastic Models* (2026). [arXiv 2603.11084](https://arxiv.org/abs/2603.11084). Read partly in summary
4. *The Proportion of the Population Never Hearing a Rumour*. [arXiv 2002.06821](https://arxiv.org/abs/2002.06821), from a search summary. The limit is 0.203
5. Centola and Macy, *Complex Contagions and the Weakness of Long Ties* (2007). [PDF](https://pdodds.w3.uvm.edu/research/papers/others/2007/centola2007ua.pdf), from a search summary
6. Park et al., *Generative Agents* (2023). [arXiv 2304.03442](https://arxiv.org/abs/2304.03442)
7. Turpin et al., *Language Models Don't Always Say What They Think* (2023). [arXiv 2305.04388](https://arxiv.org/abs/2305.04388), abstract
8. IETF, [The Idempotency-Key HTTP Header Field, draft 09](https://www.ietf.org/archive/id/draft-ietf-httpapi-idempotency-key-header-09.html) (November 2026)
9. WHATWG, [Server-sent events](https://html.spec.whatwg.org/multipage/server-sent-events.html)
10. [RFC 9457, Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457.html)

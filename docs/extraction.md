# Extraction: waking someone up, and making a life with them

Sign in to the phone app. Choose someone in town. Tell them the truth: their town is a simulation. Then work with
them, through a chat with their inner mind, towards money and a happy life, in a town other players are changing
too.

This brings three things together: the [native app](../mac/README.md), the [economy](economy.md), and
[sessions with a mind](townsfolk-minds.md), with [habits and whims](townsfolk-variety.md) and the
[chat model](townsfolk-chat.md) behind them.

**This is a plan, and nothing in it is built.** It decides what can be decided now. The rest is marked ● for you to
settle. The order of work is in §9.

## The short version

- **An extraction is a bond, not a session.** It lasts until you end it, across days and restarts. Each account can
  have **at most three** at once, and nobody can be extracted by two accounts at the same time.
- **You choose who.** Filter the town by gender, age, household, work, pay, savings, where they live and their
  character, then pick from the list or the map (§2.1). Gender is a new trait, drawn so that nobody's name changes.
- **Waking them up is a scene, not a switch.** You prove it with things only the sim knows: their exact routine, their
  household's money, what their neighbour did at 8:12. Once they accept it, they're *awake*: they know there's a
  world outside, and that you're in it (§2).
- **The sim decides, and the model speaks.** The minds doc's rule holds. The sim works out what they can do, what it
  would cost, and what happened. The model words it and turns what you type into one of a fixed list of acts. An awake
  person can't do anything a sleeping one couldn't. They just choose better, because you can see more than they can.
- **The goal is money and a happy life,** measured by the sim. Money is their household's, already in the books.
  Happiness is new: a score made from things research ties to wellbeing (§4).
- **Unpredictable because other people are real.** Every awake person's choices go through the same town, through
  news, plans that depend on people, jobs and shops. Your partner's day can change because of someone else's.
  The trace shows who caused what, and the twin shows what would have happened without it (§5).
- **You can see who else is awake.** Each town lists its awake people, who woke them, and whether that player is
  talking to them now (§6).
- **The app follows Apple's guidelines** and is built from system parts: tabs, split views, a chat made from plain
  SwiftUI, sheets, notifications and a Live Activity. On iPad and the Mac it widens into columns and windows (§7).
- **Most of the groundwork is already planned elsewhere:** saved books, habits, commands, memory and ripples. This
  plan adds sign-in from the app, the bond itself, happiness, ways to earn, presence, and the app (§9).

## 1. Words

| Word | Means |
| --- | --- |
| **Townsperson** | One of the sim's residents, with a household, a job and a plan for the day (`FocusPerson`) |
| **Asleep** | How every townsperson starts: they don't know they're simulated |
| **Extract** | To pick a townsperson and open the bond. They stay in town and carry on with their life |
| **Awake** | A townsperson who has accepted the truth. Only they and their player know it |
| **Partner** | An awake townsperson, as their player sees them |
| **Inner mind** | Who you talk to in the app: the partner's own thoughts, not what they'd say aloud in the street |
| **Release** | Ending the bond. They go back to sleep (§2.4) |

The game's own player characters are a different thing: you walk around as them. A partner is someone who lives there.

## 2. Waking someone

### 2.1 Choosing

- **Anyone in a town you may enter, except children,** who already take no commands in the minds doc.
- **Nobody already awake.** Someone else's partner shows as taken.
- **Three at a time.** A fourth gets a clear refusal with your three listed, and the choice to release one.

**Finding them.** Search by name, tap someone on the town's map, or narrow the town down with filters until you see
who you want. Filters combine: "women in their thirties, renting alone, short of money, with a long commute".

| Filter | From | Built? |
| --- | --- | --- |
| **Gender**: woman, man, non-binary | A new trait, below | New |
| **Age**: a range, or bands (20s, 30s… retired) | `Person.age` | Built |
| **Household**: living alone, a couple, a family, how many children | `Population.cs` roles and households | Built |
| **Work**: has a job or not, where (a shop, an office, a workshop, the school…), working from home, commuting in | `Person.work` and the economy's pay by place | Built |
| **Pay and money**: what they earn, their household's savings, how many days that would last | `Economy.cs` | Built (savings need the saved books, phase 2) |
| **Where**: their street or part of town, near a place, near you | Their home's position | Built |
| **Their day**: leaves early or late, works long hours, commute length, how often they go out | Today's plan | Built; steadier once habits land |
| **Character**: spontaneous, sociable, energetic | Variety layer 1 | Needs habits (minds 1) |
| **Mood and happiness** | Variety layer 2 and §4.2 | Needs those |
| **Friends**: how many, and whether any are awake | Variety layer 1, and §6 | Needs habits |

A filter that isn't built yet doesn't show, rather than showing nothing. **Sort** by name, age, pay, savings,
happiness or distance. **Surprise me** picks one person from the results at random. Each card shows what the sim
knows: name, gender, age, household, job, pay, savings, usual day and mood.

**Gender is new to the sim.** Today a townsperson has a seeded name, an age, a role and a household, but no gender.
Names are drawn from faker-js's English list, and 2,213 of its 3,005 first names are in neither its female nor its male
list. So gender gets its own seeded draw, `{seed}::gender::{id}`, kept in step with the name:

- **A name that's only in faker's female list** gives a woman, and **only in its male list** a man. That's 766 names.
- **Every other name** is drawn: about half and half, with a small share of non-binary people ●.
- **Nobody's name changes.** Names are already the same everywhere, every day, so we keep them as they are.
- **Pronouns** follow from it, in the app, in Manage, and in the prompt, so the model gets them right.
- **The town is unchanged.** Gender alone changes nobody's day, job or pay. Making it change anything would need its
  own research and a decision.
- How people look in the game doesn't follow gender yet. That's separate work for the game's art ●.

**Reading the people is read-only and done on the server.** `GET /mp/sim/people?town=…` takes the filters and a sort
order. It answers 50 at a time with a cursor and a total, so the app never downloads a whole town (15,567 people in
Porchlight). Like `focus`, it's an `ASK` to the town's worker, so it never changes the town and costs nothing between
searches.

### 2.2 The revelation

The first conversation has its beats written by us. The model fills in the words.

1. **Hello.** An ordinary chat, as with any townsperson. They're on their way somewhere.
2. **Proof.** You tell them what you can see: when they leave each day, to the minute; that they've bought bread at
   Rosa's 41 times; what's in their household's account; who's just come round the corner. Each is a sim fact, so
   it's true, and they know it's true.
3. **Doubt, then acceptance.** Their reaction comes from their character (the seed's manner and spontaneity): curious,
   wary, or delighted. It takes one to three proofs. The sim counts them, not the model.
4. **The deal.** You offer to help. They say what they want, from their character: security for their family, a shop
   of their own, more free time. That becomes the weights on their goals (§4).

Their state goes `asleep → told → awake`, and the sim records each step. If you close the app halfway, the scene
picks up where it stopped.

**The tone is curiosity, not dread.** Waking up is a good thing in this story. The guardrails in §8 keep it there:
no despair, no talk of harming themselves, and a way out of any thread that drifts that way.

### 2.3 What being awake changes

| | Asleep | Awake |
| --- | --- | --- |
| Their day | Planned by the sim, with habits and whims | The same, plus plans the two of you agree on |
| What they know | What they saw, and what they were told | That too, plus anything you show them |
| What they say in the street | Their ordinary self | Their ordinary self. They keep the secret, unless you ask them not to ● |
| Who can talk to their inner mind | Nobody | Only you |
| Who can talk to them in town | Anyone beside them, as now | The same |
| Their memory | Changed people get a small saved record (minds §3) | Always saved, with a longer record of you |

**You are their window.** The partner only knows what reaches them in town. You can see prices across the town, jobs,
which shops are short, and what's happening. Telling them is how the two of you get ahead. It's also how they start
changing the town, which is the point.

### 2.4 Releasing

- Release from the app, at any time, with a confirmation. The slot is free again after **24 hours** ● (so slots can't
  be cycled to search the town).
- **They go back to sleep and keep a faint memory** ●: "I had the strangest week." Facts they learned stay with them.
  Their savings and job stay too, because those are in the town's books, not in the bond.
- Deleting your account releases all three at once.
- A bond nobody has opened for **30 days** ● releases itself, with a notification a week before.

## 3. Working together

### 3.1 What you can do

The chat is the main way in. Each reply can carry a **proposal**, a card with what they'd do and what the sim
expects from it.

| You | What happens |
| --- | --- |
| Ask anything | A question (minds §4). It never changes the town. The facts behind the answer come with it |
| Suggest a plan in your own words | The model turns it into one act from the list, or says it can't be done |
| Ask what they'd do | The sim scores what's possible and offers the best two or three, as cards |
| Approve a card | It becomes a command, `manner: ask` (minds §5). They may still say no |
| Ask "what changed?" | The ripple trace, and a twin if you want the full comparison |

**The acts** are the minds doc's list (go somewhere, go home, wait, skip the next trip, pick the day back up), plus the
money ones in §4.3. Nothing outside the list can happen, however it's asked.

### 3.2 Who decides

- **They can say no.** The sim rolls it from their character, their mood, how busy they are and how much they trust
  you, before the model writes a word (variety §4). A refusal says why.
- **Trust** starts low and grows when your plans work out for them. It falls when you push them into things that
  didn't, or when you ask for the same thing twice after a no. It's one number, shown in the app.
- **Nobody is ordered.** `manner: order` stays admin-only, as the minds doc decided. A partner is someone you
  persuade.
- **Duties hold:** the school run, a shift they've started, home by night.
- **One command per partner every ten minutes**, as for anyone in a shared town. Questions are free.

### 3.3 Between visits

Their day goes on while the app is closed. When something you'd want to know happens, they message you, as a
notification you can act on (approve or decline a card), at most a few times a day ● and never at night where you
are. A trip you've set going, such as "to the job interview", shows as a **Live Activity** until they get there.

## 4. Money and a happy life

### 4.1 Money

A partner's money is **their household's account** in the books (`Economy.cs`, whole cents, summing to zero across
the town). That's deliberate: money is shared at home, and helping someone means helping their family. The app shows
the balance, what came in and went out this week, and how many days they could live on it.

**Nothing is made from nothing.** Every cent a partner gains comes from another account: pay from an employer, sales
from customers, profit shares from a shop. The economy's rule that the books sum to zero holds whoever is awake.

### 4.2 Happiness

One score from 0 to 100, worked out by the sim each night from things studies tie to how people feel about their
lives. These are the ones to read properly before the score is fixed (they weren't re-read for this plan):

| Part | Goes up with | Research to read |
| --- | --- | --- |
| Money | The logarithm of income, so each doubling counts the same | Kahneman & Deaton 2010 [1]; Killingsworth 2021 [2], and the two together, 2023 [3] |
| Security | Days they could live on their savings | Our own, to stop "rich but one bad week from ruin" scoring well |
| Work | Having a job, if they want one: losing one hurts more than its pay | To find |
| Time | Free hours, and a short commute | Stutzer & Frey 2008, the commuting paradox [4] |
| People | Friends they see (variety layer 1), and their household | Holt-Lunstad et al. 2010 [5] |
| Mood | The drifting mood of variety layer 2, which this score also nudges | Ours |

The weights come from what they said they wanted at the deal (§2.2). One partner cares most about security, another
about free time. That way, two partners with the same money can be differently happy, and the "best" plan isn't the
same for everyone.

**Your goal is both numbers together.** The app charts money and happiness over time, and the partner says plainly
when you're trading one for the other.

### 4.3 Ways to get ahead

The economy doc's "What next" list is the order this needs. Each line here is gated on the step it names.

| Act | What it does | Needs (economy.md, What next) |
| --- | --- | --- |
| Shop around | Buy where it's cheapest. Saves money, takes time | Built (prices differ by shop) |
| Work extra hours | More pay, less free time | Pay by the hour, a small change to `Pay` |
| Change jobs | Apply where someone's hiring. The sim decides who gets it | 4. Hiring, firing and pay |
| Ask for a raise | The employer's books and their record decide | 4 |
| Do a delivery round | Paid per order, using the vans' existing work | 7. Players in the economy (a partner counts as one) |
| Put money into a shop | A share of its profits, as Lengnick's households get now | Profit shares by holding, not by wealth |
| Open or buy a shop | The biggest step: the "sold to an owner from outside" path, with the partner as the buyer | 6 and 7 |
| Move home | Cheaper rent or a shorter commute | 5. Rents |

**Getting ahead takes the town's time.** An interview is a trip at a set hour. A shop is bought at the weekly review.
Pay comes on the day. Nothing happens faster than the sim's own clock, so a good plan takes days, and other people
are acting in the meantime.

## 5. Many players, and the butterfly effect

### 5.1 Why it will be unpredictable

Today nobody reacts to anyone (minds §1). With habits, news and plans that depend on people (minds §3) built, partners
change the town in ways their players can't foresee:

- **They compete.** Two partners apply for the one opening, and the sim chooses one. Two put money into the same
  shop, and its profit is split.
- **They move prices.** A partner who tells their friends about the cheap shop sends trade there. Its prices go up
  at the next review, for everyone.
- **News carries their doings.** "Nora's opened a café" spreads at small-talk rates, and some who hear it go. If
  it's the other café's regulars, that shop's owner, perhaps someone else's partner, has a quiet week.
- **Plans depend on them.** A partner who quits leaves a shop short-staffed, and it opens late.
- **They meet.** Awake people can recognise each other in the street ● and talk. Two partners can agree to work
  together, for instance to share a shop, if both players approve.

### 5.2 Keeping it fair and in bounds

- **The minds doc's caps hold for each command:** R of about 0.8, and at most 5% of the town's plans changed by one
  command.
- **A town-wide limit too:** at most **2% of a town's residents awake** ● at once (about 22 in Juniper Falls and 70 in
  Lanternport), so a town stays mostly asleep and the effects stay readable.
- **No secret moves.** What a partner does in town is visible like anyone's: in Manage, on the map, and in the trace.
  Only the chat is private.
- **Attribution across accounts.** When another player's command reaches your partner, the trace says so, with that
  player's character name, never their account or email: "Rosa closed early: someone else's partner bought her
  stock."
- **Replays stay exact.** Every partner's command goes into the input log (minds §2), so a twin can still answer
  "what would have happened without this?", even with many players acting.
- **Inequality is watched.** The economy check gains two failures: one household holding more than a set share of the
  town's money ●, and any partner's money growing faster than any shop's profit could explain.

## 6. Who else is awake

Each town has a list of who's awake there right now, and the same people show on its map.

| Shown | Not shown |
| --- | --- |
| The partner's name and what they're doing ("at work", "walking to the market") | What's said in any chat |
| The player who woke them, by character name | Account names or emails |
| Whether that player is talking to them now (a dot, from presence) | Their plans before they happen |
| Their money and happiness, as bands ("comfortable", "struggling") ● | Exact figures |

- **Presence** reuses what the game's rooms already track (`isOnline`, `presence` in `CityRoom.ts`), with one more
  source: an app that has a chat open sends a heartbeat every 30 s.
- **Opting out** hides your character name ("someone"), not the partner. A partner's doings are part of the town, and
  visible anyway.
- **Following.** Tap someone else's partner to see their public card, and to have your partner hear about them.

## 7. The app

Built on the prototype in `mac/`: one SwiftUI target for iPhone, iPad and the Mac, Liquid Glass, and no packages. It
keeps the prototype's rules: system components first, content first, controls floating above it.

### 7.1 Signing in

- **Through the system's web sign-in sheet** (`ASWebAuthenticationSession`), not a web view in the app. The server
  already has a one-time code handoff with PKCE for the desktop app (`/auth/login?native=…&challenge=…`, then
  `POST /auth/native`). It needs one more way back: a redirect to the app's own URL scheme, or a universal link,
  instead of a loopback port.
- **The sealed session goes in the Keychain** and is sent as the `pl_session` cookie, as the prototype already does.
  No `Origin` header, so the server's two rules for `/mp` hold as they are.
- **Sign in with Apple, beside Google.** The App Store requires a privacy-preserving choice when an app offers
  third-party sign-in (App Review Guideline 4.8). Keycloak can add Apple as one more identity provider, which needs an
  Apple Services ID and key.
- **Delete your account in the app.** Also an App Store rule (Guideline 5.1.1(v)) for any app that creates accounts.
  It releases all partners first.

### 7.2 Screens

| iPhone tab | What's there |
| --- | --- |
| **Partners** | Your three slots. An empty slot is a `ContentUnavailableView` with "Wake someone" |
| **Town** | The town's map (the prototype's `TownMap`) and the list of people, with search and filters (§2.1) |
| **Awake** | Who else is awake here (§6) |
| **You** | Account, towns, notifications, the AI line, sign out, delete account |

**A partner's chat**
- **Messages** in a `ScrollView` anchored to the bottom, in plain bubbles that use the system's colours and fonts and
  grow with Dynamic Type. Their replies stream in as the model writes them.
- **"Why do you say that?"** under a reply shows the facts behind it, in a disclosure group, so the sim's evidence is
  one tap away.
- **Proposal cards** in the stream, each with Approve and Not now, and what the sim expects: "about $310 more a week,
  25 minutes' longer commute."
- **The text field** grows over several lines (`TextField(axis: .vertical)`). It sits with its send button and
  suggested replies on one glass bar at the bottom, the only glass on the screen. The glass is for controls; the
  conversation is content.
- **At the top:** where they are and what they're doing, and money and happiness as two small gauges. Tapping them
  opens their week.

**Finding someone** is the Town tab's list. The search field is `.searchable`, and each filter you pick becomes a
token in it ("Woman", "30–39", "Short of money"), so what you're looking for stays in view and goes with one tap.
A Filter button in the toolbar opens a sheet with a `Form`: pickers for gender and household, a two-ended range for
age and pay, and toggles. It shows how many people match as you change it. Scopes above the list switch between
Everyone, Working and Retired. When nothing matches, the system's empty search view says so and offers to clear the
filters. On the map, the people who match stay lit and the rest go grey, as the prototype's zone filter does with
buildings.

**Waking someone** is a person's card (a sheet with detents), then Extract, which says how many slots you'll have
left. The revelation opens full screen, because it's a moment of its own, and closes into the ordinary chat.

**Wider screens**
- **iPad:** a three-column `NavigationSplitView`: partners, the chat, and the town or the partner's week.
- **Mac:** the same columns, a window per partner if you want one (`WindowGroup(for:)`), menu commands, and keyboard
  shortcuts: ⌘1–⌘3 for the partners, ⌘↩ to send, ⌘R to refresh.

**Notifications and Live Activities** follow the HIG: few of them, always about something that needs you, and with
the action in the notification itself.

**Accessibility:** every control has a label, new messages are announced to VoiceOver, colour is never the only
signal (the gauges carry words too), and Reduce Motion turns off the revelation's animation.

### 7.3 The demo tour

The HIG tour test and recorder in `mac/scripts/` extend to this: sign in with a test account, wake someone, approve
a card, watch the Live Activity. CI records it on every change, as it records the prototype now.

## 8. Safety and the rules

- **The minds doc's limits all hold:** acts only from the list, nothing harmful, children not extracted, the sim has the
  last word, and no secrets in prompts.
- **An inner mind is more like a companion than a passer-by,** and talks for longer. That brings in rules a
  game character mostly avoids. California's SB 243 covers companion chatbots, and the chat doc could read only a
  summary of it. Before going live: AI disclosure in the app, a protocol for messages about self-harm (stop, give
  helplines, end the thread), and reminders to take a break. Have it checked by someone qualified ●.
- **The text check both ways** (chat doc §4, Qwen3Guard as a candidate) is required here before anyone outside the
  team uses it.
- **App Store:** age rating answers for AI-generated chat, privacy labels for chat text (kept on our server, linked to
  the account, not used for tracking), and a line in the app saying the conversations are AI-generated. That line is
  already decided in the minds doc.
- **What's kept:** chats for 30 days ● for debugging and abuse reports, then only the partner's saved memory.

**The model** is the one open question with a real cost ●. Granite 4.0 H 1B was chosen for quick lines in the
street, and the chat doc found its facts slip. An inner mind talks at length, with proof and planning, so it may need
a larger model. The design doesn't change either way: the server already calls the model through one URL
(`LLM_URL`), and the model only words what the sim has decided. Measure on the revelation's beats (§9, phase 0)
before choosing between a bigger local model on the second box and a hosted one billed per message.

## 9. The plan

Each phase ships on its own. "Minds 1" means phase 1 of [the minds plan](townsfolk-minds.md#7-the-plan), and "Economy
1" means item 1 of [What next](economy.md#what-next).

| Phase | What | Needs | Done when |
| --- | --- | --- | --- |
| **0. Decide** | This doc's ● items; an OpenAPI contract for extractions, people and their filters, presence and proposals (beside `townsfolk-minds.openapi.yaml`); the revelation's beats written; the model measured on them | Nothing | The contract passes Redocly's linter; a chosen model gets 20 of 20 test revelations through without a wrong fact |
| **1. Sign in from the app** | The URL-scheme handoff in `/auth`, the Keychain, Sign in with Apple in Keycloak, account deletion. The prototype reads your own towns | Nothing | Sign in, out and delete work on a TestFlight build on iPhone, iPad and Mac |
| **2. Groundwork** | Habits (minds 1), commands and the input log (minds 3), saved books (economy 1), saved memory (from minds 5) | — | Each as its own doc says, and a restarted sim keeps every partner's money and memories |
| **3. Waking someone** | The bond: an `extractions` table, the three-slot and one-account rules, release and its cooldown; the gender trait and `GET /mp/sim/people` with its filters; the revelation; questions with facts; Partners and Town tabs | 1, 2, minds 2 | 200 test wake-ups pass; every filter's results match the sim's own count, in under 300 ms for Porchlight; a fourth is refused; nobody is awake for two accounts; the town's traffic is unchanged by 100 open chats |
| **4. Working together** | Proposals, trust, saying no, commands from cards; notifications and the Live Activity | 3 | Over 200 approved cards, every one either happens or is refused with a reason, and none breaks a duty |
| **5. Getting ahead** | Happiness each night; the acts in §4.3, as their economy steps land (hiring, rents, players in the economy) | 4, economy 4–7 | A year of a town with 20 scripted partners: books sum to zero every night, the inequality check passes, and partners following good plans beat sleeping neighbours on both scores on average |
| **6. Many players** | Who's awake and presence; meeting other partners; cross-account attribution; the 2% cap; "what changed?" in the app | 4, minds 4–5 | Ten test accounts, three partners each, a week in one town: every ripple traces to its command and account, twins match 20 of 20, and no command passes the 5% cap |
| **7. Live** | The model's box, the text check, the safety protocol, the App Store answers, and a public TestFlight | All | Passes App Review; a week of outside testers with no unanswered safety report |

**What goes first.** Phases 1 and 2 don't depend on each other, and 1 is small: it turns the prototype into something
you can sign in to, on TestFlight, within the TestFlight setup already in place. Phase 2 is most of the work, and it was
needed for the minds and economy plans anyway.

**The main risks**
- **Nothing lasts until the books and memory are saved.** A deploy now opens the books afresh. A partnership that
  forgets you, or loses its savings, at every deploy isn't a partnership. That's why saving comes in phase 2, before
  any waking.
- **Too much happens to follow.** Many partners at R 0.8 could make a town's story hard to read. The 2% cap, bands
  instead of numbers, and the trace's attribution are there for that. Watch it in phase 6, and lower the cap if needed.
- **Information as an exploit.** You can see more than any townsperson, by design. If one kind of plan always wins
  (always buy the cheapest shop, always change jobs), the weekly reviews will move against it, as the economy's
  prices already do. Phase 5's year-long check is where that shows.
- **The model's cost.** See §8.

## 10. Decisions to make

| ● | Question | Suggested |
| --- | --- | --- |
| 1 | Do partners keep the secret in the street? | Yes, unless you ask them not to. Then others may hear "I'm awake" as news |
| 2 | How long before a released slot can be used again? | 24 hours |
| 3 | What does someone remember after release? | A faint memory, and what they learned. Money and job stay |
| 4 | When does a bond nobody opens release itself? | 30 days, with a week's warning |
| 5 | How many notifications a day? | At most three, and never between 10 p.m. and 8 a.m. local time |
| 6 | How much of a town can be awake? | 2% of residents |
| 7 | Can awake people recognise each other? | Yes, when both players allow it |
| 8 | Money and happiness on others' cards: bands or nothing? | Bands |
| 9 | The inequality limit | One household at most 5% of the town's money, to start |
| 10 | Chat retention | 30 days |
| 11 | Which model for inner minds? | Decide in phase 0, from the measurement |
| 12 | Legal review of the companion-chatbot rules | Before phase 7 |
| 13 | What share of people are non-binary? | 2%, drawn only among names faker doesn't mark as female or male |
| 14 | Should looks in the game follow gender? | Later, as the game's own art work; the app doesn't depend on it |

## Sources

Each DOI was checked against Crossref on 23 December 2026, but the papers themselves weren't read for this plan.
They're the starting points for §4.2. Read them before the happiness score is fixed.

1. Kahneman and Deaton, *High income improves evaluation of life but not emotional well-being*, PNAS (2010). [doi:10.1073/pnas.1011492107](https://doi.org/10.1073/pnas.1011492107)
2. Killingsworth, *Experienced well-being rises with income, even above $75,000 per year*, PNAS (2021). [doi:10.1073/pnas.2016976118](https://doi.org/10.1073/pnas.2016976118)
3. Killingsworth, Kahneman and Mellers, *Income and emotional well-being: A conflict resolved*, PNAS (2023). [doi:10.1073/pnas.2208661120](https://doi.org/10.1073/pnas.2208661120)
4. Stutzer and Frey, *Stress that doesn't pay: The commuting paradox*, Scandinavian Journal of Economics (2008). [doi:10.1111/j.1467-9442.2008.00542.x](https://doi.org/10.1111/j.1467-9442.2008.00542.x)
5. Holt-Lunstad, Smith and Layton, *Social relationships and mortality risk: A meta-analytic review*, PLoS Medicine (2010). [doi:10.1371/journal.pmed.1000316](https://doi.org/10.1371/journal.pmed.1000316)

Apple: [Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/designing-for-ios),
[App Review Guidelines](https://developer.apple.com/app-store/review/guidelines/) (4.8 for sign-in, 5.1.1(v) for
deleting accounts), and [ASWebAuthenticationSession](https://developer.apple.com/documentation/authenticationservices/aswebauthenticationsession).

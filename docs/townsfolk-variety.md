# Surprising townsfolk: research and plan

How to make people in town do things you didn't see coming, and have it make sense when you look closer.
It goes with [townsfolk-chat.md](townsfolk-chat.md), the plan for talking to them.

**Nothing here is built yet.** This is the research, two measurements made for this doc, and a plan.

## The short version

- **The town already has plenty of randomness, in the wrong place.** Every day is drawn afresh, so most people
  have no usual time to leave, no regular friends and no favourite shop. Nobody has a routine to break, so
  nothing they do looks surprising (§1).
- **So first make people more regular, then let them stray.** Give each a steady character and habits. Then add
  small whims in the moment, and a few town happenings a day (§3).
- **Dice choose, not the language model.** Asked to pick one of eight things at random, the small model picked the
  same one 24 times in 50 (§2). The sim rolls, weighted by character. The model only says why, in their voice.
- **Every surprise has a cause you can find,** in what they say, on their name tag and in Manage.
- **It works without the chat feature,** needs no new server, and can ship first.

## 1. How varied is the town now?

We drew 28 days of plans (13 October to 9 November 2026) for every resident of the four starter towns, with the
game's own code (`TownLife.PlanOf`).

| | Porchlight | Ember Crossing | Lanternport | Juniper Falls |
| --- | --- | --- | --- | --- |
| Residents | 15,567 | 15,033 | 3,509 | 1,060 |
| Next weekday has the same trips to the same places | 10% | 11% | 11% | 15% |
| How much one office worker's leaving time moves (standard deviation) | 50 min | 50 min | 51 min | 51 min |
| Visits to somewhere they've visited before | 7% | 8% | 15% | 35% |
| Shopping trips to a shop they've used before | 31% | 36% | 46% | 83% |
| Different places in 28 days (median) | 29 | 26 | 22 | 14 |
| Trips in the last 14 days to a place new to them | 26% | 24% | 19% | 11% |

What that means:

- **Leaving for work is a fresh roll each day,** anywhere from 6:30 to 9:30. Someone can leave at 6:35 on Monday
  and 9:20 on Tuesday, for no reason.
- **Almost nobody has friends.** A visit goes to a nearby home, or a shop, chosen afresh each time.
- **The amount of novelty is about right; its shape isn't.** Studies of phone records put the chance of going
  somewhere new at about 0.6 × S^−0.21, where S is how many places you already know [1]. For 26 places that's
  30%, close to our big towns. But real people spend the rest going back to places *in proportion to how often
  they go*. Ours go back only to home, work or school, and otherwise start over. (Phone masts and our buildings
  aren't the same scale, so this is a rough match.)
- **After midnight, nothing changes anyone's mind.** The plan is fixed for the day. Traffic, a player stopping them,
  or an ambulance call can delay someone, but nobody decides to do something else.

## 2. What the research says

**People are regular, with a steady trickle of new.**
- Phone records suggest people's whereabouts are up to 88% predictable in one study [2] and 93% in another [3].
- People keep about 25 familiar places at a time, dropping old ones as they add new [4].
- In one survey more than 30% of activities were impulsive and almost 20% planned the same day. We have this
  second-hand [5]. It suggests plans should bend during the day, not only between days.

**Games hide the dice behind reasons.**
- **The Sims** scores what a Sim could do, then picks at random *among the best few*, so they're neither robotic nor
  silly [6].
- **Oblivion** let townspeople meet their goals any way they liked. Some stole and killed for it, and
  Bethesda had to dial the system back [7]. A list of allowed acts matters more than clever choices.
- **RimWorld** picks events from a sorted list by how the game is going, and its designer made them "interact and
  overlap" [8]. Players then join the dots into stories themselves.
- **James Ryan's town simulations** show the other half: simulated lives are mostly dull to watch, and the good
  bits have to be found and shown to the player [9].

**Plain dice feel wrong to people.** *Game AI Pro* has three fixes [10], and we need all of them:

| Technique | What it does | Where we'd use it |
| --- | --- | --- |
| Bell-curve numbers | Most near the usual, few far off | When they leave, how long they stay, how spontaneous they are |
| Filtered numbers | Stops streaks and repeats that look rigged | Not the same whim twice running, nor the same event twice a week |
| Smooth noise | Drifts instead of jumping | Mood over days: a good week, a low one |

**Language models are poor dice.**
- A 2026 paper found models from small to large fail at picking digits at random. One 8B model put 66% of its
  odds on "4" [11]. Raising the temperature loosens such patterns but doesn't remove them [12].
- We checked with our model, Granite 4.0 H 1B: 50 goes at "pick one at random, surprise me" from eight things to do.

| | Most-picked | Never picked | Evenness (3.00 is perfect) |
| --- | --- | --- | --- |
| The model, same list each time | 24 of 50 | 1 of 8 | 2.21 bits |
| The model, list shuffled each time | 12 of 50 | 1 of 8 | 2.65 bits |
| Ordinary dice in code | 9 of 50 | none | 2.97 bits |

Its own ideas were no better. Asked twelve times what *unexpected* thing Nora the bookseller does this afternoon, eight
answers were reading or going to a bookshop.

**Turning up the model's randomness costs accuracy.** The chat benchmark ran at temperature 0. At 0.8, right
actions fell from 36 to 32 of 40, and answers passing the simple fact check from 7 to 4 of 8 (one run each). So keep it
low, and get variety from what we put *in*: today's mood, what just happened, and why they're out.

## 3. The design

Four layers, slowest first. Each is worked out from the town's seed, so days can still be replayed and checked.

### Layer 1: who they are (never changes)

Drawn once per person from the seed:

- **A usual time** to leave, spread across town as now, so the rush hour keeps its shape. Each day moves it by about
  10 minutes, not 50.
- **Three to six friends,** nearby homes. Most visits go to them, and more to the closest.
- **Favourite shops,** still chosen by size and distance. They return to a shop in proportion to past visits.
- **Spontaneity, sociability and energy:** three numbers on a bell curve. A few people are very impulsive, most a bit.

New places still turn up, at about the rate in [1].

### Layer 2: mood (drifts over days)

One smooth number per person. It nudges the odds: low mood means home early and short answers, high mood means
visits and saying yes. Rain, a late bus or a chat with you can move it for the day.

### Layer 3: whims (in the moment)

At certain moments a person may change their mind: arriving, leaving, passing a shop, meeting a friend, being
stuck in traffic. The sim then:

1. rolls whether anything happens, by their spontaneity;
2. lists what's possible here and now;
3. scores each: character, mood, distance, time to spare, and how long since they last did it;
4. picks at random among the best three, weighted by score.

| Whim | Set off by | What it needs |
| --- | --- | --- |
| Pop into a shop they're passing | Walking by one that's open | A stop added to a trip |
| Take the long way home | A good mood, time to spare | A waypoint |
| Stop and chat with a friend | Two friends meeting on foot | Both held for a minute or two |
| Go along with a friend | After that chat | The same trip for both |
| Turn back: forgot something | Just after leaving home | Go home, then on |
| Leave work early | Low energy, or something on in town | The next trip moved up |
| Give up and walk | Waiting too long for a bus | A new trip on foot |
| Go to see what's going on | A town happening nearby | Layer 4 |
| Sit in the park | Sun, free time | Parks as places (chat plan, phase 5) |
| Drop in on a friend unannounced | A free evening | A new trip |

### Layer 4: happenings (in the town)

A few a day in each town, from a written list: a street musician, a yard sale, a lost dog, a power cut that shuts a
row of shops, a surprise party, a burst pipe that closes a street. Each has a place, a time and a pull, and the
people near it get whims. Happenings can lead to others: the power cut sends the café's customers to the market.

A small **pacing rule** picks them: more on quiet days, none on top of a big one, no repeats within a week,
and more often where there's a player to see it.

### Ground rules

- **Duties hold.** School runs, shifts already started and stallholders on market day can't be broken by a whim.
- **Only acts on the list.** Nothing violent, criminal or cruel. (That was Oblivion's lesson.)
- **Everyone's home by the end of the day,** as now.
- **Limits:** at most two whims a person a day, and 5–10% of outings across the town. Start low.
- **Separate dice.** Whims use their own stream (`{seed}::whim::{day}::{id}::{n}`), so adding one doesn't
  reshuffle everyone's plans.
- **Players can't see tomorrow's whims.** Manage shows the plan, and a whim appears only when it happens.

### Showing why

A surprise nobody can explain looks like a bug. Each whim carries a short reason, shown three ways:

- **On the name tag:** "Fancied a walk", "Gone to hear the band".
- **In Manage's "why" tree:** "Changed their mind: met Rosa, went along to the café."
- **In what they say:** the reason goes into the chat prompt, so "Where are you off to?" gets "I was going home, but
  I could smell the bread."

## 4. How it fits with talking to them

- **"Do something unexpected"** becomes a ninth action, `surprise_me`. The model says yes; the sim picks the whim.
- **Saying no.** Before the model is asked, the sim rolls whether they're willing, from character, mood and how busy
  they are. If not, the prompt says so and the actions are left out of the schema. They can't then agree by mistake,
  and it still takes one model call.
- **Fresh ideas.** A larger model can suggest whims and happenings while we develop. We choose, edit and commit
  them as plain data. Nothing new is invented on the live server.

## 5. The plan

| Phase | What | Done when |
| --- | --- | --- |
| **A. Habits** | Usual times, friends, favourite shops in `PlanDay` | An office worker's leaving time moves by 12 minutes or less; 70% or more of visits are to somewhere they've been; the morning rush keeps its size and shape, within 5% |
| **B. Whims** | `Life/Whims.cs`: five to begin with (pop into a shop, long way home, chat with a friend, turned back, leave early), with reasons | 5–10% of outings; nobody late for a school run; everyone home by midnight; a tick costs at most 10% more |
| **C. Mood and "no"** | The drifting mood, and willingness for the chat | The same person says yes on some days and no on others, and Manage shows why |
| **D. Happenings** | Five events and the pacing rule | Two to four a day in a big town, no repeat within seven days, and a street closure doesn't jam the town |
| **E. More** | A longer list, chains of events, whims with players (a wave, joining your picnic) | |

A new `variety` check would print §1's table and fail if it leaves these ranges, so later changes can't quietly
undo it.

**Where it goes in the chat plan:** A and B can come before or beside chat phase 1. `go_to` in chat phase 2 and whims
share the same code for dropping a trip and picking the day back up (`Life/Orders.cs`), so build that once. C comes
after both.

**The main risk is traffic.** Signals, parking and the buses were tuned on today's days. Phase A changes everyone's,
so it goes behind a `LifeOptions` switch (`habits` is taken; call it `regulars`) and is compared with today on the
`traffic-day` check before it's turned on.

## 6. For you to decide

1. **How odd should people get?** We suggest gentle and believable: a change of plan, not chaos. A setting could turn
   it up for a town you made.
2. **Should happenings favour places with players?** We suggest yes, a little. Otherwise most go unseen.
3. **Start with A and B, before chat?** We suggest yes. They need no model and no new server, and give people more
   to talk about.

## Sources

Read in December 2026.

1. Song et al., *Modelling the scaling properties of human mobility* (2010). [arXiv 1010.0436](https://arxiv.org/abs/1010.0436). ρ ≈ 0.6, γ = 0.21 ± 0.02
2. Lu et al., *Approaching the limit of predictability in human mobility* (2013). [PMC3795357](https://pmc.ncbi.nlm.nih.gov/articles/PMC3795357)
3. Song et al., *Limits of predictability in human mobility* (2010). [Abstract](https://pubmed.ncbi.nlm.nih.gov/20167789/)
4. Alessandretti et al., *Evidence for a conserved quantity in human mobility*. [arXiv 1609.03526](https://arxiv.org/abs/1609.03526), abstract
5. Doherty's activity survey, as quoted in [a 2012 paper](https://link.springer.com/article/10.1007/s11116-012-9402-0), from a search summary; we haven't seen the original
6. Game Maker's Toolkit, [The Genius AI Behind The Sims](https://gameindustrylibrary.com/documents/gmtk-the-genius-ai-behind-the-sims), from a search summary; the page refused us
7. The Escapist, [on Oblivion's Radiant AI](https://escapistmagazine.com/?p=44251). It warns that some of the stories may be exaggerated
8. Game Developer, [RimWorld and Dwarf Fortress](https://gamedeveloper.com/design/how-i-rimworld-i-fleshes-out-the-i-dwarf-fortress-i-formula)
9. Emily Short, [notes on James Ryan's *Curating Simulated Storyworlds*](https://emshort.blog/2019/05/28/curating-simulated-storyworlds-james-ryan-ch-6f/)
10. Rabin, Goldblatt and Silva, *Advanced Randomness Techniques for Game AI*. [Game AI Pro, ch. 3](http://www.gameaipro.com/GameAIPro/GameAIPro_Chapter03_Advanced_Randomness_Techniques_for_Game_AI.pdf)
11. *The Illusion of Stochasticity in LLMs*. [arXiv 2604.06543](https://arxiv.org/abs/2604.06543)
12. *Heads, Tails, and AI Fails*. [arXiv 2406.00092](https://arxiv.org/abs/2406.00092), abstract

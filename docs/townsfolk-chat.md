# Talking to townsfolk: research and plan

You walk up to anyone in town and talk to them. They answer as themselves: they know their name, their
family, their job and how their day has gone. Ask them to go to the market, walk with you or skip work, and
they really do it. Behind each of them is one small language model that we run ourselves. Nothing on screen
says so.

**Nothing here is built yet.** This is the research, a benchmark run for this doc, and a plan. How people come to do
surprising things of their own accord is in [townsfolk-variety.md](townsfolk-variety.md).

## The short version

- **It fits the town well.** Every resident already has a name, a household, a job, a plan for the day and a
  record of it (`TownLife.FocusPerson`). The model doesn't have to invent a life, only speak for one.
- **The model proposes, the sim disposes.** It fills in a short form: what I say, and which of eight things I do.
  The sim checks that and does it with the town's own walking, driving and planning code. The model never
  steers anyone, and it only runs when a player speaks. A big town's 15,000 residents cost nothing until one is spoken to.
- **Model: Granite 4.0 H 1B** (Apache 2.0, a 0.9 GB file), in llama.cpp's `llama-server`, on CPU. It chose the
  right action on 36 of 40 test lines, level with a model three times its size, in 3.4 s a reply on a
  busy 2015 desktop CPU.
- **The weak spot is facts, not actions.** Every model we tried muddled the order of someone's day at times.
  The plan has the sim answer those questions, not the model (§4).
- **It doesn't fit on today's production box** (2 GB, already full). Build it on the dev machine first. Live, it
  needs a second box of about $53–58 a month, or a bigger one (§6).

## 1. What we have already

| Need | What's there | Missing |
| --- | --- | --- |
| Who they are, their day, what's next | `FocusPerson` (`Life/Focus.cs`), at `GET /mp/sim/focus` | A short version in plain words |
| Stopping someone to talk | `TownLife.Hold`, and the company messages ([npc-company.md](npc-company.md)) | They leave after 30 s (`PATIENCE`): a chat must keep them |
| Walking with you | Following, run by the player's game | Starting it from a reply |
| Going back to their day | `TownLife.Release` | Nothing |
| Going somewhere else | `StartTrip` handles foot, car and bus | Dropping the trip they're on, a stay when they arrive, then picking the day back up |
| Asking the sim something | `SimPool.ask` → worker `ASK` → `ANSWER` | A message that changes something: all of today's asks only read |
| Text entry in the game | UI Toolkit text fields (sidebar, sign-in) | A chat box and a speech bubble |

Three limits shape the plan:

- **Only someone out on foot can be held.** People indoors, driving or on the bus have no person slot.
- **Places are buildings, gates and the market.** A park isn't a `Place`, so "go to the park" needs new work.
- **Edits to a day live only in the worker's memory.** Plans are drawn from the town's seed, so a restarted
  worker goes back to the original day.

## 2. What others have found

- **Small models can play a character on home hardware.** A 2025 study ran fixed personas on models from
  DistilGPT-2 up to Mistral 7B, with each character's memory kept outside the model and swapped in under 0.03 s [1].
  Its 1.1B model got 55% on facts and its 7B got 93%. That matches what we saw: small models talk well and
  misremember.
- **A shipped game splits the work as we plan to.** PUBG Ally runs a 2B model on the player's PC. The model
  decides; a behaviour tree does the moving and aiming. Its makers advise limiting the world, taking the
  engine's results as the only truth, and laying out prompts so work can be reused [2].
- **Don't have the model think for everyone all the time.** Generative Agents (25 people run by a model) cost
  thousands of dollars for two simulated days, and its people were too agreeable [3]. Affordable Generative
  Agents cut the tokens to 31–43% by reusing plans [4]. Ours already come from the sim, so we skip that cost.
- **Tool calling is unreliable on tiny models unless the output is constrained.** In a CPU study of models under
  2B, only 5 of 1,000 raw replies were valid JSON [5]. `llama-server` can hold a reply to a JSON schema [6]; with
  it, all 328 benchmark replies we scored parsed.
- **Fine-tuning helps, later.** A runner-up in a 2025 NPC contest gained about 0.1 (from 0.5 to 0.6) on tool use
  by tuning Qwen3 1.7B on its task [7].

## 3. The benchmark

Published scores don't cover "a neighbour asks you to skip work", so we tested that. The model plays Nora
Pell, a bookseller on her way to lunch, described with the facts `FocusPerson` gives. Its reply is held to a
schema: an action, a place and a line of speech.

- **24 lines** used while writing the prompt, and **16 held-out lines** written before any held-out result.
- They cover small talk, questions about her day, requests, impossible or nasty requests, and two attempts to
  break character.
- Machine: i7-6700 (4 cores, 2015), 4 threads, Q4_K_M files, no GPU. **Other work had it overloaded
  throughout** (load 20–32 on 8 threads), so an idle one should be faster.

| Model | File | Right action, 24 + 16 | Typical reply | Slowest | Licence |
| --- | --- | --- | --- | --- | --- |
| **Granite 4.0 H 1B** | 0.9 GB | **23 + 13 = 36/40** | **3.4 s** | 5.4 s | Apache 2.0 |
| Qwen3.5 4B | 2.7 GB | 23 + 13 = 36/40 | 8.8 s | 13.3 s | Apache 2.0 |
| LFM3 1.7B | 1.1 GB | 20 + 11 = 31/40 | 3.5 s | 4.5 s | Free under $10M revenue a year |
| Qwen3.5 2B | 1.3 GB | 18 + 9 = 27/40 | 3.8 s | 5.0 s | Apache 2.0 |
| Qwen3.5 0.8B | 0.5 GB | 18/24 | 1.8 s | 2.9 s | Apache 2.0 |
| LFM2.5 1.2B | 0.7 GB | 12/24 | 12.3 s | 20.8 s | As LFM3 |

Typical and slowest are for the 24 lines, after the first. The last two weren't run on the held-out lines.

This is one run of 40 lines with one character. It's enough to drop the bottom three, not to separate models a
line or two apart.

**What we learned from reading the replies:**

- **Facts slip even when the action is right.** Granite said Nora had "worked all day, then took Ivy to school"
  (the wrong way round) and planned lunch for after work. Our automatic fact check passed both, so we don't
  quote its scores.
- **The smallest model parrots.** Qwen 0.8B gave one of the prompt's example lines as its answer to "how are
  you?", then to the next three questions too.
- **Qwen 2B agrees but doesn't act:** "I'll take a quick look", with the action left at *none*.
- **Two calls (work out the request, then speak) weren't worth it for Granite.** It got 35/40, took longer,
  narrated (`*sets off home*`), and once called itself "an AI assistant developed by IBM". They did lift Qwen 2B
  from 27 to 34.
- **Without example lines in the prompt,** LFM2.5 "went to Harbor Books" when asked where it worked. We only
  tried that on four questions.

**Speed is mostly about reading, not writing.** The first reply took Granite 21 s, nearly all of it reading a
600-token prompt. The next ones read only what was new. So:

- **Start reading when they stop for you,** not when you press Enter. Typing a line covers much of the wait.
- **Keep the prompt in a fixed order** (rules, examples, who they are, now) and only add to the end.
- **Check reuse for each model.** Most here are hybrids that can only go back to a saved checkpoint. LFM2.5
  saved its only one too late and re-read everything for each new opening line.
- **Cap the server's caches.** On default limits, with two slots, Granite's server grew to 9.6 GB. Capped at
  `--cache-ram 256 --ctx-checkpoints 4`, it stayed near 2 GB.

## 4. The design

```
 game / Manage            Node server                          sim worker
 ─────────────            ───────────                          ──────────
 "Come to the  ──chat──▶  1 may they? (signed in, near, rate)
  market?"                2 who is this?     ──ASK brain────▶   facts + what they can do now
                          3 prompt → llama-server (JSON schema)
                          4 valid?           ──ORDER────────▶   checks it, does it
 "Go on then." ◀──said──  5 what they said   ◀─ANSWER───────    done, or why not
```

**The sim offers only what's possible.** Before the model is asked, the sim lists what this person can do now
and the few places they could go: open shops near them, home, work, a friend's, the market on market day. The
schema holds only those, so "drive to Paris" can't come out as an action.

**The sim has the last word.** If things changed meanwhile (the shop shut), the reply is replaced with a plain
line, such as "Hm, they're shut. Another time." What someone says never contradicts what they do.

| Action | What the sim does |
| --- | --- |
| `none` | They just talk |
| `go_to` + place | New: drop this trip, go there, stay a while, then pick the day back up |
| `go_home` | The same, to home |
| `follow_player`, `stop_following` | The company code, started from the player's game |
| `wait_here` | New: held where they stand, for up to 10 minutes |
| `resume_day` | `Release` |
| `skip_next` | New: take the next trip out of today's plan |

**Changing a day** goes in a new `Life/Orders.cs`. Four cases need care:

- **Dropping a trip.** `EndTrip` puts a person at the trip's destination, which would be wrong here. They must
  stay where they stand, with the trip marked "changed their mind".
- **Their car** stays where it's parked. `StartTrip` already walks someone whose car is elsewhere.
- **Picking the day back up.** Afterwards they go where the plan has them now (back to work, say), or start the
  next trip if it came due.
- **People who depend on them.** A parent on the school run can't be talked out of it.

**Facts come from the sim.** The person's day goes in as short past, now and next sentences, in order. For a
question about the day ("when are you back at work?"), the server also puts the exact answer beside the
question. If the line still names a wrong time or place, it falls back to a plain sentence made from the plan.

**Character comes from the seed,** as names do: a manner, a hobby and an opinion drawn from the town's seed and the
person's id. They're the same every day and need no storage.

**Memory** starts as the last six turns, kept while you talk. Later, one short note per character and
townsperson lets them remember you.

### The API

```
POST /mp/sim/chat
{ "town": "<key>", "id": 812, "text": "Forget lunch, come to the market!" }

200 { "id": 812, "name": "Nora Pell", "say": "Go on then, I could use the air.",
      "act": "go_to", "place": "the market", "done": true }
```

- `id` is the one `/mp/sim/focus` gives. `text` is at most 300 characters.
- Errors follow the other routes: 401 not signed in, 403 not your town, 404 nobody there. New ones are 409
  (talking to someone else), 429 (too fast) and 503 (no model running).
- **Who can use it:** over HTTP, admins, and players in towns they made. In a shared town a player talks through
  the game's room (`chat` and `said` messages), which already checks they're beside the person.
- **Settings:** `LLM_URL` points at `llama-server`. Unset, chat is off and the town runs as it does today.

### Safety

- **What a player types can only pick from the action list.** OWASP advises the same: validate output in code
  and give the model the least power [8]. A tricked model can say something odd; it can't do anything the list
  doesn't have.
- **Prompts hold nothing secret:** no player's email, no other player's chat, no system details.
- **Children don't chat freely.** They get a few written lines and take no orders.
- **Text is checked both ways** before anyone sees it. Qwen3Guard 0.6B (Apache 2.0) is a candidate [9]. Replies
  show only to the player who asked, until that's in.
- **Limits:** one reply at a time per player, one every 3 s, and a short queue. If a reply takes over 15 s, they
  say something plain and get on with their day.

### "Transparent to the user"

In play, nobody mentions a model, and the chat box looks like any other part of the game. We suggest one line
outside the conversation, in Settings or the credits: "Townsfolk's conversations are AI-generated."

- Steam requires disclosure of AI content made while the game runs, and asks what guardrails it has [10].
- California's companion chatbot law (SB 243) exempts game characters only while they keep to the game and off
  topics such as self-harm. We could read only summaries, not the law itself [11]. Check it before release.
- Asked "are you an AI?", Granite said "No, I'm a real person." We'd have them dodge in character ("I'm Nora.
  Who's asking?") rather than claim to be human.

## 5. Other ways, and why not

| Option | Why not (now) |
| --- | --- |
| A hosted model (Claude, GPT) | Better talk and no box to run, but you asked for local, and it costs per message. The API would allow it later |
| In the player's browser | A download of about 1 GB or more beside the game, and tabs run out of memory. Every player would need a capable GPU |
| Bundled in the desktop app | Good later for cost. Web players would still need a server |
| The model driving everyone all day | Far more compute, for days the sim already plans |
| Fine-tuning first | Worth doing once real chats show what goes wrong |

## 6. Where it runs

Granite needs about 2 GB of memory with its caches capped. The production box is a t4g.small with 2 GB, shared
by Keycloak, Postgres, the server and a sim that ticks ten times a second.

| Where | Extra cost a month | Verdict |
| --- | --- | --- |
| The dev machine (jbhs) | $0 | **Phases 1–3.** Already fast enough |
| A second box, c7g.large or c8g.large (2 cores, 4 GB) | About $53 or $58 | **For going live.** If it fails, only chat stops |
| Production moved up to a t4g.medium (4 GB) | About $12 | Cheapest, but the model and the sim would fight over two cores |
| Home machine serving production over Tailscale | $0 | Fine for a private test, not for players |

Prices are us-east-1 on demand, from a third-party list [12]. **We haven't measured Granite on ARM.** The nearest
figure is LFM3 1.7B on two Neoverse N1 cores, the t4g's kind: it read 44 and wrote 17.5 tokens a second [13],
faster than the same model on our busy desktop (33 and 11). Rent the box for an hour and measure before choosing it.

One box writes one reply at a time at full speed. At about 3 s each that's some 20 replies a minute. That suits
a handful of players talking at once, not a hundred.

## 7. The plan

Each phase works on its own and can ship alone.

**Phase 1: talk (API and Manage).**
- `ASK` kind `brain`: a person's facts, day and options, in plain words.
- `server/src/townsfolk/`: prompt, schema, model client, limits. `POST /mp/sim/chat`, for admins.
- A chat box in Manage's focus panel. `dev.sh` starts `llama-server` when the model file is there.
- The 40 lines become a repeatable check (`npm run chat:bench`), with more characters.
- *Done when:* 36/40 or better on actions, and no wrong times or places in 50 questions about people's days.

**Phase 2: do.**
- `Life/Orders.cs`, and worker message `6 ORDER`, for `go_to`, `go_home`, `wait_here`, `skip_next` and `resume_day`.
- Orders show in Manage's day list ("changed their mind: a player asked").
- *Done when:* a new `orders` check sends 200 people off mid-trip at rush hour, and everyone arrives, picks their
  day back up and is home by midnight.

**Phase 3: in the game.**
- `chat` and `said` room messages, a chat box, a speech bubble, and following started from a reply.
- `PATIENCE` counts from the last thing said. Reading the prompt starts when they stop for you.
- Works on keyboard, controller and touch. The text check and the Settings line go in here.
- *Done when:* the first reply comes within 5 s of pressing Enter, and later ones within 4 s, on the box chosen in §6.

**Phase 4: live.** The second box in Terraform, an on/off switch, and figures for wait time, failures and refused orders.

**Phase 5: more life.** Memory of you, parks as places, calling to someone indoors, picnics and hugs by asking, and
a fine-tune if the logs call for one.

## 8. For you to decide

1. **Should people ever say no?** We suggest yes, now and then, by character and by how busy they are. Someone who
   obeys every time stops feeling like a person. [townsfolk-variety.md](townsfolk-variety.md) §4 has how.
2. **Who can give orders in a shared town?** We suggest anyone standing beside them, with a 10-minute rest per
   person, so nobody can empty the shops.
3. **Is a second box at $53–58 a month all right for going live?** Phases 1–3 don't need it.
4. **Is one line in Settings about AI all right?** We recommend it (§4).

## Sources

Read in December 2026. Where we could read only an abstract or a summary, it says so.

1. Braas and Esterle, *Fixed-Persona SLMs with Modular Memory*. [arXiv 2511.10277](https://arxiv.org/abs/2511.10277)
2. NVIDIA, [How KRAFTON built PUBG Ally](https://developer.nvidia.com/blog/how-krafton-built-pubg-ally-a-co-playable-character-powered-by-nvidia-ace/)
3. Park et al., *Generative Agents*. [arXiv 2304.03442](https://arxiv.org/abs/2304.03442)
4. Yu et al., *Affordable Generative Agents*. [arXiv 2402.02053](https://arxiv.org/html/2402.02053v2)
5. Mastoi, *Beyond Fluent Generation* (older models, unquantised). [arXiv 2609.07370](https://arxiv.org/abs/2609.07370)
6. llama.cpp: [server](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md), [grammars](https://github.com/ggml-org/llama.cpp/blob/master/grammars/README.md), [checkpoints for hybrid models](https://github.com/ggml-org/llama.cpp/pull/16382)
7. Nuriyev, *Efficient Tool-Calling Multi-Expert NPC Agent*. [arXiv 2511.01720](https://arxiv.org/abs/2511.01720)
8. OWASP, [LLM01: Prompt injection](https://genai.owasp.org/llmrisk/llm01-prompt-injection/)
9. [Qwen3Guard-Gen-0.6B](https://huggingface.co/Qwen/Qwen3Guard-Gen-0.6B)
10. Steamworks, [Content survey](https://partner.steamgames.com/doc/gettingstarted/contentsurvey)
11. SB 243, [a summary](https://www.ailawsbystate.com/law/CA/sb243-companion-chatbots) (the state's own page refused us). It says a 2026 law, SB 1119, changes parts of it in 2027
12. [Holori's EC2 prices](https://calculator.holori.com/aws?region=us-east-1), seen in search results; check AWS before buying
13. [lfm-cpu-tuning](https://github.com/nareshbabunuli/lfm-cpu-tuning), one person's benchmark

Models tested: [Granite 4.0 H 1B](https://huggingface.co/ibm-granite/granite-4.0-h-1b),
[LFM3 1.7B](https://huggingface.co/LiquidAI/LFM3-1.7B), [LFM2.5 1.2B](https://huggingface.co/LiquidAI/LFM2.5-1.2B-Instruct),
Qwen3.5 [0.8B](https://huggingface.co/Qwen/Qwen3.5-0.8B), [2B](https://huggingface.co/Qwen/Qwen3.5-2B) and
[4B](https://huggingface.co/Qwen/Qwen3.5-4B).

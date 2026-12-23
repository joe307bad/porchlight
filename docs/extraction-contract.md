# Extraction: the contract between the server and the Apple app

The first playable version of [extraction.md](extraction.md). Every route is under `/mp/minds`, JSON in and
out, signed in with the `pl_session` cookie, as every `/mp` route is (no foreign `Origin`). Errors are
`{ "error": "Words for a person.", "code"?: "short_code" }`. Times are ISO 8601 (`at`) and the town's clock in
words (`clock`, "7:42 am").

## Towns

`GET /mp/minds/towns`

```jsonc
{ "towns": [ { "key": "seed=…", "name": "Juniper Falls", "people": 1111, "awake": 2, "running": true } ] }
```

The towns this account may enter whose life the server runs. `running: false`: the sim isn't running it right now
(it can't be searched or chatted in until it is).

## People

`GET /mp/minds/people?town=<key>&…`, all filters optional and combined:

| Parameter | Values |
| --- | --- |
| `q` | Part of a name, any case |
| `gender` | `woman`, `man`, `nonbinary` |
| `age` | `20-29`, `30-39`, `40-49`, `50-64`, `65-` (or any `min-max`) |
| `household` | `alone`, `couple`, `family`, `sharers`, `retired` |
| `work` | `working` (a job in town or beyond), `home` (works from home), `none` (no job, not retired), `retired`, `student` |
| `money` | `short` (under 14 days of income put by), `ok` (14–60), `comfortable` (over 60) |
| `sort` | `name` (default), `age`, `pay`, `money` |
| `offset` | Where to start; 50 a page |

```jsonc
{ "total": 212, "offset": 0, "next": 50,            // next: the next page's offset, or null
  "people": [ Person ] }
```

```jsonc
// Person
{
  "town": "seed=…", "id": 417,                    // id: the sim's person id
  "name": "Nora Pell", "first": "Nora",
  "gender": "woman",                              // woman | man | nonbinary
  "pronouns": { "subject": "she", "object": "her", "possessive": "her" },
  "age": 34, "role": "adult",                     // adult | retiree | child
  "household": "Lives with a partner and two children", "householdKind": "family",
  "work": { "place": "Mill Street Books", "kind": "Shop", "pay": 37310 } , // or null; pay: dollars a year
  "money": 4812, "moneyDays": 31,                 // the household's money (dollars), and days of income it is
  "doing": "Walking to Rosa's Café for lunch",
  "at": [112.4, 87.1],                            // tiles, the town's frame
  "taken": false,                                 // awake for another account
  "mine": false,                                  // one of yours
  "extractable": true, "whyNot": null             // false with a reason: a child, taken, already yours
}
```

`GET /mp/minds/people/<id>?town=<key>`: one Person, plus `"today": [{ "clock": "7:42 am", "what": "Off to work at Mill Street Books", "done": true }]`.

## Partners (the people you've extracted)

`GET /mp/minds/partners` → `{ "limit": 3, "partners": [Partner] }`

`POST /mp/minds/partners` `{ "town": "<key>", "person": 417 }` → **201** `{ "partner": Partner, "messages": [Message] }`.
**409** `code: "limit"` (three already: release one), **409** `taken`, **403** `child`, **404** no such person or town,
**503** `not_running`.

`GET /mp/minds/partners/<id>` → `{ "partner": Partner }`

`DELETE /mp/minds/partners/<id>` → **204**. They go back to sleep.

```jsonc
// Partner
{
  "id": "uuid", "town": "seed=…", "townName": "Juniper Falls", "person": 417,
  "name": "Nora Pell", "first": "Nora", "gender": "woman", "pronouns": { … }, "age": 34,
  "stage": "told",            // told: still being shown the truth | awake
  "proofs": { "given": 1, "needed": 2 },
  "goal": null,               // security | money | time | people, once awake and agreed
  "trust": 40,                // 0–100
  "money": 4812, "moneyDays": 31, "pay": 37310,
  "work": { "place": "Mill Street Books", "kind": "Shop", "pay": 37310 },
  "happiness": { "score": 58, "band": "Getting by",      // Thriving ≥ 75, Content ≥ 60, Getting by ≥ 40, Struggling
                 "parts": [ { "key": "money", "label": "Money", "score": 52, "note": "$37,310 a year" } ] },
  "doing": "At work at Mill Street Books", "clock": "11:05 am",
  "at": [112.4, 87.1],
  "since": "2026-12-23T19:00:00Z",
  "model": "granite-4.0-h-1b",  // the model speaking for them, or null when plain lines are used
  "cooldown": 0                 // seconds until another plan can be approved
}
```

`happiness.parts` keys: `money`, `security`, `work`, `time`, `people`, `mood`.

## The conversation

`GET /mp/minds/partners/<id>/messages` → `{ "messages": [Message], "partner": Partner }`, oldest first.

`POST /mp/minds/partners/<id>/messages` `{ "text": "…" }` or `{ "choice": "<choice id>" }` →
`{ "messages": [Message], "partner": Partner }`: your message as the server took it, then their reply (and any
card). It can take a few seconds (the model). **429** `code: "busy"`: one at a time per player.

`POST /mp/minds/partners/<id>/cards/<card id>` `{ "approve": true }` (or false) → `{ "messages": [Message], "card": Card, "partner": Partner }`:
`card` is the card as it now stands (done or refused, with `reason`); update the card already shown with it. **429**
`code: "cooldown"` with `retryAfter` (seconds).

```jsonc
// Message
{
  "id": "m_12", "from": "them",          // you | them | town (the sim reporting something: "Nora set off for the café.")
  "text": "Rosa's café. I always go on Tuesdays.",
  "at": "2026-12-23T19:01:02Z", "clock": "12:10 pm",
  "facts": [ { "says": "Going to Rosa's Café for lunch at 12:10 pm", "how": "sim" } ],   // why they said it; may be empty
  "card": Card,                          // optional: a plan to approve
  "choices": [ { "id": "proof:leave", "label": "You leave home at 7:42 every weekday." } ]  // optional suggested replies
}
```

Choices on the newest message are the suggestions to show. The kinds: `proof:*` (while `told`), `goal:*` (once
they've accepted), and `ask:*` (shortcuts: `ask:plans` "What would you do?", `ask:money`, `ask:day`).

```jsonc
// Card
{
  "id": "c_3", "act": "extra_hours",
  "title": "Work longer hours",
  "detail": "Ask Mill Street Books for 10 more hours a week.",
  "effects": [ { "label": "Pay", "value": "+$9,300 a year", "good": true },
               { "label": "Free time", "value": "−10 hours a week", "good": false } ],
  "state": "open",                       // open | done | declined | refused
  "reason": null                         // refused: why ("She's at the school gate till 3.")
}
```

The acts: `go_home`, `go_to` (a place), `skip_next`, `extra_hours`, `normal_hours`, `change_job` (a place), `ask_raise`,
`save_more`, `spend_normally`.

## Who else is awake

`GET /mp/minds/awake?town=<key>` → `{ "awake": [ { "name": "Nora Pell", "doing": "At work", "player": "Rosa",
"money": "Comfortable", "happiness": "Content", "mine": false } ] }`. Bands only, never figures; the player by
their character's name.

## Limits

Three partners per account; one account per partner; no children; one message at a time per player; one approved
card per partner every 2 minutes of real time (`429`, `code: "cooldown"`, with `retryAfter` seconds). A reply takes 3–10 s
with the model (up to 25 s from cold): show that they're thinking.

## As built (and where it differs from the plan)

- **They can say no before a card exists.** Asked plainly ("go home"), the sim rolls whether they're willing (trust and
  character); unwilling, they say so and there's no card. A card you approve goes ahead if the sim can do it.
- **The sim picks the act, not the model.** The 1B model chose acts badly in testing (a raise for "how are you
  feeling?"), so acts come from the player's words read by the server, or from "What would you do?"; the model only
  words the replies. Shops named in what you type ("go to Rosa's") are understood.
- **Released partners free their slot at once** (the 24-hour wait in the plan isn't built).

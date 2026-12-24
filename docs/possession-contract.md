# Possession: the contract between the server and the Apple app

The playable version of [possession.md](possession.md). Every route is under `/mp/minds`, JSON in and out, signed in
with the `pl_session` cookie, as every `/mp` route is (no foreign `Origin`). Errors are
`{ "error": "Words for a person.", "code"?: "short_code" }`. Times are ISO 8601 (`at`) and the town's clock in words
(`clock`, "7:42 PM"). (The routes still say `partners` for the people you've possessed.)

## Towns

`GET /mp/minds/towns` → `{ "towns": [ { "key": "seed=…", "name": "Juniper Falls", "people": 1111, "possessed": 2, "running": true } ] }`

The towns this account may enter whose life the server runs. `running: false`: not running right now (it can't be
searched or played in until it is).

## People

`GET /mp/minds/people?town=<key>&…`, all filters optional and combined:

| Parameter | Values |
| --- | --- |
| `q` | Part of a name, any case |
| `gender` | `woman`, `man`, `nonbinary` |
| `age` | `20-29`, `30-39`, `40-49`, `50-64`, `65-` (or any `min-max`) |
| `household` | `alone`, `couple`, `family`, `sharers`, `retired` |
| `work` | `working`, `home` (works from home), `none` (no job, not retired), `retired`, `student` |
| `money` | `short` (under 14 days of income put by), `ok` (14–60), `comfortable` (over 60) |
| `sort` | `name` (default), `age`, `pay`, `money` |
| `offset` | Where to start; 50 a page |

→ `{ "total": 212, "offset": 0, "next": 50, "people": [Person] }` (`next`: the next page's offset, or null)

```jsonc
// Person
{
  "town": "seed=…", "id": 417, "name": "Nora Pell", "first": "Nora",
  "gender": "woman", "pronouns": { "subject": "she", "object": "her", "possessive": "her" },
  "age": 34, "role": "adult",                     // adult | retiree | child
  "household": "Lives with a partner and two children", "householdKind": "family",
  "work": { "place": "Mill Street Books", "kind": "Shop", "pay": 37310 },   // or null; dollars a year
  "money": 4812, "moneyDays": 31,
  "doing": "Walking to Rosa's Café for lunch", "at": [112.4, 87.1],
  "taken": false,                                 // possessed by another account
  "mine": false,                                  // possessed by you
  "possessable": true, "whyNot": null             // false with a reason: a child, taken, already yours
}
```

`GET /mp/minds/people/<id>?town=<key>`: one Person, plus `"today": [{ "clock": "7:42 AM", "what": "Off to work at Mill
Street Books", "done": true }]`. **Call it when a person's sheet opens**: the narrator starts reading who they are,
so the first line after possessing them comes quickly.

## Possessed (`partners`)

`GET /mp/minds/partners` → `{ "limit": 3, "partners": [Partner] }`

`POST /mp/minds/partners` `{ "town": "<key>", "person": 417 }` → **201** `{ "partner": Partner, "messages": [Message] }`
(the narrator's first line). **409** `limit` (three already: release one), **409** `taken`, **403** `child`, **404**,
**503** `not_running`.

`GET /mp/minds/partners/<id>` → `{ "partner": Partner }`. `DELETE /mp/minds/partners/<id>` → **204**: you let them go.

```jsonc
// Partner
{
  "id": "uuid", "town": "seed=…", "townName": "Juniper Falls", "person": 417,
  "name": "Nora Pell", "first": "Nora", "gender": "woman", "pronouns": { … }, "age": 34,
  "stage": "possessed",
  "money": 4812, "moneyDays": 31, "pay": 37310,
  "work": { "place": "Mill Street Books", "kind": "Shop", "pay": 37310 },
  "happiness": { "score": 58, "band": "Getting by",      // Thriving ≥ 75, Content ≥ 60, Getting by ≥ 40, Struggling
                 "parts": [ { "key": "money", "label": "Money", "score": 52, "note": "$37,310 a year" } ] },
  "doing": "At work at Mill Street Books", "clock": "11:05 AM", "at": [112.4, 87.1],
  "since": "2026-12-23T19:00:00Z",
  "model": "granite-4.0-h-1b"   // the narrator's model, or null when plain lines are used
}
```

## Playing them

`GET /mp/minds/partners/<id>/messages` → `{ "messages": [Message], "partner": Partner }`, oldest first. **Call it
when the chat opens**: the narrator reads the conversation ahead.

`POST /mp/minds/partners/<id>/messages` `{ "text": "…" }` or `{ "choice": "<choice id>" }` →
`{ "messages": [Message], "partner": Partner }`: your message as the server took it, then the narrator's. **429**
`busy`: one at a time per player. About 1–3 s with the model (up to 20 s from cold): show it's coming.

What you type is a command or a question. A command is carried out by the sim **at once**: there's no asking and no
refusing, only what the town can't do (it's late, nobody's hiring, there's no car in the drive), and the narrator
says why. Anything else is answered from the sim's facts.

```jsonc
// Message
{
  "id": "m_12", "from": "narrator",       // you | narrator
  "text": "You pull on your coat and head for Rosa's Café, four minutes away.",
  "at": "2026-12-23T19:01:02Z", "clock": "12:10 PM",
  "facts": [ { "says": "Shops near home: Rosa's Café (4 minutes, 6% cheaper than most)", "how": "sim" } ], // for "Why?"
  "did": {                                // a command: what it was, and what the sim did with it
    "act": "go_to", "place": 3, "label": "Go to Rosa's Café",
    "ok": true, "what": "Off to Rosa's Café."     // or ok: false, what: why not
  },
  "choices": [ { "id": "do:walk", "label": "Go for a walk" }, { "id": "look", "label": "Look around" } ]
}
```

The newest message's `choices` are the suggestions: `do:<act>[:<place>]` (carried out when picked) and `look`.

### Commands

| Say | Act | |
| --- | --- | --- |
| "go home", "head back" | `go_home` | |
| "go to the store", "go to Rosa's", "go to the town hall" | `go_to` | a shop (the cheapest near home, or the one named) or anywhere named |
| "go to work" | `go_work` | for an hour or two, then home |
| "go to Bram's work", "drive to Bram's house" | `go_to` | someone in town, by name |
| "go outside", "go for a walk" | `walk` | on foot, a turn round the neighbourhood |
| "visit the neighbours" | `visit` | an hour at the nearest neighbour's |
| "find the other players", "go find Joe" | `go_near` | to where a player is in the game now |
| "follow Joe" | `go_near` | and again every 20 s as they move, till another command or "stop" |
| "skip the next thing" | `skip_next` | never a trip someone's counting on |
| "work longer hours" / "usual hours" | `extra_hours` / `normal_hours` | a quarter more pay, ten fewer free hours |
| "ask for a raise" | `ask_raise` | 5% if business is good |
| "find a better job" | `change_job` | the best-paying opening, if they're hired |
| "save more" / "spend as usual" | `save_more` / `spend_normally` | the household spends a fifth less |

"drive", "car" or "by car" with any of the trips: by car, if theirs is where they are.

## Who else is possessed

`GET /mp/minds/possessed?town=<key>` → `{ "possessed": [ { "name": "Nora Pell", "doing": "At work", "player": "Rosa",
"money": "Comfortable", "happiness": "Content", "mine": false, "at": [112.4, 87.1] } ] }`. Bands only, never figures;
the player by their character's name. (`/awake` answers the same, for older builds.)

## Limits

Three possessed per account; one account per person; no children; one message at a time per player.

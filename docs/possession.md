# Possession

You can possess up to three people in a town and play them in plain language. A narrator tells you, as "you",
where you are and what's happening. You say what to do ("go to the store", "get in the car and drive to Bram's
work", "follow Joe"), and the town's simulation does it at once. Everyone else in the game sees them do it.

This replaces extraction, in which you woke a person, proved to them that their town was a simulation, and won
their trust before they'd try anything you suggested. Playtesting showed the problem: the conversation was what
you did, and the town was only the backdrop. With possession the town is what you play, and the conversation is
how you play it.

The contract the Apple app is built to is [possession-contract.md](possession-contract.md).

## 1. Possessing someone

- **Who:** any adult resident of a town the server runs. You can search by name and filter by gender, age,
  household, work and money (the People tab). Children can't be possessed.
- **How many:** three at once, per account. A person is possessed by one account at a time. Others see them in the
  Possessed list, but only as bands ("Comfortable", "Content"), never as figures.
- **Letting go:** release someone and they carry on their day as the sim plans it. What you changed stays changed:
  a new job, longer hours, a household that saves harder.

There's no revelation and no trust to earn. The person doesn't know they're possessed, and they don't argue.

## 2. The narrator

The narrator is the game's voice for that person's life. It speaks to you in the second person and the present
tense, in a sentence or two:

> You pull on your coat and head for Hilpert & Gislason, four minutes away.
> You've $9,612 put by: about 26 days of what comes in.

It speaks only from the sim. Every turn gives it the facts that changed: where you are, what's next, your money,
your day so far, how you're doing, who else is playing nearby. A command's turn also gives it the sim's answer:
TOWN DID or TOWN COULDN'T. It never says something happened unless the sim did it.

Each line keeps the facts it drew on, so "Why?" under a line shows them.

## 3. Commands

What you type is read as a command or a question:

1. **Keywords first.** The usual phrasings are matched in the server: going home, the store, a named place,
   someone's work, a walk, the neighbours, work, the players, hours, a raise, a job, saving, and "drive"/"car" for
   going by car. It's instant, and it's right.
2. **Then the model.** Anything else goes to the command reader. That's the same model in its own slot, which
   picks one command from a fixed list or "none". Its instructions never change, so they're read once and kept,
   and a reading costs well under a second. Questions and remarks come back "none".
3. **The sim does it.** The command goes to the sim as an order (Minds.cs `Order`), which acts at once. It inserts
   the trip at the front of their day and plans a trip home after it, or it changes their pay, hours or spending.
   If the sim can't, it says why: they're at the school gate, it's past 11 PM, nobody hiring pays more, their car
   isn't here. The narrator tells you so.

| Command | In the sim |
| --- | --- |
| Go home, go to a shop or any named place, go to work, go to someone's work or house | A trip there now, then home after a while |
| Go for a walk | On foot to a turning point a few minutes away (the town's own walks: People.cs Walk), then home |
| Visit the neighbours | An hour at the nearest neighbour's |
| Find / follow a player | A trip to the nearest door to where they're standing in the game; following re-aims every 20 s while they move |
| By car | The next trip by car, if it's parked where they are (People.cs WouldDrive) |
| Skip the next thing | That trip is left out (never a school run or someone waiting) |
| Longer / usual hours | Pay ×1.25 or back; the economy's payroll and household income follow |
| Ask for a raise | 5%, more likely when the business has cash; seeded per day |
| Find a better job | Applies at the best-paying opening; a seeded chance of being hired |
| Save more / spend as usual | The household's nightly spending ×0.8 or back |

Suggestions sit under the newest line: two places to go, one other thing (the one that would help what weighs on
them most), and Look around.

## 4. Playing with others

Possessed people are ordinary townspeople in the shared simulation. When yours walks to the store, every player in
that town sees them walk there, and so does the traffic view. A player in the game is someone your possessed person
can go and find, or follow. The narrator knows who's playing in town and how far away they are.

Your possessed people's chat and their figures stay yours. Others see their names, what they're doing and bands.

## 5. Goals

Each person has a happiness score made of six parts from the sim: money, security, work, time, people and mood.
Playing them well means getting them a better job, keeping them out of the red, finding them time and getting them
out to see people. Their scores are the measure. Next to build:

- **A household's week:** a weekly summary per person (money in and out, time, happiness), and the change since
  you possessed them.
- **Meeting:** two possessed people (yours or another player's) at the same place hear each other's narrators.
- **The county's board:** players ranked by the happiness of their three, over a week.

## 6. Limits

- **The model:** Granite 4.0 H 1B (Q4_K_M) in llama-server, on a four-core CPU with no GPU. It reads about 90
  tokens a second and writes about 23. A turn has to read only what's new, so:
  - the narrator's instructions never change mid-conversation;
  - turns carry only facts that changed;
  - past turns are replayed word for word (a hybrid model can't take back part of what it's read);
  - the conversation is read ahead while you read and type: when a sheet or chat opens, and after every reply.

  That gives 1–3 s a reply. A cold start (a new window, or a server restart) takes up to 20 s.
- **What a 1B model gets wrong:** left alone it picks the wrong act (a raise for "how are you feeling?"), echoes what
  you said, and invents names. So the server reads the plain commands itself, the model reads the rest from a
  fixed list, and the narrator is held to the facts. Lines that copy you are dropped for a plain line.
- **Without the model** (no `LLM_URL`, as in production for now), plain lines from the sim say the same.
- **The sim's books aren't saved.** What possession changed (hours, raises, jobs, spending) is kept by the server
  and restored when a town's sim starts again.
- **Following** is by trips: they go to where the player was, then look again when they get there. They don't
  walk in step with them.

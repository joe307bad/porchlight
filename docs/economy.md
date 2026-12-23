# The town's economy: research, and what's built

The towns had people with homes, jobs and shopping trips, and vans on the
streets, but nothing was paid for, sold or delivered. This doc is a study of
the open-source economy simulations we could learn from, what we took from
each, what's now in the game, and what could come next.

- [The short version](#the-short-version)
- [The projects](#the-projects)
- [What's built](#whats-built)
- [Numbers, and where they're from](#numbers-and-where-theyre-from)
- [Checks](#checks)
- [What it doesn't do](#what-it-doesnt-do)
- [What next](#what-next)
- [References](#references)

**Ideas, not code.** As with [A/B Street](abstreet.md), everything here is our
own implementation, written from papers, manuals and project descriptions.
No project's source was opened, copied or translated, so no licence's terms
carry over. That matters here: several of the closest matches are GPL or AGPL,
and two have no licence file at all. We credit them all, gladly.

## The short version

| Taken | From | In the game |
| --- | --- | --- |
| Every payment moves money between two accounts, and the accounts sum to nothing | Stock-flow consistent models: Caiani et al. [E4] | `Economy.Pay`, in whole cents |
| Small, bounded price steps, taken only some of the time | Lengnick [E1] | A shop's weekly review |
| Change the price *or* the amount ordered, never both | Delli Gatti et al., the BAM model [E3] | The same review |
| Dearer shops lose custom smoothly: e^(−β·p/p̄) | Gualdi et al., Mark-0 [E2] | A factor on the Huff model that already picks shops |
| A shop's draw follows its trade | Harris & Wilson [E6] | `Business.draw` |
| Reorder points, and an order size that balances delivery against shelf cost | Inventory theory: Harris [E12]; Snyder's stockpyl [E13] | Shops' orders, brought by the vans |

**Left out on purpose:** auctions, banks and credit, bankruptcy cascades,
order books, research and development, and learned policies. They either need
national scale or are known for instability that a small town doesn't need.

## The projects

Repositories (licence, last push) were checked through GitHub's API, and each
DOI through Crossref, on 22 December 2026. "Read" says how much of the source
we actually read.

### Whole economies

| Project | Repository | Licence, language | Last push | Paper | Read |
| --- | --- | --- | --- | --- | --- |
| **Lengnick's baseline model** | [newwayland/baseline-economy](https://github.com/newwayland/baseline-economy) (someone else's version of the paper) | AGPL-3.0, Python | 2026-10 | [E1] | Full paper |
| **Mark-0** | [KarlNaumann/Mark0](https://github.com/KarlNaumann/Mark0) | MIT, Jupyter | 2022-06 | [E2] | Main sections of the preprint |
| **BAM** (bottom-up adaptive macroeconomics) | [kganitis/bam-engine](https://github.com/kganitis/bam-engine) | MIT, Python | 2026-12 | [E3] | Others' description of the model, not the book |
| **JMAB**, the benchmark stock-flow consistent model | [S120/jmab](https://github.com/S120/jmab) | No licence file, Java | 2018-09 | [E4] | Behaviour and parameters, working paper |
| **Jamel** | [pseppecher/jamel](https://github.com/pseppecher/jamel) | GPL-3.0, Java | 2019-05 | [E5] | Abstract only |
| **BeforeIT.jl** | [bancaditalia/BeforeIT.jl](https://github.com/bancaditalia/BeforeIT.jl) | Apache-2.0, Julia | 2026-12 | [E17] | For fit only: needs national accounts |
| **Keynes + Schumpeter**, on LSD | [marcov64/Lsd](https://github.com/marcov64/Lsd) | GPL (its readme), C | 2026-12 | [E18] | For fit only: capital goods and R&D |
| **AI Economist** | [salesforce/ai-economist](https://github.com/salesforce/ai-economist) | BSD-3-Clause, Python, archived | 2023-08 | [E19] | For fit only: learned tax policy |

**Lengnick** is the closest to a small town: households, firms, no bank and no
government, daily shopping and monthly pay. Its firms raise prices when stock is
short and cut them when it piles up, by up to 2%, three times in four, within a
narrow band over cost. Two warnings from it: households need several shops to
choose from, and wages that can never fall give over 50% unemployment.

**Mark-0** is mostly a study of what goes wrong. Its economy tips suddenly from
nearly full employment to collapse when firms hire more slowly than they fire,
which matters for the hiring step [below](#what-next).

### Towns, land and freight

| Project | Repository | Licence, language | Last push | Paper | Read |
| --- | --- | --- | --- | --- | --- |
| **Harris–Wilson retail**, fitted to London | [lellam/cities_and_regions](https://github.com/lellam/cities_and_regions) | No licence, Python | 2018-01 | [E6], [E7], [E8] | Equations and fitted values |
| **PolicySpace2** | [BAFurtado/PolicySpace2](https://github.com/BAFurtado/PolicySpace2) | MIT, Python | 2023-05 | [E9] | Rules and parameter table |
| **INET / Bank of England housing** | [INET-Complexity/housing-model](https://github.com/INET-Complexity/housing-model) | MIT, Java | 2024-11 | [E10] | Pricing rules |
| **UrbanSim** | [UDST/urbansim](https://github.com/UDST/urbansim) | BSD-3-Clause, Python | 2026-10 | [E11] | Documentation |
| **MASS-GT** | [mass-gt/tfs-harmony](https://github.com/mass-gt/tfs-harmony) | GPL-2.0, Python | 2026-03 | [E15] | Description: its shipment-size figures weren't found |
| **SILO** | [msmobility/silo](https://github.com/msmobility/silo) | GPL-2.0, Java | 2026-12 | [E16] | Description: its price figures weren't found |
| **MATSim** | [matsim-org/matsim-libs](https://github.com/matsim-org/matsim-libs) | GPL-2.0 or later, Java | 2026-12 | [E20] | For fit only: we have the traffic |

**Harris–Wilson** is the most useful here, because the game already picks shops
by the static half of it (Huff). It adds how shops change: the floor space W of
shop j follows its takings D, `dW/dt = ε(D − κW)`. The attraction usually goes by
W^α, and the behaviour changes abruptly at α = 1 [E8]: above it, one shop can
take the whole town.

### Goods, markets and games

| Project | Repository | Licence, language | Last push | Publication |
| --- | --- | --- | --- | --- |
| **stockpyl** | [LarrySnyder/stockpyl](https://github.com/LarrySnyder/stockpyl) | MIT, Python | 2026-06 | [E13] |
| **SupplyNetPy** | [SupplyChainSimulation/SupplyNetPy](https://github.com/SupplyChainSimulation/SupplyNetPy) | MIT, Python | 2026-11 | Preprint, arXiv:2607.09745 |
| **bazaarBot** | [larsiusprime/bazaarBot](https://github.com/larsiusprime/bazaarBot) | MIT, Haxe | 2020-06 | [E21] |
| **Mesa**, with Sugarscape | [mesa/mesa](https://github.com/mesa/mesa) | Apache-2.0, Python | 2026-12 | [E22] |
| **OpenTTD** | [OpenTTD/OpenTTD](https://github.com/OpenTTD/OpenTTD) | GPL-2.0, C++ | 2026-12 | A game: none |

**bazaarBot** implements Doran and Parberry's auctions, where each trader holds
a belief about a good's price and narrows it as trades succeed. It's the best
known economy for games, and we didn't use it. Their own paper reports that one
billionth of a coin more in one trader's purse changed who went bankrupt and moved some
prices by about 20%. A town here has to come out the same on every machine.

**Lessons we took from failures:**

- Money as floating point makes a run fragile. Ours is whole cents.
- Orders swing more than sales do (the bullwhip effect [E14]), and worst when
  goods already on the way are forgotten. Ours are counted, always.
- Shops that pay for goods nobody buys print money. Ours pay on delivery and
  earn only on a sale.

## What's built

Code: `Life/Economy.cs`, with small hooks where someone arrives (`People.cs`),
where a van calls (`Rounds.cs`) and at the end of the day (`TownLife.cs`).
`LifeOptions.economy = false` turns it all off. The nightly work is one pass over
the people, households and businesses; nothing runs per tick.

### A day

1. **Work.** Someone getting in to work is paid for the day, once. What they earn
   goes by the place: a shop, a supermarket, an office, a workshop, a school or the
   fire station. The town pays its civic staff. Commuters take theirs home beyond the
   gates.
2. **Shopping.** A shopping trip that was already in someone's plan now buys
   something: half of their household's shopping money, at that shop's price, if
   it's on the shelf. If there's too little they go without, and the money stays put
   by. Lunch, and a shop visited on an outing, buy a little.
3. **Restocking.** A shop at its reorder point, counting what's already coming,
   orders up to its level.
   - About three shops in ten buy from the nearest workshop in town. Those orders
     are ready in one to three hours.
   - The rest come from beyond the gates in 14 to 24 hours.
4. **Delivery.** An order that's ready is the next call for a van that was going
   round anyway. For a workshop's goods it goes there first. If the van goes off
   shift, gives up in traffic, or is taken by a player, the order waits for another.
   After a day it arrives without one, so a shop is never stranded.
5. **The end of the day.** Pensions and home workers' pay come in. Housing and
   everything bought outside the town go out. Tomorrow's shopping money is set
   aside. Offices and workshops are paid from beyond the gates for the day's work.
   The town's budget is balanced from outside.

### A shop's week

Each shop is reviewed once a week, a seventh of them each night.

- **Price.** If it was busier than it reckoned on, or ran out, and it's no dearer
  than the town's average, it may go up. If it was quieter and no cheaper, it may
  come down. Each step is up to 2%, taken three times in four, and a shop's
  mark-up stays between 10% and 60%.
- **Order size.** What it reckons on moves a quarter of the way to what it was
  asked for. The reorder point is `μL + z√(μL·basket)`, and the order on top is
  `√(2·μ·S/H)`: S is a delivery's cost, H a unit's shelf cost a day.
- **Draw.** `draw += ε·(its share of trade ÷ its opening share − draw)`, between 0.6
  and 1.6. This is Harris and Wilson's equation with the opening town taken as in
  balance. It counts towards pull at a power of 0.95, just under the point where
  one shop can run away with the town.
- **Profit.** Above four weeks' pay and a full shelf, the rest is shared among
  households in proportion to their money, as in Lengnick. A shop as far in debt is
  sold to an owner from outside, who clears it. The shop itself never stands empty.

### Choosing a shop

    pull = size ÷ distance² × e^(−2·(price ÷ average − 1)) × draw^0.95

The first part is the Huff model of [town-shops.md](town-shops.md), unchanged. As
the books open, no draw has moved and prices are within about 4% of the usual,
so a town's first days are close to what they were.

Prices and draws are posted **two nights ahead**. People plan a day no earlier
than the midnight before the one it starts on, so a plan drawn up again, which
Manage does to show someone's whole day, comes out as they had it.

### Money

Accounts are whole cents: each household, each business, the town, what owners
are due, and *beyond the gates*. A town is an open economy, so beyond the gates
is an account like any other. It starts by lending the town its opening money,
and all accounts always sum to exactly zero.

**The opening books are balanced by hand.** Some shops employ more people than
their own sales could pay for, most of all in Lanternport. Each of those is given
a fixed daily income from visitors, for things that aren't stock, that covers the
gap on the day the books open. After that it's on its own. Most shops in the other
starter towns need none.

### Where you can see it

- **Manage › a town › Economy:** pay, sales, purchases, shortages, deliveries and
  taxes, today and yesterday; the price level; orders waiting and aboard.
- **Manage › a building:** a shop's sales, its prices against the town's, and its shelves.
- **Hovering a van:** whether it's collecting or bringing a shop's order.
- **The API:** `summary.economy` in `GET /mp/sim/life`, and `business` in
  `GET /mp/sim/building`.

## Numbers, and where they're from

| What | Value | Source |
| --- | --- | --- |
| Yearly pay: retail, cashiers | $37,310, $33,220 | BLS, Occupational Employment and Wages, May 2025 [E23] |
| Office support, business and finance | $51,560, $95,230 | [E23] |
| Production, education, protective service | $51,600, $67,540, $60,720 | [E23] |
| All occupations: other civic, and beyond the gates | $69,770 | [E23] |
| A retired worker's benefit | $2,093 a month | Social Security Administration, November 2026 [E24] |
| Housing's share of spending | 33.9% | BLS, Consumer Expenditures 2025 [E25] |
| Bought in the town's shops | 20% | [E25] for food (13.0%) and clothing (2.5%); 4.5% for the rest is ours |
| Price step, and how often | up to 2%, 0.75 | Lengnick [E1], who has them monthly; ours are weekly |
| Opening mark-up | 31.9% | Caiani et al. [E4], over labour cost; ours is over the cost of goods |
| How fast expectations move | 0.25 | Caiani et al. [E4], quarterly; ours are weekly |
| How much price matters, β | 2 | Gualdi et al. [E2] |

**Ours, chosen to play well:** the 12% tax, the 30 days' income households like to
have put by, the share of adults working from home (60%), support for households
with no earner ($40 a day), a delivery's cost ($25), shelf cost (1% of a unit's cost a
day), the mark-up limits, and the draw's speed and limits. In `Economy.cs` each
is marked "ours".

Shelf cost is set far above a real shop's so that shelves turn over in days and
vans have work. Real American shops hold about 41 days of sales [E26].

## Checks

    dotnet run --project "unity/Tools~/Checks" -c Release -- economy server/towns juniper-falls 364

It runs two things for a town (`EconomyCheck.cs`):

- **The books alone, for a year.** Everyone's plans are made as the town makes
  them, and every trip is taken as made at once. It fails if:
  - the accounts don't sum to zero on any night, or a household is in debt;
  - more than 5% of purchases find too little on the shelf;
  - prices leave 85–115% of where they opened;
  - the middle household's money halves or doubles;
  - over a tenth of shops are sold on, or the biggest shop doubles its share;
  - the same year doesn't come out the same twice.
- **Two days on the streets.** Vans must bring at least 90% of orders. A plan drawn up
  again must match, and a town started again must carry on its books.

How the starter towns came out:

| | Juniper Falls | Lanternport | Ember Crossing | Porchlight |
| --- | ---: | ---: | ---: | ---: |
| Days of books | 364 | 182 | 28 | 28 |
| Shops, households | 4, 474 | 33, 1,515 | 53, 6,615 | 77, 6,826 |
| Prices, of 100 at the start | 99.9–102.4 | 99.3–100.4 | 99.7–100.3 | 99.6–100.1 |
| Middle household's money, opening | $4,879 | $4,726 | $4,721 | $4,685 |
| Lowest and highest after | $4,115–$4,929 | $4,054–$4,769 | $4,384–$4,766 | $4,333–$4,721 |
| Shops sold on | 0 | 0 | 0 | 0 |
| Orders brought in two days on the streets, by van | 4 of 4 | 27 of 27 | 67 of 67 | see below |

Only Juniper Falls has been run for a whole year. CI runs it for 364 days and
Lanternport for 182. The two big towns were run by hand.

**Traffic** hardly changes. `traffic-day` passes for all four towns, with trips within
0.1% of what they were and the same share of blocks with a car on them.

**Cost.** In Porchlight, the biggest, closing the day took 1.2 ms (the middle of 60
nights; the worst was 9 to 17 ms) and opening the books about 50 ms once warm, on a busy
8-core machine. Opening happens only where a town's life is run, so never in a game
following the server. Memory hasn't been measured.

To see that it can fail, we took away visitors' income and shrank the shelves: 57
sales of shops in 200 days in a town of 33, and the check failed. The accounts still
summed to zero.

## What it doesn't do

- **Its books aren't saved.** They last as long as the sim process. A deploy, or
  the sim restarting, opens them afresh. (Falling behind the clock doesn't: the town
  starts again but keeps its books.)
- **Nobody is hired or fired,** and pay doesn't change. Who works where is still
  settled when the town is made.
- **There's one kind of goods.** A bakery and a hardware shop sell the same unit.
- **Rents don't move,** and no home changes hands.
- **Players aren't in it.** They have no money, and can't buy anything.
- **Someone who finds too little on the shelf doesn't try another shop.**
- **It has only been tried for a year.** The published models run for decades.

## What next

In the order we'd do them:

1. **Save the books** with the town, on the server. Everything slow (draws,
   prices, savings) needs it to matter.
2. **Kinds of goods**, by the trades shops already have (`Storefronts.cs`), so a
   bakery needs flour from somewhere.
3. **Trying another shop** when one has run out, as Lengnick's households do. It
   adds real trips, so it needs the traffic checks.
4. **Hiring, firing and pay.** Lengnick's rules: a shop short of stock looks for
   staff, and the unemployed ask for 10% less each month. Mark-0's warning
   applies: never hire more slowly than you fire. Keep a wage floor.
5. **Rents that follow empty homes:** `growth = λ·ln(natural vacancy ÷ vacancy)`, with
   λ about 0.03 and natural vacancy about 4.2% a year, from Gabriel and Nothaft's
   American cities (read in their 1999 working paper) [E27].
6. **Shops that close and open,** once 1 and 4 are in. Harris–Wilson with α above 1 and
   a smallest viable size would do it, and changes what's on the high street.
7. **Players:** pay for missions and deliveries, buying from shops, then owning
   one. Give money ways out as well as in before opening it up.

## References

**Economies**

- **[E1]** M. Lengnick, "Agent-based macroeconomics: A baseline model", *Journal of
  Economic Behavior & Organization* 86 (2013), 102–120. [doi:10.1016/j.jebo.2012.12.021](https://doi.org/10.1016/j.jebo.2012.12.021)
- **[E2]** S. Gualdi, M. Tarzia, F. Zamponi, J.-P. Bouchaud, "Tipping points in macroeconomic
  agent-based models", *Journal of Economic Dynamics and Control* 50 (2015), 29–61.
  [doi:10.1016/j.jedc.2014.08.003](https://doi.org/10.1016/j.jedc.2014.08.003), [arXiv:1307.5319](https://arxiv.org/abs/1307.5319)
- **[E3]** D. Delli Gatti, S. Desiderio, E. Gaffeo, P. Cirillo, M. Gallegati, *Macroeconomics from
  the Bottom-up*, Springer (2011). [doi:10.1007/978-88-470-1971-3](https://doi.org/10.1007/978-88-470-1971-3)
- **[E4]** A. Caiani, A. Godin, E. Caverzasi, M. Gallegati, S. Kinsella, J. E. Stiglitz, "Agent
  based-stock flow consistent macroeconomics: Towards a benchmark model", *Journal of Economic
  Dynamics and Control* 69 (2016), 375–408. [doi:10.1016/j.jedc.2016.06.001](https://doi.org/10.1016/j.jedc.2016.06.001)
- **[E5]** P. Seppecher, "Flexibility of wages and macroeconomic instability in an agent-based
  computational model with endogenous money", *Macroeconomic Dynamics* 16 S2 (2012), 284–297.
  [doi:10.1017/S1365100511000447](https://doi.org/10.1017/S1365100511000447)
- **[E17]** S. Poledna, M. G. Miess, C. Hommes, K. Rabitsch, "Economic forecasting with an agent-based
  model", *European Economic Review* 151 (2023), 104306. [doi:10.1016/j.euroecorev.2022.104306](https://doi.org/10.1016/j.euroecorev.2022.104306)
- **[E18]** G. Dosi, G. Fagiolo, A. Roventini, "Schumpeter meeting Keynes: A policy-friendly model of
  endogenous growth and business cycles", *Journal of Economic Dynamics and Control* 34(9) (2010),
  1748–1767. [doi:10.1016/j.jedc.2010.06.018](https://doi.org/10.1016/j.jedc.2010.06.018)
- **[E19]** S. Zheng, A. Trott, S. Srinivasa, D. C. Parkes, R. Socher, "The AI Economist: Taxation
  policy design via two-level deep multiagent reinforcement learning", *Science Advances* 8(18) (2022).
  [doi:10.1126/sciadv.abk2607](https://doi.org/10.1126/sciadv.abk2607)

**Towns**

- **[E6]** B. Harris, A. G. Wilson, "Equilibrium values and dynamics of attractiveness terms in
  production-constrained spatial-interaction models", *Environment and Planning A* 10(4) (1978),
  371–388. [doi:10.1068/a100371](https://doi.org/10.1068/a100371)
- **[E7]** L. Ellam, M. Girolami, G. A. Pavliotis, A. Wilson, "Stochastic modelling of urban
  structure", *Proceedings of the Royal Society A* 474 (2018), 20170700.
  [doi:10.1098/rspa.2017.0700](https://doi.org/10.1098/rspa.2017.0700)
- **[E8]** J. Dearden, Y. Gong, M. Jones, A. Wilson, "Using the state space of a BLV retail model to
  analyse the dynamics and categorise phase transitions of urban development", *Urban Science* 3(1)
  (2019), 31. [doi:10.3390/urbansci3010031](https://doi.org/10.3390/urbansci3010031)
- **[E9]** B. Alves Furtado, "PolicySpace2: Modeling markets and endogenous public policies", *Journal
  of Artificial Societies and Social Simulation* 25(1) (2022). [doi:10.18564/jasss.4742](https://doi.org/10.18564/jasss.4742)
- **[E10]** A. Carro, M. Hinterschweiger, A. Uluc, J. D. Farmer, "Heterogeneous effects and spillovers
  of macroprudential policy in an agent-based model of the UK housing market", *Industrial and
  Corporate Change* 32(2), 386–432. [doi:10.1093/icc/dtac030](https://doi.org/10.1093/icc/dtac030)
- **[E11]** P. Waddell, "UrbanSim: Modeling urban development for land use, transportation, and
  environmental planning", *Journal of the American Planning Association* 68(3) (2002), 297–314.
  [doi:10.1080/01944360208976274](https://doi.org/10.1080/01944360208976274)
- **[E15]** M. de Bok, L. Tavasszy, S. Thoen, L. Eggers, I. Kourounioti, "MASS-GT: An empirical model
  for the simulation of freight policies", *Simulation Modelling Practice and Theory* 142 (2025),
  103140. [doi:10.1016/j.simpat.2025.103140](https://doi.org/10.1016/j.simpat.2025.103140)
- **[E16]** R. Moeckel, "Constraints in household relocation: Modeling land-use/transport interactions
  that respect time and monetary budgets", *Journal of Transport and Land Use* (2016).
  [doi:10.5198/jtlu.2015.810](https://doi.org/10.5198/jtlu.2015.810)
- **[E20]** A. Horni, K. Nagel, K. W. Axhausen (eds), *The Multi-Agent Transport Simulation MATSim*,
  Ubiquity Press (2016). [doi:10.5334/baw](https://doi.org/10.5334/baw)
- **[E27]** S. A. Gabriel, F. E. Nothaft, "Rental housing markets, the incidence and duration of
  vacancy, and the natural vacancy rate", *Journal of Urban Economics* 49(1) (2001), 121–149.
  [doi:10.1006/juec.2000.2187](https://doi.org/10.1006/juec.2000.2187)

**Goods and markets**

- **[E12]** F. W. Harris, "How many parts to make at once" (1913), reprinted in *Operations Research*
  38(6) (1990), 947–950. [doi:10.1287/opre.38.6.947](https://doi.org/10.1287/opre.38.6.947)
- **[E13]** L. V. Snyder, "Stockpyl: A Python package for inventory optimization and simulation",
  *INFORMS TutORials in Operations Research* (2023), 156–197. [doi:10.1287/educ.2023.0256](https://doi.org/10.1287/educ.2023.0256)
- **[E14]** H. L. Lee, V. Padmanabhan, S. Whang, "Information distortion in a supply chain: The bullwhip
  effect", *Management Science* 43(4) (1997), 546–558. [doi:10.1287/mnsc.43.4.546](https://doi.org/10.1287/mnsc.43.4.546)
- **[E21]** J. Doran, I. Parberry, ["Emergent economies for role playing games"](https://ianparberry.com/pubs/econ.pdf),
  *International Journal of Intelligent Games & Simulation* 7 (2012), 35–48 (first a 2010 technical report). No DOI found.
- **[E22]** E. ter Hoeven et al., "Mesa 3: Agent-based modeling with Python in 2025", *Journal of Open
  Source Software* 10(107) (2025), 7668. [doi:10.21105/joss.07668](https://doi.org/10.21105/joss.07668)

**Figures**

- **[E23]** US Bureau of Labor Statistics, [Occupational Employment and Wages, May 2025, table 1](https://www.bls.gov/news.release/ocwage.t01.htm).
- **[E24]** US Social Security Administration, [Monthly Statistical Snapshot](https://www.ssa.gov/policy/docs/quickfacts/stat_snapshot/), November 2026.
- **[E25]** US Bureau of Labor Statistics, [Consumer Expenditures 2025](https://www.bls.gov/news.release/archives/cesan_10292026.htm).
- **[E26]** US Census Bureau, [Manufacturing and Trade Inventories and Sales, October 2026](https://www.census.gov/mtis/www/data/pdf/mtis_current.pdf): 1.36 months of sales, preliminary.

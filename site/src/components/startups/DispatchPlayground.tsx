// Ada's dispatch screen in Stockroom, three ways: drawn as a player in Manage would see it, written out as text
// the way the model reads it, and the effects it sends to the sim. Pick a van for each order; the map and the
// minutes follow, and the sim's check refuses a route that won't fit in the van's shift.

import { useMemo, useState } from 'react';
import { Button, Code, Figure, Tabs } from './ui.tsx';
import {
  DEPOT,
  ORDERS,
  PER_BLOCK,
  PER_STOP,
  type Pick,
  type Plan,
  planFromPicks,
  planMinutes,
  SHIFT_LEFT,
  SHIFT_ENDS,
  CAPACITY,
  crates,
  refusal,
  suggestedPlan,
  townPlan,
  VANS,
  order,
} from './stockroom.ts';

const CELL = 24;
const PAD = 14;
const SIZE = 12 * CELL + PAD * 2;
const px = (v: number) => PAD + v * CELL;

function RouteMap({ plan, ghost }: { plan: Plan; ghost?: Plan }) {
  const path = (stops: string[]) => {
    const pts = [DEPOT, ...stops.map(order), DEPOT];
    // Streets run on the grid: across, then up or down.
    let d = `M${px(pts[0].x)},${px(pts[0].y)}`;
    for (let i = 1; i < pts.length; i++) d += ` H${px(pts[i].x)} V${px(pts[i].y)}`;
    return d;
  };
  return (
    <svg viewBox={`0 0 ${SIZE} ${SIZE}`} className="w-full max-w-sm" role="img" aria-label="Map of the routes">
      {Array.from({ length: 13 }, (_, i) => (
        <g key={i} stroke="#e5e7eb">
          <line x1={px(i)} y1={px(0)} x2={px(i)} y2={px(12)} />
          <line x1={px(0)} y1={px(i)} x2={px(12)} y2={px(i)} />
        </g>
      ))}
      {ghost &&
        VANS.map((v) => (
          <path key={`g${v.id}`} d={path(ghost[v.id])} fill="none" stroke="#9ca3af" strokeWidth={2} strokeDasharray="4 4" />
        ))}
      {VANS.map((v, i) => (
        <path
          key={v.id}
          d={path(plan[v.id])}
          transform={`translate(${i ? 3 : -3},${i ? 3 : -3})`}
          fill="none"
          stroke={v.colour}
          strokeWidth={3}
          strokeLinejoin="round"
        />
      ))}
      <rect x={px(DEPOT.x) - 8} y={px(DEPOT.y) - 8} width={16} height={16} fill="#111827" />
      <text x={px(DEPOT.x) + 11} y={px(DEPOT.y) + 4} fontSize={10}>
        depot
      </text>
      {ORDERS.map((o) => {
        const van = VANS.find((v) => plan[v.id].includes(o.id));
        return (
          <g key={o.id}>
            <circle cx={px(o.x)} cy={px(o.y)} r={7} fill={van?.colour ?? '#fff'} stroke="#111827" strokeWidth={1.5} />
            <text x={px(o.x)} y={px(o.y) - 10} fontSize={9} textAnchor="middle">
              {o.shop.split(' ')[0]}
            </text>
          </g>
        );
      })}
    </svg>
  );
}


function asText(picks: Record<string, Pick>, sent: boolean, plan: Plan) {
  const rows = ORDERS.map(
    (o) =>
      `  ${o.id}  ${o.shop.padEnd(18)} ${String(o.crates).padStart(2)} crates  ready ${o.ready}  van [${o.id} select: van-1|van-2|none] = ${picks[o.id]}`,
  );
  const m = planMinutes(plan);
  return [
    'SCREEN Dispatch · Tuesday 07:32',
    'NAV [screen:dispatch] Dispatch · [screen:drivers] Drivers',
    `TEXT ${ORDERS.length} orders ready, 2 vans on shift until ${SHIFT_ENDS}`,
    'TABLE orders',
    ...rows,
    `MAP 1 depot, ${ORDERS.length} shops; van-1 ${m['van-1'].minutes} min, van-2 ${m['van-2'].minutes} min`,
    'BUTTON [suggest] Suggest a plan',
    'BUTTON [assign] Send routes to drivers',
    'BUTTON [send] Send invoices',
    sent ? 'TEXT Routes sent to 2 drivers' : '',
  ]
    .filter(Boolean)
    .join('\n');
}

export function DispatchPlayground() {
  const [picks, setPicks] = useState<Record<string, Pick>>(() => Object.fromEntries(ORDERS.map((o) => [o.id, 'none'])));
  const [tab, setTab] = useState<'drawn' | 'text' | 'effects'>('drawn');
  const [sent, setSent] = useState(false);
  const plan = useMemo(() => planFromPicks(picks), [picks]);
  const minutes = planMinutes(plan);
  const town = townPlan();
  const townMin = planMinutes(town);
  const unassigned = ORDERS.filter((o) => picks[o.id] === 'none').length;

  const pick = (id: string, v: Pick) => {
    setPicks((p) => ({ ...p, [id]: v }));
    setSent(false);
  };

  const effects = VANS.filter((v) => plan[v.id].length).map((v) => {
    const refused = refusal(plan, v.id);
    return {
      effect: { type: 'assign_stops', van: v.id, stops: plan[v.id] },
      sim: refused ? { refused } : { accepted: true },
    };
  });

  return (
    <Figure
      title="Ada's dispatch screen: drawn, as the model reads it, and what it sends"
      caption={
        <>
          A toy town of 12 × 12 blocks: {PER_BLOCK} min a block, {PER_STOP} min to unload. The dashed grey routes are
          what the town does today (each order to the next van, first come first served). Vans hold {CAPACITY} crates and
          leave at 08:00 with {SHIFT_LEFT} minutes of shift left. Try putting everything on one van: the sim
          refuses a route that won't fit.
        </>
      }
    >
      <Tabs
        tabs={[
          ['drawn', 'Drawn (a player in Manage)'],
          ['text', 'As text (what the model reads)'],
          ['effects', 'Effects (to the sim)'],
        ]}
        value={tab}
        onChange={setTab}
      />
      <div className="grid gap-4 md:grid-cols-[1fr_auto]">
        <div className="min-w-0">
          {tab === 'drawn' && (
            <div className="border border-gray-300">
              <div className="flex items-center justify-between border-b border-gray-300 bg-gray-50 px-3 py-2 text-sm">
                <strong>Dispatch</strong>
                <span className="text-right text-gray-600">Tuesday 07:32 · Van 1 Priya, Van 2 Tom · on shift until {SHIFT_ENDS}</span>
              </div>
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead>
                    <tr className="text-left text-gray-600">
                      <th className="px-3 py-1 font-normal">Shop</th>
                      <th className="px-3 py-1 font-normal">Crates</th>
                      <th className="px-3 py-1 font-normal">Ready</th>
                      <th className="px-3 py-1 font-normal">Van</th>
                    </tr>
                  </thead>
                  <tbody>
                    {ORDERS.map((o) => (
                      <tr key={o.id} className="border-t border-gray-200">
                        <td className="px-3 py-1">{o.shop}</td>
                        <td className="px-3 py-1">{o.crates}</td>
                        <td className="px-3 py-1">{o.ready}</td>
                        <td className="px-3 py-1">
                          <select
                            className="border border-gray-300 bg-white px-1"
                            value={picks[o.id]}
                            onChange={(e) => pick(o.id, e.target.value as Pick)}
                            aria-label={`Van for ${o.shop}`}
                          >
                            <option value="none">—</option>
                            <option value="van-1">Van 1</option>
                            <option value="van-2">Van 2</option>
                          </select>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="flex flex-wrap gap-2 border-t border-gray-300 p-3">
                <Button onClick={() => (setPicks(suggestedPlan()), setSent(false))}>Suggest a plan</Button>
                <Button primary onClick={() => setSent(true)}>
                  Send routes to drivers
                </Button>
                <Button onClick={() => (setPicks(Object.fromEntries(ORDERS.map((o) => [o.id, 'none']))), setSent(false))}>
                  Clear
                </Button>
              </div>
              {sent && (
                <div className="border-t border-gray-300 px-3 py-2 text-sm">
                  {unassigned
                    ? `${unassigned} order${unassigned > 1 ? 's' : ''} left off; ${unassigned > 1 ? 'they wait' : 'it waits'} for the town's own rounds.`
                    : effects.some((e) => 'refused' in e.sim)
                      ? 'The sim refused a route: see Effects.'
                      : 'Routes sent to 2 drivers.'}
                </div>
              )}
            </div>
          )}
          {tab === 'text' && <Code>{asText(picks, sent, plan)}</Code>}
          {tab === 'effects' && (
            <Code>
              {effects.length
                ? JSON.stringify(effects, null, 2)
                : '// No van has any stops yet. Pick vans on the Drawn tab, or press Suggest a plan.'}
            </Code>
          )}
        </div>
        <div>
          <RouteMap plan={plan} ghost={town} />
          <table className="mt-2 w-full text-sm">
            <tbody>
              {VANS.map((v) => (
                <tr key={v.id}>
                  <td className="pr-2">
                    <span className="mr-1 inline-block h-3 w-3 align-middle" style={{ background: v.colour }} />
                    {v.id === 'van-1' ? 'Van 1' : 'Van 2'}
                  </td>
                  <td className={`text-right font-mono ${refusal(plan, v.id) ? 'text-red-700' : ''}`}>
                    {crates(plan[v.id])}/{CAPACITY} crates · {minutes[v.id].minutes} min
                  </td>
                </tr>
              ))}
              <tr className="border-t border-gray-300">
                <td className="pr-2">This plan{unassigned ? ` (${unassigned} left off)` : ''}</td>
                <td className="text-right font-mono">{minutes.total} van-min</td>
              </tr>
              <tr>
                <td className="pr-2 text-gray-600">The town today</td>
                <td className="text-right font-mono text-gray-600">{townMin.total} van-min</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </Figure>
  );
}

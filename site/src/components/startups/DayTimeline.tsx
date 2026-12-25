// A Tuesday at Brightwater Provisions with Stockroom: who uses it when, which model plays them (or none), and
// the events and effects between the town and the product. A sketch of a day, not a run.

import { useState } from 'react';
import { Figure } from './ui.tsx';

type Kind = 'sonnet' | 'haiku' | 'routine' | 'events' | 'effect';

const KINDS: Record<Kind, { label: string; colour: string }> = {
  sonnet: { label: 'Session, Sonnet 5.5', colour: '#7c3aed' },
  haiku: { label: 'Session, Haiku 5.5', colour: '#0d9488' },
  routine: { label: 'Routine tap, no model', colour: '#9ca3af' },
  events: { label: 'Events to the product', colour: '#f59e0b' },
  effect: { label: 'Effect, checked by the sim', colour: '#dc2626' },
};

const LANES = ['Town → Stockroom', 'Rui (owner)', 'Ada (dispatcher)', 'Priya (van 1)', 'Tom (van 2)', 'Maeve (clerk)'];

interface Block {
  lane: number;
  from: number; // hours, 6 to 19
  to: number;
  kind: Kind;
  title: string;
  detail: string;
}

const h = (hh: number, mm = 0) => hh + mm / 60;

const BLOCKS: Block[] = [
  { lane: 0, from: h(6, 40), to: h(6, 55), kind: 'events', title: 'order_ready ×4', detail: 'Overnight counts at four shops put them at their reorder point. Their orders are ready at the workshop by 06:55.' },
  { lane: 0, from: h(7, 5), to: h(7, 12), kind: 'events', title: 'order_ready ×2', detail: 'Two more orders ready. Stockroom answers with notify(Ada): the sim plans her a session at 07:30, when she starts.' },
  { lane: 2, from: h(7, 30), to: h(7, 34), kind: 'sonnet', title: 'Morning dispatch', detail: 'Ada is new to Stockroom (2nd week), so Sonnet plays her. 9 steps: suggest, move the Harbour Deli to Tom, send, read a refusal (van 2 over capacity), move the pharmacy, send. About 5¢.' },
  { lane: 0, from: h(7, 33), to: h(7, 36), kind: 'effect', title: 'assign_stops ×2', detail: 'First try: van-1 accepted, van-2 refused (32 crates, holds 30). Second try: both accepted.' },
  { lane: 3, from: h(7, 55), to: h(7, 58), kind: 'haiku', title: 'Read the route', detail: 'Priya opens My route on her phone: three stops. Haiku, 3 steps, well under a cent.' },
  { lane: 4, from: h(7, 55), to: h(7, 57), kind: 'haiku', title: 'Read the route', detail: 'Tom reads his three stops. He has used it every day for a week, so his note is good: 2 steps.' },
  ...[h(8, 20), h(8, 50), h(9, 25)].map((t, i) => ({ lane: 3, from: t, to: t + 0.06, kind: 'routine' as Kind, title: 'Delivered', detail: `Stop ${i + 1}: the van calls, the sim delivers, a scripted tap marks it done in Stockroom. No model call.` })),
  ...[h(8, 15), h(8, 45), h(9, 20)].map((t, i) => ({ lane: 4, from: t, to: t + 0.06, kind: 'routine' as Kind, title: 'Delivered', detail: `Stop ${i + 1}: delivered, a routine tap.` })),
  { lane: 0, from: h(8, 0), to: h(9, 30), kind: 'events', title: 'van_position, delivered', detail: 'Each town minute while the vans are out: where they are, and each delivery as it happens.' },
  { lane: 0, from: h(9, 40), to: h(9, 45), kind: 'events', title: 'order_ready (late)', detail: 'A late order from the Corner Bakery. Stockroom asks for Ada again.' },
  { lane: 2, from: h(9, 45), to: h(9, 47), kind: 'haiku', title: 'Add the late order', detail: 'A familiar job by now: Haiku. 3 steps, but the vans are back: she holds it for tomorrow\'s first round.' },
  { lane: 1, from: h(12, 30), to: h(12, 38), kind: 'haiku', title: 'Overview at lunch', detail: 'Rui checks the week: deliveries, shortages at his shops, what it costs. Haiku, 6 steps.' },
  { lane: 0, from: h(18, 0), to: h(18, 5), kind: 'events', title: 'shop_closed, sale ×212', detail: "The day's sales at Larch St Grocer, then closing. Stockroom works out tomorrow's suggested order." },
  { lane: 5, from: h(18, 2), to: h(18, 5), kind: 'routine', title: 'Confirm count', detail: 'A routine tap: the count matches.' },
  { lane: 5, from: h(18, 6), to: h(18, 14), kind: 'haiku', title: 'Approve the order', detail: "Maeve reads tomorrow's suggested order, cuts the bread (it didn't sell), and approves. Haiku, 7 steps." },
  { lane: 0, from: h(18, 14), to: h(18, 17), kind: 'effect', title: 'place_order', detail: 'Checked: Maeve may order, the shop can pay ($212 in the till; the order is $180). Accepted.' },
];

const START = 6;
const END = 19;
const W = 720;
const LABEL = 118;
const ROW = 30;
const x = (t: number) => LABEL + ((t - START) / (END - START)) * (W - LABEL - 8);

export function DayTimeline() {
  const [sel, setSel] = useState(2);
  const b = BLOCKS[sel];
  return (
    <Figure
      title="A Tuesday at Brightwater Provisions, with Stockroom"
      caption="A sketch of a day, not a run. Click a block. Coloured by who plays the person: Sonnet for new or hard sessions, Haiku for familiar ones, nothing for routine taps."
    >
      <div className="mb-1 text-xs text-gray-600 sm:hidden">Swipe sideways for the rest of the day →</div>
      <div className="overflow-x-auto">
        <svg viewBox={`0 0 ${W} ${LANES.length * ROW + 24}`} className="min-w-[640px]" role="img" aria-label="Timeline of the day">
          {Array.from({ length: END - START + 1 }, (_, i) => (
            <g key={i}>
              <line x1={x(START + i)} y1={0} x2={x(START + i)} y2={LANES.length * ROW} stroke="#f3f4f6" />
              <text x={x(START + i)} y={LANES.length * ROW + 16} fontSize={10} textAnchor="middle" fill="#6b7280">
                {String(START + i).padStart(2, '0')}
              </text>
            </g>
          ))}
          {LANES.map((l, i) => (
            <g key={l}>
              <line x1={0} y1={(i + 1) * ROW} x2={W} y2={(i + 1) * ROW} stroke="#e5e7eb" />
              <text x={4} y={i * ROW + 19} fontSize={11}>
                {l}
              </text>
            </g>
          ))}
          {BLOCKS.map((bl, i) => (
            <rect
              key={i}
              x={x(bl.from)}
              y={bl.lane * ROW + 6}
              width={Math.max(5, x(bl.to) - x(bl.from))}
              height={ROW - 12}
              fill={KINDS[bl.kind].colour}
              stroke={i === sel ? '#111827' : 'none'}
              strokeWidth={2}
              className="cursor-pointer"
              onClick={() => setSel(i)}
            >
              <title>{bl.title}</title>
            </rect>
          ))}
        </svg>
      </div>
      <div className="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs">
        {Object.values(KINDS).map((k) => (
          <span key={k.label}>
            <span className="mr-1 inline-block h-3 w-3 align-middle" style={{ background: k.colour }} />
            {k.label}
          </span>
        ))}
      </div>
      <div className="mt-3 border border-gray-300 p-3 text-sm">
        <div className="mb-1">
          <span className="font-mono text-gray-600">
            {fmt(b.from)}–{fmt(b.to)}
          </span>{' '}
          <strong>{b.title}</strong> <span className="text-gray-600">· {LANES[b.lane]}</span>
        </div>
        <p className="leading-6">{b.detail}</p>
      </div>
    </Figure>
  );
}

const fmt = (t: number) => {
  const m = Math.round(t * 60);
  return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
};

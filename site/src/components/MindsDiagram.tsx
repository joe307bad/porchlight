// How the simulation, the economy and a person's inner mind overlap: three circles, each region tappable, and two
// walk-throughs that light the regions a question or a plan passes through. Plain SVG and React state, so it
// prerenders like the rest of the site.

import { useState } from 'react';

type Circle = 'sim' | 'econ' | 'mind';
type Region = string; // the circles it's in, sorted and joined: "sim", "econ+sim", "econ+mind+sim"

const C: Record<Circle, { x: number; y: number; label: string; color: string }> = {
  sim: { x: 160, y: 120, label: 'Simulation', color: '#4a9ee0' },
  econ: { x: 260, y: 120, label: 'Economy', color: '#d9b44a' },
  mind: { x: 210, y: 205, label: 'Inner mind', color: '#c85fb4' },
};
const R = 85;

const key = (cs: Circle[]): Region => [...cs].sort().join('+');

const REGIONS: Record<Region, { title: string; text: string }> = {
  sim: {
    title: 'The simulation',
    text: "Everyone's day: plans drawn from the town's seed, trips on foot, by car and by bus, ten ticks a second. It's the only thing that moves anyone.",
  },
  econ: {
    title: 'The economy',
    text: 'Accounts in whole cents that always sum to zero: households, shops, the town, and everywhere beyond the gates. Prices and orders are reviewed weekly.',
  },
  mind: {
    title: 'The inner mind',
    text: "A small language model that only words things. It can't move anyone or spend a cent: it fills in a form the sim checks.",
  },
  'econ+sim': {
    title: 'Trips that pay and spend',
    text: 'Getting in to work pays the day. A shopping trip already in the plan buys at that shop. Orders ride on vans already on their rounds.',
  },
  'mind+sim': {
    title: 'Facts and acts',
    text: 'The sim hands the model what this person saw, was told and plans, and the few things they could do now. Whatever the model picks, the sim does or refuses.',
  },
  'econ+mind': {
    title: 'Money they can talk about',
    text: 'Savings, pay and prices become facts the mind can quote. A plan card says what the books expect it to change: "+$310 a week".',
  },
  'econ+mind+sim': {
    title: 'A partner',
    text: 'One person with a day, a household account and an inner mind you can talk to. Your plans for them go through all three.',
  },
};

const WALKS: { name: string; steps: { at: Region; say: string }[] }[] = [
  {
    name: 'Ask a question',
    steps: [
      { at: 'mind', say: '"Where are you off to?" goes to the server, which never lets a question change the town.' },
      { at: 'mind+sim', say: 'The sim picks the facts that bear on it: "Going to Rosa\'s café for lunch."' },
      { at: 'econ+mind', say: 'And the money ones, if it asked: what lunch there costs, and what she has.' },
      { at: 'mind', say: 'The model words it in her voice, held to a JSON schema. The answer and its facts come back together.' },
    ],
  },
  {
    name: 'Approve a plan',
    steps: [
      { at: 'econ+mind+sim', say: 'You approve "Apply at Mill Street Books". It becomes a command, with an idempotency key.' },
      { at: 'mind+sim', say: 'The sim rolls whether she\'s willing (mood, trust, how busy), then plans the trip to the interview.' },
      { at: 'sim', say: 'She walks there at the set hour, in the same streets as everyone else.' },
      { at: 'econ+sim', say: 'Hired: her pay goes into her household\'s account from her next day at work.' },
      { at: 'econ', say: "The shop's books carry one more wage. At its weekly review, that can move its prices for everyone." },
    ],
  },
];

function regionAt(x: number, y: number): Region | null {
  const inside = (Object.keys(C) as Circle[]).filter((c) => (x - C[c].x) ** 2 + (y - C[c].y) ** 2 <= R * R);
  return inside.length ? key(inside) : null;
}

export function MindsDiagram() {
  const [picked, setPicked] = useState<Region>('econ+mind+sim');
  const [walk, setWalk] = useState<{ w: number; s: number } | null>(null);

  const step = walk ? WALKS[walk.w].steps[walk.s] : null;
  const lit = step ? step.at : picked;
  const litCircles = new Set(lit.split('+'));
  const info = REGIONS[lit];

  const click = (e: React.MouseEvent<SVGSVGElement>) => {
    const box = e.currentTarget.getBoundingClientRect();
    const r = regionAt(((e.clientX - box.left) / box.width) * 420, ((e.clientY - box.top) / box.height) * 310);
    if (r) {
      setWalk(null);
      setPicked(r);
    }
  };

  return (
    <figure className="my-6 rounded-2xl border border-gray-300 p-4">
      <svg viewBox="0 0 420 310" className="mx-auto block w-full max-w-md cursor-pointer select-none" onClick={click}
        role="img" aria-label="Three overlapping circles: the simulation, the economy and the inner mind">
        <defs>
          {(Object.keys(C) as Circle[]).map((c) => (
            <clipPath key={c} id={`md-clip-${c}`}><circle cx={C[c].x} cy={C[c].y} r={R} /></clipPath>
          ))}
          {/* Everything but the circles the region isn't in. */}
          <mask id="md-not">
            <rect width="420" height="310" fill="white" />
            {(Object.keys(C) as Circle[]).filter((c) => !litCircles.has(c)).map((c) => (
              <circle key={c} cx={C[c].x} cy={C[c].y} r={R} fill="black" />
            ))}
          </mask>
        </defs>
        {(Object.keys(C) as Circle[]).map((c) => (
          <circle key={c} cx={C[c].x} cy={C[c].y} r={R} fill={C[c].color} fillOpacity={0.16} stroke={C[c].color}
            strokeWidth={litCircles.has(c) ? 3 : 1.5} />
        ))}
        {/* The region itself: inside each of its circles, and outside the others. */}
        {[...litCircles].reduce<React.ReactNode>(
          (inner, c) => <g clipPath={`url(#md-clip-${c})`}>{inner}</g>,
          <rect width="420" height="310" fill="#111827" fillOpacity={0.3} mask="url(#md-not)" />,
        )}
        <text x={112} y={78} className="fill-gray-900 text-[13px] font-semibold">Simulation</text>
        <text x={258} y={78} className="fill-gray-900 text-[13px] font-semibold">Economy</text>
        <text x={210} y={262} textAnchor="middle" className="fill-gray-900 text-[13px] font-semibold">Inner mind</text>
        <text x={210} y={158} textAnchor="middle" className="fill-gray-900 text-[11px]">partner</text>
      </svg>

      <figcaption className="mt-3 min-h-24" aria-live="polite">
        <strong className="font-semibold">{info.title}.</strong> {step ? step.say : info.text}
      </figcaption>

      <div className="mt-3 flex flex-wrap items-center gap-2 text-sm">
        {WALKS.map((w, i) => (
          <button key={w.name} type="button" onClick={() => setWalk({ w: i, s: 0 })}
            className={`rounded-full border px-3 py-1 ${walk?.w === i ? 'border-gray-900 bg-gray-900 text-white' : 'border-gray-300'}`}>
            {w.name}
          </button>
        ))}
        {walk && (
          <>
            <button type="button" disabled={walk.s === 0} onClick={() => setWalk({ ...walk, s: walk.s - 1 })}
              className="rounded-full border border-gray-300 px-3 py-1 disabled:opacity-40">Back</button>
            <button type="button" onClick={() => (walk.s + 1 < WALKS[walk.w].steps.length ? setWalk({ ...walk, s: walk.s + 1 }) : setWalk(null))}
              className="rounded-full border border-gray-300 px-3 py-1">
              {walk.s + 1 < WALKS[walk.w].steps.length ? `Next (${walk.s + 1}/${WALKS[walk.w].steps.length})` : 'Done'}
            </button>
          </>
        )}
      </div>

      {/* The same regions as buttons, for keyboards and screen readers. */}
      <div className="mt-3 flex flex-wrap gap-1 text-xs">
        {Object.entries(REGIONS).map(([r, v]) => (
          <button key={r} type="button" onClick={() => { setWalk(null); setPicked(r); }}
            className={`rounded border px-2 py-0.5 ${lit === r && !walk ? 'border-gray-900' : 'border-gray-300 text-gray-600'}`}>
            {v.title}
          </button>
        ))}
      </div>
    </figure>
  );
}

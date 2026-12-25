// Three small interactive charts for the post: adoption (the Bass model), learning (a power law with patience),
// and what a town's sessions cost a day. All computed here, in the page, from the sliders.

import { useMemo, useState } from 'react';
import { Figure, Slider } from './ui.tsx';

const W = 640;
const H = 300;
const L = 52;
const B = 40;

function Axes({ xMax, yMax, xLabel, yLabel, xTicks, yTicks }: { xMax: number; yMax: number; xLabel: string; yLabel: string; xTicks: number[]; yTicks: number[] }) {
  const sx = (v: number) => L + (v / xMax) * (W - L - 10);
  const sy = (v: number) => H - B - (v / yMax) * (H - B - 10);
  return (
    <g fontSize={15} fill="#6b7280">
      {yTicks.map((t) => (
        <g key={`y${t}`}>
          <line x1={L} x2={W - 10} y1={sy(t)} y2={sy(t)} stroke="#f3f4f6" />
          <text x={L - 4} y={sy(t) + 3} textAnchor="end">
            {t}
          </text>
        </g>
      ))}
      {xTicks.map((t) => (
        <text key={`x${t}`} x={sx(t)} y={H - B + 18} textAnchor="middle">
          {t}
        </text>
      ))}
      <line x1={L} x2={W - 10} y1={H - B} y2={H - B} stroke="#9ca3af" />
      <line x1={L} x2={L} y1={10} y2={H - B} stroke="#9ca3af" />
      <text x={(W + L) / 2} y={H - 4} textAnchor="middle">
        {xLabel}
      </text>
      <text x={16} y={(H - B) / 2} textAnchor="middle" transform={`rotate(-90 16 ${(H - B) / 2})`}>
        {yLabel}
      </text>
    </g>
  );
}

const line = (pts: [number, number][], xMax: number, yMax: number) =>
  pts
    .map(([a, b], i) => `${i ? 'L' : 'M'}${(L + (a / xMax) * (W - L - 10)).toFixed(1)},${(H - B - (Math.min(b, yMax) / yMax) * (H - B - 10)).toFixed(1)}`)
    .join(' ');

/** Businesses in a town that could buy it, over a year: the Bass model, a week at a time. */
export function AdoptionCurve() {
  const [p, setP] = useState(0.01);
  const [q, setQ] = useState(0.3);
  const [m, setM] = useState(40);
  const weeks = 52;
  const { cum, fresh } = useMemo(() => {
    const cum: [number, number][] = [[0, 0]];
    const fresh: [number, number][] = [[0, 0]];
    let n = 0;
    for (let t = 1; t <= weeks; t++) {
      const add = (p + (q * n) / m) * (m - n);
      n += add;
      cum.push([t, n]);
      fresh.push([t, add]);
    }
    return { cum, fresh };
  }, [p, q, m]);
  const peak = Math.log(q / p) / (p + q);
  const half = cum.find(([, v]) => v >= m / 2)?.[0];
  const yMax = Math.ceil(m / 10) * 10;
  return (
    <Figure
      title="How a town finds out: the Bass model"
      caption={
        <>
          p is the weekly chance a business hears from outside (a sign, a sales visit); q is how strongly each business
          that has it brings in others (word of mouth). In the sim neither is set: they come out of who passes which
          sign and who talks to whom. We fit them afterwards, as a check. Real products usually have q several times p.
        </>
      }
    >
      <svg viewBox={`0 0 ${W} ${H}`} className="w-full" role="img" aria-label="Adoption over a year">
        <Axes xMax={weeks} yMax={yMax} xLabel="week" yLabel="businesses" xTicks={[0, 13, 26, 39, 52]} yTicks={[0, yMax / 2, yMax]} />
        <path d={line(cum, weeks, yMax)} fill="none" stroke="#2563eb" strokeWidth={2.5} />
        <path d={line(fresh.map(([a, b]) => [a, b * 5]), weeks, yMax)} fill="none" stroke="#d97706" strokeWidth={1.5} strokeDasharray="4 3" />
      </svg>
      <div className="mb-3 flex flex-wrap gap-x-4 text-xs">
        <span>
          <span className="mr-1 inline-block h-0.5 w-4 bg-blue-600 align-middle" /> have it
        </span>
        <span>
          <span className="mr-1 inline-block h-0.5 w-4 bg-amber-600 align-middle" /> new each week (× 5)
        </span>
        <span>
          Busiest week: <span className="font-mono">{peak > 0 && peak < weeks ? peak.toFixed(1) : '—'}</span>
        </span>
        <span>
          Half have it by week <span className="font-mono">{half ?? '> 52'}</span>
        </span>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <Slider label="p, from outside" value={p} min={0.001} max={0.05} step={0.001} onChange={setP} format={(v) => v.toFixed(3)} />
        <Slider label="q, word of mouth" value={q} min={0.02} max={0.8} step={0.01} onChange={setQ} format={(v) => v.toFixed(2)} />
        <Slider label="Businesses that could use it" value={m} min={5} max={120} step={1} onChange={setM} />
      </div>
    </Figure>
  );
}

/** Steps to get the job done, session by session, for people of each tech comfort, against their patience. */
export function LearningCurve() {
  const [b, setB] = useState(0.45);
  const [patience, setPatience] = useState(20);
  const [redesign, setRedesign] = useState(false);
  const sessions = 20;
  const best = 5;
  const first = (comfort: number) => 10 + 4 * (5 - comfort);
  const steps = (comfort: number, n: number) => {
    const s1 = first(comfort);
    if (redesign && n >= 10) return best + (s1 - best) * 0.6 * Math.pow(n - 9, -b);
    return best + (s1 - best) * Math.pow(n, -b);
  };
  const people = [
    { comfort: 1, colour: '#dc2626' },
    { comfort: 3, colour: '#2563eb' },
    { comfort: 5, colour: '#059669' },
  ];
  const yMax = 30;
  const sx = (n: number) => L + (n / sessions) * (W - L - 10);
  const sy = (v: number) => H - B - (Math.min(v, yMax) / yMax) * (H - B - 10);
  // Someone who runs out of patience gives up, and only comes back if word of mouth or work brings them back.
  const gaveUpAt = (c: number) => {
    for (let n = 1; n <= sessions; n++) if (steps(c, n) > patience) return n;
    return null;
  };
  return (
    <Figure
      title="Learning it: steps to get the job done, session by session"
      caption={
        <>
          An illustration of the model, not a measurement. Each session's steps follow a power law of practice. A
          session that needs more steps than the person's patience is a give up (✕): people who are least comfortable
          with computers are the first to give up, before they've had the chance to learn. A more learnable product
          (a steeper curve) keeps them. A redesign at session 10 sends everyone part of the way back.
        </>
      }
    >
      <svg viewBox={`0 0 ${W} ${H}`} className="w-full" role="img" aria-label="Learning curves">
        <Axes xMax={sessions} yMax={yMax} xLabel="session" yLabel="steps" xTicks={[1, 5, 10, 15, 20]} yTicks={[0, 10, 20, 30]} />
        <line x1={L} x2={W - 10} y1={sy(patience)} y2={sy(patience)} stroke="#111827" strokeDasharray="5 4" />
        <text x={W - 12} y={sy(patience) - 5} fontSize={15} textAnchor="end">
          patience
        </text>
        {people.map(({ comfort, colour }) => {
          const g = gaveUpAt(comfort);
          const pts: [number, number][] = [];
          for (let n = 1; n <= sessions; n++) pts.push([n, steps(comfort, n)]);
          return (
            <g key={comfort}>
              <path d={line(pts, sessions, yMax)} fill="none" stroke={colour} strokeWidth={2} opacity={0.9} />
              {pts.map(([n, v]) =>
                v > patience ? (
                  <text key={n} x={sx(n)} y={sy(v) + 4} fontSize={16} textAnchor="middle" fill={colour}>
                    ✕
                  </text>
                ) : (
                  <circle key={n} cx={sx(n)} cy={sy(v)} r={3.5} fill={colour} />
                ),
              )}
              {g === 1 && (
                <text x={sx(1) + 10} y={sy(steps(comfort, 1)) - 4} fontSize={15} fill={colour}>
                  gives up the first time
                </text>
              )}
            </g>
          );
        })}
      </svg>
      <div className="mb-3 flex flex-wrap gap-x-4 text-xs">
        {people.map((p) => (
          <span key={p.comfort}>
            <span className="mr-1 inline-block h-3 w-3 align-middle" style={{ background: p.colour }} /> tech comfort {p.comfort}
          </span>
        ))}
      </div>
      <div className="grid items-end gap-3 sm:grid-cols-3">
        <Slider label="How learnable (curve steepness)" value={b} min={0.05} max={0.9} step={0.05} onChange={setB} format={(v) => v.toFixed(2)} />
        <Slider label="Patience, in steps" value={patience} min={8} max={30} step={1} onChange={setPatience} />
        <label className="text-sm">
          <input type="checkbox" className="mr-2" checked={redesign} onChange={(e) => setRedesign(e.target.checked)} />
          Ship a redesign at session 10
        </label>
      </div>
    </Figure>
  );
}

const PRICE = {
  haiku: { in: 0.1, cache: 0.01, out: 0.5 },
  sonnet: { in: 2, cache: 0.1, out: 10 },
};

/** What a session costs, from tokens and list prices. */
function sessionCost(model: keyof typeof PRICE, steps: number) {
  const prefix = 3000;
  const fresh = 1500;
  const out = 150;
  const form = 400;
  const p = PRICE[model];
  return (steps * (prefix * p.cache + fresh * p.in + out * p.out) + prefix * p.in + form * p.out) / 1e6;
}

export function CostCalculator() {
  const [businesses, setBusinesses] = useState(12);
  const [staff, setStaff] = useState(4);
  const [perDay, setPerDay] = useState(2);
  const [steps, setSteps] = useState(12);
  const [sonnetShare, setSonnetShare] = useState(0.15);
  const [taps, setTaps] = useState(6);
  const sessions = businesses * staff * perDay;
  const h = sessionCost('haiku', steps);
  const s = sessionCost('sonnet', steps);
  const day = sessions * ((1 - sonnetShare) * h + sonnetShare * s);
  const money = (v: number) => (v < 1 ? `${(v * 100).toFixed(v < 0.1 ? 2 : 1)}¢` : `$${v.toFixed(2)}`);
  return (
    <Figure
      title="What a town's sessions cost"
      caption={
        <>
          Per step: about 3,000 tokens of cached prefix (tools, system prompt, persona card, note), 1,500 new tokens of
          view and history, 150 out; plus the end-of-session form. List prices per million tokens: Haiku 5.5 $0.10 in,
          $0.50 out; Sonnet 5.5 $2 in, $10 out, $0.10 cache reads. Haiku's cache reads are assumed at a tenth of its
          input price. Estimates, to be measured in phase 1.
        </>
      }
    >
      <div className="grid gap-3 sm:grid-cols-2">
        <Slider label="Businesses using it" value={businesses} min={1} max={60} step={1} onChange={setBusinesses} />
        <Slider label="Staff using it, each" value={staff} min={1} max={12} step={1} onChange={setStaff} />
        <Slider label="Sessions a person, a day" value={perDay} min={1} max={6} step={1} onChange={setPerDay} />
        <Slider label="Steps a session" value={steps} min={3} max={30} step={1} onChange={setSteps} />
        <Slider label="Share on Sonnet (new users, releases)" value={sonnetShare} min={0} max={1} step={0.05} onChange={setSonnetShare} format={(v) => `${Math.round(v * 100)}%`} />
        <Slider label="Routine taps a person, a day" value={taps} min={0} max={30} step={1} onChange={setTaps} />
      </div>
      <table className="mt-4 w-full text-sm">
        <tbody>
          <tr className="border-t border-gray-200">
            <td className="py-1">A session on Haiku 5.5</td>
            <td className="text-right font-mono">{money(h)}</td>
          </tr>
          <tr className="border-t border-gray-200">
            <td className="py-1">A session on Sonnet 5.5</td>
            <td className="text-right font-mono">{money(s)}</td>
          </tr>
          <tr className="border-t border-gray-200">
            <td className="py-1">Model sessions a day</td>
            <td className="text-right font-mono">{sessions.toLocaleString('en-US')}</td>
          </tr>
          <tr className="border-t border-gray-200">
            <td className="py-1">Routine taps a day (no model, free)</td>
            <td className="text-right font-mono">{(businesses * staff * taps).toLocaleString('en-US')}</td>
          </tr>
          <tr className="border-t border-gray-300 font-semibold">
            <td className="py-1">A day</td>
            <td className="text-right font-mono">{money(day)}</td>
          </tr>
          <tr className="border-t border-gray-200">
            <td className="py-1">A month (30 days)</td>
            <td className="text-right font-mono">{money(day * 30)}</td>
          </tr>
        </tbody>
      </table>
    </Figure>
  );
}

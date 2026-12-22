// Beside the map, as breadcrumbs (crumbs.ts):
//
//   County          the towns, each with its people; the players, click one to follow
//   › Lanternport   its calendar, its congestion (an hour at a time, its worst streets), then everything out in it,
//                   a section a sort
//   › Car 12        what's clicked: followed on the map, what it's doing, what's next, its day
//   › House 7       a building: what it is, who works and lives there, who's inside
//
// Going back to a crumb picks up as it was left. What the map shows (its layers, the kinds of car and person) is in
// the ⓘ, with the key. Re-read from the World four times a second: never in the map's frame.

import { Fragment, useEffect, useRef, useState } from 'react';
import { briefOn, congestionOf, editorUrl, townOnly, type CountyMap } from '../api.ts';
import { CALENDAR, CONGESTION, PAGE, TABS, crumbLabel, tabEntities, type Crumb, type Memory, type TownMemory } from '../crumbs.ts';
import type { FeedStatus } from '../feed/feed.ts';
import { PARK, ZONES } from '../geo.ts';
import { ALL_WAY, LAMPS, PERSON, SPEEDS, STOP_SIGN, type Layers } from '../gl/view.ts';
import {
  ENTITY_KINDS,
  SERVICE_NAMES,
  buildingFacts,
  buildingTitle,
  dayLines,
  describeInside,
  heldText,
  holdBars,
  hoursText,
  kindWord,
  marketText,
  streetBetween,
  streetName,
  streetText,
  untilText,
  type BuildingLife,
  type Congestion,
  type CongestedStreet,
  type EntityFocus,
  type FocusTarget,
  type Named,
  type TownLife,
} from '../life.ts';
import { REACH, doing, type PlayerView } from '../world.ts';

const REFRESH_MS = 250;
const CONGESTION_MS = 10_000;
const NEXT = 4;

interface Props {
  personName: (town: string, id: number) => string | undefined;
  buildingName: (town: string, building: number) => string | undefined;
  onBuilding: (town: string, building: number) => void;
  admin: boolean;
  editable: { key: string; editable: boolean }[];
  map: CountyMap;
  status: FeedStatus;
  layers: Layers;
  onLayers: (l: Layers) => void;
  hidden: Set<string>;
  onHidden: (h: Set<string>) => void;
  lives: Map<string, TownLife>;
  livesAsked: boolean;
  crumbs: Crumb[];
  memory: Memory;
  onCrumb: (i: number) => void;
  onTown: (key: string) => void;
  onPick: (town: string, of: 'car' | 'person', slot: number) => void;
  onFocus: (t: FocusTarget) => void;
  building: BuildingLife | null;
  focus: EntityFocus | null;
  focusNote: string | null;
  followingFocus: boolean;
  onFollowFocus: (on: boolean) => void;
  onCongestion: (key: string | null, streets: CongestedStreet[] | null) => void;
  onStreet: (key: string, points: number[]) => void;
  players: () => PlayerView[];
  following: string | null;
  onFollow: (sid: string | null) => void;
}

const LAYERS: { key: keyof Layers; short: string; label: string; legend?: { color: string; label: string; shape?: 'dot' | 'ring' | 'stop' }[] }[] = [
  { key: 'cars', short: 'Cars', label: 'Cars, by speed', legend: SPEEDS.map((s) => ({ color: s.color, label: s.label })) },
  { key: 'people', short: 'People', label: 'Townsfolk', legend: [{ color: PERSON, label: 'on foot' }] },
  {
    key: 'signals',
    short: 'Lights',
    label: 'Traffic lights',
    legend: [
      { color: LAMPS.green, label: 'go', shape: 'dot' },
      { color: LAMPS.amber, label: 'ending', shape: 'dot' },
      { color: LAMPS.red, label: 'stop', shape: 'dot' },
    ],
  },
  {
    key: 'stops',
    short: 'Stop signs',
    label: 'Stop signs',
    legend: [
      { color: STOP_SIGN, label: 'stop for the bigger road', shape: 'stop' },
      { color: ALL_WAY, label: 'all-way stop', shape: 'stop' },
    ],
  },
  { key: 'zoning', short: 'Land use', label: 'Land use (buildings by what they are for, a disc on each sized by the people inside)', legend: [...ZONES.map((z) => ({ color: z.color, label: z.label })), { color: PARK.color, label: PARK.label }] },
  { key: 'players', short: 'Players', label: 'Players', legend: [{ color: '#8ab4ff', label: 'player', shape: 'ring' }] },
  { key: 'roads', short: 'Streets', label: 'Streets' },
  { key: 'names', short: 'Names', label: 'Town and street names' },
  { key: 'trails', short: 'Trails', label: 'Trails: where things have been lately' },
  { key: 'reach', short: 'Reach', label: `Reach: who's near whom (within ${REACH} tiles)` },
];

export function Panel(p: Props) {
  const [, setTick] = useState(0);
  // On a phone the map comes first: the panel starts folded under it (Show opens it).
  const [open, setOpen] = useState(() => !matchMedia('(max-width: 720px)').matches);
  const [key, setKey] = useState(false);
  useEffect(() => {
    const t = setInterval(() => setTick((n) => n + 1), REFRESH_MS);
    return () => clearInterval(t);
  }, []);
  const townName = (k: string) => p.map.towns.find((t) => t.key === k)?.name ?? k;
  const simMissing = simMissingNote(p.map.sim, p.lives.size > 0, p.livesAsked);
  const top = p.crumbs[p.crumbs.length - 1];

  return (
    <aside className={`panel ${open ? '' : 'panel-closed'}`}>
      <header className="panel-head">
        <h1>Porchlight</h1>
        <Status status={p.status} />
        <button className="icon-btn" onClick={() => setKey(true)} aria-label="Key and what the map shows" title="Key and what the map shows">
          ⓘ
        </button>
        <button className="btn btn-small panel-toggle" onClick={() => setOpen(!open)} aria-expanded={open}>
          {open ? 'Hide' : 'Show'}
        </button>
      </header>
      {key && <KeyModal sim={simMissing} layers={p.layers} onLayers={p.onLayers} hidden={p.hidden} onHidden={p.onHidden} onClose={() => setKey(false)} />}
      {open && (
        <div className={`panel-body ${top.at === 'town' ? 'fill' : ''}`}>
          {simMissing && (
            <button className="warn line" role="status" onClick={() => setKey(true)} title="Why, and how to start it">
              {simMissing.title}
            </button>
          )}
          <nav className="crumbs" aria-label="Breadcrumbs">
            <ol>
              {p.crumbs.map((c, i) => (
                <li key={i}>
                  {i === p.crumbs.length - 1 ? (
                    <span aria-current="page">{crumbLabel(c, townName, p.personName, p.buildingName)}</span>
                  ) : (
                    <button className="link" onClick={() => p.onCrumb(i)}>
                      {crumbLabel(c, townName, p.personName, p.buildingName)}
                    </button>
                  )}
                </li>
              ))}
            </ol>
          </nav>
          {p.focusNote && top.at !== 'entity' && <p className="sub line">{p.focusNote}</p>}
          {top.at === 'county' && (
            <>
              <Towns towns={p.map.towns} lives={p.lives} picked={p.memory.town} onTown={p.onTown} />
              <Players players={p.players()} following={p.following} onFollow={p.onFollow} />
            </>
          )}
          {top.at === 'town' && (
            <TownView
              key={top.town}
              townKey={top.town}
              life={p.lives.get(top.town)}
              memory={p.memory}
              admin={p.admin}
              editable={p.editable}
              onPick={p.onPick}
              onCongestion={p.onCongestion}
              onStreet={p.onStreet}
            />
          )}
          {top.at === 'entity' && <FocusView f={p.focus} note={p.focusNote} town={townName(top.town)} following={p.followingFocus} onFollow={p.onFollowFocus} onFocus={p.onFocus} onBuilding={p.onBuilding} />}
          {top.at === 'building' && (p.building ? <Building building={p.building} onFocus={p.onFocus} /> : <p className="sub line">Looking…</p>)}
        </div>
      )}
    </aside>
  );
}

function Towns({ towns, lives, picked, onTown }: { towns: CountyMap['towns']; lives: Map<string, TownLife>; picked: string | null; onTown: (key: string) => void }) {
  return (
    <ul className="list" aria-label="Towns">
      {towns.map((t) => {
        const people = lives.get(t.key)?.summary.people ?? null;
        return (
          <li key={t.key} className={picked === t.key ? 'sel' : ''}>
            <button className="row line" onClick={() => onTown(t.key)}>
              <span className="name">{t.name}</span>
              <span className="figs">{people === null ? '–' : people.toLocaleString()}</span>
            </button>
          </li>
        );
      })}
    </ul>
  );
}

function Players({ players, following, onFollow }: { players: PlayerView[]; following: string | null; onFollow: (sid: string | null) => void }) {
  const sorted = [...players].sort((a, b) => a.name.localeCompare(b.name) || a.sid.localeCompare(b.sid));
  return (
    <>
      <h2 className="line">Players{players.length > 0 ? ` · ${players.length}` : ''}</h2>
      {sorted.length === 0 ? (
        <p className="sub line">Nobody's playing right now.</p>
      ) : (
        <ul className="list" aria-label="Players">
          {sorted.map((pl) => {
            const on = following === pl.sid;
            return (
              <li key={pl.sid} className={on ? 'sel' : ''}>
                <button className="row line" onClick={() => onFollow(on ? null : pl.sid)} aria-pressed={on} title={on ? `Following ${pl.name} (click to stop)` : `Follow ${pl.name} · ${doing(pl)} in ${pl.town}`}>
                  <i className="swatch player-dot" style={{ background: pl.color }} />
                  <span className="name">{pl.name}</span>
                  <span className="figs">
                    {doing(pl)} · {pl.town}
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}

function TownView({
  townKey,
  life,
  memory,
  admin,
  editable,
  onPick,
  onCongestion,
  onStreet,
}: {
  townKey: string;
  life: TownLife | undefined;
  memory: Memory;
  admin: boolean;
  editable: { key: string; editable: boolean }[];
  onPick: Props['onPick'];
  onCongestion: Props['onCongestion'];
  onStreet: Props['onStreet'];
}) {
  const [m, setM] = useState<TownMemory>(() => memory.of(townKey));
  const change = (patch: Partial<TownMemory>) => setM(memory.set(townKey, patch));
  const toggle = (id: string) => change({ open: m.open === id ? null : id });
  const counts = new Map(TABS.map((t) => [t.id, tabEntities(life, t.id).length]));
  const all = m.open && m.open !== CONGESTION && m.open !== CALENDAR ? tabEntities(life, m.open) : [];
  const listed = all.slice(0, m.shown);
  const lines = useBriefs(townKey, listed);
  const picked = useRef<HTMLLIElement>(null);
  useEffect(() => {
    picked.current?.scrollIntoView?.({ block: 'center' });
  }, []);
  const edit = admin ? editable.find((t) => townOnly(t.key) === townOnly(townKey)) : undefined;
  const editButton = edit && (
    <div className="edit-entry">
      <a className="btn btn-small" href={editorUrl(edit.key)} title="Change this town's roads, junctions and centre in a draft, then commit it (Manage's street editor)">
        Edit streets
      </a>
    </div>
  );
  if (!life)
    return (
      <>
        {editButton}
        <p className="sub line">Not running</p>
      </>
    );
  return (
    <div className="sections">
      {editButton}
      {life.calendar && life.calendar.length > 0 && (
        <Section title="Calendar" open={m.open === CALENDAR} onToggle={() => toggle(CALENDAR)}>
          <CalendarView life={life} />
        </Section>
      )}
      <Section title="Congestion" open={m.open === CONGESTION} onToggle={() => toggle(CONGESTION)}>
        <CongestionView townKey={townKey} ago={m.ago} onAgo={(ago) => change({ ago })} onCongestion={onCongestion} onStreet={onStreet} />
      </Section>
      {TABS.filter((t) => counts.get(t.id)! > 0 || t.id === m.open).map((t) => (
        <Section key={t.id} title={t.label} figs={counts.get(t.id)!} open={m.open === t.id} onToggle={() => toggle(t.id)}>
          <ul className="list">
            {listed.map((e) => {
              const id = `${e.of}|${e.slot}`;
              const on = m.picked === id;
              return (
                <li key={id} className={on ? 'sel' : ''} ref={on ? picked : undefined}>
                  <button
                    className="row line"
                    onClick={() => {
                      change({ picked: id });
                      onPick(townKey, e.of, e.slot);
                    }}
                    title={lines.get(id) ?? e.kind}
                  >
                    <span className="name">{lines.get(id) ?? e.kind}</span>
                  </button>
                </li>
              );
            })}
            {all.length === 0 && <li className="sub line">None out now</li>}
          </ul>
          {all.length > listed.length && (
            <button className="btn btn-small more" onClick={() => change({ shown: m.shown + PAGE })}>
              Show {Math.min(PAGE, all.length - listed.length)} more of {(all.length - listed.length).toLocaleString()}
            </button>
          )}
        </Section>
      ))}
    </div>
  );
}

function CalendarView({ life }: { life: TownLife }) {
  const days = life.calendar ?? [];
  const market = marketText(life);
  return (
    <div className="calendar">
      {market && (
        <p className="sub line">
          <strong>Market</strong> {market}
        </p>
      )}
      <ol className="list calendar-days">
        {days.map((d, i) => (
          <li key={d.day} className={`${d.weekend ? 'weekend' : ''} ${d.holiday ? 'holiday' : ''}`}>
            <span className="calendar-name">{i === 0 ? `Today, ${d.name}` : d.name}</span>
            <span className="sub">{d.events.length > 0 ? d.events.join(' · ') : d.weekend ? 'The weekend' : 'An ordinary day'}</span>
          </li>
        ))}
      </ol>
    </div>
  );
}

function Section({ title, figs, open, onToggle, children }: { title: string; figs?: number; open: boolean; onToggle: () => void; children: React.ReactNode }) {
  return (
    <section className={`sb-section ${open ? 'open' : ''}`}>
      <button className="sb-section-head" aria-expanded={open} onClick={onToggle}>
        <span className="sb-head-label">{title}</span>
        {figs !== undefined && <span className="sb-head-figs figs">{figs.toLocaleString()}</span>}
        <span className="sb-section-arrow" aria-hidden="true">
          ›
        </span>
      </button>
      {open && (
        <div className="sb-section-body" role="region" aria-label={title}>
          {children}
        </div>
      )}
    </section>
  );
}

const heard = new Map<string, string>();

/** The simulation's line on each listed record, asked for once each time the list is shown. */
function useBriefs(town: string, listed: { of: 'car' | 'person'; slot: number }[]): Map<string, string> {
  const [lines, setLines] = useState<Map<string, string>>(() => {
    const m = new Map<string, string>();
    for (const [k, line] of heard) if (k.startsWith(`${town}|`)) m.set(k.slice(town.length + 1), line);
    return m;
  });
  const asked = useRef(new Set<string>());
  const ids = listed.map((e) => `${e.of}|${e.slot}`).join(',');
  useEffect(() => {
    for (const e of listed) {
      const id = `${e.of}|${e.slot}`;
      if (asked.current.has(id)) continue;
      asked.current.add(id);
      void briefOn(town, e.of, e.slot).then((line) => {
        if (!line) return;
        heard.set(`${town}|${id}`, line);
        setLines((m) => new Map(m).set(id, line));
      });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [town, ids]);
  return lines;
}

function CongestionView({ townKey, ago, onAgo, onCongestion, onStreet }: { townKey: string; ago: number; onAgo: (ago: number) => void; onCongestion: Props['onCongestion']; onStreet: Props['onStreet'] }) {
  const [c, setC] = useState<Congestion | null>(null);
  useEffect(() => {
    let live = true;
    const ask = () => void congestionOf(townKey, ago).then((a) => live && setC(a), () => {});
    ask();
    const t = setInterval(ask, CONGESTION_MS);
    return () => {
      live = false;
      clearInterval(t);
    };
  }, [townKey, ago]);
  useEffect(() => {
    onCongestion(c && c.ago === ago ? c.town : null, c && c.ago === ago ? c.streets : null);
  }, [c, ago, onCongestion]);
  useEffect(() => () => onCongestion(null, null), [onCongestion]);
  if (!c) return <p className="sub line">Looking…</p>;
  const bars = holdBars(c.hours);
  const at = c.hours.length - 1 - ago;
  const hour = c.hours[at];
  const until = ago === 0 ? 'now' : (c.hours[at + 1]?.time ?? '');
  return (
    <div className="congestion">
      <div className="bars" role="group" aria-label="Hold-ups each hour">
        {bars.map((b, i) => (
          <button
            key={i}
            className={`bar ${i === at ? 'on' : ''}`}
            style={{ height: `${Math.max(2, Math.round(b * 28))}px` }}
            onClick={() => onAgo(c.hours.length - 1 - i)}
            title={`${c.hours[i].time}: ${heldText(c.hours[i].hold)} held up, ${c.hours[i].cars.toLocaleString()} cars`}
            aria-label={c.hours[i].time}
          />
        ))}
      </div>
      <input
        type="range"
        className="hour-slider"
        min={0}
        max={c.hours.length - 1}
        value={at}
        onChange={(e) => onAgo(c.hours.length - 1 - Number(e.target.value))}
        aria-label="Hour"
        aria-valuetext={hour ? `${hour.time} to ${until}` : ''}
      />
      {hour && (
        <p className="sub line">
          {hour.time}–{until} · {heldText(hour.hold)} held up · {hour.cars.toLocaleString()} cars
        </p>
      )}
      <h2 className="line">Most congested</h2>
      <ol className="list" aria-label="Most congested streets">
        {c.streets.map((s, n) => (
          <li key={s.road}>
            <button className="row" onClick={() => onStreet(townKey, s.points)} title={`${streetText(s)}: ${heldText(s.hold)} held up in all, ${heldText(s.mean)} a car`}>
              <span className="name wrap">
                {n + 1}. {streetName(s)}
                {streetBetween(s) && <span className="between">{streetBetween(s)}</span>}
              </span>
              <span className="figs">{heldText(s.hold)}</span>
            </button>
          </li>
        ))}
        {c.streets.length === 0 && <li className="sub line">Nobody held up</li>}
      </ol>
    </div>
  );
}

function KeyModal({ sim, layers, onLayers, hidden, onHidden, onClose }: { sim: SimNote | null; layers: Layers; onLayers: (l: Layers) => void; hidden: Set<string>; onHidden: (h: Set<string>) => void; onClose: () => void }) {
  const toggle = (id: string) => {
    const h = new Set(hidden);
    if (h.has(id)) h.delete(id);
    else h.add(id);
    onHidden(h);
  };
  useEffect(() => {
    const esc = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.preventDefault();
      onClose();
    };
    window.addEventListener('keydown', esc);
    return () => window.removeEventListener('keydown', esc);
  }, [onClose]);
  return (
    <div className="modal-back" onClick={onClose}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Key" onClick={(e) => e.stopPropagation()}>
        <header className="modal-head">
          <h2>Key</h2>
          <button className="icon-btn" onClick={onClose} aria-label="Close">
            ✕
          </button>
        </header>
        {sim && (
          <section className="warn">
            <h3>{sim.title}</h3>
            <p className="sub">{sim.body}</p>
          </section>
        )}
        <h3>Show on the map</h3>
        <ul className="layer-grid">
          {LAYERS.map((l) => (
            <li key={l.key}>
              <label className="check line" title={l.label}>
                <input type="checkbox" checked={layers[l.key]} onChange={(e) => onLayers({ ...layers, [l.key]: e.target.checked })} />
                {l.short}
              </label>
            </li>
          ))}
        </ul>
        <ul className="layer-grid">
          {ENTITY_KINDS.map((k) => (
            <li key={k.id}>
              <label className="check line" title={k.label}>
                <input type="checkbox" checked={!hidden.has(k.id)} onChange={() => toggle(k.id)} />
                {k.label}
              </label>
            </li>
          ))}
        </ul>
        <h3>Looking closer</h3>
        <p className="sub">
          Click a <b>town</b> for its congestion and everything out in it, a tab a sort. Click a <b>car</b> or <b>townsperson</b>, there or on the map, to follow it and see what it's doing and what it'll do next; a <b>building</b> for who's inside. The
          breadcrumbs at the top go back, as you left it. Right-click a spot to send one of your characters there. Zoom in to see street names, traffic lights and stop signs. <b>3D</b> (or shift-drag, or the middle button) tilts and turns
          the map so the town stands up.
        </p>
        {LAYERS.filter((l) => l.legend).map((l) => (
          <div key={l.key} className="key-row">
            <h3>{l.label}</h3>
            <span className="legend">
              {l.legend!.map((k) => (
                <span key={k.label}>
                  <i className={k.shape ?? ''} style={{ background: k.color }} /> {k.label}
                </span>
              ))}
            </span>
          </div>
        ))}
        <h3>On the map</h3>
        <ul className="sub key-list">
          <li>
            <b>Residents' cars</b>: the town's own, driven by those who live there
          </li>
          <li>
            <b>Commuters' cars</b>: driven in from out of town to work
          </li>
          <li>
            <b>Through traffic</b>: driving across town, gate to gate
          </li>
          <li>
            <b>Vans on their rounds</b>: deliveries, tradespeople, the post and taxis, day and night
          </li>
          <li>
            <b>Buses</b> on their routes, and <b>boats</b> on the water
          </li>
          <li>
            <b>Workers</b>, <b>students</b>, and those <b>out on errands</b> (at home in the day), on foot
          </li>
          <li>
            <b>Commuters on foot</b>, to and from their cars; anyone <b>out for a walk</b> is on a stroll that's part of their day
          </li>
        </ul>
        <h3>The rest</h3>
        <ul className="sub key-list">
          {LAYERS.filter((l) => !l.legend).map((l) => (
            <li key={l.key}>
              <b>{l.short}</b>: {l.label}
            </li>
          ))}
          <li>
            <b>Towns</b>: the people who live in each
          </li>
        </ul>
      </div>
    </div>
  );
}

interface SimNote {
  title: string;
  body: string;
}

export function simMissingNote(sim: boolean | undefined, running: boolean, asked: boolean): SimNote | null {
  if (running || (sim !== false && !asked)) return null;
  return sim === false
    ? {
        title: 'No town simulation on this server',
        body: "The cars, townsfolk, traffic lights, stop signs, who's in each building and what you click on all come from the server's town simulation (sim/, .NET 8), and this server hasn't got it. Install the .NET SDK (8 or newer: brew install --cask dotnet-sdk on a Mac), then start ./dev.sh again: it builds it.",
      }
    : {
        title: 'No town is running yet',
        body: "The server's town simulation hasn't started any towns, so there are no cars, townsfolk, lights or stop signs yet. A town takes a few seconds to start; if this stays, look for [sim] lines in the server's output.",
      };
}

function People({ label, people, count, town, onFocus }: { label: string; people: Named[]; count: number; town: string; onFocus: (t: FocusTarget) => void }) {
  if (count === 0) return null;
  return (
    <>
      <h3 className="day-head">
        {label} · {count}
      </h3>
      <ul className="list" aria-label={label}>
        {people.map((w) => (
          <li key={w.id}>
            <button className="row line" onClick={() => onFocus({ town, kind: 'person', id: w.id })} title={`${w.name} · ${kindWord(w.kind)}`}>
              <span className="name">{w.name}</span>
              <span className="sub">{kindWord(w.kind)}</span>
            </button>
          </li>
        ))}
        {count > people.length && <li className="sub line">{count - people.length} more</li>}
      </ul>
    </>
  );
}

function Building({ building: b, onFocus }: { building: BuildingLife; onFocus: (t: FocusTarget) => void }) {
  const hours = hoursText(b.hours);
  return (
    <section className="building" aria-label="Building">
      <header className="focus-head line">
        <h2 title={buildingTitle(b)}>{buildingTitle(b)}</h2>
        {b.named && (
          <span className="tag" title="Named by an admin">
            named
          </span>
        )}
      </header>
      {b.sign && (
        <p className="sign-chip line" aria-label="Its sign" title={`${b.sign.shape} board, ${b.sign.edge.toLowerCase()} edge, ${b.sign.mount === 'Fascia' ? 'over the front' : 'on a bracket'}, in ${b.sign.font}`}>
          <span className={`sign-board shape-${b.sign.shape.toLowerCase()}`} style={{ background: b.sign.board, color: b.sign.ink }}>
            {b.sign.words}
          </span>
          <span className="sub">{b.sign.slogan}</span>
        </p>
      )}
      <p className="sub line">{buildingFacts(b)}</p>
      {hours && <p className={`line ${b.hours?.open ? 'open' : 'shut'}`}>{hours}</p>}
      {b.display && b.display !== 'General' && <p className="sub line">In the window: {b.display.toLowerCase()}</p>}
      <People label="Works here" people={b.staff ?? []} count={b.staffCount ?? 0} town={b.town} onFocus={onFocus} />
      <People label="Lives here" people={b.residents ?? []} count={b.residentCount ?? 0} town={b.town} onFocus={onFocus} />
      <h3 className="day-head">{b.inside.length === 0 ? 'Nobody in' : `${b.inside.length}${b.inside.length >= 50 ? '+' : ''} inside`}</h3>
      <ul className="list" aria-label="Who's in the building">
        {describeInside(b).map((line, i) => (
          <li key={`${b.inside[i].id}`}>
            <button className="row line" onClick={() => onFocus({ town: b.town, kind: 'person', id: b.inside[i].id })} title={line}>
              <span className="name">{line}</span>
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}

function FocusView({
  f,
  note,
  town,
  following,
  onFollow,
  onFocus,
  onBuilding,
}: {
  f: EntityFocus | null;
  note: string | null;
  town: string;
  following: boolean;
  onFollow: (on: boolean) => void;
  onFocus: (t: FocusTarget) => void;
  onBuilding: (town: string, building: number) => void;
}) {
  if (!f) return <p className="sub line">{note ?? 'Looking…'}</p>;
  const what = f.kind === 'person' ? 'Person' : f.bus !== undefined && f.bus >= 0 ? 'Bus' : f.service ? (SERVICE_NAMES[f.service] ?? 'Vehicle') : f.van !== undefined && f.van >= 0 ? 'Van' : 'Car';
  const next = f.queue.filter((q) => !q.now).slice(0, NEXT);
  return (
    <section className="entity" aria-label="Following">
      <header className="focus-head line">
        <h2 title={f.who}>
          {f.kind === 'person' && f.name ? f.name : `${what} #${f.kind === 'car' && f.van !== undefined && f.van >= 0 ? f.van : f.id}`} · {town}
        </h2>
        <button className={`icon-btn ${following ? 'on' : ''}`} onClick={() => onFollow(!following)} aria-pressed={following} aria-label="Follow" title={following ? 'Following' : 'Follow'}>
          ◎
        </button>
        {f.kind === 'person' && f.car !== undefined && f.car >= 0 && (
          <button className="icon-btn" onClick={() => onFocus({ town: f.town, kind: 'car', id: f.car! })} aria-label="Their car" title="Their car">
            🚗
          </button>
        )}
        {f.kind === 'car' && f.owner !== undefined && f.owner >= 0 && (
          <button className="icon-btn" onClick={() => onFocus({ town: f.town, kind: 'person', id: f.owner! })} aria-label="Its driver" title="Its driver">
            👤
          </button>
        )}
      </header>
      {f.kind === 'car' && f.ownerName && <p className="sub line">{f.ownerName}'s car</p>}
      {f.kind === 'person' && f.household && <p className="sub line">{f.household}</p>}
      <p className="doing line" title={f.doing}>
        {f.doing}
      </p>
      {note && <p className="small bad line">{note}</p>}
      {f.kind === 'car' && (
        <ol className="queue">
          {next.map((item, i) => (
            <li key={i} className="line" title={item.what}>
              <span className="when">{untilText(item, f.clock)}</span>
              <span className="what">{item.what}</span>
            </li>
          ))}
          {next.length === 0 && <li className="sub line">Nothing next</li>}
        </ol>
      )}
      <DayList f={f} onBuilding={(b) => onBuilding(f.town, b)} />
    </section>
  );
}

function DayList({ f, onBuilding }: { f: EntityFocus; onBuilding: (building: number) => void }) {
  const lines = dayLines(f.day);
  if (lines.length === 0) return null;
  return (
    <>
      <h3 className="day-head">{f.kind === 'person' ? 'Their day' : "Its driver's day"}</h3>
      <ol className="queue day" aria-label="Their day">
        {lines.map((l, i) => (
          <Fragment key={i}>
            {(i === 0 || lines[i - 1].day !== l.day) && <li className="day-group">{l.day}</li>}
            <li className={`line ${l.status}`} title={l.note ? `${l.text} · ${l.note}` : l.text}>
              <span className="when">{l.when}</span>
              <span className="mark">{l.mark}</span>
              <span className="what">
                {l.building !== null ? (
                  <button className="link place" onClick={() => onBuilding(l.building!)} title="Open this building">
                    {l.text}
                  </button>
                ) : (
                  l.text
                )}
                {l.note && <span className="note"> · {l.note}</span>}
              </span>
            </li>
          </Fragment>
        ))}
      </ol>
    </>
  );
}

function Status({ status }: { status: FeedStatus }) {
  switch (status.state) {
    case 'live':
      return (
        <p className="status live" title="Live">
          <i />
        </p>
      );
    case 'connecting':
      return <p className="status line">Connecting…</p>;
    case 'retrying':
      return (
        <p className="status bad line" title={status.why}>
          Again in {Math.ceil(status.inMs / 1000)} s
        </p>
      );
    case 'refused':
      return (
        <p className="status bad line" title={status.why}>
          {status.why}
        </p>
      );
    case 'signedOut':
      return <p className="status bad line">Signed out</p>;
  }
}

// Porchlight in Three.js: sign in (the game's own session), then the county, live, with the panel beside it.
//
// The map draws itself every animation frame from the World (gl/view.ts) and never waits on React. React draws only
// the panel and the menus, a few times a second at most, from the same World. Every poll keeps to the docs' rates
// (concepts/architecture): the towns' life every 5 s, the lights in view every second (only close in), the one
// followed every second, the towns looked at said every half second (only when it changes).

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { briefOn, buildingLife, county, editableTowns, editorUrl, focusOn, inDesktopApp, isMock, mockBusy, me, signInUrl, signalsOf, townLife, townOnly, type CountyMap, type Me } from '../api.ts';
import { COUNTY, Memory, backTo, intoTown, onTo, onToBuilding, type Crumb } from '../crumbs.ts';
import { Feed, type FeedStatus } from '../feed/feed.ts';
import { DEFAULT_LAYERS, MapView, type Hover, type Layers } from '../gl/view.ts';
import { buildingTitle, isFocus, type BuildingLife, type CongestedStreet, type EntityFocus, type FocusTarget, type TownLife } from '../life.ts';
import { World } from '../world.ts';
import { backToApp, backToGame, embedded } from './embed.ts';
import { Panel } from './Panel.tsx';
import { PerfBadge } from './PerfBadge.tsx';
import { SpotMenu, type SpotClick } from './SpotMenu.tsx';
import { CharacterScreen, PlayHud } from './Play.tsx';
import { Game } from '../play/game.ts';
import { Controls } from '../play/controls.ts';
import type { Character } from '../play/account.ts';

type Phase = { state: 'loading' } | { state: 'signedOut' } | { state: 'error'; why: string } | { state: 'ready'; who: Me; map: CountyMap };

const LAYERS_KEY = 'porchlight.three.layers';
const HIDDEN_KEY = 'porchlight.three.hidden';
const LIFE_MS = 5_000;
const SIGNALS_MS = 1_000;
const FOCUS_MS = 1_000;
const NOBODY = "Nobody's there now (or the server isn't running that town).";

function saved<T>(key: string, fallback: T, read: (raw: string) => T): T {
  try {
    const raw = localStorage.getItem(key);
    return raw ? read(raw) : fallback;
  } catch {
    return fallback;
  }
}

function remember(key: string, value: unknown): void {
  try {
    localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // No storage (a private window): not remembered.
  }
}

export function App() {
  const [phase, setPhase] = useState<Phase>({ state: 'loading' });
  const load = useCallback(async () => {
    setPhase({ state: 'loading' });
    try {
      const who = await me();
      if (!who) return setPhase({ state: 'signedOut' });
      setPhase({ state: 'ready', who, map: await county() });
    } catch (err) {
      setPhase({ state: 'error', why: (err as Error).message });
    }
  }, []);
  useEffect(() => void load(), [load]);
  const signedOut = useCallback(() => setPhase({ state: 'signedOut' }), []);

  if (phase.state === 'loading') return <Card title="Porchlight">Loading the county…</Card>;
  if (phase.state === 'signedOut')
    return inDesktopApp() ? (
      <Card title="Porchlight">
        <p>Sign in in the game first, then open this from its sidebar again.</p>
      </Card>
    ) : (
      <Card title="Porchlight">
        <p>Sign in with the same account you play with to watch the county live.</p>
        <a className="btn btn-primary" href={signInUrl()}>
          Sign in
        </a>
      </Card>
    );
  if (phase.state === 'error')
    return (
      <Card title="Porchlight">
        <p>{phase.why}</p>
        <button className="btn" onClick={() => void load()}>
          Try again
        </button>
      </Card>
    );
  return <Live who={phase.who} map={phase.map} onSignedOut={signedOut} />;
}

/** The hover line, kept inside the map; on a touch screen (a tap's line, not a hover's) gone after a few seconds. */
function Tip({ hover, onGone }: { hover: Hover; onGone: () => void }) {
  const touch = useMemo(() => matchMedia('(hover: none)').matches, []);
  useEffect(() => {
    if (!touch) return;
    const t = setTimeout(onGone, 3500);
    return () => clearTimeout(t);
  }, [hover, touch, onGone]);
  const left = Math.max(8, Math.min(hover.x + 14, window.innerWidth - 300));
  return (
    <div className="tip" style={{ left, top: hover.y + 14 }}>
      {hover.text}
    </div>
  );
}

function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <main className="card-page">
      <section className="card">
        <h1>{title}</h1>
        {children}
      </section>
    </main>
  );
}

function Live({ who, map: firstMap, onSignedOut }: { who: Me; map: CountyMap; onSignedOut: () => void }) {
  const host = useRef<HTMLDivElement>(null);
  const world = useMemo(() => new World(), []);
  const [map, setMap] = useState(firstMap);
  const mapRef = useRef(firstMap);
  const [view, setView] = useState<MapView | null>(null);
  const [status, setStatus] = useState<FeedStatus>({ state: 'connecting' });
  const [layers, setLayers] = useState<Layers>(() => saved(LAYERS_KEY, DEFAULT_LAYERS, (raw) => ({ ...DEFAULT_LAYERS, ...(JSON.parse(raw) as Partial<Layers>) })));
  const [hidden, setHidden] = useState<Set<string>>(() => saved(HIDDEN_KEY, new Set<string>(), (raw) => new Set(JSON.parse(raw) as string[])));
  const [spot, setSpot] = useState<SpotClick | null>(null);
  const closeSpot = useCallback(() => setSpot(null), []);
  const [following, setFollowing] = useState<string | null>(null);
  const [hover, setHover] = useState<Hover | null>(null);
  const clearHover = useCallback(() => setHover(null), []);
  const [lives, setLives] = useState<Map<string, TownLife>>(new Map());
  const [livesAsked, setLivesAsked] = useState(false);
  const [building, setBuilding] = useState<BuildingLife | null>(null);
  const [target, setTarget] = useState<FocusTarget | null>(null);
  const [focus, setFocus] = useState<EntityFocus | null>(null);
  const [focusNote, setFocusNote] = useState<string | null>(null);
  const [followingFocus, setFollowingFocus] = useState(false);
  const [crumbs, setCrumbs] = useState<Crumb[]>([COUNTY]);
  const [tilted, setTilted] = useState(false);
  const [yaw, setYaw] = useState(0);
  const [choosing, setChoosing] = useState(false);
  const [play, setPlay] = useState<{ game: Game; controls: Controls } | null>(null);
  const [editable, setEditable] = useState<{ key: string; editable: boolean }[]>([]);
  const [editNote, setEditNote] = useState<string | null>(null);
  const memory = useMemo(() => new Memory(), []);
  const names = useRef(new Map<string, string>());
  const buildingNames = useRef(new Map<string, string>());
  const admin = !!who.admin;
  const clicks = useRef<{
    entity: (e: { key: string; kind: 'car' | 'person'; slot: number }) => void;
    building: (b: { key: string; i: number } | null, from?: 'entity' | Crumb[]) => void;
  }>({ entity: () => {}, building: () => {} });

  useEffect(() => {
    if (!admin) return;
    let live = true;
    void editableTowns().then((ts) => live && setEditable(ts.filter((t) => t.editable)));
    return () => {
      live = false;
    };
  }, [admin]);
  useEffect(() => {
    if (!editNote) return;
    const t = setTimeout(() => setEditNote(null), 3000);
    return () => clearTimeout(t);
  }, [editNote]);

  useEffect(() => {
    const v = new MapView(host.current!, world, mapRef.current);
    v.onSelect = (sid) => {
      setFollowing(null);
      v.follow(null);
      v.select(sid);
    };
    v.onFollowEnd = () => setFollowing(null);
    v.onFollowMoved = (sid) => setFollowing(sid);
    v.onFocusFollowEnd = () => setFollowingFocus(false);
    v.onEntity = (e) => clicks.current.entity(e);
    v.onBuilding = (b) => clicks.current.building(b);
    v.onContext = (c) => setSpot(c);
    v.onCamera = () => {
      setTilted(v.tilted);
      setYaw(v.yaw);
    };
    // Hovering a car or person: the map's own line at once, then the simulation's once it answers, if still there.
    let hovered = '';
    const briefs = new Map<string, { line: string | null; at: number }>();
    v.onHover = (h) => {
      if (!h) hovered = '';
      setHover((was) => (h && hovered && was?.key === hovered && was.text.includes('click for why') ? { ...was, x: h.x, y: h.y } : h));
    };
    v.onHoverEntity = (e) => {
      const k = e ? `${e.key}|${e.kind}|${e.slot}` : '';
      if (k === hovered) return;
      hovered = k;
      if (!e) return;
      const show = (line: string | null) => {
        if (hovered === k && line) setHover({ x: e.x, y: e.y, text: `${line} · click for why`, key: k });
      };
      const kept = briefs.get(k);
      if (kept && performance.now() - kept.at < 2000) return show(kept.line);
      void briefOn(e.key, e.kind, e.slot).then((line) => {
        briefs.set(k, { line, at: performance.now() });
        show(line);
      });
    };
    setView(v);
    // The perf test drives the camera (test/perf.mjs).
    if (isMock() || new URLSearchParams(location.search).has('debug')) (window as unknown as { __view: MapView }).__view = v;

    const feed = new Feed(
      world,
      (s) => {
        setStatus(s);
        if (s.state === 'signedOut') onSignedOut();
      },
      (key) => mapRef.current.towns.some((t) => t.key === key),
      isMock() ? { busy: mockBusy() } : null,
    );
    // A town in the feed the map hasn't got (made since, or rebuilt from a street edit): fetch the map again, once a
    // while at most.
    let refetching = 0;
    feed.onUnknownTown = () => {
      const now = Date.now();
      if (now - refetching < 15_000) return;
      refetching = now;
      void county()
        .then((m) => {
          mapRef.current = m;
          setMap(m);
          v.setMap(m);
        })
        .catch(() => {});
    };
    feed.start();
    const focusTimer = setInterval(() => feed.focus(v.townsInView()), 500);
    let stopped = false;
    const lifeOnce = async () => {
      const got = new Map<string, TownLife>();
      await Promise.all(
        mapRef.current.towns.map(async (t) => {
          const life = await townLife(t.key).catch(() => null);
          if (stopped || !life) return;
          got.set(t.key, life);
          v.setLife(t.key, life);
        }),
      );
      if (stopped) return;
      setLives(got);
      setLivesAsked(true);
    };
    void lifeOnce();
    const lifeTimer = setInterval(() => void lifeOnce(), LIFE_MS);
    const signalTimer = setInterval(() => {
      if (!v.showsSignals()) return;
      for (const key of v.townsInView()) void signalsOf(key, !v.hasStops(key)).then((s) => !stopped && v.setSignals(key, s)).catch(() => {});
    }, SIGNALS_MS);
    // Hidden, the page draws nothing; the feed keeps coming (cheap), so the map's current the moment it's back.
    const perfTimer = setInterval(() => ((window as unknown as { __perf: unknown }).__perf = { ...v.perf, feedMs: feed.lastApplyMs }), 1000);
    return () => {
      stopped = true;
      clearInterval(lifeTimer);
      clearInterval(signalTimer);
      clearInterval(focusTimer);
      clearInterval(perfTimer);
      feed.stop();
      v.dispose();
    };
  }, [world, onSignedOut]);

  useEffect(() => {
    if (!view) return;
    view.hidden = hidden;
    remember(HIDDEN_KEY, [...hidden]);
  }, [view, hidden]);
  useEffect(() => {
    if (!view) return;
    view.layers = layers;
    remember(LAYERS_KEY, layers);
  }, [view, layers]);

  // The one followed, asked about again every second.
  useEffect(() => {
    if (!target) return;
    let stopped = false;
    const once = async () => {
      const a = await focusOn(target.town, target.kind, 'id', target.id).catch(() => null);
      if (stopped) return;
      if (isFocus(a)) {
        if (a.kind === 'person' && a.name) names.current.set(`${a.town}|${a.id}`, a.name);
        if (a.kind === 'car' && a.ownerName && a.owner !== undefined && a.owner >= 0) names.current.set(`${a.town}|${a.owner}`, a.ownerName);
        for (const e of a.day?.entries ?? []) if (e.place?.name && e.place.building !== undefined) buildingNames.current.set(`${a.town}|${e.place.building}`, e.place.name);
        setFocus(a);
        setFocusNote(null);
      } else setFocusNote("Lost track of them: the server isn't running that town now.");
    };
    void once();
    const t = setInterval(() => void once(), FOCUS_MS);
    return () => {
      stopped = true;
      clearInterval(t);
    };
  }, [target]);

  useEffect(() => view?.setFocus(focus), [view, focus]);

  const closeFocus = useCallback(() => {
    setTarget(null);
    setFocus(null);
    setFocusNote(null);
    setFollowingFocus(false);
    view?.followFocus(false);
    view?.setFocus(null);
  }, [view]);

  const follow = useCallback(
    (sid: string | null) => {
      setFollowing(sid);
      if (sid) {
        setFollowingFocus(false);
        view?.followFocus(false);
      }
      view?.follow(sid);
    },
    [view],
  );

  const focusTo = useCallback(
    (t: FocusTarget, fresh = false) => {
      setCrumbs((c) => onTo(c, t, fresh));
      setBuilding(null);
      setFocus(null);
      setFocusNote(null);
      setTarget(t);
      setFollowing(null);
      view?.follow(null);
      setFollowingFocus(true);
      view?.followFocus(true);
    },
    [view],
  );

  const focusSlot = useCallback(
    (key: string, kind: 'car' | 'person', slot: number) => {
      void focusOn(key, kind, 'slot', slot)
        .catch(() => null)
        .then((a) => {
          if (!isFocus(a)) {
            setTarget(null);
            setFocus(null);
            setFocusNote(NOBODY);
            setFollowingFocus(false);
            view?.followFocus(false);
            return;
          }
          focusTo({ town: key, kind: a.kind, id: a.id });
        });
    },
    [focusTo, view],
  );

  clicks.current.entity = (e) => {
    void focusOn(e.key, e.kind, 'slot', e.slot)
      .catch(() => null)
      .then((a) => {
        if (!isFocus(a)) return setFocusNote(NOBODY);
        focusTo({ town: e.key, kind: a.kind, id: a.id }, true);
      });
  };
  clicks.current.building = (b, from) => {
    if (!b) return;
    closeFocus();
    setCrumbs((c) => (Array.isArray(from) ? from : onToBuilding(b.key, b.i, from ? c : undefined)));
    setBuilding(null);
    void buildingLife(b.key, b.i)
      .catch(() => null)
      .then((got) => {
        setBuilding(got);
        if (got) buildingNames.current.set(`${b.key}|${b.i}`, buildingTitle(got));
        else setFocusNote("Can't tell who's in it: the server's simulation isn't running that town.");
      });
  };

  const fitTown = useCallback(
    (key: string) => {
      const t = map.towns.find((x) => x.key === key);
      if (t) view?.fit(t.x0, t.y0, t.width, t.height);
    },
    [map, view],
  );

  const openTown = useCallback(
    (key: string) => {
      memory.town = key;
      closeFocus();
      setBuilding(null);
      setCrumbs(intoTown(key));
      follow(null);
      fitTown(key);
    },
    [memory, closeFocus, follow, fitTown],
  );

  const goCrumb = useCallback(
    (i: number) => {
      const stack = backTo(crumbs, i);
      const top = stack[stack.length - 1];
      setCrumbs(stack);
      if (top.at === 'entity') return focusTo(top.target);
      closeFocus();
      if (top.at === 'building') return clicks.current.building({ key: top.town, i: top.building }, stack);
      setBuilding(null);
      follow(null);
      if (top.at === 'town') fitTown(top.town);
      else view?.fitAll();
    },
    [crumbs, focusTo, closeFocus, follow, fitTown, view],
  );

  const followFocus = useCallback(
    (on: boolean) => {
      setFollowingFocus(on);
      if (on) setFollowing(null);
      view?.followFocus(on);
    },
    [view],
  );

  const congestion = useCallback((key: string | null, streets: CongestedStreet[] | null) => view?.setCongestion(key, streets), [view]);
  const street = useCallback(
    (key: string, points: number[]) => {
      follow(null);
      view?.fitStreet(key, points);
    },
    [view, follow],
  );
  const players = useCallback(() => world.players().filter((p) => p.seen), [world]);

  const startPlay = (c: Character, account: string) => {
    if (!view || !host.current) return;
    setChoosing(false);
    setSpot(null);
    setHover(null);
    closeFocus();
    follow(null);
    const game = new Game(map, world, c, account);
    view.setPlay(game);
    const controls = new Controls(host.current, game);
    game.start();
    // The perf test drives the game (test/perf.mjs).
    // For tests (and ?debug): the game, to drive and look at.
    if (isMock() || new URLSearchParams(location.search).has('debug')) (window as unknown as { __game: Game }).__game = game;
    setPlay({ game, controls });
  };

  const stopPlay = useCallback(() => {
    setPlay((p) => {
      if (!p) return null;
      p.controls.dispose();
      p.game.stop();
      view?.setPlay(null);
      view?.fitAll();
      return null;
    });
  }, [view]);

  useEffect(() => {
    if (!play) return;
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && stopPlay();
    window.addEventListener('keydown', esc);
    return () => window.removeEventListener('keydown', esc);
  }, [play, stopPlay]);
  useEffect(() => () => void (play && (play.controls.dispose(), play.game.stop())), [play]);

  const editHere = () => {
    const at = view?.lookingAt();
    if (!at) return setEditNote('Move the map over a town to edit its streets');
    const t = editable.find((x) => townOnly(x.key) === townOnly(at.key));
    if (!t) return setEditNote(`${map.towns.find((x) => x.key === at.key)?.name ?? 'That town'} can't be edited`);
    location.href = editorUrl(t.key, at);
  };

  return (
    <div className="app">
      <div className="map-wrap" ref={host}>
        {hover && <Tip hover={hover} onGone={clearHover} />}
        {spot && <SpotMenu at={spot} map={map} onClose={closeSpot} />}
        {play && <PlayHud game={play.game} controls={play.controls} world={world} map={map} onLeave={stopPlay} />}
        {choosing && <CharacterScreen onPlay={startPlay} onClose={() => setChoosing(false)} />}
        <div className="map-buttons" hidden={!!play}>
          <button className="btn btn-primary" onClick={() => setChoosing(true)} title="Play as one of your characters, in the county">
            ▶ Play
          </button>
          {!embedded && inDesktopApp() && (
            <button className="btn btn-primary" onClick={() => void backToApp()} title="Back to the Porchlight app (this stays open here)">
              ← Back to Porchlight
            </button>
          )}
          {embedded && (
            <button className="btn btn-primary" onClick={backToGame} title="Back to the game (Esc)">
              ← Back to the game
            </button>
          )}
          <button className="btn" onClick={() => goCrumb(0)} title="The whole county">
            Whole county
          </button>
          <button className={`btn ${tilted ? 'on' : ''}`} onClick={() => view?.setTilt(!tilted)} aria-pressed={tilted} title="Tilt the map to see the town standing up (or shift-drag to turn and tilt it)">
            3D
          </button>
          {admin && (
            <button className="btn" onClick={editHere} title="Edit the streets of the town in the middle of the map, zoomed in where you're looking (in Manage's street editor)">
              Edit
            </button>
          )}
          {editNote && <p className="map-note">{editNote}</p>}
        </div>
        {view && <PerfBadge view={view} />}
        <div className="map-zoom" role="group" aria-label="Zoom and turn" hidden={!!play}>
          <button className="btn" onClick={() => view?.zoomBy(2)} aria-label="Zoom in" title="Zoom in">
            +
          </button>
          <button className="btn" onClick={() => view?.zoomBy(0.5)} aria-label="Zoom out" title="Zoom out">
            −
          </button>
          {(tilted || Math.abs(yaw) > 0.01) && (
            <button className="btn compass" onClick={() => view?.northUp()} aria-label="North up, flat" title="North up, flat">
              <span style={{ transform: `rotate(${yaw}rad)` }}>▲</span>
            </button>
          )}
        </div>
      </div>
      {!play && <Panel
        personName={(town, id) => names.current.get(`${town}|${id}`)}
        buildingName={(town, i) => buildingNames.current.get(`${town}|${i}`)}
        onBuilding={(town, i) => clicks.current.building({ key: town, i }, 'entity')}
        admin={admin}
        editable={editable}
        map={map}
        status={status}
        layers={layers}
        onLayers={setLayers}
        hidden={hidden}
        onHidden={setHidden}
        lives={lives}
        livesAsked={livesAsked}
        crumbs={crumbs}
        memory={memory}
        onCrumb={goCrumb}
        onTown={openTown}
        onPick={focusSlot}
        onFocus={focusTo}
        building={building}
        focus={focus}
        focusNote={focusNote}
        followingFocus={followingFocus}
        onFollowFocus={followFocus}
        onCongestion={congestion}
        onStreet={street}
        players={players}
        following={following}
        onFollow={follow}
      />}
    </div>
  );
}

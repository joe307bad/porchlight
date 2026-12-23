// Playing, as the game has it: choose a character (or make one, with a name and a look, and give them a home town),
// then play them in the county, with buttons for what can be done there and then.

import { useCallback, useEffect, useState } from 'react';
import { LOOKS, characters, lookOf, makeCharacter, moveTo, towns, type Character, type TownChoice } from '../play/account.ts';
import type { Controls } from '../play/controls.ts';
import type { Game, Hud } from '../play/game.ts';
import type { CountyMap } from '../api.ts';
import type { World } from '../world.ts';
import { BigMap, MiniMap } from './PlayMap.tsx';

export function CharacterScreen({ onPlay, onClose }: { onPlay: (c: Character, account: string) => void; onClose: () => void }) {
  const [list, setList] = useState<Character[] | null>(null);
  const [account, setAccount] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [making, setMaking] = useState(false);
  const [homeFor, setHomeFor] = useState<Character | null>(null);

  const load = useCallback(async () => {
    setError(null);
    try {
      const [cs, ts] = await Promise.all([characters(), towns()]);
      setList(cs);
      setAccount(ts.account);
      if (cs.length === 0) setMaking(true);
    } catch (err) {
      setError((err as Error).message);
    }
  }, []);
  useEffect(() => void load(), [load]);

  const pick = (c: Character) => {
    if (c.inUse) return setError(`${c.name} is being played on another device.`);
    if (!c.home) return setHomeFor(c);
    onPlay(c, account);
  };

  return (
    <div className="play-screen" role="dialog" aria-modal="true" aria-label="Choose a character">
      <div className="play-card">
        <header className="modal-head">
          <h2>{homeFor ? `Where does ${homeFor.name} live?` : making ? 'A new character' : 'Who are you playing?'}</h2>
          <button className="icon-btn" onClick={onClose} aria-label="Back to the map">
            ✕
          </button>
        </header>
        {error && <p className="bad line">{error}</p>}
        {homeFor ? (
          <TownPicker
            onPick={async (t) => {
              try {
                await moveTo(homeFor.id, t.id);
                const cs = await characters();
                setList(cs);
                const c = cs.find((x) => x.id === homeFor.id);
                setHomeFor(null);
                if (c?.home) onPlay(c, account);
              } catch (err) {
                setError((err as Error).message);
              }
            }}
          />
        ) : making ? (
          <NewCharacter
            onCancel={list && list.length > 0 ? () => setMaking(false) : undefined}
            onMade={(c) => {
              setMaking(false);
              setList((l) => [...(l ?? []), c]);
              setHomeFor(c);
            }}
            onError={setError}
          />
        ) : list === null ? (
          <p className="sub">Looking…</p>
        ) : (
          <>
            <ul className="char-list">
              {list.map((c) => {
                const look = lookOf(c.look);
                return (
                  <li key={c.id}>
                    <button className="char" onClick={() => pick(c)} disabled={c.inUse}>
                      <Figure coat={look.coat} skin={look.skin} />
                      <span className="char-name">{c.name}</span>
                      <span className="sub">{c.inUse ? 'Playing on another device' : c.home ? `Lives in ${c.home.townName}` : 'No home yet'}</span>
                    </button>
                  </li>
                );
              })}
            </ul>
            <button className="btn" onClick={() => setMaking(true)}>
              + New character
            </button>
          </>
        )}
      </div>
    </div>
  );
}

function Figure({ coat, skin }: { coat: string; skin: string }) {
  return (
    <svg className="figure" viewBox="0 0 40 52" aria-hidden="true">
      <circle cx="20" cy="13" r="9" fill={skin} />
      <rect x="11" y="6" width="18" height="5" rx="2" fill={coat} />
      <path d="M8 50 Q8 25 20 25 Q32 25 32 50 Z" fill={coat} />
    </svg>
  );
}

function NewCharacter({ onMade, onCancel, onError }: { onMade: (c: Character) => void; onCancel?: () => void; onError: (e: string) => void }) {
  const [name, setName] = useState('');
  const [look, setLook] = useState(LOOKS[0].id);
  const [busy, setBusy] = useState(false);
  const make = async () => {
    const n = name.trim();
    if (!n || n.length > 20) return onError('A name is 1 to 20 characters.');
    setBusy(true);
    try {
      onMade(await makeCharacter(n, look));
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <form
      className="new-char"
      onSubmit={(e) => {
        e.preventDefault();
        void make();
      }}
    >
      <label className="line">
        Name <input value={name} onChange={(e) => setName(e.target.value)} maxLength={20} autoFocus placeholder="Their name" />
      </label>
      <ul className="look-grid" role="radiogroup" aria-label="Their look">
        {LOOKS.map((l, i) => (
          <li key={l.id}>
            <button type="button" role="radio" aria-checked={look === l.id} className={`look ${look === l.id ? 'on' : ''}`} onClick={() => setLook(l.id)} title={`Look ${i + 1}`}>
              <Figure coat={l.coat} skin={l.skin} />
            </button>
          </li>
        ))}
      </ul>
      <div className="row-buttons">
        {onCancel && (
          <button type="button" className="btn" onClick={onCancel}>
            Back
          </button>
        )}
        <button className="btn btn-primary" disabled={busy}>
          Make them
        </button>
      </div>
    </form>
  );
}

function TownPicker({ onPick }: { onPick: (t: TownChoice) => void }) {
  const [list, setList] = useState<TownChoice[] | null>(null);
  useEffect(() => void towns().then((t) => setList(t.towns), () => setList([])), []);
  if (!list) return <p className="sub">Looking…</p>;
  return (
    <ul className="list">
      {list.map((t) => (
        <li key={t.id}>
          <button className="row line" onClick={() => onPick(t)}>
            <span className="name">{t.name}</span>
            <span className="figs">{t.playing > 0 ? `${t.playing} playing` : ''}</span>
          </button>
        </li>
      ))}
    </ul>
  );
}

/** Over the map while playing: where, how fast, and the buttons for what can be done now. */
export function PlayHud({ game, controls, world, map, onLeave }: { game: Game; controls: Controls | null; world: World; map: CountyMap; onLeave: () => void }) {
  const [hud, setHud] = useState<Hud>(game.hudNow);
  const [mapOpen, setMapOpen] = useState(false);
  const closeMap = useCallback(() => setMapOpen(false), []);
  const touch = matchMedia('(pointer: coarse)').matches;
  useEffect(() => {
    const key = (e: KeyboardEvent) => {
      if (e.code === 'KeyM' && !e.repeat && !(e.target as HTMLElement).closest?.('input, textarea')) setMapOpen(true);
    };
    window.addEventListener('keydown', key);
    return () => window.removeEventListener('keydown', key);
  }, []);
  useEffect(() => {
    const t = setInterval(() => setHud(game.hudNow), 200);
    return () => clearInterval(t);
  }, [game]);
  const holdable = (what: 'sprint' | 'jump') => ({
    onPointerDown: (e: React.PointerEvent) => {
      e.currentTarget.setPointerCapture(e.pointerId);
      controls?.hold(what, true);
    },
    onPointerUp: () => controls?.hold(what, false),
    onPointerCancel: () => controls?.hold(what, false),
  });
  const driving = hud.mode === 'car';
  const s = hud.status;
  return (
    <div className="play-hud">
      <div className="play-top">
        <button className="btn" onClick={onLeave} title="Stop playing, back to the map (Esc)">
          ← Map
        </button>
        <span className="play-where line">
          {s.state === 'joining' ? `Going to ${s.town || 'town'}…` : s.state === 'lost' ? s.why : hud.town}
        </span>
        {s.state === 'lost' && s.again && (
          <button className="btn btn-primary" onClick={() => game.retry()}>
            Try again
          </button>
        )}
        {(driving || hud.mode === 'train' || hud.mode === 'passenger') && <span className="play-speed">{hud.kmh} km/h</span>}
      </div>
      {hud.directions && (
        <div className="play-directions" role="status" aria-label="Directions to your waypoint">
          <span className="dir-icon" aria-hidden="true">
            {hud.directions.icon}
          </span>
          <span className="dir-body">
            <span className="dir-text">{hud.directions.text}</span>
            <span className="sub">
              {hud.directions.in ? `in ${hud.directions.in} · ` : ''}
              {hud.directions.left} to go{hud.directions.then ? ` · then ${hud.directions.then.replace(/^./, (c) => c.toLowerCase())}` : ''}
            </span>
          </span>
          <button className="icon-btn" onClick={() => game.clearWaypoint()} aria-label="Clear the waypoint" title="Clear the waypoint">
            ×
          </button>
        </div>
      )}
      {hud.notice && <p className={`play-notice ${hud.directions ? 'low' : ''}`}>{hud.notice}</p>}
      {!game.ready && s.state !== 'lost' && <p className="play-notice">Finding your feet…</p>}
      <div className="play-buttons">
        {hud.car && (
          <button className="btn play-btn" onClick={() => game.action('car')} title="G">
            {hud.car === 'out' ? 'Get out' : hud.car === 'ride' ? 'Ride along' : 'Drive'}
            {!touch && <kbd>G</kbd>}
          </button>
        )}
        {hud.train && (
          <button className={`btn play-btn ${hud.train === 'locked' ? 'muted' : ''}`} onClick={() => game.action('train')} title="T">
            {hud.train === 'off' ? 'Get off' : hud.train === 'locked' ? 'Needs All aboard' : 'Board'}
            {!touch && <kbd>T</kbd>}
          </button>
        )}
        {(touch || driving) && hud.mode !== 'train' && hud.mode !== 'passenger' && (
          <>
            <button className="btn play-btn round" {...holdable('sprint')} aria-label={driving ? 'Boost' : 'Sprint'}>
              {driving ? 'Boost' : 'Run'}
            </button>
            <button className="btn play-btn round big" {...holdable('jump')} aria-label={driving ? 'Brake' : 'Jump'}>
              {driving ? 'Brake' : 'Jump'}
            </button>
          </>
        )}
      </div>
      {!mapOpen && <MiniMap game={game} world={world} map={map} onOpen={() => setMapOpen(true)} />}
      {mapOpen && <BigMap game={game} world={world} map={map} onClose={closeMap} />}
      {!touch && <p className="play-keys">WASD move · Shift run · Space jump · G car · T train · M map (click it for directions) · drag to look · wheel to zoom · Esc leave</p>}
    </div>
  );
}

// The street editor (docs/street-editor.md §6): one town, full screen. The map's on the left (canvas.ts),
// a few tools along its top, and the panel on the right (under the map on a phone): Regenerate and what to
// put in the blocks picked, what the draft changes, the town's figures, a day run on it, and Commit. Click
// blocks on the map to pick them (shift-drag, or Box, for many), tick what's wanted, and Regenerate: that's a
// region added to the skeleton with a fresh salt, and the draft re-planned. The worker sorts out the angles
// and spacing itself, so there's nothing to fix by hand. Its answer carries the skeleton as it planned it,
// which the draft takes, and the new blocks in the same place are picked again, so Regenerate again re-rolls
// them. The bullseye is downtown. The draft saves itself a second after each change, with its undo.

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import * as api from './api.ts';
import { DEFAULT_EDIT_LAYERS, EditRenderer, type EditLayers, type EditTool, type RoadDraft } from './canvas.ts';
import { addBlocks, addRegion, addStreet, buildingAt, editRoad, junctionAt, junctionNotes, canCommit, changeCount, CONTROLS, cornersOf, mainsOf, moveDowntown, NO_WANT, normalize, noteOf, pickRoad, rebase, removeRoad, reselect, roadShape, sameHeading, sameSkeleton, setBuilding, setJunction, setStreet, toggleBlock, toggleSlip, type RoadEdit, type RoadShape } from './skeleton.ts';
import type { Changes, CommitAnswer, Commands, Control, Day, DayProgress, EverydayKind, Pt, Skeleton, Town, TownBuilding, TownJunction, Want } from './types.ts';
import { SHOP_TRADES } from './trades.ts';

const UNDO_CAP = 100;
const SAVE_MS = 1000;
const LAYERS_KEY = 'porchlight.manage.edit.layers';

type Step = { label: string; skeleton: Skeleton };

const WANTS: { id: keyof Want; label: string }[] = [
  { id: 'roundabout', label: 'Roundabout' },
  { id: 'park', label: 'Park' },
  { id: 'school', label: 'School' },
  { id: 'shops', label: 'Shops' },
  { id: 'houses', label: 'Houses' },
];

function savedLayers(): EditLayers {
  try {
    const raw = localStorage.getItem(LAYERS_KEY);
    return raw ? { ...DEFAULT_EDIT_LAYERS, ...(JSON.parse(raw) as Partial<EditLayers>) } : DEFAULT_EDIT_LAYERS;
  } catch {
    return DEFAULT_EDIT_LAYERS;
  }
}

export function EditScreen({ townKey, at, onBack }: { townKey: string; at?: [number, number]; onBack: () => void }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [renderer, setRenderer] = useState<EditRenderer | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  // The draft: its skeleton, the revision it's from (and that revision's skeleton), and undo.
  const [skel, setSkel] = useState<Skeleton>(() => normalize(null));
  const [baseRev, setBaseRev] = useState(0);
  const [base, setBase] = useState<Skeleton>(() => normalize(null));
  const [undo, setUndo] = useState<Step[]>([]);
  const [redo, setRedo] = useState<Step[]>([]);
  const [stale, setStale] = useState<{ rev: number; skeleton: Skeleton } | null>(null);
  const [clashes, setClashes] = useState<string[] | null>(null);
  // The latest answer.
  const [town, setTown] = useState<Town | null>(null);
  const [changes, setChanges] = useState<Changes | null>(null);
  const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
  const [planError, setPlanError] = useState<string | null>(null);
  const [planMs, setPlanMs] = useState<number | null>(null);
  const [pending, setPending] = useState(false);
  const [live, setLive] = useState<Town | null>(null);
  // The screen.
  const [selection, setSelection] = useState<Pt[][]>([]);
  const [want, setWant] = useState<Want>(NO_WANT);
  const [boxMode, setBoxMode] = useState(false);
  const [layers, setLayers] = useState<EditLayers>(savedLayers);
  const [layersOpen, setLayersOpen] = useState(false);
  const [saved, setSaved] = useState<'saved' | 'saving' | 'unsaved' | 'failed'>('saved');
  const [panelOpen, setPanelOpen] = useState(true);
  const [day, setDay] = useState<{ draft: Day; live: Day } | null>(null);
  const [dayBusy, setDayBusy] = useState(false);
  const [dayError, setDayError] = useState<string | null>(null);
  /** How the day under way is going (the loader), and which of its worst junctions is picked (red on the map). */
  const [dayProgress, setDayProgress] = useState<DayProgress | null>(null);
  const [dayPicked, setDayPicked] = useState<number | null>(null);
  const [committing, setCommitting] = useState(false);
  // What a click on the map does, and what's picked with it.
  const [tool, setTool] = useState<EditTool>('blocks');
  const [pickedJunction, setPickedJunction] = useState<number | null>(null);
  const [pickedBuilding, setPickedBuilding] = useState<number | null>(null);
  /** The road being drawn, and which of the skeleton's streets it is once both ends are down (null: not yet). */
  const [road, setRoad] = useState<RoadDraft | null>(null);
  const [roadStreet, setRoadStreet] = useState<number | null>(null);
  const roadStreetRef = useRef(roadStreet);
  roadStreetRef.current = roadStreet;
  /** An existing road picked to change (null: drawing a new one), and where its change is held now. */
  const [roadEdit, setRoadEdit] = useState<RoadEdit | null>(null);
  const roadEditRef = useRef<RoadEdit | null>(null);
  const editing = (e: RoadEdit | null) => {
    roadEditRef.current = e;
    setRoadEdit(e);
  };

  const seq = useRef(0);
  const skelRef = useRef(skel);
  skelRef.current = skel;
  const townRef = useRef(town);
  townRef.current = town;
  const dirty = useRef(false);

  // --- Re-planning -------------------------------------------------------------------------------

  const replan = useCallback(
    (s: Skeleton) => {
      const mine = ++seq.current;
      setPending(true);
      void api
        .plan(townKey, s, mine)
        .then((a) => {
          if (mine !== seq.current) return; // A newer one's on its way.
          setPending(false);
          if (!a.ok || !a.town) {
            setPlanError(a.error ?? "The draft couldn't be planned.");
            return;
          }
          // The skeleton as it was planned (a salt moved on, a region dropped) takes the place of the one
          // asked for, in the same undo step.
          const planned = a.skeleton ? normalize(a.skeleton) : s;
          if (a.skeleton && !sameSkeleton(planned, skelRef.current)) {
            setSkel(planned);
            skelRef.current = planned;
            dirty.current = true;
            setSaved('unsaved');
          }
          const t = a.town;
          setPlanError(null);
          setTown(t);
          // The blocks have been planned again: pick the new ones in the same place.
          setSelection((sel) => reselect(t.blocks, sel));
          setChanges(a.changes ?? null);
          setNote(noteOf(a, planned));
          setPlanMs(a.ms ?? null);
        })
        .catch((e: Error) => {
          if (mine !== seq.current) return;
          setPending(false);
          setPlanError(e.message);
        });
    },
    [townKey],
  );

  // --- Loading -----------------------------------------------------------------------------------

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const d = await api.loadDraft(townKey);
      const current = d.current.skeleton ?? normalize(null);
      const c = d.commands;
      setSkel(d.skeleton);
      skelRef.current = d.skeleton;
      setBaseRev(d.baseRev);
      setBase(c?.base ? normalize(c.base) : d.baseRev === d.current.rev ? current : d.skeleton);
      setUndo(c?.undo ?? []);
      setRedo(c?.redo ?? []);
      setStale(d.stale ? { rev: d.current.rev, skeleton: current } : null);
      setClashes(null);
      setDay(null);
      setSelection([]);
      setNote(null);
      dirty.current = false;
      setSaved('saved');
      setLoaded(true);
      replan(d.skeleton);
      void api.liveTown(townKey, current).then(setLive);
    } catch (e) {
      setLoadError((e as Error).message);
    }
  }, [townKey, replan]);

  useEffect(() => {
    void load();
  }, [load]);

  // --- The map -----------------------------------------------------------------------------------

  useEffect(() => {
    const r = new EditRenderer(canvas.current!);
    r.startAt = at ?? null;
    setRenderer(r);
    // The mock's for trying it out and for headless tests, which find things on the map through it.
    if (api.isMock()) (window as unknown as { editRenderer: EditRenderer }).editRenderer = r;
    return () => r.dispose();
  }, []);

  /** A change to the draft: undoable, planned and saved. */
  const change = useCallback(
    (next: Skeleton, label: string) => {
      const was = skelRef.current;
      if (sameSkeleton(was, next)) return;
      setUndo((u) => [...u, { label, skeleton: was }].slice(-UNDO_CAP));
      setRedo([]);
      setSkel(next);
      skelRef.current = next;
      dirty.current = true;
      setSaved('unsaved');
      replan(next);
    },
    [replan],
  );

  /** The road drawn, or the existing one being changed, laid as its draft has it now (and planned again). */
  const applyRoad = useCallback(
    (r: RoadDraft) => {
      if (!r.to) return;
      // Kept on the map, a tile in (a handle dragged off its edge, or a corner squared off past it), as the town keeps it.
      const t = townRef.current;
      const inside = (p: Pt): Pt => (t ? [Math.min(t.width - 1, Math.max(1, p[0])), Math.min(t.height - 1, Math.max(1, p[1]))] : p);
      const pts = roadShape(r.from, r.to, r.handle, r.shape ?? 'curve', r.kind ?? 'street').map((p, i, all) => (r.kind === 'main' && (i === 0 || i === all.length - 1) ? p : inside(p)));
      const how = !r.handle ? 'Straighten' : r.shape === 'right' ? 'Square off' : r.shape === 'corner' ? 'Turn a corner in' : 'Bend';
      const edit = roadEditRef.current;
      if (edit) {
        const out = editRoad(skelRef.current, edit, pts, mainsOf(townRef.current?.roads ?? []));
        editing(out.edit);
        change(out.skel, `${how} ${edit.name || 'the road'}`);
        return;
      }
      const i = roadStreetRef.current;
      if (i === null) {
        const next = addStreet(skelRef.current, pts);
        change(next, 'Draw a road');
        setRoadStreet((next.streets?.length ?? 1) - 1);
      } else change(setStreet(skelRef.current, i, pts), `${how} the road`);
    },
    [change],
  );

  // The tools: a junction or building clicked is picked; a road's second end puts it in the draft, and letting
  // its handle go bends it there (each re-planned at once, the buildings round it made again).
  useEffect(() => {
    if (!renderer) return;
    renderer.tool = tool;
    renderer.onJunction = (node) => setPickedJunction(node);
    renderer.onBuilding = (id) => setPickedBuilding(id);
    renderer.onRoad = (r) => {
      setRoad(r);
      if (!r || !r.to) {
        setRoadStreet(null);
        editing(null);
        return;
      }
      applyRoad(r);
    };
    renderer.onPickRoad = (picked) => {
      const { edit, handle } = pickRoad(skelRef.current, picked);
      editing(edit);
      setRoadStreet(null);
      const d: RoadDraft = { from: edit.from, to: edit.to, handle, shape: 'curve', kind: edit.kind, was: edit.pts };
      renderer.setRoad(d);
      setRoad(d);
    };
  }, [renderer, tool, change, applyRoad]);
  useEffect(() => {
    if (!renderer) return;
    renderer.pickedJunction = tool === 'junctions' ? pickedJunction : null;
    renderer.pickedBuilding = tool === 'buildings' ? pickedBuilding : null;
    if (tool !== 'road') renderer.setRoad(null);
    renderer.redraw();
  }, [renderer, tool, pickedJunction, pickedBuilding]);
  const pickTool = (t: EditTool) => {
    setTool(t);
    setRoad(null);
    setRoadStreet(null);
    editing(null);
    if (t !== 'blocks') setSelection([]);
  };

  useEffect(() => {
    if (!renderer) return;
    renderer.onToggle = (poly) => setSelection((sel) => toggleBlock(sel, poly));
    renderer.onBox = (polys) => setSelection((sel) => addBlocks(sel, polys));
    renderer.onDowntown = (at) => change(moveDowntown(skelRef.current, at, townRef.current), 'Move downtown');
  }, [renderer, change]);

  useEffect(() => {
    renderer?.setTown(town);
  }, [renderer, town]);
  useEffect(() => {
    if (renderer) {
      renderer.live = live;
      renderer.redraw();
    }
  }, [renderer, live]);
  useEffect(() => {
    if (!renderer) return;
    renderer.pending = pending;
    renderer.downtown = skel.center ?? null;
    renderer.redraw();
  }, [renderer, pending, skel.center, changes]);
  useEffect(() => {
    renderer?.setSelection(selection);
  }, [renderer, selection]);
  useEffect(() => {
    if (!renderer) return;
    renderer.boxMode = boxMode;
  }, [renderer, boxMode]);
  useEffect(() => {
    if (!renderer) return;
    renderer.layers = layers;
    renderer.redraw();
    try {
      localStorage.setItem(LAYERS_KEY, JSON.stringify(layers));
    } catch {
      // Not remembered.
    }
  }, [renderer, layers]);

  // --- Regenerating ------------------------------------------------------------------------------

  const regenerate = useCallback(() => {
    if (!selection.length) return;
    const n = selection.length;
    change(addRegion(skelRef.current, selection, want), `Regenerate ${n} block${n === 1 ? '' : 's'}`);
  }, [selection, want, change]);

  // --- Saving ------------------------------------------------------------------------------------

  const commands = useMemo<Commands>(() => ({ base, undo, redo }), [base, undo, redo]);
  const save = useCallback(async () => {
    if (!dirty.current) return;
    dirty.current = false;
    setSaved('saving');
    try {
      await api.saveDraft(townKey, baseRev, skelRef.current, commands);
      setSaved((s) => (s === 'saving' ? 'saved' : s));
    } catch {
      dirty.current = true;
      setSaved('failed');
    }
  }, [townKey, baseRev, commands]);
  useEffect(() => {
    if (saved !== 'unsaved') return;
    const t = setTimeout(() => void save(), SAVE_MS);
    return () => clearTimeout(t);
  }, [skel, saved, save]);

  const back = useCallback(() => {
    void save().finally(onBack);
  }, [save, onBack]);

  // --- Undo --------------------------------------------------------------------------------------

  const doUndo = useCallback(() => {
    if (!undo.length) return;
    const step = undo[undo.length - 1];
    setUndo(undo.slice(0, -1));
    setRedo([...redo, { label: step.label, skeleton: skelRef.current }]);
    setSkel(step.skeleton);
    skelRef.current = step.skeleton;
    dirty.current = true;
    setSaved('unsaved');
    replan(step.skeleton);
  }, [undo, redo, replan]);
  const doRedo = useCallback(() => {
    if (!redo.length) return;
    const step = redo[redo.length - 1];
    setRedo(redo.slice(0, -1));
    setUndo([...undo, { label: step.label, skeleton: skelRef.current }]);
    setSkel(step.skeleton);
    skelRef.current = step.skeleton;
    dirty.current = true;
    setSaved('unsaved');
    replan(step.skeleton);
  }, [undo, redo, replan]);

  // --- Keys --------------------------------------------------------------------------------------

  useEffect(() => {
    const key = (e: KeyboardEvent) => {
      const el = e.target as HTMLElement | null;
      if (el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' || el.tagName === 'SELECT')) return;
      const mod = e.ctrlKey || e.metaKey;
      if (mod && e.key.toLowerCase() === 'z') {
        e.preventDefault();
        if (e.shiftKey) doRedo();
        else doUndo();
      } else if (mod && e.key.toLowerCase() === 'y') {
        e.preventDefault();
        doRedo();
      } else if (mod) return;
      else if (e.key === 'Escape') {
        renderer?.cancel();
        setSelection([]);
      } else if (e.key === 'b' || e.key === 'B') setBoxMode((b) => !b);
    };
    window.addEventListener('keydown', key);
    return () => window.removeEventListener('keydown', key);
  }, [doUndo, doRedo, renderer]);

  // --- Stale drafts ------------------------------------------------------------------------------

  const doRebase = () => {
    if (!stale) return;
    const r = rebase(base, skelRef.current, stale.skeleton);
    setBase(stale.skeleton);
    setBaseRev(stale.rev);
    setUndo([]);
    setRedo([]);
    setSkel(r.skeleton);
    skelRef.current = r.skeleton;
    setStale(null);
    setClashes(r.clashes);
    dirty.current = true;
    setSaved('unsaved');
    replan(r.skeleton);
    void api.liveTown(townKey, stale.skeleton).then(setLive);
  };
  const doDiscard = async () => {
    if (!confirm('Throw this draft away and start again from the town as it is now?')) return;
    await api.discardDraft(townKey).catch(() => {});
    await load();
  };

  // --- A day -------------------------------------------------------------------------------------

  const runDay = async () => {
    setDayBusy(true);
    setDayError(null);
    setDayProgress(null);
    setDayPicked(null);
    try {
      setDay(await api.runDay(townKey, skelRef.current));
    } catch (e) {
      setDayError((e as Error).message);
    } finally {
      setDayBusy(false);
      setDayProgress(null);
    }
  };
  const clearDay = () => {
    setDay(null);
    setDayPicked(null);
    setDayError(null);
  };
  // While a day runs: how it's going, asked every half second.
  useEffect(() => {
    if (!dayBusy) return;
    let stopped = false;
    const ask = () =>
      void api
        .dayProgress(townKey)
        .then((p) => !stopped && p.running && setDayProgress(p))
        .catch(() => {});
    ask();
    const timer = setInterval(ask, 500);
    return () => {
      stopped = true;
      clearInterval(timer);
    };
  }, [dayBusy, townKey]);
  // The results on the map, red; cleared, gone.
  useEffect(() => {
    renderer?.setResults(day?.draft.worst ?? [], dayPicked);
  }, [renderer, day, dayPicked]);

  const goTo = (p: Pt | null) => {
    if (p) renderer?.goTo(p, 10);
    if (window.matchMedia?.('(max-width: 720px)').matches) setPanelOpen(false);
  };

  if (loadError)
    return (
      <main className="card-page">
        <section className="card">
          <h1>Edit streets</h1>
          <p>{loadError}</p>
          <div className="edit-row">
            <button className="btn" onClick={() => void load()}>
              Try again
            </button>
            <button className="btn" onClick={onBack}>
              Back
            </button>
          </div>
        </section>
      </main>
    );

  const townName = new URLSearchParams(townKey).get('seed') ?? 'Town';
  const count = changeCount(skel, base);
  const picked = selection.length;
  return (
    <div className={`edit ${panelOpen ? '' : 'panel-closed'}`}>
      <div className="edit-map">
        <canvas ref={canvas} className={`map ${boxMode ? 'boxing' : ''}`} aria-label="The town's blocks, to pick" />
        <div className="edit-tools" role="toolbar" aria-label="Tools">
          <button className="btn btn-small" onClick={back} title="Back to the county map">
            ← Back
          </button>
          <span className="edit-tool-group" role="group" aria-label="What a click does">
            {TOOLS.map((t) => (
              <button key={t.id} className={`btn btn-small ${tool === t.id ? 'on' : ''}`} onClick={() => pickTool(t.id)} aria-pressed={tool === t.id} title={t.title}>
                {t.label}
              </button>
            ))}
          </span>
          <button className={`btn btn-small ${boxMode ? 'on' : ''}`} onClick={() => setBoxMode(!boxMode)} aria-pressed={boxMode} title="Drag a box to pick every block in it (B, or shift-drag)">
            Box <kbd>B</kbd>
          </button>
          <button className="btn btn-small" onClick={() => setSelection([])} disabled={!picked} title="Pick nothing (Esc)">
            Clear
          </button>
          <button className="btn btn-small" onClick={doUndo} disabled={!undo.length} title={undo.length ? `Undo: ${undo[undo.length - 1].label} (Ctrl Z)` : 'Nothing to undo'}>
            Undo
          </button>
          <button className="btn btn-small" onClick={doRedo} disabled={!redo.length} title={redo.length ? `Redo: ${redo[redo.length - 1].label} (Ctrl Shift Z)` : 'Nothing to redo'}>
            Redo
          </button>
          <button className="btn btn-small" onClick={() => setLayersOpen(!layersOpen)} aria-expanded={layersOpen}>
            Layers
          </button>
          <button className="btn btn-small" onClick={() => renderer?.fit()} title="The whole town">
            Fit
          </button>
        </div>
        {layersOpen && (
          <div className="edit-layers">
            {(
              [
                ['blocks', 'Blocks'],
                ['buildings', 'Buildings'],
                ['lanes', 'Lanes and pockets'],
                ['controls', 'Signals and signs'],
                ['heat', 'Traffic (v/c)'],
                ['ghost', 'The town as it is'],
              ] as [keyof EditLayers, string][]
            ).map(([k, label]) => (
              <label key={k}>
                <input type="checkbox" checked={layers[k]} onChange={(e) => setLayers({ ...layers, [k]: e.target.checked })} /> {label}
              </label>
            ))}
          </div>
        )}
        {stale && (
          <div className="edit-banner warn">
            Someone committed revision {stale.rev} since this draft began.
            <button className="btn btn-small btn-primary" onClick={doRebase}>
              Rebase
            </button>
            <button className="btn btn-small" onClick={() => void doDiscard()}>
              Discard
            </button>
          </div>
        )}
        {clashes && (
          <div className="edit-banner">
            {clashes.length ? (
              <>
                Rebased onto revision {baseRev}. Both changed: {clashes.join('; ')}.
              </>
            ) : (
              <>Rebased onto revision {baseRev}, nothing clashed.</>
            )}
            <button className="btn btn-small" onClick={() => setClashes(null)}>
              OK
            </button>
          </div>
        )}
        <div className="edit-status">
          {!loaded ? 'Loading the draft…' : pending ? 'Planning…' : planError ? <span className="bad">{planError}</span> : planMs !== null ? `Planned in ${planMs} ms` : ''}
          {' · '}
          {saved === 'saved' ? 'Saved' : saved === 'saving' ? 'Saving…' : saved === 'failed' ? <span className="bad">Not saved</span> : 'Unsaved'}
          {' · '}Drag the bullseye to move downtown
        </div>
        <button className="btn btn-small edit-panel-toggle" onClick={() => setPanelOpen(!panelOpen)} aria-expanded={panelOpen}>
          {panelOpen ? 'Hide panel' : `Panel${picked ? ` (${picked} picked)` : ''}`}
        </button>
      </div>
      <aside className="panel edit-panel" aria-label="The draft">
        <div className="panel-head">
          <h1>Edit {townName}</h1>
          <span className="sub">
            {count} change{count === 1 ? '' : 's'} · rev {baseRev}
          </span>
        </div>
        <div className="panel-body">
          {tool === 'junctions' && (
            <JunctionPanel
              junction={town?.junctions.find((j) => j.node === pickedJunction) ?? null}
              skel={skel}
              notes={town?.notes ?? []}
              pending={pending}
              onControl={(j, c) => change(setJunction(skelRef.current, j.at, { control: c }), `Make it ${CONTROLS.find((x) => x.id === c)?.label.toLowerCase()}`)}
              onSlip={(j, heading, where) => change(toggleSlip(skelRef.current, j.at, heading), `Slip road, ${where} corner`)}
            />
          )}
          {tool === 'road' && (
            <RoadPanel
              road={road}
              edit={roadEdit}
              onShape={(shape) => {
                if (!road) return;
                // Squaring off a straight road needs a corner: off to one side of its middle.
                const handle = road.handle ?? (shape === 'right' && road.to ? ([(road.from[0] + road.to[0]) / 2, (road.from[1] + road.to[1]) / 2] as Pt) : null);
                // A road picked and not yet moved stays as it is, unless it's to be squared off (that moves it).
                const apply = !!road.to && !!handle && (!road.was || shape === 'right');
                const d: RoadDraft = { ...road, shape, handle, was: apply ? null : road.was };
                renderer?.setRoad(d);
                setRoad(d);
                if (apply) applyRoad(d);
              }}
              onRemove={() => {
                const edit = roadEditRef.current;
                if (edit) change(removeRoad(skelRef.current, edit), `Take ${edit.name || 'the road'} away`);
                else if (roadStreet !== null) change(setStreet(skelRef.current, roadStreet, null), 'Take the road away');
                setRoad(null);
                setRoadStreet(null);
                editing(null);
                renderer?.setRoad(null);
              }}
              onNew={() => {
                setRoad(null);
                setRoadStreet(null);
                editing(null);
                renderer?.setRoad(null);
              }}
            />
          )}
          {tool === 'buildings' && (
            <BuildingPanel
              key={pickedBuilding ?? -1}
              building={town?.buildings.find((b) => b.id === pickedBuilding) ?? null}
              skel={skel}
              onEdit={(b, patch, label) => {
                if (!b.at) return;
                change(setBuilding(skelRef.current, b.at, patch), label);
                if (patch.removed) setPickedBuilding(null);
              }}
            />
          )}
          <div className="edit-form edit-regen" hidden={tool !== 'blocks'}>
            <p className="sub">
              {picked ? `${picked} block${picked === 1 ? '' : 's'} picked.` : 'Click blocks on the map to pick them; shift-drag (or Box) to pick many.'}
            </p>
            <div className="edit-row">
              <button className="btn btn-primary" onClick={regenerate} disabled={!picked} title={picked ? 'Make these blocks again, a new way each time' : 'Pick some blocks first'}>
                Regenerate
              </button>
              <button className="btn" onClick={doUndo} disabled={!undo.length} title={undo.length ? `Undo: ${undo[undo.length - 1].label}` : 'Nothing to undo'}>
                Undo
              </button>
              {picked > 0 && (
                <button className="btn btn-small" onClick={() => setSelection([])}>
                  Clear
                </button>
              )}
            </div>
            <div className="edit-wants" role="group" aria-label="What to put there">
              {WANTS.map((w) => (
                <label key={w.id} className="check">
                  <input type="checkbox" checked={want[w.id]} onChange={(e) => setWant({ ...want, [w.id]: e.target.checked })} /> {w.label}
                </label>
              ))}
            </div>
            {note && <p className={`sub edit-note ${note.ok ? '' : 'warn'}`}>{note.text}</p>}
          </div>

          <h2>Changes</h2>
          {changes ? <ChangesView c={changes} /> : <p className="sub line">—</p>}

          <h2>The town</h2>
          {town ? <Stats town={town} /> : <p className="sub line">—</p>}

          <h2>A day</h2>
          <div className="edit-row">
            <button className="btn btn-small" onClick={() => void runDay()} disabled={dayBusy || !town}>
              {dayBusy ? 'Running a day…' : day ? 'Run it again' : 'Run a day'}
            </button>
            {day && !dayBusy && (
              <button className="btn btn-small" onClick={clearDay}>
                Clear results
              </button>
            )}
          </div>
          {dayBusy && <DayLoader progress={dayProgress} />}
          {dayError && <p className="sub bad">{dayError}</p>}
          {day && !dayBusy && (
            <DayView
              day={day}
              picked={dayPicked}
              onPick={(i) => {
                setDayPicked(i === dayPicked ? null : i);
                if (i !== dayPicked) goTo(day.draft.worst[i].at);
              }}
            />
          )}

          <div className="edit-commit">
            <button className="btn btn-primary" disabled={!canCommit(skel, base, pending)} onClick={() => setCommitting(true)} title={pending ? 'Wait for the plan' : count === 0 ? 'Nothing to commit yet' : undefined}>
              Commit…
            </button>
            <button className="btn btn-small" onClick={() => void doDiscard()}>
              Discard draft
            </button>
          </div>
        </div>
      </aside>
      {committing && (
        <CommitModal
          townKey={townKey}
          skel={skel}
          changes={changes}
          onClose={() => setCommitting(false)}
          onDone={() => {
            setCommitting(false);
            void load();
          }}
        />
      )}
    </div>
  );
}

// --- The side panel's parts --------------------------------------------------------------------------

function ChangesView({ c }: { c: Changes }) {
  const pair = (label: string, [a, b]: [number, number]) => (a !== b ? <li key={label}>{`${label}: ${a} → ${b}`}</li> : null);
  const items = [
    c.population && c.population[0] !== c.population[1] ? (
      <li key="people" className={c.population[1] < c.population[0] ? 'bad' : undefined}>{`Population: ${c.population[0].toLocaleString()} → ${c.population[1].toLocaleString()}`}</li>
    ) : null,
    c.roadsAdded ? <li key="ra">{c.roadsAdded} roads added</li> : null,
    c.roadsRemoved ? <li key="rr">{c.roadsRemoved} roads taken out</li> : null,
    pair('Shops', c.shops),
    pair('Roundabouts', c.roundabouts),
    pair('Signals', c.signals),
  ].filter(Boolean);
  return items.length ? <ul className="edit-changes">{items}</ul> : <p className="sub line">Nothing yet.</p>;
}

function Stats({ town }: { town: Town }) {
  const rows = Object.entries(town.stats).filter(([, v]) => typeof v === 'number') as [string, number][];
  return (
    <dl className="edit-stats">
      {rows.map(([k, v]) => (
        <div key={k}>
          <dt>{k}</dt>
          <dd>{v}</dd>
        </div>
      ))}
    </dl>
  );
}

const TOOLS: { id: EditTool; label: string; title: string }[] = [
  { id: 'blocks', label: 'Blocks', title: 'Click blocks to pick them, then regenerate them' },
  { id: 'junctions', label: 'Junctions', title: 'Click a junction: its control, a roundabout, slip roads at its corners' },
  { id: 'road', label: 'Roads', title: 'Click one junction, then another: a road between them; or click a road to change it. Drag the handle to bend it, or turn a corner' },
  { id: 'buildings', label: 'Buildings', title: 'Click a building: take it away, change it, name it, make it a favourite' },
];

/** A junction picked: what controls it (a roundabout among them), and a slip road at each corner, to ask for. */
function JunctionPanel({
  junction: j,
  skel,
  notes,
  pending,
  onControl,
  onSlip,
}: {
  junction: TownJunction | null;
  /** The draft: what's asked of the junction is read from it (at once, before the plan comes back). */
  skel: Skeleton;
  /** The planned town's design notes (why a roundabout or a slip road asked for isn't there). */
  notes: { at: Pt; text: string }[];
  /** A plan on its way: the town's word on what was asked isn't in yet. */
  pending: boolean;
  onControl: (j: TownJunction, c: Control) => void;
  onSlip: (j: TownJunction, heading: number, where: string) => void;
}) {
  if (!j) return <p className="sub edit-pick-help">Click a junction on the map.</p>;
  const mine = junctionAt(skel, j.at);
  const asked = mine?.control ?? 'auto';
  const now = j.form === 'roundabout' ? 'a roundabout' : ({ free: 'no control', stop: 'stop signs', allway: 'an all-way stop', signal: 'traffic lights', yield: 'give way', auto: 'as the town would' } as Record<string, string>)[j.control] ?? j.control;
  const corners = cornersOf(j.legs ?? []);
  const askedSlips = mine?.slips ?? [];
  return (
    <section className="edit-form edit-junction" aria-label="The junction">
      <h2>Junction</h2>
      <p className="sub">
        {j.legs?.length ?? '?'} roads meet · now {now}
        {j.slips.length ? ` · ${j.slips.length} slip road${j.slips.length === 1 ? '' : 's'}` : ''}
      </p>
      <label className="edit-field">
        Control
        <select value={asked} onChange={(e) => onControl(j, e.target.value as Control)} aria-label="Control">
          {CONTROLS.map((c) => (
            <option key={c.id} value={c.id}>
              {c.label}
            </option>
          ))}
        </select>
      </label>
      {j.form !== 'roundabout' && corners.length > 0 && (
        <div role="group" aria-label="Slip roads">
          <p className="sub">Slip roads (a right turn round the corner, free of the junction)</p>
          {corners.map((c) => (
            <label key={c.heading} className="check">
              <input type="checkbox" checked={askedSlips.some((h) => sameHeading(h, c.heading))} onChange={() => onSlip(j, c.heading, c.where)} /> {c.where}: {c.from} → {c.to}
            </label>
          ))}
        </div>
      )}
      {j.form === 'roundabout' && <p className="sub">A roundabout has no slip roads.</p>}
      {pending && mine && <p className="sub edit-note">Planning…</p>}
      {junctionNotes(j, notes, asked, pending).map((t) => (
        <p key={t} className="sub edit-note warn" role="status">
          {t}
        </p>
      ))}
    </section>
  );
}

const SHAPES: { id: RoadShape; label: string; title: string }[] = [
  { id: 'curve', label: 'Curve', title: 'The road curves through the handle' },
  { id: 'corner', label: 'Corner', title: 'The road runs straight to the handle and turns there' },
  { id: 'right', label: 'Right angle', title: 'The road turns a square corner, the handle at the corner' },
];

/** The road being drawn, or an existing one picked: its shape, how to change it, and taking it away. */
function RoadPanel({ road, edit, onShape, onRemove, onNew }: { road: RoadDraft | null; edit: RoadEdit | null; onShape: (s: RoadShape) => void; onRemove: () => void; onNew: () => void }) {
  const shape = road?.shape ?? 'curve';
  const what = edit ? (edit.name || (edit.kind === 'main' ? 'This main road' : edit.kind === 'path' ? 'This path' : 'This street')) : null;
  return (
    <section className="edit-form edit-road" aria-label="The road">
      <h2>{what ? `Change ${what}` : 'Draw a road'}</h2>
      <p className="sub">
        {!road
          ? 'Click a junction (or a road’s end) to start a road, or click a road to change it.'
          : !road.to
            ? 'Now click the junction it goes to.'
            : shape === 'curve'
              ? 'Drag the gold handle to bend it; let go and the town is planned round it again (streets meet it, buildings made again beside it). Click the handle to straighten it.'
              : shape === 'corner'
                ? 'Drag the gold handle to where it turns: it runs straight there and on, the corner rounded for the kerbs. Click the handle to straighten it.'
                : 'Drag the gold handle to either side: the road turns a square corner there. Click the handle to straighten it.'}
      </p>
      {road && (
        <div className="edit-row edit-shapes" role="radiogroup" aria-label="Shape">
          {SHAPES.map((x) => (
            <button key={x.id} role="radio" aria-checked={shape === x.id} className={`btn btn-small${shape === x.id ? ' on' : ''}`} title={x.title} onClick={() => onShape(x.id)}>
              {x.label}
            </button>
          ))}
        </div>
      )}
      {edit?.kind === 'main' && <p className="sub edit-note">A main road: changing it makes all the main roads yours to keep as they are.</p>}
      {road?.to && (
        <div className="edit-row">
          <button className="btn btn-small" onClick={onNew}>
            {edit ? 'Done' : 'Another road'}
          </button>
          {edit?.kind !== 'main' && (
            <button className="btn btn-small" onClick={onRemove}>
              Take it away
            </button>
          )}
        </div>
      )}
    </section>
  );
}

/** A building picked: its name and favourite, its kind (and trade), or taken away. The town's own can be named, not changed. */
function BuildingPanel({
  building: b,
  skel,
  onEdit,
}: {
  building: TownBuilding | null;
  /** The draft: the edit's read from it (at once, before the plan comes back), else from the plan's answer. */
  skel: Skeleton;
  onEdit: (b: TownBuilding, patch: { removed?: boolean; kind?: EverydayKind; trade?: string; name?: string; favorite?: boolean }, label: string) => void;
}) {
  const [name, setName] = useState(b?.named ? (b.name ?? '') : '');
  if (!b) return <p className="sub edit-pick-help">Click a building on the map.</p>;
  const mine = b.at ? buildingAt(skel, b.at) : null;
  const favorite = mine ? !!mine.favorite : !!b.favorite;
  const kind = mine?.kind ?? b.kind;
  const trade = mine?.trade ?? b.trade ?? '';
  const everyday = b.everyday ?? (b.kind === 'house' || b.kind === 'shop' || b.kind === 'workshop');
  const saveName = () => {
    if ((b.named ? b.name : '') !== name.trim()) onEdit(b, { name: name.trim() || undefined }, name.trim() ? `Name it ${name.trim()}` : 'Take its name away');
  };
  return (
    <section className="edit-form edit-building" aria-label="The building">
      <h2>{b.name ?? `${b.kind[0].toUpperCase()}${b.kind.slice(1)} ${b.id}`}</h2>
      <p className="sub">
        {b.what ?? b.kind} · {b.floors} floor{b.floors === 1 ? '' : 's'}
        {b.named ? ' · named by you' : ''}
      </p>
      <label className="edit-field">
        Name
        <input
          value={name}
          maxLength={40}
          placeholder={b.name ?? 'A name of its own'}
          onChange={(e) => setName(e.target.value)}
          onBlur={saveName}
          onKeyDown={(e) => e.key === 'Enter' && saveName()}
          aria-label="Name"
        />
      </label>
      <label className="check">
        <input type="checkbox" checked={favorite} onChange={(e) => onEdit(b, { favorite: e.target.checked }, e.target.checked ? 'Make it a favourite' : 'No longer a favourite')} /> A favourite: everyone
        playing gets directions to it (it stays one when the town's planned again, perhaps a few doors along)
      </label>
      {everyday ? (
        <>
          <label className="edit-field">
            What it is
            <select value={kind} onChange={(e) => onEdit(b, { kind: e.target.value as EverydayKind }, `Make it a ${e.target.value}`)} aria-label="What it is">
              <option value="house">House</option>
              <option value="shop">Shop</option>
              <option value="workshop">Workshop</option>
            </select>
          </label>
          {kind === 'shop' && (
            <label className="edit-field">
              Sells
              <select value={trade} onChange={(e) => onEdit(b, { trade: e.target.value || undefined }, `Make it a ${e.target.selectedOptions[0]?.text.toLowerCase()}`)} aria-label="Sells">
                {SHOP_TRADES.map((t) => (
                  <option key={t.id} value={t.id}>
                    {t.label}
                  </option>
                ))}
              </select>
            </label>
          )}
          <div className="edit-row">
            <button className="btn btn-small" onClick={() => onEdit(b, { removed: true }, 'Take a building away')}>
              Take it away
            </button>
          </div>
        </>
      ) : (
        <p className="sub">The town places its {b.kind === 'petrol' ? 'gas station' : b.kind}s itself: it can be named, not changed or taken away.</p>
      )}
    </section>
  );
}

/**
 * A day under way: the draft's run and the town-as-it-is run, each a bar with what it's doing ("Living the day:
 * 7:30 AM"), and how long it's been. The worker runs one at a time, so the second waits its turn.
 */
function DayLoader({ progress }: { progress: DayProgress | null }) {
  const bar = (label: string, p: { stage: string; done: number } | null | undefined) => (
    <div className="day-run" key={label}>
      <div className="day-run-head">
        <span>{label}</span>
        <span className="sub">{p ? `${Math.round(p.done * 100)}%` : ''}</span>
      </div>
      <div className="day-bar" role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={p ? Math.round(p.done * 100) : 0}>
        <i style={{ width: `${(p?.done ?? 0) * 100}%` }} />
      </div>
      <p className="sub line">{p ? p.stage : 'Waiting its turn'}</p>
    </div>
  );
  return (
    <div className="day-loader" aria-live="polite" aria-label="Running a day">
      <p className="sub">
        A day of everyone's trips, midnight to the next morning, in the draft and in the town as it is
        {progress?.seconds ? ` · ${progress.seconds} s` : ''}
      </p>
      {bar('The draft', progress?.draft)}
      {bar('The town as it is', progress?.live)}
    </div>
  );
}

function DayView({ day, picked, onPick }: { day: { draft: Day; live: Day }; picked: number | null; onPick: (i: number) => void }) {
  const row = (label: string, f: (d: Day) => number, unit = '', lowerBetter = true) => {
    const [a, b] = [f(day.live), f(day.draft)];
    const better = lowerBetter ? b < a : b > a;
    return (
      <tr key={label}>
        <th>{label}</th>
        <td>
          {a}
          {unit}
        </td>
        <td className={a === b ? '' : better ? 'good' : 'bad'}>
          {b}
          {unit}
        </td>
      </tr>
    );
  };
  return (
    <>
      <table className="edit-day">
        <thead>
          <tr>
            <th />
            <th>Now</th>
            <th>Draft</th>
          </tr>
        </thead>
        <tbody>
          {row('Trips', (d) => d.trips, '', false)}
          {row('Mean drive', (d) => d.meanCarMin, ' min')}
          {row('90% drive', (d) => d.p90CarMin, ' min')}
          {row('Mean walk', (d) => d.meanWalkMin, ' min')}
          {row('Failed', (d) => d.failed)}
          {row('Gave up', (d) => d.gaveUp)}
        </tbody>
      </table>
      {day.draft.worst.length > 0 && (
        <>
          <p className="sub">Worst junctions in the draft (red on the map; pick one for its roads in)</p>
          <ul className="list">
            {day.draft.worst.map((w, i) => (
              <li key={i}>
                <button className={`row line ${picked === i ? 'sel bad' : ''}`} onClick={() => onPick(i)} aria-pressed={picked === i} title={picked === i ? 'Picked: red on the map (click again to let go)' : 'Show it on the map, in red'}>
                  <span className="name">{w.control}</span>
                  <span className="sub">{w.delayS} s a car</span>
                </button>
              </li>
            ))}
          </ul>
        </>
      )}
    </>
  );
}

function CommitModal({
  townKey,
  skel,
  changes,
  onClose,
  onDone,
}: {
  townKey: string;
  skel: Skeleton;
  changes: Changes | null;
  onClose: () => void;
  onDone: () => void;
}) {
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<CommitAnswer | null>(null);
  const go = async () => {
    setBusy(true);
    setError(null);
    try {
      const a = await api.commit(townKey, skel, message.trim());
      // An older server can still refuse a draft for its problems: said in a line, not a list.
      if ('problems' in a) setError(a.problems[0]?.text ?? "The server couldn't commit this draft.");
      else setDone(a);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="edit-modal-back" role="dialog" aria-modal="true" aria-label="Commit the draft">
      <section className="card edit-modal">
        {done ? (
          <>
            <h1>Committed: revision {done.rev}</h1>
            <p>
              The town is rebuilt from it. {done.rehoused ? `${done.rehoused} household${done.rehoused === 1 ? ' was' : 's were'} rehoused. ` : ''}
              {done.players ? `${done.players} player${done.players === 1 ? '' : 's'} in the town will see it change.` : ''}
            </p>
            <button className="btn btn-primary" onClick={onDone}>
              OK
            </button>
          </>
        ) : (
          <>
            <h1>Commit the draft</h1>
            {changes && <ChangesView c={changes} />}
            <label className="edit-message">
              What changed, and why
              <textarea value={message} onChange={(e) => setMessage(e.target.value)} rows={3} placeholder="A park and a school in the north end" autoFocus />
            </label>
            {error && <p className="sub bad">{error}</p>}
            <div className="edit-row">
              <button className="btn btn-primary" onClick={() => void go()} disabled={busy || !message.trim()}>
                {busy ? 'Committing…' : 'Commit'}
              </button>
              <button className="btn" onClick={onClose} disabled={busy}>
                Cancel
              </button>
            </div>
          </>
        )}
      </section>
    </div>
  );
}

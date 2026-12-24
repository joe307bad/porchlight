// The language model that words a mind's replies (docs/townsfolk-chat.md): llama.cpp's
// llama-server at LLM_URL, its OpenAI-style chat route, every reply held to a JSON
// schema so it can only pick from what the sim offered. Unset, or down, or slow:
// null, and the mind speaks plain lines instead (mind.ts). The model never decides
// what happens; it only says it.

/** A chat turn for the model. */
export interface Turn {
  role: 'system' | 'user' | 'assistant';
  content: string;
}

export interface Llm {
  /** What the app shows as speaking for them (`partner.model`). */
  readonly name: string;
  /** The reply as the schema has it, and as the model wrote it (`raw`: to give it back word for word), or null (no answer in time, or it didn't parse). */
  reply(turns: Turn[], schema: object, maxTokens?: number, slot?: number): Promise<{ data: Record<string, unknown>; raw: string } | null>;
  /**
   * Read `turns` ahead of time, so the reply that follows them only reads its own turn. Done when nothing else is:
   * a reply that comes along stops it.
   */
  warm(turns: Turn[], slot?: number): void;
}

/** A reply that takes longer than this gets a plain line instead (a conversation read from cold, on a busy CPU). */
const REPLY_MS = 20_000;
/** Words a reply is held to: thirty words or so, a second at this CPU's thirty-odd tokens a second. */
const MAX_TOKENS = 90;
/** Marks where the next turn would start, to cut the rendered conversation just before it. */
const MARK = '\u2063NEXT\u2063';
/** Replies at once: llama-server's slots (-np 1: one conversation read on from where it was, the rest from its RAM cache). The rest wait their turn. */
const AT_ONCE = 1;

export function llmFrom(url: string | undefined, name = process.env.LLM_NAME ?? 'granite-4.0-h-1b'): Llm | null {
  if (!url) return null;
  const base = url.replace(/\/+$/, '');
  let running = 0;
  const waiting: (() => void)[] = [];
  const turn = async (): Promise<void> => {
    warming?.abort();
    if (running < AT_ONCE) {
      running++;
      return;
    }
    await new Promise<void>((resolve) => waiting.push(resolve));
    running++;
  };
  const done = () => {
    running--;
    const next = waiting.shift();
    if (next) next();
    else if (nextWarm) void warmNow();
  };

  // Reading ahead: the latest conversation asked for only, and only while no reply is waiting.
  let warming: AbortController | null = null;
  let nextWarm: { turns: Turn[]; slot: number } | null = null;
  const post = (path: string, body: unknown, signal: AbortSignal) =>
    fetch(`${base}${path}`, { method: 'POST', headers: { 'content-type': 'application/json' }, signal, body: JSON.stringify(body) });
  async function warmNow(): Promise<void> {
    const next = nextWarm;
    nextWarm = null;
    if (!next || running > 0 || waiting.length) return;
    const { turns, slot } = next;
    running++;
    const ctl = (warming = new AbortController());
    const timer = setTimeout(() => ctl.abort(), REPLY_MS * 2);
    const began = Date.now();
    try {
      // The conversation as the model's chat template has it, cut where the next turn would begin.
      const t = await post('/apply-template', { messages: [...turns, { role: 'user', content: MARK }] }, ctl.signal);
      const prompt = ((await t.json()) as { prompt?: string }).prompt ?? '';
      const cut = prompt.indexOf(MARK);
      if (cut < 0) return;
      const r = await post('/completion', { prompt: prompt.slice(0, cut), n_predict: 0, cache_prompt: true, id_slot: slot }, ctl.signal);
      const timings = ((await r.json()) as { timings?: { prompt_n?: number; cache_n?: number } }).timings;
      if (timings && (timings.prompt_n ?? 0) > 8) console.log(`minds: read ahead ${timings.prompt_n} tokens (${timings.cache_n ?? 0} already read) in ${Date.now() - began} ms`);
    } catch {
      // Stopped for a reply, or the model's away: the reply reads it instead.
    } finally {
      clearTimeout(timer);
      if (warming === ctl) warming = null;
      done();
    }
  }

  return {
    name,
    warm(turns, slot = 0) {
      nextWarm = { turns, slot };
      if (running === 0) void warmNow();
    },
    async reply(turns, schema, maxTokens = MAX_TOKENS, slot = 0) {
      await turn();
      const began = Date.now();
      const abort = new AbortController();
      const timer = setTimeout(() => abort.abort(), REPLY_MS);
      try {
        const res = await fetch(`${base}/v1/chat/completions`, {
          method: 'POST',
          headers: { 'content-type': 'application/json' },
          signal: abort.signal,
          body: JSON.stringify({
            messages: turns,
            temperature: 0.4,
            top_p: 0.9,
            max_tokens: maxTokens,
            cache_prompt: true,
            // Its own slot each (llama-server -np 2): the narrator's conversations in 0, reading commands in 1, whose
            // instructions never change, so they're read once and kept.
            id_slot: slot,
            response_format: { type: 'json_schema', json_schema: { name: 'reply', strict: true, schema } },
          }),
        });
        if (!res.ok) {
          console.warn(`minds: the model said ${res.status}`);
          return null;
        }
        const body = (await res.json()) as { choices?: { message?: { content?: string } }[]; timings?: { prompt_n?: number; cache_n?: number; predicted_n?: number } };
        const t = body.timings;
        if (t) console.log(`minds: reply in ${Date.now() - began} ms: read ${t.prompt_n} new tokens (${t.cache_n} already read), wrote ${t.predicted_n}`);
        const text = body.choices?.[0]?.message?.content;
        if (!text) return null;
        const parsed = JSON.parse(text) as unknown;
        return parsed && typeof parsed === 'object' ? { data: parsed as Record<string, unknown>, raw: text } : null;
      } catch (err) {
        console.warn(`minds: no reply from the model: ${(err as Error).message}`);
        return null;
      } finally {
        clearTimeout(timer);
        done();
      }
    },
  };
}

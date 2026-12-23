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
  reply(turns: Turn[], schema: object, maxTokens?: number): Promise<{ data: Record<string, unknown>; raw: string } | null>;
}

/** A reply that takes longer than this gets a plain line instead: reading a conversation from cold takes the 1B model 10 s or so on a busy CPU. */
const REPLY_MS = 25_000;
/** Replies at once: llama-server's slots (-np 1: one conversation read on from where it was, the rest from its RAM cache). The rest wait their turn. */
const AT_ONCE = 1;

export function llmFrom(url: string | undefined, name = process.env.LLM_NAME ?? 'granite-4.0-h-1b'): Llm | null {
  if (!url) return null;
  const base = url.replace(/\/+$/, '');
  let running = 0;
  const waiting: (() => void)[] = [];
  const turn = async (): Promise<void> => {
    if (running < AT_ONCE) {
      running++;
      return;
    }
    await new Promise<void>((resolve) => waiting.push(resolve));
    running++;
  };
  const done = () => {
    running--;
    waiting.shift()?.();
  };
  return {
    name,
    async reply(turns, schema, maxTokens = 220) {
      await turn();
      const abort = new AbortController();
      const timer = setTimeout(() => abort.abort(), REPLY_MS);
      try {
        const res = await fetch(`${base}/v1/chat/completions`, {
          method: 'POST',
          headers: { 'content-type': 'application/json' },
          signal: abort.signal,
          body: JSON.stringify({
            messages: turns,
            temperature: 0.6,
            top_p: 0.9,
            max_tokens: maxTokens,
            cache_prompt: true,
            response_format: { type: 'json_schema', json_schema: { name: 'reply', strict: true, schema } },
          }),
        });
        if (!res.ok) {
          console.warn(`minds: the model said ${res.status}`);
          return null;
        }
        const body = (await res.json()) as { choices?: { message?: { content?: string } }[] };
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

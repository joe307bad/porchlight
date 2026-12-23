// How MDX's elements are drawn: plain, with a few Tailwind classes so headings,
// lists, tables and code read as such (Tailwind's reset takes all of that away).

import type { ComponentProps, ReactNode } from 'react';
import { Link } from 'react-router';
import { MindsDiagram } from './components/MindsDiagram';

type P<T extends keyof React.JSX.IntrinsicElements> = ComponentProps<T>;

function A({ href = '', ...props }: P<'a'>) {
  // Links within the site go through the router; the rest are ordinary links.
  if (href.startsWith('/')) return <Link to={href} className="underline" {...props} />;
  return <a href={href} className="underline" {...props} />;
}

export const components = {
  /** How the simulation, the economy and a person's inner mind overlap (blog, extraction docs). */
  MindsDiagram,
  h1: (p: P<'h1'>) => <h1 className="mt-2 mb-4 text-3xl font-bold" {...p} />,
  h2: (p: P<'h2'>) => <h2 className="mt-10 mb-3 text-2xl font-bold" {...p} />,
  h3: (p: P<'h3'>) => <h3 className="mt-8 mb-2 text-xl font-semibold" {...p} />,
  h4: (p: P<'h4'>) => <h4 className="mt-6 mb-2 font-semibold" {...p} />,
  p: (p: P<'p'>) => <p className="my-4 leading-7" {...p} />,
  a: A,
  ul: (p: P<'ul'>) => <ul className="my-4 list-disc pl-6 leading-7" {...p} />,
  ol: (p: P<'ol'>) => <ol className="my-4 list-decimal pl-6 leading-7" {...p} />,
  li: (p: P<'li'>) => <li className="my-1" {...p} />,
  blockquote: (p: P<'blockquote'>) => <blockquote className="my-4 border-l-4 border-gray-300 pl-4 text-gray-700" {...p} />,
  hr: (p: P<'hr'>) => <hr className="my-8 border-gray-300" {...p} />,
  pre: (p: P<'pre'>) => <pre className="my-4 overflow-x-auto bg-gray-100 p-4 text-sm leading-6" {...p} />,
  code: (p: P<'code'>) => <code className="bg-gray-100 px-1 font-mono text-[0.9em]" {...p} />,
  table: (p: P<'table'>) => (
    <div className="my-4 overflow-x-auto">
      <table className="w-full border-collapse text-sm" {...p} />
    </div>
  ),
  th: (p: P<'th'>) => <th className="border border-gray-300 px-2 py-1 text-left align-top font-semibold" {...p} />,
  td: (p: P<'td'>) => <td className="border border-gray-300 px-2 py-1 align-top" {...p} />,
  strong: (p: P<'strong'>) => <strong className="font-semibold" {...p} />,
  /** A note set apart from the text: `<Note>…</Note>`, or `<Note kind="warning">`. */
  Note: ({ kind = 'note', children }: { kind?: 'note' | 'warning'; children: ReactNode }) => (
    <div className="my-4 border border-gray-300 p-4">
      <strong className="font-semibold">{kind === 'warning' ? 'Warning' : 'Note'}:</strong> {children}
    </div>
  ),
};

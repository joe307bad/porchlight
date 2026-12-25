// Small pieces the post's interactive figures share: a frame with a caption, a labelled slider, tabs and a
// code block. Plain, like the rest of the site.

import type { ReactNode } from 'react';

export function Figure({ title, caption, children }: { title: string; caption?: ReactNode; children: ReactNode }) {
  return (
    <figure className="my-8 border border-gray-300">
      <div className="border-b border-gray-300 bg-gray-50 px-4 py-2 text-sm font-semibold">{title}</div>
      <div className="p-4">{children}</div>
      {caption && <figcaption className="border-t border-gray-300 px-4 py-2 text-sm text-gray-600">{caption}</figcaption>}
    </figure>
  );
}

export function Slider(props: {
  label: string;
  value: number;
  min: number;
  max: number;
  step: number;
  onChange: (v: number) => void;
  format?: (v: number) => string;
}) {
  const { label, value, min, max, step, onChange, format = String } = props;
  return (
    <label className="block text-sm">
      <span className="flex justify-between gap-2">
        <span>{label}</span>
        <span className="font-mono">{format(value)}</span>
      </span>
      <input
        type="range"
        className="w-full"
        min={min}
        max={max}
        step={step}
        value={value}
        onChange={(e) => onChange(Number(e.target.value))}
      />
    </label>
  );
}

export function Tabs<T extends string>({ tabs, value, onChange }: { tabs: [T, string][]; value: T; onChange: (t: T) => void }) {
  return (
    <div className="mb-3 flex flex-wrap gap-1 text-sm" role="tablist">
      {tabs.map(([id, label]) => (
        <button
          key={id}
          role="tab"
          aria-selected={value === id}
          onClick={() => onChange(id)}
          className={`border px-3 py-1 ${value === id ? 'border-gray-800 bg-gray-800 text-white' : 'border-gray-300 bg-white hover:bg-gray-100'}`}
        >
          {label}
        </button>
      ))}
    </div>
  );
}

export function Code({ children }: { children: string }) {
  return <pre className="max-h-80 overflow-auto bg-gray-100 p-3 font-mono text-xs leading-5 whitespace-pre-wrap break-words">{children}</pre>;
}

export function Button({ onClick, children, primary }: { onClick: () => void; children: ReactNode; primary?: boolean }) {
  return (
    <button
      onClick={onClick}
      className={`border px-3 py-1 text-sm ${primary ? 'border-gray-800 bg-gray-800 text-white hover:bg-gray-700' : 'border-gray-300 bg-white hover:bg-gray-100'}`}
    >
      {children}
    </button>
  );
}

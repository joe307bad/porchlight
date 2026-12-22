import { Link, Outlet } from 'react-router';
import { BLOG, formatDate, posts, type Post } from '../content.ts';

export function BlogLayout() {
  return (
    <main className="mx-auto max-w-3xl px-4 py-8">
      <Outlet />
    </main>
  );
}

export function BlogIndex() {
  return (
    <>
      <h1 className="mt-2 mb-4 text-3xl font-bold">Blog</h1>
      <ul>
        {posts.map((p) => (
          <li key={p.slug} className="my-6">
            <Link to={p.path} className="text-xl font-semibold underline">{p.title}</Link>
            <p className="text-sm text-gray-600">
              {formatDate(p.date)} · {p.author}
            </p>
            {p.description && <p className="mt-1 leading-7">{p.description}</p>}
          </li>
        ))}
      </ul>
    </>
  );
}

export function BlogPost({ post }: { post: Post }) {
  const { Component } = post;
  return (
    <article>
      <p className="text-sm">
        <Link to={BLOG} className="underline">← Blog</Link>
      </p>
      <h1 className="mt-4 mb-2 text-3xl font-bold">{post.title}</h1>
      <p className="mb-6 text-sm text-gray-600">
        {formatDate(post.date)} · {post.author}
      </p>
      <Component />
    </article>
  );
}

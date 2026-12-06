import { useCallback, useEffect, useState } from 'react';
import { Newspaper, Plus, Pencil, Trash2, Eye, EyeOff, Loader2, Link2, X, RefreshCw } from 'lucide-react';
import { format } from 'date-fns';
import toast from 'react-hot-toast';
import clsx from 'clsx';
import { adminNewsApi, apiErrorMessage, type NewsStory, type NewsStoryInput } from '../../services/api';

const CATEGORIES = [
  'News report', 'Analysis', 'Fact-check', 'Policy update', 'Official update',
  'Research report', 'Counterfeit goods', 'South African video report',
];

const empty = (): NewsStoryInput => ({
  category: 'News report',
  date: format(new Date(), 'yyyy-MM-dd'),
  title: '',
  summary: '',
  source: '',
  body: '',
  links: [{ label: 'Read the article', url: '' }],
  isPublished: true,
});

/** The stories in the app's News tab. A change shows in the app the next time people refresh News. */
export default function AdminNewsPage() {
  const [items, setItems] = useState<NewsStory[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<{ id?: string; form: NewsStoryInput } | null>(null);
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setItems(await adminNewsApi.list());
    } catch (err) {
      setError(apiErrorMessage(err, 'News could not be loaded'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { load(); }, [load]);

  const save = async () => {
    if (!editing) return;
    setSaving(true);
    try {
      const form = { ...editing.form, links: editing.form.links.filter((l) => l.label.trim() || l.url.trim()) };
      const res = editing.id ? await adminNewsApi.update(editing.id, form) : await adminNewsApi.create(form);
      toast.success(res.message ?? 'Story saved.');
      setEditing(null);
      load();
    } catch (err) {
      toast.error(apiErrorMessage(err, 'The story could not be saved'));
    } finally {
      setSaving(false);
    }
  };

  const togglePublished = async (story: NewsStory) => {
    try {
      await adminNewsApi.update(story.id, { ...toInput(story), isPublished: !story.isPublished });
      toast.success(story.isPublished ? 'Story hidden from the app.' : 'Story published.');
      load();
    } catch (err) {
      toast.error(apiErrorMessage(err, 'Could not change the story'));
    }
  };

  const remove = async (story: NewsStory) => {
    if (!window.confirm(`Delete "${story.title}"? This can't be undone. Hide it instead to keep it.`)) return;
    try {
      await adminNewsApi.delete(story.id);
      toast.success('Story deleted.');
      load();
    } catch (err) {
      toast.error(apiErrorMessage(err, 'Could not delete the story'));
    }
  };

  const set = (patch: Partial<NewsStoryInput>) => setEditing((e) => (e ? { ...e, form: { ...e.form, ...patch } } : e));
  const setLink = (i: number, patch: Partial<{ label: string; url: string }>) =>
    setEditing((e) => (e ? { ...e, form: { ...e.form, links: e.form.links.map((l, j) => (j === i ? { ...l, ...patch } : l)) } } : e));

  return (
    <div className="p-4 sm:p-6 space-y-5 max-w-5xl mx-auto">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="page-title flex items-center gap-2"><Newspaper size={22} className="text-brand-blue" /> News</h1>
          <p className="page-subtitle">Stories in the app&apos;s News tab. People see changes when they open or pull down to refresh News.</p>
        </div>
        <button type="button" className="btn-primary inline-flex items-center gap-2" onClick={() => setEditing({ form: empty() })}>
          <Plus size={16} /> Add story
        </button>
      </div>

      {error && (
        <div role="alert" className="flex items-center gap-3 rounded-2xl border border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
          <span className="flex-1">{error}</span>
          <button type="button" onClick={load} className="inline-flex items-center gap-1.5 font-semibold"><RefreshCw size={13} /> Try again</button>
        </div>
      )}

      {loading ? (
        <div className="flex justify-center p-10"><Loader2 className="animate-spin text-brand-blue" /></div>
      ) : items.length === 0 && !error ? (
        <div className="card p-10 text-center text-ink-3">No stories yet. Add the first one.</div>
      ) : (
        <div className="space-y-3">
          {items.map((s) => (
            <div key={s.id} className={clsx('card p-4 flex gap-4', !s.isPublished && 'opacity-60')}>
              <div className="flex-1 min-w-0">
                <div className="flex flex-wrap items-center gap-2 text-xs">
                  <span className="rounded-full bg-brand-blue-light text-brand-blue px-2 py-0.5 font-bold">{s.category}</span>
                  <span className="text-ink-3">{format(new Date(s.date), 'd MMMM yyyy')}</span>
                  <span className="text-ink-3">· {s.source}</span>
                  {!s.isPublished && <span className="rounded-full bg-gray-100 text-gray-600 px-2 py-0.5 font-bold">Hidden</span>}
                </div>
                <p className="mt-1.5 font-bold text-ink">{s.title}</p>
                <p className="mt-1 text-sm text-ink-2 line-clamp-2">{s.summary}</p>
                {s.links.length > 0 && (
                  <p className="mt-1.5 text-xs text-ink-3 inline-flex items-center gap-1"><Link2 size={12} /> {s.links.length} link{s.links.length === 1 ? '' : 's'}</p>
                )}
              </div>
              <div className="flex flex-col gap-1">
                <button type="button" title="Edit" aria-label={`Edit ${s.title}`} className="p-2 rounded-lg hover:bg-gray-100"
                  onClick={() => setEditing({ id: s.id, form: toInput(s) })}><Pencil size={16} /></button>
                <button type="button" title={s.isPublished ? 'Hide from the app' : 'Publish'} aria-label={s.isPublished ? 'Hide' : 'Publish'}
                  className="p-2 rounded-lg hover:bg-gray-100" onClick={() => togglePublished(s)}>
                  {s.isPublished ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
                <button type="button" title="Delete" aria-label={`Delete ${s.title}`} className="p-2 rounded-lg hover:bg-red-50 text-red-600"
                  onClick={() => remove(s)}><Trash2 size={16} /></button>
              </div>
            </div>
          ))}
        </div>
      )}

      {editing && (
        <div className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-black/40 p-4" role="dialog" aria-modal="true">
          <div className="card w-full max-w-2xl p-6 my-8 space-y-4">
            <div className="flex items-center justify-between">
              <h2 className="text-lg font-black text-ink">{editing.id ? 'Edit story' : 'Add story'}</h2>
              <button type="button" aria-label="Close" onClick={() => setEditing(null)} className="p-1.5 rounded-lg hover:bg-gray-100"><X size={18} /></button>
            </div>
            <div className="grid sm:grid-cols-2 gap-3">
              <label className="block">
                <span className="label">Category</span>
                <input className="input" list="news-categories" value={editing.form.category} onChange={(e) => set({ category: e.target.value })} />
                <datalist id="news-categories">{CATEGORIES.map((c) => <option key={c} value={c} />)}</datalist>
              </label>
              <label className="block">
                <span className="label">Published on</span>
                <input className="input" type="date" value={editing.form.date} max={format(new Date(), 'yyyy-MM-dd')}
                  onChange={(e) => set({ date: e.target.value })} />
              </label>
            </div>
            <label className="block">
              <span className="label">Title</span>
              <input className="input" value={editing.form.title} maxLength={300} onChange={(e) => set({ title: e.target.value })} />
            </label>
            <label className="block">
              <span className="label">Summary (shown in the list)</span>
              <textarea className="input min-h-[90px]" value={editing.form.summary} maxLength={4000} onChange={(e) => set({ summary: e.target.value })} />
            </label>
            <label className="block">
              <span className="label">Full text (optional, shown on the story&apos;s page)</span>
              <textarea className="input min-h-[120px]" value={editing.form.body ?? ''} maxLength={20000} onChange={(e) => set({ body: e.target.value })} />
            </label>
            <label className="block">
              <span className="label">Source</span>
              <input className="input" placeholder="e.g. SABC News" value={editing.form.source} maxLength={300} onChange={(e) => set({ source: e.target.value })} />
            </label>
            <div className="space-y-2">
              <span className="label">Links (articles, PDFs or YouTube videos)</span>
              {editing.form.links.map((l, i) => (
                <div key={i} className="flex gap-2">
                  <input className="input w-44" placeholder="Label" value={l.label} onChange={(e) => setLink(i, { label: e.target.value })} aria-label={`Link ${i + 1} label`} />
                  <input className="input flex-1" placeholder="https://" value={l.url} onChange={(e) => setLink(i, { url: e.target.value })} aria-label={`Link ${i + 1} address`} />
                  <button type="button" aria-label="Remove link" className="p-2 rounded-lg hover:bg-gray-100"
                    onClick={() => set({ links: editing.form.links.filter((_, j) => j !== i) })}><X size={16} /></button>
                </div>
              ))}
              {editing.form.links.length < 10 && (
                <button type="button" className="text-sm font-semibold text-brand-blue inline-flex items-center gap-1"
                  onClick={() => set({ links: [...editing.form.links, { label: '', url: '' }] })}><Plus size={14} /> Add link</button>
              )}
            </div>
            <label className="flex items-center gap-2 text-sm font-semibold">
              <input type="checkbox" checked={editing.form.isPublished} onChange={(e) => set({ isPublished: e.target.checked })} />
              Show in the app
            </label>
            <div className="flex justify-end gap-2 pt-2">
              <button type="button" className="btn-secondary" onClick={() => setEditing(null)}>Cancel</button>
              <button type="button" className="btn-primary inline-flex items-center gap-2" disabled={saving} onClick={save}>
                {saving && <Loader2 size={14} className="animate-spin" />} Save
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

function toInput(s: NewsStory): NewsStoryInput {
  return {
    category: s.category, date: s.date, title: s.title, summary: s.summary, source: s.source,
    body: s.body ?? '', links: s.links.length ? s.links : [{ label: '', url: '' }], isPublished: s.isPublished,
  };
}

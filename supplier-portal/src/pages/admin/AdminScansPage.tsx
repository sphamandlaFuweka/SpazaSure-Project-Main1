import { useCallback, useEffect, useState } from 'react';
import { ScanLine, Search, Loader2, MapPin, RefreshCw, Camera, QrCode } from 'lucide-react';
import { format } from 'date-fns';
import clsx from 'clsx';
import { adminScansApi, apiErrorMessage, type ScanRecordRow, type ScanSummary } from '../../services/api';

type Period = '24h' | '7d' | '30d' | 'all';
const PERIODS: { key: Period; label: string }[] = [
  { key: '24h', label: 'Last 24 hours' },
  { key: '7d', label: 'Last 7 days' },
  { key: '30d', label: 'Last 30 days' },
  { key: 'all', label: 'All time' },
];
const HOURS: Record<Exclude<Period, 'all'>, number> = { '24h': 24, '7d': 168, '30d': 720 };

const RISKS: Record<string, { label: string; cls: string }> = {
  low: { label: 'Looks fine', cls: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  medium: { label: 'Some concerns', cls: 'bg-amber-50 text-amber-700 border-amber-200' },
  high: { label: 'High risk', cls: 'bg-red-50 text-red-700 border-red-200' },
  unknown: { label: 'Unknown', cls: 'bg-gray-50 text-gray-600 border-gray-200' },
};
const ROLES: Record<string, string> = {
  customer: 'Shopper', spaza_owner: 'Shop owner', supplier: 'Supplier', admin: 'Admin',
};

/** Every product check people made, newest first, with a summary of the period. */
export default function AdminScansPage() {
  const [period, setPeriod] = useState<Period>('7d');
  const [method, setMethod] = useState('');
  const [risk, setRisk] = useState('');
  const [role, setRole] = useState('');
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [items, setItems] = useState<ScanRecordRow[]>([]);
  const [summary, setSummary] = useState<ScanSummary | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Search waits for a pause in typing
  useEffect(() => {
    const t = window.setTimeout(() => setQuery(search.trim()), 400);
    return () => window.clearTimeout(t);
  }, [search]);

  const load = useCallback(async (nextPage: number) => {
    setLoading(true);
    setError(null);
    try {
      const from = period === 'all' ? undefined : new Date(Date.now() - HOURS[period] * 3_600_000).toISOString();
      const res = await adminScansApi.list({
        from, method: method || undefined, risk: risk || undefined, role: role || undefined,
        search: query || undefined, page: nextPage, pageSize: 50,
      });
      setItems((prev) => (nextPage === 1 ? res.items : [...prev, ...res.items]));
      setSummary(res.summary);
      setTotal(res.total);
      setPage(nextPage);
    } catch (err) {
      setError(apiErrorMessage(err, 'Scans could not be loaded'));
    } finally {
      setLoading(false);
    }
  }, [period, method, risk, role, query]);

  useEffect(() => { load(1); }, [load]);

  const count = (key: string) => summary?.byRisk.find((r) => r.risk === key)?.count ?? 0;
  const packaging = summary?.byMethod.find((m) => m.method === 'packaging')?.count ?? 0;
  const filtered = !!(method || risk || role || query);

  return (
    <div className="p-4 sm:p-6 space-y-5 max-w-7xl mx-auto">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="page-title flex items-center gap-2"><ScanLine size={22} className="text-brand-blue" /> Scans</h1>
          <p className="page-subtitle">Every product check made in the app (barcodes, QR and typed codes, and packaging photos) and what SpazaSure found.</p>
        </div>
        <div role="group" aria-label="Period" className="inline-flex rounded-xl border border-gray-200 bg-white p-1">
          {PERIODS.map((p) => (
            <button key={p.key} type="button" aria-pressed={period === p.key} onClick={() => setPeriod(p.key)}
              className={clsx('px-3 py-1.5 text-xs font-bold rounded-lg', period === p.key ? 'bg-brand-blue text-white' : 'text-gray-600 hover:bg-gray-100')}>
              {p.label}
            </button>
          ))}
        </div>
      </div>

      {/* The period at a glance; a card filters the list */}
      <div className="grid grid-cols-2 lg:grid-cols-5 gap-3">
        {[
          { label: 'Scans', value: summary?.scans ?? 0, onClick: () => { setRisk(''); setMethod(''); } },
          { label: 'People scanning', value: summary?.people ?? 0 },
          { label: 'High risk', value: count('high'), onClick: () => setRisk('high'), tone: 'text-red-600' },
          { label: 'Some concerns', value: count('medium'), onClick: () => setRisk('medium'), tone: 'text-amber-600' },
          { label: 'Packaging checks', value: packaging, onClick: () => setMethod('packaging') },
        ].map((c) => (
          <button key={c.label} type="button" disabled={!c.onClick} onClick={c.onClick}
            className="card p-4 text-left disabled:cursor-default enabled:hover:ring-2 enabled:hover:ring-brand-blue-light transition">
            <p className="text-[11px] font-bold text-gray-400 uppercase tracking-wider">{c.label}</p>
            <p className={clsx('mt-1 text-2xl font-black tabular-nums', c.tone ?? 'text-gray-900')}>{c.value.toLocaleString()}</p>
          </button>
        ))}
      </div>

      {summary && summary.topProducts.length > 0 && (
        <div className="card p-4">
          <p className="text-sm font-bold text-gray-900 mb-2">Most scanned products</p>
          <div className="flex flex-wrap gap-2">
            {summary.topProducts.map((p) => (
              <button key={p.name} type="button" onClick={() => setSearch(p.name)}
                className="inline-flex items-center gap-2 rounded-full border border-gray-200 bg-white px-3 py-1.5 text-xs font-semibold hover:border-brand-blue">
                {p.name} <span className="tabular-nums text-gray-500">{p.count}</span>
                {p.highRisk > 0 && <span className="rounded-full bg-red-50 text-red-700 px-1.5">{p.highRisk} high risk</span>}
              </button>
            ))}
          </div>
        </div>
      )}

      <div className="flex flex-wrap items-center gap-2">
        <div className="relative flex-1 min-w-[220px]">
          <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-gray-400" />
          <input className="input pl-9" placeholder="Search product, code or phone number" value={search}
            onChange={(e) => setSearch(e.target.value)} aria-label="Search scans" />
        </div>
        <select className="input w-auto" value={method} onChange={(e) => setMethod(e.target.value)} aria-label="How">
          <option value="">All checks</option>
          <option value="code">Barcode, QR or code</option>
          <option value="packaging">Packaging photos</option>
        </select>
        <select className="input w-auto" value={risk} onChange={(e) => setRisk(e.target.value)} aria-label="Result">
          <option value="">Any result</option>
          {Object.entries(RISKS).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </select>
        <select className="input w-auto" value={role} onChange={(e) => setRole(e.target.value)} aria-label="Who">
          <option value="">Everyone</option>
          {Object.entries(ROLES).map(([k, v]) => <option key={k} value={k}>{v}s</option>)}
        </select>
        {filtered && (
          <button type="button" className="text-sm font-semibold text-brand-blue"
            onClick={() => { setMethod(''); setRisk(''); setRole(''); setSearch(''); }}>
            Clear filters
          </button>
        )}
      </div>

      {error && (
        <div role="alert" className="flex items-center gap-3 rounded-2xl border border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
          <span className="flex-1">{error}</span>
          <button type="button" onClick={() => load(1)} className="inline-flex items-center gap-1.5 font-semibold">
            <RefreshCw size={13} /> Try again
          </button>
        </div>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-sm min-w-[860px]">
          <thead>
            <tr className="text-left text-xs text-gray-500 border-b border-gray-100">
              <th className="p-3">When</th>
              <th className="p-3">Who</th>
              <th className="p-3">How</th>
              <th className="p-3">Product</th>
              <th className="p-3">Result</th>
              <th className="p-3">Where</th>
            </tr>
          </thead>
          <tbody>
            {items.map((s) => {
              const r = RISKS[s.riskLevel ?? 'unknown'] ?? RISKS.unknown;
              return (
                <tr key={s.id} className="border-b border-gray-50 last:border-0">
                  <td className="p-3 whitespace-nowrap tabular-nums">{format(new Date(s.createdAt), 'd MMM, HH:mm')}</td>
                  <td className="p-3">
                    <p className="font-semibold text-gray-900">{s.person ?? 'Deleted account'}</p>
                    <p className="text-xs text-gray-500">{s.role ? ROLES[s.role] ?? s.role : ''}</p>
                  </td>
                  <td className="p-3">
                    <span className="inline-flex items-center gap-1.5 text-gray-700">
                      {s.method === 'packaging' ? <Camera size={14} /> : <QrCode size={14} />}
                      {s.method === 'packaging' ? 'Packaging' : 'Code'}
                    </span>
                  </td>
                  <td className="p-3">
                    <p className="font-semibold text-gray-900">{s.productName ?? 'Not identified'}</p>
                    {s.code && <p className="text-xs text-gray-500 font-mono">{s.code}</p>}
                  </td>
                  <td className="p-3">
                    <span className={clsx('inline-block rounded-full border px-2 py-0.5 text-xs font-bold', r.cls)}>{r.label}</span>
                    {s.verdict && s.verdict !== 'unknown' && (
                      <p className="text-xs text-gray-500 mt-1">{s.verdict === 'check_unavailable' ? 'Photo check unavailable' : s.verdict.replace(/_/g, ' ')}</p>
                    )}
                  </td>
                  <td className="p-3">
                    {s.latitude != null && s.longitude != null ? (
                      <a className="inline-flex items-center gap-1 text-brand-blue font-semibold" target="_blank" rel="noreferrer"
                        href={`https://www.openstreetmap.org/?mlat=${s.latitude}&mlon=${s.longitude}#map=16/${s.latitude}/${s.longitude}`}>
                        <MapPin size={13} /> Map
                      </a>
                    ) : <span className="text-gray-400">—</span>}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {!loading && items.length === 0 && !error && (
          <p className="p-10 text-center text-gray-400">{filtered ? 'No scans match these filters.' : 'No scans in this period yet.'}</p>
        )}
      </div>

      <div className="flex items-center justify-between text-sm text-gray-500">
        <span>Showing {items.length.toLocaleString()} of {total.toLocaleString()}</span>
        {items.length < total && (
          <button type="button" className="btn-primary inline-flex items-center gap-2" disabled={loading} onClick={() => load(page + 1)}>
            {loading && <Loader2 size={14} className="animate-spin" />} Load more
          </button>
        )}
        {loading && items.length === 0 && <Loader2 size={18} className="animate-spin" />}
      </div>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { GraduationCap, Building2, Truck, CheckCircle2, XCircle, Loader2, Plus, Bell, ExternalLink } from 'lucide-react';
import toast from 'react-hot-toast';
import { format, parseISO } from 'date-fns';
import clsx from 'clsx';
import {
  adminStudentsApi, adminDriversApi, apiErrorMessage,
  type AdminDeliveryDayRequest, type AdminStudent, type Residence, type ResidenceInput, type ResidenceRun, type Driver,
} from '../../services/api';
import AddressAutocomplete from '../../components/ui/AddressAutocomplete';

type Tab = 'runs' | 'students' | 'residences' | 'day-requests';
const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

/** Students, the residences they live in, and the delivery runs that serve each residence. */
export default function AdminStudentsPage() {
  const [tab, setTab] = useState<Tab>('runs');
  const tabs: { key: Tab; label: string; Icon: typeof Truck }[] = [
    { key: 'runs', label: 'Delivery runs', Icon: Truck },
    { key: 'students', label: 'Students', Icon: GraduationCap },
    { key: 'residences', label: 'Residences', Icon: Building2 },
    { key: 'day-requests', label: 'Day requests', Icon: Bell },
  ];
  return (
    <div className="max-w-5xl mx-auto space-y-5">
      <div>
        <h1 className="text-xl font-bold text-gray-900 flex items-center gap-2">
          <GraduationCap size={22} className="text-indigo-600" /> Students & Residences
        </h1>
        <p className="text-sm text-gray-500 mt-1">
          Verified students' orders go to their residence and are delivered together on the residence's delivery day.
        </p>
      </div>
      <div className="flex gap-2 border-b border-gray-200">
        {tabs.map(({ key, label, Icon }) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            className={clsx('flex items-center gap-1.5 px-3 py-2 text-sm font-semibold border-b-2 -mb-px',
              tab === key ? 'border-indigo-600 text-indigo-700' : 'border-transparent text-gray-500 hover:text-gray-800')}
          >
            <Icon size={15} /> {label}
          </button>
        ))}
      </div>
      {tab === 'runs' && <RunsTab />}
      {tab === 'students' && <StudentsTab />}
      {tab === 'residences' && <ResidencesTab />}
      {tab === 'day-requests' && <DeliveryDayRequestsTab />}
    </div>
  );
}

function DeliveryDayRequestsTab() {
  const [status, setStatus] = useState('pending');
  const [requests, setRequests] = useState<AdminDeliveryDayRequest[] | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = () => adminStudentsApi.deliveryDayRequests(status)
    .then(setRequests)
    .catch((e) => toast.error(apiErrorMessage(e, 'Could not load delivery day requests')));
  useEffect(() => { load(); }, [status]);

  const decide = async (request: AdminDeliveryDayRequest, approve: boolean) => {
    const note = approve ? '' : window.prompt('Why is this request being declined?');
    if (note === null) return;
    if (!approve && note.trim().length < 5) {
      toast.error('Please provide a short reason.');
      return;
    }
    setBusy(request.id);
    try {
      const result = await adminStudentsApi.decideDeliveryDayRequest(request.id, approve, note);
      toast.success(result.message ?? 'Saved');
      await load();
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not review this request'));
    } finally {
      setBusy(null);
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between gap-3">
        <p className="text-sm text-gray-500">Approving a request schedules that residence's weekly delivery day.</p>
        <select className="input w-auto" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="pending">Awaiting review</option>
          <option value="all">All requests</option>
          <option value="approved">Approved</option>
          <option value="declined">Declined</option>
          <option value="cancelled">Cancelled</option>
        </select>
      </div>
      {requests === null && <Loader2 className="animate-spin text-gray-400" />}
      {requests?.length === 0 && <p className="text-sm text-gray-500">No delivery day requests to show.</p>}
      {requests?.map((request) => (
        <div key={request.id} className="bg-white border border-gray-200 rounded-2xl p-4 flex flex-wrap items-start gap-3">
          <div className="flex-1 min-w-[240px]">
            <p className="font-bold text-gray-900">{request.residence} · {request.preferredDayName}</p>
            <p className="text-sm text-gray-700">{request.student || 'Student'}{request.room && ` · ${request.room}`}</p>
            <p className="text-xs text-gray-500">{request.campus} · {request.phone ?? 'No phone'}{request.email && ` · ${request.email}`}</p>
            <p className="text-xs text-gray-400 mt-1">Requested {format(parseISO(request.requestedAt), 'd MMM yyyy, HH:mm')} · {request.status}</p>
            {request.reviewNote && <p className="text-xs text-gray-500 mt-1">{request.reviewNote}</p>}
          </div>
          {request.status === 'pending' && (
            <div className="flex gap-2">
              <button disabled={busy === request.id} onClick={() => decide(request, true)}
                className="text-xs font-bold bg-emerald-600 text-white px-3 py-1.5 rounded-lg inline-flex items-center gap-1">
                {busy === request.id ? <Loader2 size={13} className="animate-spin" /> : <CheckCircle2 size={13} />} Schedule day
              </button>
              <button disabled={busy === request.id} onClick={() => decide(request, false)}
                className="text-xs font-bold border border-red-200 text-red-600 px-3 py-1.5 rounded-lg inline-flex items-center gap-1">
                <XCircle size={13} /> Decline
              </button>
            </div>
          )}
        </div>
      ))}
    </div>
  );
}

// ── Delivery runs ─────────────────────────────────────────────────────────

function RunsTab() {
  const [runs, setRuns] = useState<ResidenceRun[] | null>(null);
  const [drivers, setDrivers] = useState<Driver[]>([]);
  const [busy, setBusy] = useState<string | null>(null);

  const load = () => adminStudentsApi.runs().then(setRuns).catch((e) => toast.error(apiErrorMessage(e, 'Could not load delivery runs')));
  useEffect(() => {
    load();
    adminDriversApi.list().then((d) => setDrivers(d.filter((x) => x.isActive))).catch(() => {});
  }, []);

  const key = (r: ResidenceRun) => `${r.residenceId}/${r.date}`;

  const assign = async (run: ResidenceRun, driverId: string) => {
    if (!run.date) return;
    setBusy(key(run));
    try {
      const res = await adminStudentsApi.assignRun(run.residenceId, run.date, driverId || null);
      toast.success(res.message ?? 'Saved');
      await load();
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not allocate the driver'));
    } finally {
      setBusy(null);
    }
  };

  const notify = async (run: ResidenceRun) => {
    if (!run.date) return;
    const message = window.prompt(
      `Message every student in this run (${run.students}). Leave as is for the standard "on its way" message.`,
      `Your SpazaSure order is on its way to ${run.residence}. Have your delivery code ready.`);
    if (message === null) return;
    setBusy(key(run));
    try {
      const res = await adminStudentsApi.notifyRun(run.residenceId, run.date, message);
      toast.success(res.message ?? 'Sent');
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not notify the students'));
    } finally {
      setBusy(null);
    }
  };

  if (runs === null) return <Loader2 className="animate-spin text-gray-400" />;
  if (runs.length === 0) return <p className="text-sm text-gray-500">No paid student orders waiting for delivery.</p>;

  return (
    <div className="space-y-4">
      {runs.map((run) => (
        <div key={key(run)} className="bg-white border border-gray-200 rounded-2xl p-4">
          <div className="flex flex-wrap items-start gap-3">
            <div className="flex-1 min-w-[220px]">
              <p className="font-bold text-gray-900">{run.residence}</p>
              <p className="text-xs text-gray-500">{run.campus} · {run.address}</p>
              <p className="text-sm text-gray-800 mt-1">
                <strong>{run.date ? format(parseISO(run.date), 'EEEE d MMM') : 'No date'}</strong>
                {' · '}{run.orders} orders from {run.students} students · {run.suppliers.join(', ')}
              </p>
              {run.unassigned > 0
                ? <p className="text-xs font-semibold text-amber-700 mt-1">{run.unassigned} without a driver</p>
                : <p className="text-xs text-emerald-700 mt-1">Driver: {run.drivers.join(', ')}</p>}
            </div>
            <div className="flex items-center gap-2">
              <select
                className="input text-sm py-1.5"
                disabled={busy === key(run)}
                value=""
                onChange={(e) => e.target.value && assign(run, e.target.value)}
              >
                <option value="">Allocate a driver to all…</option>
                {drivers.map((d) => <option key={d.id} value={d.id}>{d.fullName} ({d.vehicleType})</option>)}
              </select>
              <button
                onClick={() => notify(run)}
                disabled={busy === key(run)}
                className="text-xs font-bold border border-indigo-200 text-indigo-700 px-3 py-2 rounded-lg hover:bg-indigo-50 inline-flex items-center gap-1"
              >
                <Bell size={13} /> Tell students
              </button>
            </div>
          </div>
          <table className="w-full text-xs mt-3">
            <thead className="text-gray-400 text-left">
              <tr><th className="py-1">Order</th><th>Student</th><th>Room / address</th><th>Supplier</th><th>Status</th><th>Driver</th></tr>
            </thead>
            <tbody>
              {run.items.map((o) => (
                <tr key={o.id} className="border-t border-gray-100">
                  <td className="py-1.5 font-semibold">{o.orderNumber}</td>
                  <td>{o.shopName}<div className="text-gray-400">{o.shopPhone}</div></td>
                  <td className="max-w-[220px]">{o.deliveryAddress}</td>
                  <td>{o.supplierName}</td>
                  <td>{o.status}</td>
                  <td>{o.driver?.fullName ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ))}
    </div>
  );
}

// ── Students ──────────────────────────────────────────────────────────────

function StudentsTab() {
  const [status, setStatus] = useState('pending');
  const [students, setStudents] = useState<AdminStudent[] | null>(null);

  const load = () => {
    setStudents(null);
    adminStudentsApi.students(status).then(setStudents).catch((e) => toast.error(apiErrorMessage(e, 'Could not load students')));
  };
  useEffect(load, [status]);

  const decide = async (s: AdminStudent, approve: boolean) => {
    const note = approve
      ? window.prompt(`Approve ${s.name || 'this student'} at ${s.campus}? Optional note:`, '')
      : window.prompt(`Why isn't ${s.name || 'this student'}'s card accepted? They will be told.`, '');
    if (note === null) return;
    try {
      const res = await adminStudentsApi.decide(s.id, approve, note);
      toast.success(res.message ?? 'Saved');
      load();
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not save'));
    }
  };

  return (
    <div className="space-y-3">
      <div className="flex gap-2">
        {['pending', 'approved', 'rejected', 'all'].map((s) => (
          <button key={s} onClick={() => setStatus(s)}
            className={clsx('text-xs font-semibold px-3 py-1.5 rounded-full border',
              status === s ? 'bg-indigo-600 text-white border-indigo-600' : 'border-gray-200 text-gray-600')}>
            {s[0].toUpperCase() + s.slice(1)}
          </button>
        ))}
      </div>
      {students === null && <Loader2 className="animate-spin text-gray-400" />}
      {students?.length === 0 && <p className="text-sm text-gray-500">No students here.</p>}
      {students?.map((s) => (
        <div key={s.id} className="bg-white border border-gray-200 rounded-2xl p-4">
          <div className="flex flex-wrap items-start gap-3">
            <div className="flex-1 min-w-[220px]">
              <p className="font-bold text-gray-900">{s.name || 'No name'} <span className="text-xs font-semibold text-gray-400">· {s.status}</span></p>
              <p className="text-xs text-gray-500">{s.phone} {s.email && `· ${s.email}`}</p>
              <p className="text-sm text-gray-800 mt-1">
                {s.campus} · student no. <strong>{s.studentNumber}</strong>
                {s.residence && <> · {s.residence}{s.room && `, ${s.room}`}</>}
              </p>
              {s.checkSummary && (
                <p className={clsx('text-xs mt-1', s.checkStatus === 'passed' ? 'text-emerald-700' : s.checkStatus === 'failed' ? 'text-red-600' : 'text-amber-700')}>
                  Card check ({s.checkStatus}): {s.checkSummary}
                </p>
              )}
              {s.checkDetails?.findings && (
                <ul className="mt-1 text-xs text-gray-600 list-disc pl-5">
                  {s.checkDetails.findings.map((f, i) => <li key={i}><strong>{f.label}</strong> ({f.status}): {f.detail}</li>)}
                </ul>
              )}
              {s.reviewNote && <p className="text-xs text-gray-400 mt-1">{s.reviewNote}</p>}
            </div>
            <div className="flex items-center gap-2">
              {s.cardUrl
                ? <a href={s.cardUrl} target="_blank" rel="noreferrer" className="text-xs font-semibold text-indigo-700 inline-flex items-center gap-1"><ExternalLink size={12} /> Card</a>
                : <span className="text-xs text-gray-400">No card yet</span>}
              {s.status !== 'approved' && s.cardUrl && (
                <button onClick={() => decide(s, true)} className="text-xs font-bold bg-emerald-600 text-white px-3 py-1.5 rounded-lg inline-flex items-center gap-1">
                  <CheckCircle2 size={13} /> Approve
                </button>
              )}
              {s.status !== 'rejected' && (
                <button onClick={() => decide(s, false)} className="text-xs font-bold border border-red-200 text-red-600 px-3 py-1.5 rounded-lg inline-flex items-center gap-1">
                  <XCircle size={13} /> Not accepted
                </button>
              )}
            </div>
          </div>
        </div>
      ))}
    </div>
  );
}

// ── Residences ────────────────────────────────────────────────────────────

const emptyForm = { name: '', campus: '', address: '', city: '', province: '', latitude: undefined as number | undefined, longitude: undefined as number | undefined, deliveryDay: undefined as number | undefined, cutoffHour: 18 };

function ResidencesTab() {
  const [list, setList] = useState<{ residence: Residence; students: number }[] | null>(null);
  const [form, setForm] = useState(emptyForm);
  const [editing, setEditing] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const load = () => adminStudentsApi.residences().then(setList).catch((e) => toast.error(apiErrorMessage(e, 'Could not load residences')));
  useEffect(() => { load(); }, []);

  const startEdit = (r: Residence) => {
    setEditing(r.id);
    setForm({ name: r.name, campus: r.campus, address: r.address, city: r.city ?? '', province: r.province, latitude: r.latitude, longitude: r.longitude, deliveryDay: r.deliveryDay ?? undefined, cutoffHour: r.cutoffHour });
  };

  const save = async () => {
    setSaving(true);
    const body: ResidenceInput = {
      ...form,
      city: form.city || null,
      clearDeliveryDay: editing !== null && form.deliveryDay === undefined,
    };
    try {
      const res = editing ? await adminStudentsApi.updateResidence(editing, body) : await adminStudentsApi.createResidence(body);
      toast.success(res.message ?? 'Saved');
      setForm(emptyForm);
      setEditing(null);
      load();
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not save the residence'));
    } finally {
      setSaving(false);
    }
  };

  const toggle = async (r: Residence) => {
    try {
      await adminStudentsApi.updateResidence(r.id, { isActive: !r.isActive });
      load();
    } catch (e) {
      toast.error(apiErrorMessage(e, 'Could not update'));
    }
  };

  const campuses = Array.from(new Set((list ?? []).map((x) => x.residence.campus)));

  return (
    <div className="space-y-5">
      <div className="bg-white border border-gray-200 rounded-2xl p-4 space-y-3">
        <p className="text-sm font-bold text-gray-900 flex items-center gap-1.5"><Plus size={15} /> {editing ? 'Edit residence' : 'Add a residence'}</p>
        <div className="grid sm:grid-cols-2 gap-3">
          <div>
            <label className="label">Residence name</label>
            <input className="input" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder="e.g. Sophiatown Res" />
          </div>
          <div>
            <label className="label">Campus</label>
            <input className="input" list="campuses" value={form.campus} onChange={(e) => setForm({ ...form, campus: e.target.value })} placeholder="e.g. University of Johannesburg, APK" />
            <datalist id="campuses">{campuses.map((c) => <option key={c} value={c} />)}</datalist>
          </div>
        </div>
        <div>
          <label className="label">Delivery address (main gate or reception)</label>
          <AddressAutocomplete
            value={form.address}
            confirmed={form.latitude !== undefined}
            onTextChange={(text) => setForm({ ...form, address: text, latitude: undefined, longitude: undefined })}
            onSelect={(s) => setForm({ ...form, address: s.label, city: s.city, province: s.province, latitude: s.latitude, longitude: s.longitude })}
          />
        </div>
        <div className="grid sm:grid-cols-2 gap-3">
          <div>
            <label className="label">Delivery day</label>
            <select className="input" value={form.deliveryDay ?? ''} onChange={(e) => setForm({ ...form, deliveryDay: e.target.value === '' ? undefined : Number(e.target.value) })}>
              <option value="">No delivery day scheduled</option>
              {days.map((d, i) => <option key={d} value={i}>{d}</option>)}
            </select>
          </div>
          <div>
            <label className="label">Order cut-off (the day before, hour)</label>
            <input className="input" type="number" min={0} max={23} value={form.cutoffHour} onChange={(e) => setForm({ ...form, cutoffHour: Number(e.target.value) })} />
            <p className="text-xs text-gray-400 mt-1">
              {form.deliveryDay === undefined
                ? 'Students can request a delivery day while none is scheduled.'
                : `Orders before ${days[(form.deliveryDay + 6) % 7]} ${String(form.cutoffHour).padStart(2, '0')}:00 go on that ${days[form.deliveryDay]}'s run.`}
            </p>
          </div>
        </div>
        <div className="flex gap-2">
          <button onClick={save} disabled={saving} className="btn-primary text-sm inline-flex items-center gap-2">
            {saving && <Loader2 size={14} className="animate-spin" />} {editing ? 'Save residence' : 'Add residence'}
          </button>
          {editing && <button onClick={() => { setEditing(null); setForm(emptyForm); }} className="text-sm text-gray-500">Cancel</button>}
        </div>
      </div>

      {list === null && <Loader2 className="animate-spin text-gray-400" />}
      {list?.length === 0 && <p className="text-sm text-gray-500">No residences yet. Add the first one above; students choose from this list.</p>}
      <div className="grid sm:grid-cols-2 gap-3">
        {list?.map(({ residence: r, students }) => (
          <div key={r.id} className={clsx('bg-white border rounded-2xl p-4', r.isActive ? 'border-gray-200' : 'border-gray-100 opacity-60')}>
            <p className="font-bold text-gray-900">{r.name}</p>
            <p className="text-xs text-gray-500">{r.campus}</p>
            <p className="text-xs text-gray-500 mt-1">{r.address}</p>
            <p className="text-sm mt-2">
              {r.nextDeliveryDate && r.deliveryDayName
                ? <>Delivers <strong>{r.deliveryDayName}s</strong> · next {format(parseISO(r.nextDeliveryDate), 'd MMM')} (order by {r.orderBy})</>
                : 'No delivery day scheduled'}
            </p>
            <p className="text-xs text-gray-500 mt-1">{students} verified students</p>
            <div className="flex gap-3 mt-2 text-xs font-semibold">
              <button onClick={() => startEdit(r)} className="text-indigo-700">Edit</button>
              <button onClick={() => toggle(r)} className="text-gray-500">{r.isActive ? 'Hide from students' : 'Show to students'}</button>
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import {
  Send, MessageSquareText, Mail, Search, X, AlertTriangle, CheckCircle2, XCircle, Loader2, UserRound,
} from 'lucide-react';
import toast from 'react-hot-toast';
import clsx from 'clsx';
import {
  adminDirectMessageApi, apiErrorMessage,
  type DirectChannel, type DirectMessagePreview, type DirectMessageStatus, type DirectPerson, type DirectResult,
} from '../../services/api';

const roleLabels: Record<string, string> = {
  customer: 'Shopper',
  spaza_owner: 'Spaza shop',
  supplier: 'Supplier',
  admin: 'Admin',
};

/** Splits a typed list on commas, semicolons and new lines. */
const entries = (text: string) => text.split(/[,;\n\r]+/).map((t) => t.trim()).filter(Boolean);

/**
 * An admin's own SMS or email to particular people: an account found by search, or any number or
 * address typed in. For one-to-one service messages; announcements to whole groups use SMS Announcements.
 * Links can prefill it: /admin/messages?channel=email&to=a@b.co.za
 */
export default function AdminDirectMessagesPage() {
  const [params] = useSearchParams();
  const [status, setStatus] = useState<DirectMessageStatus | null>(null);
  const [channel, setChannel] = useState<DirectChannel>(params.get('channel') === 'email' ? 'email' : 'sms');
  const [picked, setPicked] = useState<{ to: string; label: string }[]>([]);
  const [typed, setTyped] = useState(params.get('to') ?? '');
  const [subject, setSubject] = useState('');
  const [message, setMessage] = useState('');
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<DirectPerson[]>([]);
  const [searching, setSearching] = useState(false);
  const [preview, setPreview] = useState<DirectMessagePreview | null>(null);
  const [sending, setSending] = useState(false);
  const [results, setResults] = useState<DirectResult[] | null>(null);

  const sms = channel === 'sms';
  const to = useMemo(() => [...picked.map((p) => p.to), ...entries(typed)], [picked, typed]);

  useEffect(() => {
    adminDirectMessageApi.status()
      .then(setStatus)
      .catch((err) => toast.error(apiErrorMessage(err, 'Could not load messaging settings')));
  }, []);

  // Find accounts as the admin types (debounced)
  useEffect(() => {
    if (query.trim().length < 2) { setFound([]); return; }
    setSearching(true);
    const timer = window.setTimeout(() => {
      adminDirectMessageApi.people(query.trim())
        .then(setFound)
        .catch(() => setFound([]))
        .finally(() => setSearching(false));
    }, 300);
    return () => window.clearTimeout(timer);
  }, [query]);

  // Recheck recipients and the message as it will arrive (debounced)
  useEffect(() => {
    if (to.length === 0) { setPreview(null); return; }
    const timer = window.setTimeout(() => {
      adminDirectMessageApi.preview(channel, to, subject, message)
        .then(setPreview)
        .catch((err) => toast.error(apiErrorMessage(err, 'Could not load the preview')));
    }, 450);
    return () => window.clearTimeout(timer);
  }, [channel, to, subject, message]);

  const switchChannel = (next: DirectChannel) => {
    if (next === channel) return;
    // Phone numbers and email addresses don't carry over
    setChannel(next);
    setPicked([]);
    setTyped('');
    setPreview(null);
    setResults(null);
  };

  const add = (person: DirectPerson) => {
    const contact = sms ? person.phone : person.email;
    if (!contact) return;
    if (!picked.some((p) => p.to === contact)) setPicked((current) => [...current, { to: contact, label: person.name }]);
    setQuery('');
    setFound([]);
  };

  const configured = status ? (sms ? status.smsConfigured : status.emailConfigured) : true;
  const maxSms = status?.maxSmsCharacters ?? 459;
  const smsTooLong = sms && (preview?.sample?.characters ?? 0) > maxSms;
  const canSend = configured && !sending && message.trim().length > 0 && (sms || subject.trim().length > 0)
    && !!preview && preview.total > 0 && preview.invalid.length === 0 && !preview.tooMany && !smsTooLong;
  const optedOut = preview?.recipients.filter((r) => r.optedOut) ?? [];

  const send = async () => {
    if (!preview) return;
    const what = sms ? 'SMS' : 'email';
    const who = preview.total === 1 ? (preview.recipients[0]?.name ?? preview.recipients[0]?.to) : `${preview.total} people`;
    if (!window.confirm(`Send this ${what} to ${who}? This can't be undone.`)) return;
    setSending(true);
    try {
      const res = await adminDirectMessageApi.send(channel, to, subject, message);
      setResults(res.results);
      const failed = res.results.filter((r) => !r.sent).length;
      if (failed === 0) {
        toast.success(res.message ?? 'Sent');
        setPicked([]);
        setTyped('');
      } else {
        toast.error(res.message ?? `${failed} didn't go through`);
        // Keep only the ones that failed, ready to try again
        const failedTo = new Set(res.results.filter((r) => !r.sent).map((r) => r.to));
        setPicked([]);
        setTyped([...failedTo].join('\n'));
      }
    } catch (err) {
      toast.error(apiErrorMessage(err, `Could not send the ${what}`));
    } finally {
      setSending(false);
    }
  };

  return (
    <div className="max-w-3xl mx-auto space-y-5">
      <div>
        <h1 className="text-xl font-bold text-gray-900 flex items-center gap-2">
          <Send size={22} className="text-indigo-600" /> Direct Messages
        </h1>
        <p className="text-sm text-gray-500 mt-1">
          Send your own SMS or email to particular people: an account you find below, or any number or address you type.
          Use it for service messages, such as an order, an account or a follow-up. For announcements to whole groups, use SMS Announcements.
        </p>
      </div>

      <div className="inline-flex rounded-xl border border-gray-200 bg-white p-1">
        {([['sms', 'SMS', MessageSquareText], ['email', 'Email', Mail]] as const).map(([key, label, Icon]) => (
          <button
            key={key}
            onClick={() => switchChannel(key)}
            className={clsx('inline-flex items-center gap-2 px-4 py-2 rounded-lg text-sm font-semibold',
              channel === key ? 'bg-indigo-600 text-white' : 'text-gray-600 hover:bg-gray-50')}
          >
            <Icon size={16} /> {label}
          </button>
        ))}
      </div>

      {!configured && (
        <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-sm text-amber-800 flex gap-2">
          <AlertTriangle size={16} className="mt-0.5 flex-shrink-0" />
          {sms
            ? 'SMS isn\'t set up on the server yet (SMSPortal or Africa\'s Talking secrets).'
            : 'Email isn\'t set up on the server yet (the PROD_SMTP_* secrets).'}
        </div>
      )}

      <div className="bg-white border border-gray-200 rounded-2xl p-5 space-y-5">
        <div>
          <p className="text-sm font-bold text-gray-900 mb-2">To</p>
          <div className="relative">
            <Search size={16} className="absolute left-3 top-1/2 -translate-y-1/2 text-gray-400" />
            <input
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Find a shop, supplier or shopper by name, phone or email"
              className="w-full border border-gray-200 rounded-xl pl-9 pr-9 py-2.5 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-100 focus:border-indigo-300"
            />
            {searching && <Loader2 size={16} className="absolute right-3 top-1/2 -translate-y-1/2 animate-spin text-gray-400" />}
            {found.length > 0 && (
              <ul className="absolute z-10 mt-1 w-full bg-white border border-gray-200 rounded-xl shadow-lg max-h-72 overflow-auto">
                {found.map((p) => {
                  const contact = sms ? p.phone : p.email;
                  return (
                    <li key={p.userId}>
                      <button
                        onClick={() => add(p)}
                        disabled={!contact}
                        className="w-full text-left px-3 py-2 hover:bg-indigo-50 disabled:opacity-50 disabled:hover:bg-white flex items-center gap-3"
                      >
                        <UserRound size={16} className="text-gray-400 flex-shrink-0" />
                        <span className="min-w-0">
                          <span className="block text-sm font-semibold text-gray-900 truncate">{p.name}</span>
                          <span className="block text-xs text-gray-500 truncate">
                            {roleLabels[p.role] ?? p.role} · {contact ?? (sms ? 'no phone number' : 'no email address')}
                          </span>
                        </span>
                      </button>
                    </li>
                  );
                })}
              </ul>
            )}
          </div>

          {picked.length > 0 && (
            <div className="flex flex-wrap gap-2 mt-3">
              {picked.map((p) => (
                <span key={p.to} className="inline-flex items-center gap-1.5 bg-indigo-50 text-indigo-800 border border-indigo-200 rounded-full pl-3 pr-1.5 py-1 text-xs">
                  <span className="font-semibold">{p.label}</span>
                  <span className="text-indigo-500">{p.to}</span>
                  <button onClick={() => setPicked((c) => c.filter((x) => x.to !== p.to))} className="p-0.5 rounded-full hover:bg-indigo-100" aria-label={`Remove ${p.label}`}>
                    <X size={12} />
                  </button>
                </span>
              ))}
            </div>
          )}

          <textarea
            value={typed}
            onChange={(e) => setTyped(e.target.value)}
            rows={2}
            placeholder={sms
              ? 'Or type phone numbers, e.g. 082 123 4567, separated by commas or new lines'
              : 'Or type email addresses, separated by commas or new lines'}
            className="w-full mt-3 border border-gray-200 rounded-xl px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-100 focus:border-indigo-300"
          />
          <p className="text-xs text-gray-500 mt-1">Up to {status?.maxRecipients ?? 50} people at a time.</p>
        </div>

        {!sms && (
          <div>
            <p className="text-sm font-bold text-gray-900 mb-2">Subject</p>
            <input
              value={subject}
              onChange={(e) => setSubject(e.target.value)}
              maxLength={150}
              placeholder="e.g. About your SpazaSure order"
              className="w-full border border-gray-200 rounded-xl px-4 py-2.5 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-100 focus:border-indigo-300"
            />
          </div>
        )}

        <div>
          <div className="flex items-center justify-between mb-2">
            <p className="text-sm font-bold text-gray-900">Message</p>
            <button
              onClick={() => setMessage((m) => `${m}{name}`)}
              className="text-xs font-semibold text-indigo-600 hover:underline"
            >
              Insert {'{name}'}
            </button>
          </div>
          <textarea
            value={message}
            onChange={(e) => setMessage(e.target.value)}
            rows={sms ? 4 : 8}
            maxLength={sms ? 500 : status?.maxEmailCharacters ?? 5000}
            placeholder={sms
              ? 'Hi {name}, your order is ready for collection.'
              : 'Hi {name},\n\nThanks for joining SpazaSure...'}
            className="w-full border border-gray-200 rounded-xl px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-100 focus:border-indigo-300"
          />
          <p className="text-xs text-gray-500 mt-1">
            {'{name}'} becomes each person's first name when they have a SpazaSure account, otherwise "there".
            {!sms && ' Leave a blank line to start a new paragraph. Replies go to the reply-to address set on the server.'}
          </p>
        </div>

        {preview && (
          <div className="space-y-3">
            {preview.invalid.length > 0 && (
              <div className="rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">
                Not a valid {sms ? 'South African mobile number' : 'email address'}: <strong>{preview.invalid.join(', ')}</strong>. Fix or remove {preview.invalid.length === 1 ? 'it' : 'them'} to send.
              </div>
            )}
            {preview.tooMany && (
              <div className="rounded-xl border border-red-200 bg-red-50 p-3 text-sm text-red-700">
                That's {preview.total} people. Send to at most {status?.maxRecipients ?? 50} at a time.
              </div>
            )}
            {optedOut.length > 0 && (
              <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-sm text-amber-800 flex gap-2">
                <AlertTriangle size={16} className="mt-0.5 flex-shrink-0" />
                <span>
                  {optedOut.map((r) => r.name ?? r.to).join(', ')} turned off {sms ? 'SMS updates' : 'SpazaSure emails'}.
                  Only message them about something they need to know (their order, account or a question they asked), never promotions.
                </span>
              </div>
            )}

            {preview.recipients.length > 0 && (
              <div className="rounded-xl border border-gray-200">
                <p className="text-xs font-semibold text-gray-500 px-3 pt-3">Who gets it ({preview.total})</p>
                <ul className="divide-y divide-gray-100 max-h-56 overflow-auto">
                  {preview.recipients.map((r) => (
                    <li key={r.to} className="px-3 py-2 flex items-center justify-between gap-3 text-sm">
                      <span className="min-w-0">
                        <span className="font-medium text-gray-900">{r.name ?? 'Not a SpazaSure account'}</span>
                        {r.role && <span className="text-xs text-gray-500 ml-2">{roleLabels[r.role] ?? r.role}</span>}
                      </span>
                      <span className="text-gray-500 text-xs flex-shrink-0">{r.to}</span>
                    </li>
                  ))}
                </ul>
              </div>
            )}

            {preview.sample && (
              <div className="rounded-xl bg-gray-50 border border-gray-200 p-3">
                <p className="text-xs font-semibold text-gray-500 mb-2">
                  What {preview.recipients[0]?.name ?? 'the first person'} will receive
                </p>
                {sms ? (
                  <>
                    <p className="text-sm text-gray-900 bg-white border border-gray-200 rounded-xl p-3 whitespace-pre-wrap">{preview.sample.text}</p>
                    <p className={clsx('text-xs mt-2', smsTooLong ? 'text-red-600 font-semibold' : 'text-gray-500')}>
                      {preview.sample.characters} / {maxSms} characters
                      {(preview.sample.characters ?? 0) > 160 && !smsTooLong ? ' (sent as more than one SMS)' : ''}
                    </p>
                  </>
                ) : (
                  <>
                    <p className="text-sm text-gray-900 mb-2"><span className="text-gray-500">Subject:</span> {preview.sample.subject || '(add a subject)'}</p>
                    <iframe
                      title="Email preview"
                      sandbox=""
                      srcDoc={preview.sample.html}
                      className="w-full h-96 bg-white border border-gray-200 rounded-xl"
                    />
                  </>
                )}
              </div>
            )}
          </div>
        )}

        <div className="flex flex-wrap items-center gap-3 border-t border-gray-100 pt-4">
          <p className="text-sm text-gray-700 flex-1">
            {to.length === 0 ? 'Add who it goes to.' : preview ? <><strong>{preview.total}</strong> {preview.total === 1 ? 'person' : 'people'}</> : 'Checking…'}
          </p>
          <button onClick={send} disabled={!canSend} className="btn-primary inline-flex items-center gap-2 text-sm disabled:opacity-50">
            {sending ? <Loader2 size={16} className="animate-spin" /> : <Send size={16} />}
            Send {sms ? 'SMS' : 'email'}
          </button>
        </div>
      </div>

      {results && (
        <div className="bg-white border border-gray-200 rounded-2xl p-5">
          <p className="text-sm font-bold text-gray-900 mb-2">Last send</p>
          <ul className="space-y-1.5">
            {results.map((r) => (
              <li key={r.to} className="flex items-start gap-2 text-sm">
                {r.sent
                  ? <CheckCircle2 size={16} className="text-emerald-600 mt-0.5 flex-shrink-0" />
                  : <XCircle size={16} className="text-red-600 mt-0.5 flex-shrink-0" />}
                <span>
                  <span className="font-medium text-gray-900">{r.name ?? r.to}</span>
                  {r.name && <span className="text-gray-500 text-xs ml-2">{r.to}</span>}
                  {r.error && <span className="block text-xs text-red-600">{r.error}</span>}
                </span>
              </li>
            ))}
          </ul>
          <p className="text-xs text-gray-400 mt-3">
            "Sent" means the {sms ? 'SMS provider' : 'email service (Brevo)'} accepted it. Delivery to each {sms ? 'phone' : 'inbox'} shows in {sms ? 'the SMS provider\'s reports' : 'Brevo → Transactional → Logs'}.
          </p>
        </div>
      )}
    </div>
  );
}

import { useEffect, useState } from 'react';
import { MessageSquareText, Send, AlertTriangle, CheckCircle2, Loader2 } from 'lucide-react';
import toast from 'react-hot-toast';
import { format } from 'date-fns';
import clsx from 'clsx';
import { adminSmsApi, apiErrorMessage, type SmsBroadcastPreview } from '../../services/api';

const audiences: { key: string; label: string; help: string }[] = [
  { key: 'shops', label: 'Shop owners', help: 'Spaza shops that ticked "news and offers" when registering' },
  { key: 'customers', label: 'Customers', help: 'Shoppers who agreed to marketing in the app' },
  { key: 'waitlist', label: 'Website sign-ups', help: 'People who explicitly opted in to marketing SMS on spazasure.co.za' },
];

const DEFAULT_MESSAGE = 'Order your stock by Friday! Open the SpazaSure app to order.';
const MAX_SMS_CHARACTERS = 459;
const MAX_SMS_INPUT_CHARACTERS = 500;

/**
 * Announcement SMS to shop owners, customers and website sign-ups. Only people who agreed to marketing get it (POPIA
 * s69), and every SMS ends with an opt-out line added by the server ("Reply STOP to opt out." or
 * the public opt-out page when replies are unavailable).
 */
export default function AdminSmsPage() {
  const [chosen, setChosen] = useState<string[]>(['shops', 'customers']);
  const [message, setMessage] = useState(DEFAULT_MESSAGE);
  const [preview, setPreview] = useState<SmsBroadcastPreview | null>(null);
  const [sending, setSending] = useState(false);

  // Recount recipients and re-check the length as the admin types (debounced)
  useEffect(() => {
    const timer = window.setTimeout(() => {
      adminSmsApi.preview(chosen, message)
        .then(setPreview)
        .catch((err) => toast.error(apiErrorMessage(err, 'Could not load the SMS preview')));
    }, 400);
    return () => window.clearTimeout(timer);
  }, [chosen, message]);

  // Follow a running broadcast
  useEffect(() => {
    if (!preview?.last?.running) return;
    const timer = window.setInterval(() => {
      adminSmsApi.preview(chosen, message).then(setPreview).catch(() => {});
    }, 3000);
    return () => window.clearInterval(timer);
  }, [preview?.last?.running, chosen, message]);

  const tooLong = (preview?.characters ?? 0) > (preview?.maxCharacters ?? MAX_SMS_CHARACTERS);
  const running = preview?.last?.running === true;
  const canSend = !!preview?.configured && chosen.length > 0 && message.trim().length > 0
    && !tooLong && (preview?.recipients ?? 0) > 0 && !running && !sending;

  const toggle = (key: string) =>
    setChosen((current) => current.includes(key) ? current.filter((k) => k !== key) : [...current, key]);

  const send = async () => {
    if (!preview) return;
    const ok = window.confirm(
      `Send this SMS to ${preview.recipients} people?\n\n"${preview.text}"\n\n` +
      `Longer messages may be charged as multiple SMS segments by the provider. This can't be undone.`);
    if (!ok) return;
    setSending(true);
    try {
      const res = await adminSmsApi.send(chosen, message);
      toast.success(res.message ?? 'Sending');
      setPreview(await adminSmsApi.preview(chosen, message));
    } catch (err) {
      toast.error(apiErrorMessage(err, 'Could not send the SMS'));
    } finally {
      setSending(false);
    }
  };

  return (
    <div className="max-w-3xl mx-auto space-y-5">
      <div>
        <h1 className="text-xl font-bold text-gray-900 flex items-center gap-2">
          <MessageSquareText size={22} className="text-indigo-600" /> SMS Announcements
        </h1>
        <p className="text-sm text-gray-500 mt-1">
          Text an announcement of up to 459 characters (including the prefix and opt-out line) to shop owners, customers and website sign-ups. Only people who agreed to marketing receive it,
          and every SMS ends with a line telling them how to opt out. Longer messages may be charged as multiple SMS segments.
        </p>
      </div>

      {preview && !preview.configured && (
        <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-sm text-amber-800 flex gap-2">
          <AlertTriangle size={16} className="mt-0.5 flex-shrink-0" />
          SMS isn't set up yet. Add the SMSPortal client ID and API secret (PROD_SMSPORTAL_CLIENT_ID and
          PROD_SMSPORTAL_API_SECRET) as GitHub secrets and redeploy the backend.
        </div>
      )}

      <div className="bg-white border border-gray-200 rounded-2xl p-5 space-y-5">
        <div>
          <p className="text-sm font-bold text-gray-900 mb-2">Who gets it</p>
          <div className="grid sm:grid-cols-2 gap-2">
            {audiences.map((a) => (
              <label
                key={a.key}
                className={clsx('flex items-start gap-3 border rounded-xl p-3 cursor-pointer',
                  chosen.includes(a.key) ? 'border-indigo-300 bg-indigo-50' : 'border-gray-200')}
              >
                <input type="checkbox" className="mt-1" checked={chosen.includes(a.key)} onChange={() => toggle(a.key)} />
                <span>
                  <span className="text-sm font-semibold text-gray-900">{a.label}</span>
                  <span className="text-xs text-gray-500 ml-1">({preview?.byAudience?.[a.key] ?? 0})</span>
                  <span className="block text-xs text-gray-500 mt-0.5">{a.help}</span>
                </span>
              </label>
            ))}
          </div>
        </div>

        <div>
          <p className="text-sm font-bold text-gray-900 mb-2">Message</p>
          <textarea
            value={message}
            onChange={(e) => setMessage(e.target.value)}
            rows={3}
            maxLength={MAX_SMS_INPUT_CHARACTERS}
            className="w-full border border-gray-200 rounded-xl px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-100 focus:border-indigo-300"
          />
          {preview?.text && (
            <div className="mt-3 rounded-xl bg-gray-50 border border-gray-200 p-3">
              <p className="text-xs font-semibold text-gray-500 mb-1">What people will receive</p>
              <p className="text-sm text-gray-900">{preview.text}</p>
              <p className={clsx('text-xs mt-2', tooLong ? 'text-red-600 font-semibold' : 'text-gray-500')}>
                {preview.characters} / {preview.maxCharacters} characters
                {tooLong ? ': too long; shorten the message.' : ' (may use multiple SMS segments)'}
              </p>
            </div>
          )}
        </div>

        <div className="flex flex-wrap items-center gap-3 border-t border-gray-100 pt-4">
          <p className="text-sm text-gray-700 flex-1">
            {preview ? <><strong>{preview.recipients}</strong> people will get this SMS.</> : 'Counting recipients…'}
          </p>
          <button
            onClick={send}
            disabled={!canSend}
            className="btn-primary inline-flex items-center gap-2 text-sm disabled:opacity-50"
          >
            {sending ? <Loader2 size={16} className="animate-spin" /> : <Send size={16} />}
            Send SMS
          </button>
        </div>
      </div>

      {preview?.last && (
        <div className="bg-white border border-gray-200 rounded-2xl p-5">
          <p className="text-sm font-bold text-gray-900 flex items-center gap-2">
            {preview.last.running
              ? <><Loader2 size={16} className="animate-spin text-indigo-600" /> Sending…</>
              : <><CheckCircle2 size={16} className="text-emerald-600" /> Last announcement</>}
          </p>
          <p className="text-xs text-gray-500 mt-1">
            {format(new Date(preview.last.startedAt), 'd MMM yyyy, HH:mm')} by {preview.last.startedBy}
          </p>
          <p className="text-sm text-gray-800 mt-2">"{preview.last.text}"</p>
          <p className="text-sm mt-2">
            <strong>{preview.last.sent}</strong> sent
            {preview.last.failed > 0 && <>, <strong className="text-red-600">{preview.last.failed}</strong> failed</>}
            {' '}of {preview.last.total}
          </p>
          <p className="text-xs text-gray-400 mt-2">
            Delivery to each phone shows in the SMS provider's sent reports (SMSPortal → Reports). This history resets when the service restarts.
          </p>
        </div>
      )}
    </div>
  );
}

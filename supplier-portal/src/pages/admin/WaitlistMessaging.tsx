import { useEffect, useMemo, useState } from 'react';
import { Mail, Phone, MessageCircle, Send, X, Copy, Check, Loader2, Smartphone } from 'lucide-react';
import toast from 'react-hot-toast';
import clsx from 'clsx';
import { adminSmsApi, adminWaitlistApi, apiErrorMessage, type SmsBroadcastPreview, type WaitlistSignup } from '../../services/api';

export const ANDROID_APP = 'https://play.google.com/store/apps/details?id=com.spazasure.spazasure_app';
export const IPHONE_APP = 'https://apps.apple.com/za/app/spazasure/id6842252795';
export const SUPPLIER_DASHBOARD = 'https://portal.spazasure.co.za/register';

export const interestLabels: Record<string, string> = {
  customer: 'Shopper',
  spaza_owner: 'Spaza shop',
  supplier: 'Supplier',
  investor_partner: 'Investor / partner',
  government_ngo: 'Government / NGO',
};

/** Group names for the audience picker (plural). */
const groupLabels: Record<string, string> = {
  '': 'Everyone on the waitlist',
  spaza_owner: 'Spaza shops',
  supplier: 'Suppliers',
  customer: 'Shoppers',
  investor_partner: 'Investors and partners',
  government_ngo: 'Government and NGOs',
};

type Purpose = 'app' | 'dashboard' | 'call' | 'custom';

const purposeLabels: Record<Purpose, string> = {
  app: 'Download the app',
  dashboard: 'Open the supplier dashboard',
  call: 'Ask for a call',
  custom: 'Write my own',
};

/** The purpose that fits each kind of person by default. */
export const defaultPurpose = (interest?: string): Purpose =>
  interest === 'supplier' ? 'dashboard' : interest === 'investor_partner' || interest === 'government_ngo' ? 'call' : 'app';

/** A ready-made message; "{name}" is replaced per person where the channel allows it. */
export function template(purpose: Purpose, interest?: string): { subject: string; body: string } {
  switch (purpose) {
    case 'app':
      return {
        subject: 'SpazaSure is ready for you',
        body: interest === 'spaza_owner'
          ? `Hi {name}, thank you for your interest in SpazaSure. Download the SpazaSure app to register your shop, order stock and get your verified sticker. Android: ${ANDROID_APP} iPhone: ${IPHONE_APP}`
          : `Hi {name}, thank you for your interest in SpazaSure. Download the SpazaSure app to check products before you buy and find verified shops near you. Android: ${ANDROID_APP} iPhone: ${IPHONE_APP}`,
      };
    case 'dashboard':
      return {
        subject: 'List your products on SpazaSure',
        body: `Hi {name}, thank you for your interest in supplying through SpazaSure. Create your supplier account to list your products and receive orders from spaza shops near you: ${SUPPLIER_DASHBOARD}`,
      };
    case 'call':
      return {
        subject: 'Following up from SpazaSure',
        body: 'Hi {name}, thank you for reaching out to SpazaSure. We would love to set up a short call to hear more. When suits you this week?',
      };
    default:
      return { subject: 'A message from SpazaSure', body: 'Hi {name}, ' };
  }
}

const firstName = (w: WaitlistSignup) => (w.name ?? '').trim().split(/\s+/)[0] || 'there';
const personalise = (text: string, w?: WaitlistSignup) => text.split('{name}').join(w ? firstName(w) : 'there');
/** SMS goes to many people at once, so it can't be personalised. */
const forSms = (text: string) => text.replace(/Hi \{name\},?\s*/i, 'Hi, ').split('{name}').join('there');

/** A South African number for WhatsApp links (27…), or null. */
export function whatsappNumber(phone?: string | null): string | null {
  const digits = (phone ?? '').replace(/\D/g, '');
  if (digits.length === 10 && digits.startsWith('0')) return '27' + digits.slice(1);
  if (digits.length === 11 && digits.startsWith('27')) return digits;
  return null;
}

export const mailtoLink = (to: string, subject: string, body: string) =>
  `mailto:${encodeURIComponent(to)}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`;
export const whatsappLink = (number: string, text: string) => `https://wa.me/${number}?text=${encodeURIComponent(text)}`;

/** Email, call and WhatsApp buttons for one person, with a message that fits what they signed up as. */
export function ContactButtons({ w }: { w: WaitlistSignup }) {
  const t = template(defaultPurpose(w.interest), w.interest);
  const wa = whatsappNumber(w.phone);
  const btn = 'p-2 rounded-lg text-gray-400 transition-colors';
  return (
    <div className="flex items-center justify-end gap-0.5">
      {w.email && !w.unsubscribedAt && (
        <a className={clsx(btn, 'hover:text-brand-blue hover:bg-brand-blue-light')} title={`Email ${w.email}`}
          href={mailtoLink(w.email, t.subject, personalise(t.body, w))}>
          <Mail size={16} />
        </a>
      )}
      {w.phone && (
        <a className={clsx(btn, 'hover:text-brand-blue hover:bg-brand-blue-light')} title={`Call ${w.phone}`} href={`tel:${w.phone.replace(/\s/g, '')}`}>
          <Phone size={16} />
        </a>
      )}
      {wa && (
        <a className={clsx(btn, 'hover:text-emerald-600 hover:bg-emerald-50')} title="WhatsApp" target="_blank" rel="noreferrer"
          href={whatsappLink(wa, personalise(t.body, w))}>
          <MessageCircle size={16} />
        </a>
      )}
    </div>
  );
}

type Channel = 'sms' | 'email' | 'whatsapp';

/** What a set of people have in common ("supplier"), or "" when they're mixed. */
const commonInterest = (list: WaitlistSignup[]) =>
  list.length > 0 && list.every((p) => p.interest === list[0].interest) ? list[0].interest : '';

/**
 * Message a whole group of the waitlist ("As a"), or the people an admin ticked ([selected]):
 * SMS through SpazaSure, email from your mail app, or WhatsApp one by one.
 */
export function GroupMessageDialog({ initialInterest, selected, onClose, onSent }: {
  initialInterest: string;
  selected?: WaitlistSignup[];
  onClose: () => void;
  onSent?: () => void;
}) {
  const picked = selected && selected.length > 0 ? selected : null;
  const startInterest = picked ? commonInterest(picked) : initialInterest;
  const [interest, setInterest] = useState(startInterest);
  const [purpose, setPurpose] = useState<Purpose>(defaultPurpose(startInterest));
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');
  const [channel, setChannel] = useState<Channel>('sms');
  const [people, setPeople] = useState<WaitlistSignup[] | null>(null);
  const [sms, setSms] = useState<SmsBroadcastPreview | null>(null);
  const [sending, setSending] = useState(false);
  const [done, setDone] = useState<Set<string>>(new Set());

  // A new group or purpose fills in the matching message
  useEffect(() => {
    const t = template(purpose, interest || undefined);
    setSubject(t.subject);
    setBody(t.body);
  }, [purpose, interest]);

  // Everyone in the group (all pages), or just the ticked people
  useEffect(() => {
    if (picked) { setPeople(picked); return; }
    let cancelled = false;
    setPeople(null);
    (async () => {
      const all: WaitlistSignup[] = [];
      for (let page = 1; page <= 25; page++) {
        const res = await adminWaitlistApi.list({ interest: interest || undefined, page, pageSize: 200 });
        all.push(...res.items);
        if (all.length >= res.total || res.items.length === 0) break;
      }
      if (!cancelled) setPeople(all);
    })().catch((err) => toast.error(apiErrorMessage(err, 'Could not load the group')));
    return () => { cancelled = true; };
  }, [interest, picked]);

  const audiences = useMemo(() => [interest ? `waitlist:${interest}` : 'waitlist'], [interest]);

  // SMS: who would get it and the final text (with the opt-out line)
  useEffect(() => {
    if (channel !== 'sms') return;
    const t = window.setTimeout(() => {
      (picked ? adminSmsApi.previewPicked(picked.map((p) => p.id), forSms(body)) : adminSmsApi.preview(audiences, forSms(body)))
        .then(setSms).catch(() => setSms(null));
    }, 400);
    return () => window.clearTimeout(t);
  }, [channel, audiences, body, picked]);

  const emails = (people ?? []).filter((p) => p.email && !p.unsubscribedAt).map((p) => p.email);
  const whatsappPeople = (people ?? []).filter((p) => whatsappNumber(p.phone));

  const sendSms = async () => {
    if (!sms || sms.recipients === 0) return;
    if (!window.confirm(`Send this SMS to ${sms.recipients} ${sms.recipients === 1 ? 'person' : 'people'}?`)) return;
    setSending(true);
    try {
      const res = picked
        ? await adminSmsApi.send([], forSms(body), picked.map((p) => p.id))
        : await adminSmsApi.send(audiences, forSms(body));
      toast.success(res.message ?? 'Sending');
      onSent?.();
      onClose();
    } catch (err) {
      toast.error(apiErrorMessage(err, 'The SMS could not be sent'));
    } finally {
      setSending(false);
    }
  };

  const copyEmails = async () => {
    await navigator.clipboard.writeText(emails.join(', '));
    toast.success(`${emails.length} email addresses copied`);
  };

  const tab = (c: Channel, label: string, Icon: typeof Mail) => (
    <button type="button" onClick={() => setChannel(c)} aria-pressed={channel === c}
      className={clsx('flex-1 inline-flex items-center justify-center gap-2 rounded-lg px-3 py-2 text-sm font-bold',
        channel === c ? 'bg-brand-blue text-white' : 'text-gray-600 hover:bg-gray-100')}>
      <Icon size={15} /> {label}
    </button>
  );

  return (
    <div className="fixed inset-0 z-50 flex items-start justify-center overflow-y-auto bg-black/40 p-4" role="dialog" aria-modal="true">
      <div className="card w-full max-w-2xl p-6 my-8 space-y-4">
        <div className="flex items-center justify-between">
          <h2 className="text-lg font-black text-gray-900">
            {picked ? `Message ${picked.length} selected ${picked.length === 1 ? 'person' : 'people'}` : 'Message a group'}
          </h2>
          <button type="button" aria-label="Close" onClick={onClose} className="p-1.5 rounded-lg hover:bg-gray-100"><X size={18} /></button>
        </div>

        <div className="grid sm:grid-cols-2 gap-3">
          {picked ? (
            <div className="block">
              <span className="label">Who</span>
              <p className="input bg-gray-50">
                {picked.length} selected{interest ? ` · ${groupLabels[interest]}` : ' · mixed'}
              </p>
            </div>
          ) : (
            <label className="block">
              <span className="label">Who</span>
              <select className="select" value={interest} onChange={(e) => { setInterest(e.target.value); setPurpose(defaultPurpose(e.target.value)); }}>
                {Object.entries(groupLabels).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
              </select>
            </label>
          )}
          <label className="block">
            <span className="label">What for</span>
            <select className="select" value={purpose} onChange={(e) => setPurpose(e.target.value as Purpose)}>
              {Object.entries(purposeLabels).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
          </label>
        </div>

        <div className="inline-flex w-full gap-1 rounded-xl border border-gray-200 bg-white p-1">
          {tab('sms', 'SMS', Smartphone)}
          {tab('email', 'Email', Mail)}
          {tab('whatsapp', 'WhatsApp', MessageCircle)}
        </div>

        {channel === 'email' && (
          <label className="block">
            <span className="label">Subject</span>
            <input className="input" value={subject} onChange={(e) => setSubject(e.target.value)} />
          </label>
        )}
        <label className="block">
          <span className="label">Message {channel !== 'sms' && <span className="font-normal text-gray-400">({'{name}'} becomes each person&apos;s first name)</span>}</span>
          <textarea className="input min-h-[120px]" value={body} onChange={(e) => setBody(e.target.value)} />
        </label>

        {people === null ? (
          <div className="flex justify-center py-4"><Loader2 className="animate-spin text-brand-blue" /></div>
        ) : channel === 'sms' ? (
          <div className="space-y-3">
            <div className="rounded-xl bg-gray-50 p-3 text-sm">
              {sms ? (
                <>
                  <p className="font-semibold text-gray-900">
                    {sms.recipients} {sms.recipients === 1 ? 'person' : 'people'} agreed to SMS and will get it
                  </p>
                  {sms.text && <p className="mt-2 whitespace-pre-wrap text-gray-600">{sms.text}</p>}
                  <p className={clsx('mt-1 text-xs', sms.characters > sms.maxCharacters ? 'text-red-600 font-bold' : 'text-gray-400')}>
                    {sms.characters} of {sms.maxCharacters} characters
                  </p>
                  {!sms.configured && <p className="mt-1 text-xs font-bold text-amber-700">SMS isn&apos;t set up on the server yet.</p>}
                </>
              ) : <p className="text-gray-500">Checking who can get it…</p>}
            </div>
            <p className="text-xs text-gray-400">Only people who ticked the SMS box on the website get SMS. Everyone can reply or follow the link to opt out.</p>
            <div className="flex justify-end">
              <button type="button" className="btn-primary inline-flex items-center gap-2" onClick={sendSms}
                disabled={sending || !sms || sms.recipients === 0 || !sms.configured || sms.characters > sms.maxCharacters}>
                {sending ? <Loader2 size={14} className="animate-spin" /> : <Send size={14} />} Send SMS
              </button>
            </div>
          </div>
        ) : channel === 'email' ? (
          <div className="space-y-3">
            <p className="text-sm text-gray-700"><span className="font-bold">{emails.length}</span> email {emails.length === 1 ? 'address' : 'addresses'} {picked ? 'selected' : 'in this group'} (people who left the list are skipped).</p>
            <p className="text-xs text-gray-400">This opens your own email with everyone in BCC, so nobody sees the others&apos; addresses. {'{name}'} becomes &quot;there&quot; in a group email.</p>
            <div className="flex flex-wrap justify-end gap-2">
              <button type="button" className="btn-secondary inline-flex items-center gap-2" onClick={copyEmails} disabled={emails.length === 0}>
                <Copy size={14} /> Copy addresses
              </button>
              <a className={clsx('btn-primary inline-flex items-center gap-2', emails.length === 0 && 'pointer-events-none opacity-50')}
                href={`mailto:?bcc=${encodeURIComponent(emails.join(','))}&subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(personalise(body))}`}>
                <Mail size={14} /> Open in my email
              </a>
            </div>
            {emails.length > 50 && <p className="text-xs text-amber-700">Some email apps can&apos;t open this many addresses at once. If nothing opens, use Copy addresses and paste them into BCC.</p>}
          </div>
        ) : (
          <div className="space-y-2">
            <p className="text-sm text-gray-700">Tap each person to open WhatsApp with the message ready, then press send there.</p>
            {whatsappPeople.length === 0 && <p className="text-sm text-gray-400">Nobody in this group left a phone number.</p>}
            <ul className="max-h-72 overflow-y-auto divide-y divide-gray-100 rounded-xl border border-gray-100">
              {whatsappPeople.map((p) => (
                <li key={p.id} className="flex items-center gap-3 px-3 py-2">
                  <div className="flex-1 min-w-0">
                    <p className="text-sm font-semibold text-gray-900 truncate">{p.name || p.email}</p>
                    <p className="text-xs text-gray-400">{p.phone} · {interestLabels[p.interest] ?? p.interest}</p>
                  </div>
                  <a target="_blank" rel="noreferrer" href={whatsappLink(whatsappNumber(p.phone)!, personalise(body, p))}
                    onClick={() => setDone((d) => new Set(d).add(p.id))}
                    className={clsx('inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-xs font-bold',
                      done.has(p.id) ? 'bg-emerald-50 text-emerald-700' : 'bg-emerald-600 text-white hover:bg-emerald-700')}>
                    {done.has(p.id) ? <><Check size={13} /> Opened</> : <><MessageCircle size={13} /> WhatsApp</>}
                  </a>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>
    </div>
  );
}

import { useState } from 'react';
import { Eye, EyeOff, KeyRound, Loader2 } from 'lucide-react';
import toast from 'react-hot-toast';
import { accountApi, apiErrorMessage } from '../../services/api';

/** Why a new password isn't good enough, or null. Matches the server's rule. */
export function weakPassword(password: string): string | null {
  if (password.length < 8) return 'Use at least 8 characters.';
  if (!/[A-Za-z]/.test(password) || !/\d/.test(password)) return 'Use letters and at least one number.';
  return null;
}

/**
 * Change the signed-in person's password (suppliers and admins). Needs the current password;
 * other devices are signed out, this one stays signed in.
 */
export default function ChangePasswordCard() {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [show, setShow] = useState(false);
  const [saving, setSaving] = useState(false);

  const problem = next.length === 0 ? null : weakPassword(next);
  const mismatch = confirm.length > 0 && confirm !== next;
  const canSave = current.length > 0 && next.length > 0 && !problem && confirm === next && !saving;

  const save = async () => {
    setSaving(true);
    try {
      const res = await accountApi.changePassword(current, next);
      toast.success(res.message ?? 'Password changed');
      setCurrent('');
      setNext('');
      setConfirm('');
    } catch (err) {
      toast.error(apiErrorMessage(err, 'Could not change your password'));
    } finally {
      setSaving(false);
    }
  };

  const type = show ? 'text' : 'password';
  return (
    <div className="card p-5 space-y-4">
      <div className="flex items-start justify-between gap-3">
        <div>
          <p className="text-sm font-bold text-gray-900 flex items-center gap-2">
            <KeyRound size={16} className="text-brand-blue" /> Change password
          </p>
          <p className="text-xs text-ink-3 mt-0.5">You'll stay signed in here; other devices are signed out.</p>
        </div>
        <button type="button" className="text-xs font-semibold text-brand-blue inline-flex items-center gap-1"
          onClick={() => setShow((s) => !s)}>
          {show ? <EyeOff size={14} /> : <Eye size={14} />} {show ? 'Hide' : 'Show'}
        </button>
      </div>
      <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
        <div>
          <label className="label" htmlFor="currentPassword">Current password</label>
          <input id="currentPassword" type={type} autoComplete="current-password" className="input"
            value={current} onChange={(e) => setCurrent(e.target.value)} />
        </div>
        <div>
          <label className="label" htmlFor="newPassword">New password</label>
          <input id="newPassword" type={type} autoComplete="new-password" className="input"
            value={next} onChange={(e) => setNext(e.target.value)} />
          {problem && <p className="text-xs text-red-600 mt-1">{problem}</p>}
        </div>
        <div>
          <label className="label" htmlFor="confirmPassword">Confirm new password</label>
          <input id="confirmPassword" type={type} autoComplete="new-password" className="input"
            value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          {mismatch && <p className="text-xs text-red-600 mt-1">The passwords don't match.</p>}
        </div>
      </div>
      <div className="flex justify-end">
        <button type="button" className="btn-primary inline-flex items-center gap-2" disabled={!canSave} onClick={save}>
          {saving ? <Loader2 size={14} className="animate-spin" /> : <KeyRound size={14} />} Change password
        </button>
      </div>
    </div>
  );
}

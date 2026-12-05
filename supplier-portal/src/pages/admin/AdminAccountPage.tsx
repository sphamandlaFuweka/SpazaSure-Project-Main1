import { useEffect, useState } from 'react';
import { Loader2, Save, UserCircle2 } from 'lucide-react';
import toast from 'react-hot-toast';
import { adminTeamApi, apiErrorMessage } from '../../services/api';
import { useAuthStore } from '../../store/authStore';
import ChangePasswordCard from '../../components/account/ChangePasswordCard';

/** The signed-in admin's own account: their name and password. */
export default function AdminAccountPage() {
  const { user, adminProfile, setAdminProfile } = useAuthStore();
  const [name, setName] = useState(adminProfile?.displayName ?? '');
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (adminProfile?.displayName) setName(adminProfile.displayName);
  }, [adminProfile?.displayName]);

  const saveName = async () => {
    setSaving(true);
    try {
      const res = await adminTeamApi.updateMe(name.trim());
      toast.success(res.message ?? 'Saved');
      setAdminProfile(await adminTeamApi.me());
    } catch (err) {
      toast.error(apiErrorMessage(err, 'Could not save your name'));
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="p-6 compact:p-4 max-w-3xl mx-auto space-y-5">
      <div>
        <h1 className="page-title">My account</h1>
        <p className="page-subtitle">Your name and password for the admin console.</p>
      </div>

      <div className="card p-5 space-y-4">
        <p className="text-sm font-bold text-gray-900 flex items-center gap-2">
          <UserCircle2 size={16} className="text-brand-blue" /> Profile
        </p>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <div>
            <label className="label" htmlFor="displayName">Your name</label>
            <input id="displayName" className="input" maxLength={120} value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div>
            <label className="label" htmlFor="email">Email (used to sign in)</label>
            <input id="email" className="input bg-gray-50" value={adminProfile?.email ?? user?.email ?? ''} readOnly />
          </div>
        </div>
        <p className="text-xs text-ink-3">
          Role: <strong>{adminProfile?.title || (adminProfile?.isMaster ? 'Master admin' : 'Staff')}</strong>. Your role and
          access are set by a master admin on the Team page.
        </p>
        <div className="flex justify-end">
          <button type="button" className="btn-primary inline-flex items-center gap-2"
            disabled={saving || name.trim().length < 2 || name.trim() === (adminProfile?.displayName ?? '')}
            onClick={saveName}>
            {saving ? <Loader2 size={14} className="animate-spin" /> : <Save size={14} />} Save name
          </button>
        </div>
      </div>

      <ChangePasswordCard />
    </div>
  );
}

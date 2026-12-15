import { useState, useEffect } from 'react';
import { useNavigate, Link } from 'react-router-dom';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import toast from 'react-hot-toast';
import { Eye, EyeOff, ArrowRight, Package, TrendingUp, ShieldCheck, Users, Lock, BadgeCheck, MailCheck } from 'lucide-react';
import { useAuthStore } from '../../store/authStore';
import { Spinner } from '../../components/ui';
import { authApi, profileApi } from '../../services/api';
import { APP_TARGET } from '../../config/target';
import clsx from 'clsx';
import ConnectivityMap from '../../components/ui/ConnectivityMap';

/* ─── Schema ─── */
const schema = z.object({
  email: z.string().email('Invalid email address'),
  password: z.string().min(6, 'Password must be at least 6 characters'),
});
type FormData = z.infer<typeof schema>;

/* ─── Feature cards data ─── */
const features = [
  { icon: Package, title: 'Product Catalog', desc: 'Manage inventory with bulk pricing & smart restock alerts' },
  { icon: TrendingUp, title: 'Live Analytics', desc: 'Real-time revenue, orders & growth insights' },
  { icon: ShieldCheck, title: 'Compliance Hub', desc: 'CIPC, POPIA & document verification' },
  { icon: Users, title: 'Shop Network', desc: 'Connect with 1,000+ verified spaza shops' },
];

/* ─── Main Component ─── */
export default function LoginPage() {
  const [showPw, setShowPw] = useState(false);
  const [loading, setLoading] = useState(false);
  const activeRole = APP_TARGET;
  const [ready, setReady] = useState(false);
  const { setUser } = useAuthStore();
  const navigate = useNavigate();
  // Admins: the password was right and a sign-in code was emailed
  const [challenge, setChallenge] = useState<{ challengeId: string; email: string; signInEmail: string } | null>(null);
  const [code, setCode] = useState('');

  useEffect(() => { const t = setTimeout(() => setReady(true), 50); return () => clearTimeout(t); }, []);

  const { register, handleSubmit, formState: { errors } } = useForm<FormData>({
    resolver: zodResolver(schema),
  });

  const showError = (err: unknown) => {
    const response = (err as { response?: { status?: number; data?: { message?: string } } })?.response;
    if (response?.data?.message) toast.error(response.data.message);
    // No response at all: offline, or the browser blocked the request. Not a wrong password.
    else if (!response) toast.error("Can't reach SpazaSure right now. Check your connection and try again.");
    else if ((response.status ?? 0) >= 500) toast.error('Something went wrong on our side. Please try again in a few minutes.');
    else toast.error('Invalid email or password. Please try again.');
  };

  const onSubmit = async (data: FormData) => {
    setLoading(true);
    try {
      const res = await authApi.login(data.email, data.password, activeRole);
      if (!res.success) { toast.error(res.message || 'Login failed'); return; }
      if (res.data?.requiresCode) {
        setChallenge({ challengeId: res.data.challengeId, email: res.data.email, signInEmail: data.email });
        setCode('');
        toast.success(res.message || 'We emailed you a sign-in code.');
        return;
      }
      await completeSignIn(res.data, data.email);
    } catch (err: unknown) {
      showError(err);
    } finally {
      setLoading(false);
    }
  };

  const onSubmitCode = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!challenge || code.length !== 6) return;
    setLoading(true);
    try {
      const res = await authApi.verifyLoginCode(challenge.challengeId, code);
      if (!res.success) { toast.error(res.message || 'That code did not work'); return; }
      await completeSignIn(res.data, challenge.signInEmail);
    } catch (err: unknown) {
      showError(err);
    } finally {
      setLoading(false);
    }
  };

  const completeSignIn = async (
    session: { accessToken: string; refreshToken: string; expiresAt: string | number; role: string; userId: string },
    email: string,
  ) => {
    const data = { email };
    {
      const { accessToken, refreshToken, expiresAt, role, userId } = session;
      const userRole: 'supplier' | 'admin' = role === 'admin' ? 'admin' : 'supplier';
      if (userRole !== activeRole) {
        // The server already refuses these; this only guards against an unexpected response
        toast.error('Invalid credentials. Please try again.');
        return;
      }
      setUser({
        id: String(userId),
        email: data.email,
        companyName: userRole === 'admin' ? 'SpazaSure Admin' : '',
        role: userRole,
        tier: userRole === 'admin' ? 'gold' : 'basic',
        isVerified: userRole === 'admin',
        token: accessToken,
        refreshToken,
        tokenExpiresAt: typeof expiresAt === 'string' ? expiresAt : new Date(expiresAt).toISOString(),
      });

      // AuthResponse only carries token + role + userId — it doesn't include
      // companyName/tier/logoUrl, so the header/sidebar would otherwise show
      // a blank name and a hardcoded "Basic" badge forever. Hydrate the real
      // values from the profile endpoint now that we have a token to call it
      // with. Login still succeeds even if this fetch fails.
      if (userRole === 'supplier') {
        try {
          const profile = await profileApi.get();
          setUser({
            id: String(userId),
            email: profile.email || data.email,
            companyName: profile.companyName,
            role: userRole,
            tier: profile.tier,
            isVerified: profile.isVerified,
            logoUrl: profile.logoUrl,
            token: accessToken,
            refreshToken,
            tokenExpiresAt: typeof expiresAt === 'string' ? expiresAt : new Date(expiresAt).toISOString(),
          });
        } catch {
          // Non-fatal — dashboard will just show a blank company name/tier
          // until the Profile page is visited and refreshes the store.
        }
      }

      toast.success('Welcome back!');
      setTimeout(() => navigate(__APP_TARGET__ === 'admin' ? '/admin/dashboard' : '/dashboard'), 50);
    }
  };

  /* Stagger animation helper */
  const stagger = (delay: number) =>
    ready
      ? { opacity: 1, transform: 'translateY(0)', transition: `all 0.7s cubic-bezier(0.16,1,0.3,1) ${delay}ms` }
      : { opacity: 0, transform: 'translateY(24px)' };

  return (
    <div className="login-page relative min-h-[100dvh] w-full flex items-center justify-center p-3 lg:p-6 short:lg:p-4 bg-[#F5F7FF] overflow-x-hidden">
      {/* Paystack-style dotted map of our supplier network */}
      {/* The map covers the whole page; land and sea dots keep the left side from looking empty */}
      <ConnectivityMap ocean className="absolute inset-0 h-full w-full opacity-[0.35]" />
      <div className="relative z-10 w-full max-w-6xl flex flex-col lg:flex-row gap-4 lg:gap-8 lg:h-[min(640px,calc(100dvh-3rem))] short:lg:h-[calc(100dvh-2rem)]">

      {/* LEFT PANEL: headline, feature chips and studio shot */}
      <div className="hidden lg:flex lg:w-[48%] rounded-[1.75rem] relative flex-col overflow-hidden px-10 pt-12 short:px-8 short:pt-8 bg-gradient-to-br from-primary-700 via-primary-600 to-primary-500 shadow-2xl shadow-primary/20">
        <div className="absolute -top-24 -right-24 w-72 h-72 rounded-full bg-white/10 blur-2xl" />
        {/* Supplier network across southern Africa, behind the headline and photo */}
        <ConnectivityMap tone="dark" className="absolute inset-x-0 -top-[20%] w-full h-[120%] opacity-[0.25]" />
        <div className="absolute bottom-10 -left-20 w-64 h-64 rounded-full bg-accent/20 blur-3xl" />

        <div style={stagger(0)} className="relative z-10">
          <h2 className="text-[2.6rem] short:text-[2rem] font-black text-white leading-[1.1] tracking-tight">
            Simplify your spaza supply with our{' '}
            <span className="relative inline-block">
              dashboard
              <span className="absolute left-0 -bottom-1 w-full h-1 rounded-full bg-accent" />
            </span>
            .
          </h2>
          <p className="text-white/80 text-sm leading-relaxed mt-5 short:mt-3 max-w-sm">
            {activeRole === 'admin'
              ? 'Verify suppliers, review compliance documents and keep the SpazaSure marketplace running smoothly.'
              : 'Connect with thousands of verified spaza shops. Manage products, orders and payments in one place.'}
          </p>
          <div className="flex flex-wrap gap-2 mt-5 short:mt-3">
            {features.map(({ icon: Icon, title }) => (
              <span key={title} className="flex items-center gap-1.5 bg-white/15 border border-white/20 text-white text-xs font-semibold px-3 py-1.5 rounded-full">
                <Icon size={13} /> {title}
              </span>
            ))}
          </div>
        </div>

        <div style={stagger(150)} className="relative z-10 flex-1 min-h-0 flex items-end justify-center mt-6 short:mt-3">
          <img
            src="/studioshot_square_plain.webp"
            alt="Shop owner juggling groceries"
            className="max-h-full w-auto object-contain object-bottom" width={800} height={800} decoding="async"
            onError={(e) => { e.currentTarget.style.display = 'none'; }}
          />
        </div>
      </div>


      {/* ═══════════════════════════════════════════════════════
          RIGHT PANEL — Login form (45% desktop, full mobile)
          ═══════════════════════════════════════════════════════ */}
      <div className="flex-1 flex items-start lg:items-center justify-center relative py-8 short:py-4 lg:py-0">

        <div className="w-full max-w-[460px] bg-white/90 backdrop-blur-sm rounded-[2rem] border border-brand-blue-light shadow-2xl shadow-primary/10 px-6 sm:px-10 py-8 sm:py-10 short:py-6 short:sm:py-6">

          {/* Logo */}
          <div style={stagger(0)} className="flex flex-col items-center mb-6 short:mb-3">
            <img src="/spazasure_logo.png" alt="SpazaSure" width={56} height={56} className="w-14 h-14 short:w-10 short:h-10 object-contain mb-3 short:mb-1.5" />
            <h1 className="text-xl font-black text-gray-900 tracking-tight">SPAZASURE</h1>
            <p className="text-[10px] font-bold tracking-[0.2em] uppercase text-primary-400">{activeRole === 'admin' ? 'Admin Console' : 'Supplier Portal'}</p>
          </div>

          {/* Form card */}
          <div
            style={stagger(160)}
            className="p-2 sm:p-4 short:sm:py-2"
          >
            {/* Title */}
            <div className="mb-6 short:mb-4">
              <h2 className="text-2xl short:text-xl font-black text-gray-900 tracking-tight">
                {activeRole === 'admin' ? 'Welcome back, Admin' : 'Welcome back'}
              </h2>
              <p className="text-gray-500 text-sm mt-1">
                {activeRole === 'admin' ? 'Sign in to your admin dashboard' : 'Sign in to your supplier account'}
              </p>
            </div>

            {challenge ? (
              <form onSubmit={onSubmitCode} className="space-y-4 short:space-y-3">
                <div className="flex items-start gap-3 rounded-xl bg-primary-50 border border-primary-100 p-3 text-sm text-gray-700">
                  <MailCheck size={18} className="text-primary mt-0.5 flex-shrink-0" />
                  <span>We emailed a 6-digit sign-in code to <span className="font-semibold">{challenge.email}</span>. It works for 10 minutes.</span>
                </div>
                <div>
                  <label className="block text-xs font-semibold text-gray-700 mb-1.5">Sign-in code</label>
                  <input
                    value={code}
                    onChange={(e) => setCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    autoFocus
                    placeholder="123456"
                    className="w-full px-4 py-3 rounded-xl border text-lg tracking-[0.4em] font-bold text-center bg-gray-50 focus:bg-white border-gray-200 focus:border-[#607CC8] focus:ring-2 focus:ring-[#607CC8]/10 outline-none"
                  />
                </div>
                <button
                  type="submit"
                  disabled={loading || code.length !== 6}
                  className="w-full py-3.5 rounded-xl font-bold text-white text-sm transition-all duration-300 disabled:opacity-60 disabled:cursor-not-allowed"
                  style={{ background: 'linear-gradient(135deg, #25449A, #3F5DB0, #25449A)' }}
                >
                  <span className="flex items-center justify-center gap-2">
                    {loading ? <Spinner size="sm" /> : <>Verify and sign in <ArrowRight size={16} /></>}
                  </span>
                </button>
                <button type="button" onClick={() => setChallenge(null)} className="w-full text-xs font-semibold text-[#3F5DB0] hover:text-[#25449A]">
                  Didn't get it? Sign in again for a new code
                </button>
              </form>
            ) : (
            <form onSubmit={handleSubmit(onSubmit)} className="space-y-4 short:space-y-3">
              {/* Email */}
              <div>
                <label className="block text-xs font-semibold text-gray-700 mb-1.5">Email address</label>
                <input
                  type="email"
                  {...register('email')}
                  placeholder="you@company.co.za"
                  className={clsx(
                    'w-full px-4 py-3 rounded-xl border text-sm transition-all duration-200 outline-none',
                    'bg-gray-50 focus:bg-white',
                    errors.email
                      ? 'border-red-300 focus:border-red-400 focus:ring-2 focus:ring-red-100'
                      : 'border-gray-200 focus:border-[#607CC8] focus:ring-2 focus:ring-[#607CC8]/10'
                  )}
                />
                {errors.email && (
                  <p className="text-red-500 text-xs mt-1 font-medium">{errors.email.message}</p>
                )}
              </div>

              {/* Password */}
              <div>
                <label className="block text-xs font-semibold text-gray-700 mb-1.5">Password</label>
                <div className="relative">
                  <input
                    type={showPw ? 'text' : 'password'}
                    {...register('password')}
                    placeholder="••••••••"
                    className={clsx(
                      'w-full px-4 py-3 pr-11 rounded-xl border text-sm transition-all duration-200 outline-none',
                      'bg-gray-50 focus:bg-white',
                      errors.password
                        ? 'border-red-300 focus:border-red-400 focus:ring-2 focus:ring-red-100'
                        : 'border-gray-200 focus:border-[#607CC8] focus:ring-2 focus:ring-[#607CC8]/10'
                    )}
                  />
                  <button
                    type="button"
                    onClick={() => setShowPw(!showPw)}
                    className="absolute right-3 top-1/2 -translate-y-1/2 text-gray-400 hover:text-gray-600 transition-colors"
                    tabIndex={-1}
                  >
                    {showPw ? <EyeOff size={18} /> : <Eye size={18} />}
                  </button>
                </div>
                {errors.password && (
                  <p className="text-red-500 text-xs mt-1 font-medium">{errors.password.message}</p>
                )}
              </div>

              {/* Forgot password */}
              <div className="flex justify-end">
                <Link
                  to="/forgot-password"
                  className="text-xs font-semibold text-[#3F5DB0] hover:text-[#25449A] transition-colors"
                >
                  Forgot password?
                </Link>
              </div>

              {/* Submit button */}
              <button
                type="submit"
                disabled={loading}
                className="login-btn-shimmer relative w-full py-3.5 rounded-xl font-bold text-white text-sm overflow-hidden transition-all duration-300 hover:shadow-lg hover:shadow-[#25449A]/25 hover:-translate-y-0.5 disabled:opacity-60 disabled:cursor-not-allowed disabled:hover:translate-y-0"
                style={{
                  background: 'linear-gradient(135deg, #25449A, #3F5DB0, #25449A)',
                  backgroundSize: '200% 200%',
                }}
              >
                <span className="relative z-10 flex items-center justify-center gap-2">
                  {loading ? (
                    <Spinner size="sm" />
                  ) : (
                    <>
                      Sign in
                      <ArrowRight size={16} className="group-hover:translate-x-0.5 transition-transform" />
                    </>
                  )}
                </span>
              </button>
            </form>
            )}

            {/* Request access link (supplier only) */}
            {activeRole === 'supplier' && (
              <p className="text-center text-sm text-gray-500 mt-5">
                New supplier?{' '}
                <Link to="/register" className="font-semibold text-[#3F5DB0] hover:text-[#25449A] transition-colors">
                  Request to join
                </Link>
              </p>
            )}
          </div>

          {/* Trust badges */}
          <div style={stagger(280)} className="flex items-center justify-center gap-4 mt-6 short:hidden text-[11px] text-gray-400 font-medium">
            <span className="flex items-center gap-1"><Lock size={12} /> SSL Encrypted</span>
            <span className="w-1 h-1 rounded-full bg-gray-300" />
            <span className="flex items-center gap-1"><BadgeCheck size={12} /> CIPC Verified</span>
          </div>
        </div>
      </div>
      </div>

      {/* ═══════════════════════════════════════════════════════
          Inline Styles for animations
          ═══════════════════════════════════════════════════════ */}
      <style>{`
        /* Orb drift animations */
        .login-orb-1 { animation: orbDrift1 12s ease-in-out infinite; }
        .login-orb-2 { animation: orbDrift2 14s ease-in-out infinite; }
        .login-orb-3 { animation: orbDrift3 10s ease-in-out infinite; }
        @keyframes orbDrift1 {
          0%, 100% { transform: translate(0, 0); }
          33% { transform: translate(30px, 20px); }
          66% { transform: translate(-20px, 10px); }
        }
        @keyframes orbDrift2 {
          0%, 100% { transform: translate(0, 0); }
          33% { transform: translate(-25px, -15px); }
          66% { transform: translate(15px, -25px); }
        }
        @keyframes orbDrift3 {
          0%, 100% { transform: translate(0, 0) scale(1); }
          50% { transform: translate(20px, -20px) scale(1.1); }
        }

        /* Floating particles */
        .login-particle { animation: particleFloat 7s ease-in-out infinite; }
        @keyframes particleFloat {
          0%, 100% { transform: translateY(0) scale(1); opacity: 0.3; }
          50% { transform: translateY(-20px) scale(1.5); opacity: 0.7; }
        }

        /* ═══ 3D LOGO ANIMATIONS ═══ */
        .login-3d-logo-wrapper {
          width: 160px;
          height: 160px;
          display: flex;
          align-items: center;
          justify-content: center;
          perspective: 800px;
        }

        /* Main logo with 3D rotation */
        .login-3d-logo {
          width: 100px;
          height: 100px;
          position: relative;
          z-index: 10;
          transform-style: preserve-3d;
          animation: logo3DFloat 6s ease-in-out infinite, logo3DRotate 12s ease-in-out infinite;
        }
        .login-3d-logo-inner {
          width: 100%;
          height: 100%;
          border-radius: 24px;
          overflow: hidden;
          box-shadow:
            0 20px 60px rgba(0, 0, 0, 0.5),
            0 0 40px rgba(76, 175, 80, 0.3),
            inset 0 -4px 12px rgba(0, 0, 0, 0.2);
          border: 3px solid rgba(255, 255, 255, 0.15);
          transform-style: preserve-3d;
          backface-visibility: hidden;
        }

        @keyframes logo3DFloat {
          0%, 100% { transform: translateY(0) translateZ(0); }
          25% { transform: translateY(-8px) translateZ(10px); }
          50% { transform: translateY(-4px) translateZ(20px); }
          75% { transform: translateY(-10px) translateZ(5px); }
        }
        @keyframes logo3DRotate {
          0%, 100% { transform: rotateY(0deg) rotateX(0deg); }
          25% { transform: rotateY(8deg) rotateX(-4deg); }
          50% { transform: rotateY(-5deg) rotateX(6deg); }
          75% { transform: rotateY(6deg) rotateX(-3deg); }
        }

        /* Glow rings */
        .login-3d-ring {
          position: absolute;
          border-radius: 50%;
          border: 1.5px solid rgba(76, 175, 80, 0.2);
          top: 50%;
          left: 50%;
          transform: translate(-50%, -50%);
          animation: ringPulse 4s ease-in-out infinite;
        }
        .login-3d-ring-1 {
          width: 120px;
          height: 120px;
          border-color: rgba(76, 175, 80, 0.25);
          animation-delay: 0s;
        }
        .login-3d-ring-2 {
          width: 140px;
          height: 140px;
          border-color: rgba(76, 175, 80, 0.15);
          animation-delay: 0.8s;
        }
        .login-3d-ring-3 {
          width: 160px;
          height: 160px;
          border-color: rgba(76, 175, 80, 0.08);
          animation-delay: 1.6s;
        }
        @keyframes ringPulse {
          0%, 100% { transform: translate(-50%, -50%) scale(1); opacity: 0.6; }
          50% { transform: translate(-50%, -50%) scale(1.08); opacity: 1; }
        }

        /* Orbiting dots */
        .login-3d-orbit {
          position: absolute;
          width: 140px;
          height: 140px;
          top: 50%;
          left: 50%;
          transform: translate(-50%, -50%);
          animation: orbitSpin 8s linear infinite;
        }
        .login-3d-orbit-dot {
          position: absolute;
          width: 6px;
          height: 6px;
          border-radius: 50%;
          background: #607CC8;
          box-shadow: 0 0 8px rgba(76, 175, 80, 0.8), 0 0 20px rgba(76, 175, 80, 0.4);
        }
        .login-3d-orbit-dot-1 { top: 0; left: 50%; transform: translateX(-50%); background: #607CC8; }
        .login-3d-orbit-dot-2 { bottom: 0; left: 50%; transform: translateX(-50%); background: #81C784; }
        .login-3d-orbit-dot-3 { top: 50%; left: 0; transform: translateY(-50%); background: #F59E0B; box-shadow: 0 0 8px rgba(245, 158, 11, 0.8); }
        .login-3d-orbit-dot-4 { top: 50%; right: 0; transform: translateY(-50%); background: #3F5DB0; }
        @keyframes orbitSpin {
          from { transform: translate(-50%, -50%) rotate(0deg); }
          to { transform: translate(-50%, -50%) rotate(360deg); }
        }

        /* Reflection below logo */
        .login-3d-reflection {
          position: absolute;
          bottom: -20px;
          left: 50%;
          transform: translateX(-50%);
          width: 80px;
          height: 20px;
          background: radial-gradient(ellipse, rgba(76, 175, 80, 0.3) 0%, transparent 70%);
          filter: blur(4px);
          animation: reflectionPulse 3s ease-in-out infinite;
        }
        @keyframes reflectionPulse {
          0%, 100% { opacity: 0.5; transform: translateX(-50%) scaleX(1); }
          50% { opacity: 0.8; transform: translateX(-50%) scaleX(1.2); }
        }

        /* Brand text shimmer */
        .login-3d-text-shimmer {
          background: linear-gradient(90deg, #ffffff 0%, #607CC8 30%, #81C784 50%, #ffffff 70%, #607CC8 100%);
          background-size: 300% 100%;
          -webkit-background-clip: text;
          -webkit-text-fill-color: transparent;
          animation: textShimmer3D 4s ease-in-out infinite;
        }
        @keyframes textShimmer3D {
          0% { background-position: 100% 0; }
          100% { background-position: -100% 0; }
        }

        /* Subtitle wave */
        .login-3d-subtitle {
          animation: subtitleGlow 3s ease-in-out infinite;
        }
        @keyframes subtitleGlow {
          0%, 100% { opacity: 0.7; letter-spacing: 0.4em; }
          50% { opacity: 1; letter-spacing: 0.5em; }
        }

        /* Card shadow animation */
        .login-card-shadow {
          animation: cardShadow 4s ease-in-out infinite;
        }
        @keyframes cardShadow {
          0%, 100% { box-shadow: 0 25px 50px -12px rgba(0, 0, 0, 0.08), 0 0 0 1px rgba(0, 0, 0, 0.02); }
          50% { box-shadow: 0 30px 60px -15px rgba(0, 0, 0, 0.12), 0 0 0 1px rgba(0, 0, 0, 0.03); }
        }

        /* Button shimmer */
        .login-btn-shimmer::before {
          content: '';
          position: absolute;
          top: 0;
          left: -100%;
          width: 100%;
          height: 100%;
          background: linear-gradient(90deg, transparent, rgba(255,255,255,0.15), transparent);
          animation: shimmerSweep 3s ease-in-out infinite;
        }
        @keyframes shimmerSweep {
          0% { left: -100%; }
          50%, 100% { left: 100%; }
        }
      `}</style>
    </div>
  );
}

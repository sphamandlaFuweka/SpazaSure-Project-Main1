import { NavLink, useNavigate, useLocation } from 'react-router-dom';
import {
  LayoutDashboard, Package, ShoppingCart, BarChart2, User,
  LogOut, ChevronLeft, ChevronRight, Crown, Users, Bell, Sparkles, BadgeCheck, MessageSquareText, MessageSquareHeart,
} from 'lucide-react';
import clsx from 'clsx';
import { useEffect, useState } from 'react';
import { useAuthStore } from '../../store/authStore';
import { useOrderStore } from '../../store/orderStore';
import { TierBadge } from '../ui';
import { resolveUploadUrl } from '../../services/api';
import FeedbackDialog from '../ui/FeedbackDialog';

type NavItem = { to: string; icon: typeof LayoutDashboard; label: string };

const navSections: { title: string; items: NavItem[] }[] = [
  {
    title: 'Main menu',
    items: [
      { to: '/dashboard', icon: LayoutDashboard, label: 'Dashboard' },
      { to: '/orders',    icon: ShoppingCart,    label: 'Orders' },
      { to: '/feedback',  icon: MessageSquareText, label: 'Ratings & Disputes' },
      { to: '/products',  icon: Package,         label: 'Products' },
      { to: '/group-buy', icon: Users,           label: 'Group Buy Requests' },
    ],
  },
  {
    title: 'Business',
    items: [
      { to: '/analytics',     icon: BarChart2, label: 'Analytics' },
      { to: '/notifications', icon: Bell,      label: 'Notifications' },
      { to: '/subscription',  icon: Crown,     label: 'Subscription' },
      { to: '/profile',       icon: User,      label: 'Profile & Documents' },
    ],
  },
];

interface SidebarProps {
  collapsed: boolean;
  onToggle: () => void;
  mobileOpen: boolean;
  onClose: () => void;
}

export default function Sidebar({ collapsed, onToggle, mobileOpen, onClose }: SidebarProps) {
  const { user, logout } = useAuthStore();
  const { pendingCount, fetchPendingCount } = useOrderStore();
  const navigate = useNavigate();
  const location = useLocation();

  // Fetch pending order count on mount and poll every 60 seconds
  useEffect(() => {
    fetchPendingCount();
    const interval = setInterval(fetchPendingCount, 60_000);
    return () => clearInterval(interval);
  }, [fetchPendingCount]);

  const handleLogout = () => { logout(); navigate('/login'); };
  const [feedbackOpen, setFeedbackOpen] = useState(false);
  const onTopTier = user?.tier === 'gold';

  return (
    <aside
      className={clsx(
        'fixed inset-y-0 left-0 z-50 flex h-[100dvh] w-[264px] flex-col flex-shrink-0 bg-[#0E1B42] border-r border-white/5 text-white',
        'transition-transform duration-300 ease-in-out lg:sticky lg:top-0 lg:translate-x-0 lg:transition-[width] lg:duration-300',
        mobileOpen ? 'translate-x-0 shadow-card-xl' : '-translate-x-full',
        collapsed ? 'lg:w-[84px]' : 'lg:w-[264px]'
      )}
    >
      {/* Collapse toggle */}
      <button
        onClick={onToggle}
        aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
        className="absolute -right-3 top-8 z-10 hidden w-6 h-6 bg-[#1A2B63] border border-white/15 rounded-full lg:flex items-center justify-center shadow-card text-white/70 hover:text-white hover:bg-brand-blue transition-colors"
      >
        {collapsed ? <ChevronRight size={12} /> : <ChevronLeft size={12} />}
      </button>

      {/* Logo */}
      <div className={clsx('flex items-center gap-3 h-[72px] flex-shrink-0 border-b border-white/[0.06]', collapsed ? 'justify-center px-3' : 'px-5')}>
        <span className="w-10 h-10 rounded-xl bg-white flex items-center justify-center flex-shrink-0 shadow-sm">
          <img src="/spazasure_logo.png" alt="SpazaSure" className="w-8 h-8 object-contain" />
        </span>
        {!collapsed && (
          <div className="min-w-0">
            <p className="text-[17px] font-black text-white tracking-tight leading-none">SPAZASURE</p>
            <p className="mt-1 inline-flex text-[10px] font-extrabold uppercase tracking-wider text-brand-blue bg-brand-yellow px-2 py-0.5 rounded-full">Supplier Portal</p>
          </div>
        )}
      </div>

      {/* Nav */}
      <nav className={clsx('sidebar-scroll flex-1 overflow-y-auto pt-2 pb-4', collapsed ? 'px-3' : 'px-3')} aria-label="Main navigation">
        {navSections.map((section) => (
          <div key={section.title} className="mt-5 first:mt-2">
            {!collapsed && (
              <p className="px-3 mb-1.5 text-[10.5px] font-bold uppercase tracking-[0.14em] text-white/35">{section.title}</p>
            )}
            <div className="space-y-0.5">
              {section.items.map(({ to, icon: Icon, label }) => {
                const isActive = location.pathname.startsWith(to);
                const badge = to === '/orders' && pendingCount > 0 ? pendingCount : undefined;
                return (
                  <NavLink
                    key={to}
                    to={to}
                    onClick={onClose}
                    title={collapsed ? label : undefined}
                    aria-current={isActive ? 'page' : undefined}
                    className={clsx(
                      'group relative flex items-center rounded-xl text-[13.5px] font-semibold transition-colors duration-150',
                      collapsed ? 'justify-center h-10' : 'gap-3 px-3 h-10',
                      isActive
                        ? 'bg-white/[0.09] text-white'
                        : 'text-white/65 hover:bg-white/[0.05] hover:text-white'
                    )}
                  >
                    {isActive && <span className="absolute left-0 top-2 bottom-2 w-[3px] rounded-r-full bg-brand-yellow" aria-hidden="true" />}
                    <Icon size={17} className={clsx('flex-shrink-0', isActive ? 'text-brand-yellow' : 'text-white/55 group-hover:text-white')} />
                    {!collapsed && <span className="flex-1 truncate">{label}</span>}
                    {!collapsed && badge && (
                      <span className={clsx(
                        'text-[11px] font-black px-2 py-0.5 rounded-full min-w-[22px] text-center',
                        'bg-brand-yellow text-brand-blue'
                      )}>
                        {badge}
                      </span>
                    )}
                    {collapsed && badge && (
                      <span className="absolute top-1.5 right-1.5 w-2.5 h-2.5 bg-brand-yellow rounded-full ring-2 ring-[#0E1B42]" />
                    )}
                  </NavLink>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      {/* Upgrade card (reference: "Upgrade to Pro") */}
      {!collapsed && !onTopTier && (
        <div className="mx-3 mb-3 rounded-2xl bg-gradient-to-br from-brand-blue to-[#1A3278] ring-1 ring-white/10 p-4 text-white relative overflow-hidden">
          <div className="absolute -right-6 -top-6 w-24 h-24 rounded-full bg-white/10" aria-hidden="true" />
          <Sparkles size={18} className="text-brand-yellow" />
          <p className="mt-2 text-sm font-black leading-snug">Pay less commission</p>
          <p className="text-xs text-white/70 mt-1 leading-relaxed">Upgrade your plan to keep more of every order.</p>
          <button
            onClick={() => { onClose(); navigate('/subscription'); }}
            className="mt-3 w-full rounded-full bg-brand-yellow text-brand-blue text-xs font-extrabold py-2 hover:bg-accent-400 transition-colors"
          >
            View plans
          </button>
        </div>
      )}

      {/* Account */}
      <div className={clsx('border-t border-white/[0.06] py-3', collapsed ? 'px-3' : 'px-3')}>
        {user && !collapsed && (
          <div className="flex items-center gap-3 rounded-xl bg-white/[0.05] px-3 py-2.5 mb-2">
            <div className="w-9 h-9 rounded-full overflow-hidden bg-brand-yellow flex items-center justify-center font-black text-brand-blue flex-shrink-0">
              {user.logoUrl
                ? <img src={resolveUploadUrl(user.logoUrl)} alt="" className="w-full h-full object-cover" />
                : user.companyName.charAt(0).toUpperCase()}
            </div>
            <div className="min-w-0 flex-1">
              <p className="text-sm font-bold text-white truncate flex items-center gap-1">
                {user.companyName}
                {user.isVerified && <BadgeCheck size={14} className="text-emerald-400 flex-shrink-0" aria-label="Verified" />}
              </p>
              <div className="mt-0.5"><TierBadge tier={user.tier} /></div>
            </div>
          </div>
        )}
        <button
          onClick={() => setFeedbackOpen(true)}
          title={collapsed ? 'Send feedback' : undefined}
          className={clsx(
            'flex items-center rounded-xl text-[13.5px] font-semibold text-white/65 hover:bg-white/[0.05] hover:text-white transition-colors w-full h-10',
            collapsed ? 'justify-center' : 'gap-3 px-3'
          )}
        >
          <MessageSquareHeart size={16} className="flex-shrink-0" />
          {!collapsed && <span>Send feedback</span>}
        </button>
        <button
          onClick={handleLogout}
          title={collapsed ? 'Sign out' : undefined}
          className={clsx(
            'flex items-center rounded-xl text-[13.5px] font-semibold text-white/65 hover:bg-brand-red/15 hover:text-red-300 transition-colors w-full h-10',
            collapsed ? 'justify-center' : 'gap-3 px-3'
          )}
        >
          <LogOut size={16} className="flex-shrink-0" />
          {!collapsed && <span>Sign out</span>}
        </button>
      </div>
      {feedbackOpen && <FeedbackDialog onClose={() => setFeedbackOpen(false)} />}
    </aside>
  );
}

import { NavLink, useNavigate, useLocation } from 'react-router-dom';
import {
  LayoutDashboard, ScanLine, Users, ShieldCheck, Package, ShoppingCart, Bell,
  BarChart2, Settings, LogOut, ChevronLeft, ChevronRight, Flag, MapPin, UsersRound, Wallet, Landmark, Banknote, ArrowUpFromLine, ClipboardList,
  KeyRound, UserX, Truck, MessageSquareHeart, ListPlus, MailCheck, MessageSquareText, GraduationCap, Newspaper, Send,
} from 'lucide-react';
import clsx from 'clsx';
import { useEffect } from 'react';
import { useAuthStore } from '../../store/authStore';
import { useAdminBadgeStore } from '../../store/adminBadgeStore';
import { canOpenAdminPath } from '../../utils/adminAccess';

interface AdminSidebarProps {
  collapsed: boolean;
  onToggle: () => void;
  mobileOpen: boolean;
  onClose: () => void;
}

export default function AdminSidebar({ collapsed, onToggle, mobileOpen, onClose }: AdminSidebarProps) {
  const { user, adminProfile, logout } = useAuthStore();
  const { pendingSuppliers, pendingDocuments, pendingReports, pendingDeposits, pendingWithdrawals, fetchBadges } = useAdminBadgeStore();
  const navigate = useNavigate();
  const location = useLocation();

  // Fetch badge counts on mount and poll every 60 seconds
  useEffect(() => {
    fetchBadges();
    const interval = setInterval(fetchBadges, 60_000);
    return () => clearInterval(interval);
  }, [fetchBadges]);

  const handleLogout = () => { logout(); navigate('/login'); };

  // Grouped by the job an admin is doing, in the order a day usually goes: see how things
  // stand, look after people, run the marketplace, handle the money, deal with issues,
  // grow and communicate, then administer the platform.
  const allSections: { title: string; items: { to: string; icon: typeof Users; label: string; badge?: number }[] }[] = [
    {
      title: 'Overview',
      items: [
        { to: '/admin/dashboard', icon: LayoutDashboard, label: 'Dashboard' },
        { to: '/admin/analytics', icon: BarChart2,       label: 'Analytics' },
        { to: '/admin/projects',  icon: ClipboardList,   label: 'Projects & Impact' },
      ],
    },
    {
      title: 'Users & verification',
      items: [
        { to: '/admin/suppliers', icon: Users,       label: 'Suppliers, Shops & Customers', badge: pendingSuppliers || undefined },
        { to: '/admin/documents', icon: ShieldCheck, label: 'Documents', badge: pendingDocuments || undefined },
        { to: '/admin/shops-map', icon: MapPin,      label: 'Shops Map' },
      ],
    },
    {
      title: 'Marketplace',
      items: [
        { to: '/admin/products',   icon: Package,      label: 'Products' },
        { to: '/admin/orders',     icon: ShoppingCart, label: 'Orders' },
        { to: '/admin/group-buys', icon: UsersRound,   label: 'Group Buys' },
        { to: '/admin/deliveries', icon: Truck,        label: 'Deliveries' },
        { to: '/admin/students',   icon: GraduationCap, label: 'Students & Residences' },
      ],
    },
    {
      title: 'Money',
      items: [
        { to: '/admin/finance',     icon: Banknote,        label: 'Finance' },
        { to: '/admin/payouts',     icon: Wallet,          label: 'Supplier Payouts' },
        { to: '/admin/deposits',    icon: Landmark,        label: 'Wallet Deposits', badge: pendingDeposits || undefined },
        { to: '/admin/withdrawals', icon: ArrowUpFromLine, label: 'Wallet Withdrawals', badge: pendingWithdrawals || undefined },
      ],
    },
    {
      title: 'Support & safety',
      items: [
        { to: '/admin/reports',           icon: Flag,               label: 'Reports', badge: pendingReports || undefined },
        { to: '/admin/scans',             icon: ScanLine,           label: 'Scans' },
        { to: '/admin/feedback',          icon: MessageSquareHeart, label: 'Tester Feedback' },
        { to: '/admin/deletion-requests', icon: UserX,              label: 'Deletion Requests' },
      ],
    },
    {
      title: 'Growth & messages',
      items: [
        { to: '/admin/waitlist',      icon: ListPlus,  label: 'Waitlist' },
        { to: '/admin/emails',        icon: MailCheck, label: 'Automated Emails' },
        { to: '/admin/messages',      icon: Send,      label: 'Direct Messages' },
        { to: '/admin/sms',           icon: MessageSquareText, label: 'SMS Announcements' },
        { to: '/admin/news',          icon: Newspaper, label: 'App News' },
        { to: '/admin/notifications', icon: Bell,      label: 'Notifications' },
      ],
    },
    {
      title: 'Administration',
      items: [
        { to: '/admin/team',     icon: KeyRound, label: 'Team & Access' },
        { to: '/admin/settings', icon: Settings, label: 'Settings' },
      ],
    },
  ];

  // Each staff member only sees the areas their role includes (master admins see everything).
  const sections = allSections
    .map((section) => ({ ...section, items: section.items.filter((item) => canOpenAdminPath(adminProfile, item.to)) }))
    .filter((section) => section.items.length > 0);

  return (
    <aside
      className={clsx(
        'fixed inset-y-0 left-0 z-50 flex h-[100dvh] w-[264px] flex-col flex-shrink-0 bg-[#0E1B42] border-r border-white/5 text-white',
        'transition-transform duration-300 ease-in-out lg:sticky lg:top-0 lg:translate-x-0 lg:transition-[width] lg:duration-300',
        mobileOpen ? 'translate-x-0 shadow-card-xl' : '-translate-x-full',
        collapsed ? 'lg:w-[84px]' : 'lg:w-[264px]'
      )}
    >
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
            <p className="mt-1 inline-flex text-[10px] font-extrabold uppercase tracking-wider text-white bg-brand-red px-2 py-0.5 rounded-full">
              Admin Console
            </p>
          </div>
        )}
      </div>

      {/* Nav */}
      <nav className={clsx('sidebar-scroll flex-1 overflow-y-auto pt-2 pb-4', collapsed ? 'px-3' : 'px-3')} aria-label="Admin navigation">
        {sections.map((section) => (
          <div key={section.title} className="mt-5 first:mt-2">
            {!collapsed && (
              <p className="px-3 mb-1.5 text-[10.5px] font-bold uppercase tracking-[0.14em] text-white/35">{section.title}</p>
            )}
            <div className="space-y-0.5">
              {section.items.map(({ to, icon: Icon, label, badge }) => {
                const isActive = location.pathname.startsWith(to);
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
                        'bg-brand-red text-white'
                      )}>
                        {badge > 99 ? '99+' : badge}
                      </span>
                    )}
                    {collapsed && badge && (
                      <span className="absolute top-1.5 right-1.5 w-2.5 h-2.5 bg-brand-red rounded-full ring-2 ring-[#0E1B42]" />
                    )}
                  </NavLink>
                );
              })}
            </div>
          </div>
        ))}
      </nav>

      {/* Account */}
      <div className={clsx('border-t border-white/[0.06] py-3', collapsed ? 'px-3' : 'px-3')}>
        {!collapsed && (
          <div className="flex items-center gap-3 rounded-xl bg-white/[0.05] px-3 py-2.5 mb-2">
            <div className="w-9 h-9 rounded-full bg-brand-yellow text-brand-blue flex items-center justify-center font-black flex-shrink-0">
              {(adminProfile?.displayName || user?.email || 'A').charAt(0).toUpperCase()}
            </div>
            <div className="min-w-0">
              <p className="text-sm font-bold text-white truncate">{adminProfile?.displayName || 'Platform Admin'}</p>
              <p className="text-[11px] font-medium text-white/50 truncate">
                {adminProfile?.title || (adminProfile?.isMaster ? 'Master admin' : user?.email)}
              </p>
            </div>
          </div>
        )}
        <button
          onClick={handleLogout}
          aria-label="Sign out"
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
    </aside>
  );
}

import { Moon, Sun } from 'lucide-react';
import { useThemeStore } from '../../store/themeStore';

/** Switches the portal between light and dark mode. */
export default function ThemeToggle() {
  const { theme, toggle } = useThemeStore();
  const dark = theme === 'dark';
  return (
    <button
      type="button"
      onClick={toggle}
      aria-label={dark ? 'Switch to light mode' : 'Switch to dark mode'}
      title={dark ? 'Light mode' : 'Dark mode'}
      className="btn-icon w-10 h-10 bg-white border border-brand-blue-light"
    >
      {dark ? <Sun size={17} /> : <Moon size={17} />}
    </button>
  );
}

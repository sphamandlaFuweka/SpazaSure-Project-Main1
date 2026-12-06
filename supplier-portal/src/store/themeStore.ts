import { create } from 'zustand';

export type Theme = 'light' | 'dark';

const KEY = 'spazasure-theme';

/** The theme saved on this browser; light until someone chooses dark. */
function initialTheme(): Theme {
  try {
    const saved = localStorage.getItem(KEY);
    if (saved === 'light' || saved === 'dark') return saved;
  } catch { /* private mode */ }
  return 'light';
}

function apply(theme: Theme) {
  document.documentElement.classList.toggle('dark', theme === 'dark');
  document.documentElement.style.colorScheme = theme;
}

interface ThemeState {
  theme: Theme;
  setTheme: (theme: Theme) => void;
  toggle: () => void;
}

/** Light or dark mode for the portal, remembered on this browser. */
export const useThemeStore = create<ThemeState>((set, get) => {
  const theme = initialTheme();
  apply(theme);
  return {
    theme,
    setTheme: (next) => {
      apply(next);
      try { localStorage.setItem(KEY, next); } catch { /* private mode */ }
      set({ theme: next });
    },
    toggle: () => get().setTheme(get().theme === 'dark' ? 'light' : 'dark'),
  };
});

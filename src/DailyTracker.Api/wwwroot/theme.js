// Colour theme: a button switches between Light and Dark. The first visit follows this computer's setting. The choice is
// kept on this computer only. Loaded in the head so the right theme is set before the first paint.
(() => {
  const KEY = 'dt-theme';
  const media = window.matchMedia('(prefers-color-scheme: dark)');
  const saved = () => { try { return localStorage.getItem(KEY) || 'system'; } catch { return 'system'; } };
  const apply = choice => {
    const dark = choice === 'dark' || (choice === 'system' && media.matches);
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
    document.documentElement.style.colorScheme = dark ? 'dark' : 'light';
    document.dispatchEvent(new Event('themechange'));
  };
  apply(saved());
  media.addEventListener?.('change', () => { if (saved() === 'system') apply('system'); });
  document.addEventListener('DOMContentLoaded', () => {
    const btn = document.getElementById('theme');
    if (!btn) return;
    const isDark = () => document.documentElement.dataset.theme === 'dark';
    const paint = () => {
      // The label names the mode the button switches to.
      btn.textContent = isDark() ? 'Light mode' : 'Dark mode';
      btn.setAttribute('aria-pressed', String(isDark()));
      btn.setAttribute('aria-label', isDark() ? 'Switch to light mode' : 'Switch to dark mode');
    };
    btn.onclick = () => {
      const next = isDark() ? 'light' : 'dark';
      try { localStorage.setItem(KEY, next); } catch { /* storage blocked: the choice lasts for this page only */ }
      apply(next);
    };
    document.addEventListener('themechange', paint);
    paint();
  });
})();

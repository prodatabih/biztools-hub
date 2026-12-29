import { useTheme, type ThemeMode } from '../core/theme';
import { registeredModules } from '../modules';

const THEME_OPTIONS: readonly { value: ThemeMode; label: string }[] = [
  { value: 'system', label: 'Sistem' },
  { value: 'light', label: 'Svijetla' },
  { value: 'dark', label: 'Tamna' }
];

export function LandingPlaceholder() {
  const { mode, setMode } = useTheme();

  return (
    <div className="min-h-screen bg-ground text-ink">
      <header className="border-b border-rule bg-surface print:hidden">
        <div className="mx-auto flex max-w-5xl items-center justify-between gap-4 px-4 py-3">
          <div>
            <div className="text-lg font-bold tracking-tight text-ink">BizTools OS</div>
            <div className="text-xs text-ink-faint">Modularna poslovna platforma · biztools.ba</div>
          </div>

          <div
            className="inline-flex rounded border border-rule bg-surface p-0.5"
            role="group"
            aria-label="Izbor teme"
          >
            {THEME_OPTIONS.map((opt) => {
              const active = mode === opt.value;
              return (
                <button
                  key={opt.value}
                  type="button"
                  onClick={() => setMode(opt.value)}
                  className={
                    active
                      ? 'rounded bg-accent-wash px-2.5 py-1 text-xs font-semibold text-accent-ink'
                      : 'rounded px-2.5 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2 hover:text-ink'
                  }
                >
                  {opt.label}
                </button>
              );
            })}
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-5xl p-4">
        <section className="rounded border border-rule bg-surface">
          <div className="border-b border-rule px-4 py-3">
            <h1 className="text-xl font-semibold text-ink">BizTools OS — Temelj platforme (Faza 0)</h1>
            <p className="mt-0.5 text-sm text-ink-soft">
              Kostur modularnog monolita, App Shell sa skill-neapp tokenima i CI provjere su spremni za Fazu 1.
            </p>
          </div>
          <div className="space-y-2 px-4 py-4 text-sm text-ink-soft">
            <p>
              Status jezgre:{' '}
              <span className="inline-block rounded border border-good bg-good-wash px-1.5 py-0.5 text-xs font-medium text-good">
                ✓ Spremno za Fazu 1
              </span>
            </p>
            <p>
              Registrovani moduli:{' '}
              <span className="font-mono text-xs text-ink tabular">{registeredModules.length}</span>
            </p>
          </div>
        </section>
      </main>
    </div>
  );
}

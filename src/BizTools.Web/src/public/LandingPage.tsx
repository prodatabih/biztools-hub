import { Link } from 'react-router-dom';
import { useTheme, type ThemeMode } from '../core/theme';
import { useAuth } from '../core/lib/auth';
import { registeredModules } from '../modules';
import { Badge, Button, Card, CardHeader } from '../core/components/ui';

const THEME_OPTIONS: readonly { value: ThemeMode; label: string }[] = [
  { value: 'system', label: 'Sistem' },
  { value: 'light', label: 'Svijetla' },
  { value: 'dark', label: 'Tamna' }
];

export function LandingPage() {
  const { mode, setMode } = useTheme();
  const { user } = useAuth();

  const publicCards = registeredModules
    .filter((m) => Boolean(m.publicCard))
    .map((m) => ({ key: m.key, card: m.publicCard! }));

  return (
    <div className="min-h-screen bg-ground text-ink">
      <header className="border-b border-rule bg-surface print:hidden">
        <div className="mx-auto flex max-w-5xl flex-wrap items-center justify-between gap-3 px-4 py-3">
          <div>
            <div className="text-lg font-bold tracking-tight text-ink">BizTools OS</div>
            <div className="text-xs text-ink-faint">Modularna poslovna platforma za BiH · biztools.ba</div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <div
              className="inline-flex rounded border border-rule bg-surface p-0.5"
              role="group"
              aria-label="Izbor teme"
            >
              {THEME_OPTIONS.map((opt) => (
                <button
                  key={opt.value}
                  type="button"
                  onClick={() => setMode(opt.value)}
                  className={
                    mode === opt.value
                      ? 'rounded bg-accent-wash px-2 py-1 text-xs font-semibold text-accent-ink'
                      : 'rounded px-2 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2 hover:text-ink'
                  }
                >
                  {opt.label}
                </button>
              ))}
            </div>

            <Link to={user ? '/app' : '/prijava'}>
              <Button variant="primary">{user ? 'Otvori radni prostor' : 'Prijava u radni prostor'}</Button>
            </Link>
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-5xl space-y-6 p-4">
        <Card>
          <div className="px-6 py-8">
            <Badge tone="accent">BizTools OS · Hibridna platforma</Badge>
            <h1 className="mt-3 text-xl font-semibold text-ink">
              Jedinstveni poslovni operativni sistem za finansije, računovodstvo i kontroling
            </h1>
            <p className="mt-2 max-w-2xl text-sm text-ink-soft">
              Zajednička jezgra firmi, poslovnih partnera, dvoslojnog kontnog plana, zakonskih stopa BiH i jedinstvenog
              MCP pristupa iz AI klijenata — uz javne brze kalkulatore bez registracije.
            </p>
            <div className="mt-5 flex flex-wrap gap-3">
              <Link to={user ? '/app' : '/prijava'}>
                <Button variant="primary">{user ? 'Idi na Komandnu tablu' : 'Prijavi se ili kreiraj račun'}</Button>
              </Link>
            </div>
          </div>
        </Card>

        <Card>
          <CardHeader
            title="Javni brzi alati i moduli platforme"
            description="Kartice se dinamički generišu iz registrovanih modula BizTools OS-a."
          />
          <div className="grid grid-cols-1 gap-4 p-4 sm:grid-cols-2">
            {publicCards.length > 0 ? (
              publicCards.map(({ key, card }) => (
                <div key={key} className="flex flex-col justify-between rounded border border-rule bg-surface p-4">
                  <div>
                    <Badge tone="good">✓ Javno dostupno</Badge>
                    <h3 className="mt-2 text-base font-semibold text-ink">{card.title}</h3>
                    <p className="mt-1 text-sm text-ink-soft">{card.description}</p>
                  </div>
                  <div className="mt-4">
                    <Link to={card.publicRoute}>
                      <Button variant="secondary">{card.actionLabel}</Button>
                    </Link>
                  </div>
                </div>
              ))
            ) : (
              <div className="sm:col-span-2 rounded border border-rule bg-surface-2 p-4 text-sm text-ink-soft">
                Platformska jezgra (<span className="font-mono text-xs text-ink">BizTools.Core</span>) je aktivna.
                Javni kalkulatori modula <strong>Kamate</strong> i modul <strong>Analiza bilansa</strong> dodaju se u narednim fazama bez izmjene jezgre.
              </div>
            )}
          </div>
        </Card>
      </main>
    </div>
  );
}

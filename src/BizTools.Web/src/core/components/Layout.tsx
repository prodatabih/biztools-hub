import { useMemo, useState, type FormEvent, type ReactNode } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import { useTheme, type ThemeMode } from '../theme';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import { registeredModules } from '../../modules';
import { Button } from './ui';

interface NavItem {
  group: string;
  label: string;
  to: string;
  permissions?: string[];
  alwaysVisible?: boolean;
  moduleKey?: string;
}

const CORE_NAV_ITEMS: NavItem[] = [
  { group: 'Pregled', label: 'Komandna tabla', to: '/app', alwaysVisible: true },
  { group: 'Pregled', label: 'AI asistent', to: '/ai-asistent', alwaysVisible: true },
  { group: 'Pregled', label: 'Pretraga', to: '/pretraga', alwaysVisible: true },
  {
    group: 'Šifarnici',
    label: 'Firme i moduli',
    to: '/firme',
    permissions: [CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead]
  },
  {
    group: 'Šifarnici',
    label: 'Poslovni partneri',
    to: '/partneri',
    permissions: [CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead]
  },
  {
    group: 'Šifarnici',
    label: 'Kontni plan',
    to: '/kontni-plan',
    permissions: [CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead]
  },
  {
    group: 'Šifarnici',
    label: 'Regulatorni registar',
    to: '/regulatorni-registar',
    permissions: [CorePermissions.RegulatoryAllRead]
  },
  {
    group: 'Sistem',
    label: 'Korisnici i uloge',
    to: '/administracija',
    permissions: [CorePermissions.AdminUsersRead, CorePermissions.AdminOwnUsersRead, CorePermissions.AdminRolesRead]
  },
  {
    group: 'Sistem',
    label: 'AI postavke',
    to: '/ai-postavke',
    permissions: [CorePermissions.AdminUsersWrite]
  },
  {
    group: 'Sistem',
    label: 'Revizijski log',
    to: '/revizijski-log',
    permissions: [CorePermissions.AuditAllRead]
  },
  {
    group: 'Chat (MCP)',
    label: 'Pristup iz chata',
    to: '/mcp-pristup',
    permissions: [CorePermissions.McpUse]
  },
  {
    group: 'Chat (MCP)',
    label: 'Log poziva iz chata',
    to: '/mcp-pozivi',
    permissions: [CorePermissions.AuditAllRead]
  },
  { group: 'Podrška', label: 'Pomoć', to: '/pomoc', alwaysVisible: true }
];

const THEME_OPTIONS: readonly { value: ThemeMode; label: string }[] = [
  { value: 'system', label: 'Sistem' },
  { value: 'light', label: 'Svijetla' },
  { value: 'dark', label: 'Tamna' }
];

export function Layout({ children }: { children: ReactNode }) {
  const { user, logout, hasAnyPermission } = useAuth();
  const { activeTenant, isModuleEnabled } = useTenant();
  const { mode, setMode } = useTheme();
  const location = useLocation();
  const navigate = useNavigate();

  const [drawerOpen, setDrawerOpen] = useState(false);
  const [quickSearch, setQuickSearch] = useState('');

  const visibleItems = useMemo(() => {
    const moduleItems: NavItem[] = [];
    for (const mod of registeredModules) {
      if (!isModuleEnabled(mod.key)) continue;
      for (const item of mod.menuItems) {
        moduleItems.push({ ...item, moduleKey: mod.key });
      }
    }

    const all = [...CORE_NAV_ITEMS.slice(0, 3), ...moduleItems, ...CORE_NAV_ITEMS.slice(3)];
    if (import.meta.env.DEV) {
      all.push({ group: 'Podrška', label: 'Pregled dizajna', to: '/dizajn', alwaysVisible: true });
    }

    return all
      .filter((item) => {
        if (item.alwaysVisible) return true;
        if (!item.permissions || item.permissions.length === 0) return true;
        return hasAnyPermission(...item.permissions);
      })
      .map((item) => {
        if (
          item.to === '/administracija' &&
          !hasAnyPermission(CorePermissions.AdminUsersRead, CorePermissions.AdminUsersWrite)
        ) {
          return { ...item, label: 'Moji korisnici' };
        }
        return item;
      });
  }, [hasAnyPermission, isModuleEnabled]);

  const groupedNav = useMemo(() => {
    const groups = new Map<string, NavItem[]>();
    for (const item of visibleItems) {
      const list = groups.get(item.group) ?? [];
      list.push(item);
      groups.set(item.group, list);
    }
    return Array.from(groups.entries());
  }, [visibleItems]);

  const currentItem = visibleItems.find(
    (item) => location.pathname === item.to || (item.to !== '/app' && location.pathname.startsWith(`${item.to}/`))
  );
  const headerTitle = currentItem ? `${currentItem.group} · ${currentItem.label}` : 'BizTools OS';

  const handleQuickSearch = (e: FormEvent) => {
    e.preventDefault();
    const q = quickSearch.trim();
    if (q.length >= 2) {
      navigate(`/pretraga?q=${encodeURIComponent(q)}`);
      setDrawerOpen(false);
    }
  };

  const sidebarContent = (
    <div className="flex h-full flex-col bg-surface">
      <div className="border-b border-rule px-4 py-3">
        <Link to="/app" className="block" onClick={() => setDrawerOpen(false)}>
          <div className="text-lg font-bold tracking-tight text-ink">BizTools OS</div>
          <div className="text-xs text-ink-faint">Poslovna platforma · biztools.ba</div>
        </Link>

        {activeTenant && (
          <Link
            to="/app"
            onClick={() => setDrawerOpen(false)}
            className="mt-2.5 block rounded border border-rule bg-surface-2 px-2.5 py-1.5 text-xs hover:bg-accent-wash"
            title="Promijeni aktivnu firmu na glavnom ekranu"
          >
            <div className="flex items-center justify-between gap-1">
              <span className="text-[10px] font-semibold uppercase tracking-wider text-ink-faint">Aktivna firma</span>
              <span className="font-mono text-[10px] font-semibold text-accent">
                {activeTenant.jurisdiction === 'BrckoDistrikt' ? 'Brčko' : activeTenant.jurisdiction}
              </span>
            </div>
            <span className="block truncate font-medium text-ink">{activeTenant.name}</span>
          </Link>
        )}
      </div>

      <nav className="flex-1 overflow-y-auto px-3 py-3" aria-label="Glavna navigacija">
        {groupedNav.map(([group, items]) => (
          <div key={group} className="mb-4 last:mb-0">
            <div className="mb-1 px-2 text-[11px] font-semibold uppercase tracking-wider text-ink-faint">
              {group}
            </div>
            <ul className="space-y-0.5">
              {items.map((item) => (
                <li key={item.to}>
                  <NavLink
                    to={item.to}
                    end={item.to === '/app'}
                    onClick={() => setDrawerOpen(false)}
                    className={({ isActive }) =>
                      `block rounded px-2.5 py-1.5 text-sm transition-colors ${
                        isActive
                          ? 'bg-accent-wash font-semibold text-accent-ink'
                          : 'text-ink-soft hover:bg-surface-2 hover:text-ink'
                      }`
                    }
                  >
                    {item.label}
                  </NavLink>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </nav>

      <div className="border-t border-rule px-4 py-3">
        <div className="truncate text-sm font-medium text-ink">{user?.fullName}</div>
        <div className="truncate text-xs text-ink-soft">{user?.email}</div>
        <div className="mt-2">
          <Button
            variant="ghost"
            className="w-full justify-start px-2 py-1 text-xs"
            onClick={async () => {
              await logout();
              navigate('/prijava');
            }}
          >
            Odjava
          </Button>
        </div>
      </div>
    </div>
  );

  return (
    <div className="flex min-h-screen w-full overflow-x-hidden bg-ground text-ink">
      {/* Desktop sidebar */}
      <aside className="hidden w-72 shrink-0 border-r border-rule bg-surface lg:block print:hidden">
        <div className="sticky top-0 h-screen">{sidebarContent}</div>
      </aside>

      {/* Mobile drawer */}
      {drawerOpen && (
        <div className="fixed inset-0 z-40 flex lg:hidden print:hidden">
          <div className="fixed inset-0 bg-scrim" onClick={() => setDrawerOpen(false)} />
          <aside className="relative z-10 h-full w-72 max-w-[85vw] border-r border-rule bg-surface">
            {sidebarContent}
          </aside>
        </div>
      )}

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-20 flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-surface px-4 py-2.5 print:hidden">
          <div className="flex min-w-0 items-center gap-2">
            <Button
              variant="secondary"
              className="lg:hidden"
              onClick={() => setDrawerOpen(true)}
              aria-label="Otvori meni"
            >
              Meni
            </Button>
            <h1 className="truncate text-sm font-semibold text-ink">{headerTitle}</h1>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <form onSubmit={handleQuickSearch} className="hidden sm:block">
              <input
                type="search"
                value={quickSearch}
                onChange={(e) => setQuickSearch(e.target.value)}
                placeholder="Pretraga platforme…"
                aria-label="Brza pretraga platforme"
                className="w-48 rounded border border-rule bg-surface px-2.5 py-1 text-xs text-ink placeholder:text-ink-faint"
              />
            </form>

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
                        ? 'rounded bg-accent-wash px-2 py-1 text-xs font-semibold text-accent-ink'
                        : 'rounded px-2 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2 hover:text-ink'
                    }
                  >
                    {opt.label}
                  </button>
                );
              })}
            </div>
          </div>
        </header>

        <main className="mx-auto w-full max-w-5xl flex-1 space-y-4 p-4 print:max-w-none print:p-0">
          {children}
        </main>
      </div>
    </div>
  );
}

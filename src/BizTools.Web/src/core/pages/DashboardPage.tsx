import { useState, type FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type NotificationSeverity } from '../lib/api';
import { useTenant } from '../lib/tenant';
import { formatDateTime } from '../lib/format';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  EmptyState,
  ErrorNotice,
  Input,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar,
  type SemanticTone
} from '../components/ui';

function toTone(raw: string): SemanticTone {
  if (raw === 'good' || raw === 'warn' || raw === 'bad' || raw === 'accent') return raw;
  return 'neutral';
}

function severityToTone(severity: NotificationSeverity): SemanticTone {
  if (severity === 'Error') return 'bad';
  if (severity === 'Warning') return 'warn';
  if (severity === 'Success') return 'good';
  return 'accent';
}

function severityLabel(severity: NotificationSeverity): string {
  if (severity === 'Error') return 'Kritično';
  if (severity === 'Warning') return 'Upozorenje';
  if (severity === 'Success') return 'Završeno';
  return 'Obavijest';
}

export function DashboardPage() {
  const { tenants, activeTenantId, setActiveTenantId } = useTenant();
  const queryClient = useQueryClient();

  const query = useQuery({
    queryKey: ['core', 'dashboard', activeTenantId],
    queryFn: () => coreApi.dashboard(activeTenantId ?? undefined)
  });

  const notificationsQuery = useQuery({
    queryKey: ['core', 'notifications'],
    queryFn: () => coreApi.listNotifications(false, 10)
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => coreApi.markNotificationRead(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'notifications'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'dashboard', activeTenantId] });
    }
  });

  if (query.isLoading) return <Spinner />;
  if (query.isError) return <ErrorNotice error={query.error} onRetry={() => void query.refetch()} />;

  const data = query.data!;
  const notifications = notificationsQuery.data ?? [];

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 className="text-xl font-semibold text-ink">Komandna tabla</h2>
          {data.tenantName && (
            <p className="text-sm text-ink-soft">Aktivna firma: {data.tenantName}</p>
          )}
        </div>

        {tenants.length > 0 && (
          <div className="w-full sm:w-72">
            <label htmlFor="dashboard-tenant-switcher" className="mb-1 block text-xs font-medium text-ink-soft">
              Odaberi firmu
            </label>
            <select
              id="dashboard-tenant-switcher"
              value={activeTenantId ?? ''}
              onChange={(e) => setActiveTenantId(e.target.value)}
              className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm font-medium text-ink"
            >
              {tenants.map((t) => (
                <option key={t.id} value={t.id}>
                  {t.code} · {t.name}
                </option>
              ))}
            </select>
          </div>
        )}
      </div>

      {/* Osnovni pokazatelji */}
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Card className="p-4">
          <div className="text-xs font-medium text-ink-soft">Aktivne firme</div>
          <div className="mt-1 text-xl font-semibold text-ink tabular">{data.totalTenants}</div>
        </Card>
        <Card className="p-4">
          <div className="text-xs font-medium text-ink-soft">Poslovni partneri</div>
          <div className="mt-1 text-xl font-semibold text-ink tabular">{data.activePartners}</div>
        </Card>
        <Card className="p-4">
          <div className="text-xs font-medium text-ink-soft">Konta u kontnom planu</div>
          <div className="mt-1 text-xl font-semibold text-ink tabular">{data.companyAccountsCount}</div>
        </Card>
        <Card className="p-4">
          <div className="text-xs font-medium text-ink-soft">Nepročitana obavještenja</div>
          <div className="mt-1 text-xl font-semibold text-ink tabular">{data.unreadNotifications}</div>
        </Card>
      </div>

      {/* Brze akcije */}
      {data.quickActions.length > 0 && (
        <Card>
          <CardHeader title="Brze akcije" />
          <div className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-2 lg:grid-cols-4">
            {data.quickActions.map((a) => (
              <Link
                key={a.key}
                to={a.routeUrl}
                className="rounded border border-rule bg-surface p-3 hover:bg-surface-2"
              >
                <div className="text-sm font-semibold text-accent">{a.label}</div>
                <div className="mt-0.5 text-xs text-ink-soft">{a.description}</div>
              </Link>
            ))}
          </div>
        </Card>
      )}

      {/* Pregled po modulima */}
      <Card>
        <CardHeader title="Pregled aktivnih modula" />
        {data.widgets.length === 0 ? (
          <EmptyState
            title="Nema aktivnih modula"
            description="Uključite željene module u postavkama firme."
            action={
              <Link to="/firme">
                <Button variant="secondary">Firme i moduli</Button>
              </Link>
            }
          />
        ) : (
          <div className="grid grid-cols-1 gap-4 p-4 md:grid-cols-2">
            {data.widgets.map((w) => (
              <div key={`${w.moduleKey}-${w.widgetKey}`} className="rounded border border-rule p-4">
                <div className="flex items-start justify-between gap-2">
                  <div>
                    <h3 className="text-base font-semibold text-ink">{w.title}</h3>
                    {w.subtitle && <p className="text-xs text-ink-soft">{w.subtitle}</p>}
                  </div>
                  <Badge tone="accent">{w.moduleKey}</Badge>
                </div>
                <div className="mt-3 grid grid-cols-2 gap-2">
                  {w.metrics.map((m, idx) => (
                    <div key={idx} className="rounded border border-rule bg-surface-2 p-2">
                      <div className="text-xs text-ink-soft">{m.label}</div>
                      <div className="mt-0.5 flex items-center gap-1.5">
                        <Badge tone={toTone(m.tone)}>{m.value}</Badge>
                      </div>
                    </div>
                  ))}
                </div>
                {w.linkUrl && (
                  <div className="mt-3">
                    <Link to={w.linkUrl} className="text-xs font-medium text-accent hover:text-accent-ink">
                      {w.linkLabel ?? 'Otvori detalje →'}
                    </Link>
                  </div>
                )}
              </div>
            ))}
          </div>
        )}
      </Card>

      {/* Obavještenja i podsjetnici */}
      <Card>
        <CardHeader title="Obavještenja i podsjetnici" />
        {notificationsQuery.isLoading ? (
          <Spinner />
        ) : notifications.length === 0 ? (
          <EmptyState
            title="Nema novih obavještenja"
            description="Trenutno nema aktivnih podsjetnika za odabranu firmu."
          />
        ) : (
          <div className="divide-y divide-rule">
            {notifications.map((n) => (
              <div
                key={n.id}
                className={`flex flex-wrap items-start justify-between gap-3 px-4 py-3 ${n.isRead ? '' : 'bg-accent-wash'}`}
              >
                <div className="space-y-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge tone={severityToTone(n.severity)}>{severityLabel(n.severity)}</Badge>
                    <Badge tone="neutral">{n.moduleKey}</Badge>
                    <span className="text-sm font-semibold text-ink">{n.title}</span>
                    <span className="text-xs text-ink-faint tabular">{formatDateTime(n.createdAt)}</span>
                  </div>
                  <p className="text-xs text-ink-soft">{n.message}</p>
                </div>
                <div className="flex items-center gap-2">
                  {n.linkUrl && (
                    <Link to={n.linkUrl} className="text-xs font-medium text-accent hover:text-accent-ink">
                      Otvori →
                    </Link>
                  )}
                  {!n.isRead && (
                    <Button
                      variant="ghost"
                      disabled={markReadMutation.isPending}
                      onClick={() => markReadMutation.mutate(n.id)}
                    >
                      Označi pročitano
                    </Button>
                  )}
                </div>
              </div>
            ))}
          </div>
        )}
      </Card>
    </div>
  );
}

export function SearchPage() {
  const [params, setParams] = useSearchParams();
  const { activeTenantId } = useTenant();
  const queryTerm = params.get('q') ?? '';
  const [inputValue, setInputValue] = useState(queryTerm);

  const searchQuery = useQuery({
    queryKey: ['core', 'search', activeTenantId, queryTerm],
    queryFn: () => coreApi.search(queryTerm, activeTenantId ?? undefined),
    enabled: queryTerm.trim().length >= 2
  });

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    setParams(inputValue.trim() ? { q: inputValue.trim() } : {});
  };

  return (
    <Card>
      <CardHeader
        title="Univerzalna pretraga"
        description="Jednim upitom pretražite firme, poslovne partnere, kontni plan i aktivne module."
      />
      <Toolbar>
        <form onSubmit={handleSubmit} className="flex w-full flex-wrap items-center gap-2">
          <Input
            value={inputValue}
            onChange={(e) => setInputValue(e.target.value)}
            placeholder="Unesite najmanje 2 znaka (naziv, šifra, JIB, konto…)"
            className="flex-1 min-w-56"
          />
          <Button type="submit" variant="primary">
            Pretraži
          </Button>
        </form>
      </Toolbar>

      {queryTerm.trim().length < 2 ? (
        <EmptyState
          title="Unesite pojam za pretragu"
          description="Pretraga obuhvata sve dostupne firme, poslovne partnere, kontni plan i registrovane module."
        />
      ) : searchQuery.isLoading ? (
        <Spinner />
      ) : searchQuery.isError ? (
        <div className="p-4">
          <ErrorNotice error={searchQuery.error} onRetry={() => void searchQuery.refetch()} />
        </div>
      ) : (searchQuery.data?.length ?? 0) === 0 ? (
        <EmptyState
          title="Nema rezultata"
          description={`Za pojam "${queryTerm}" nije pronađen nijedan zapis u aktivnom opsegu.`}
        />
      ) : (
        <Table>
          <thead>
            <tr>
              <Th>Tip</Th>
              <Th>Naziv</Th>
              <Th>Detalji</Th>
              <Th>Modul</Th>
              <Th align="right">Akcija</Th>
            </tr>
          </thead>
          <tbody>
            {searchQuery.data!.map((hit) => (
              <tr key={`${hit.moduleKey}-${hit.entityType}-${hit.entityId}`} className="hover:bg-surface-2">
                <Td>
                  <Badge tone="neutral">{hit.entityType}</Badge>
                </Td>
                <Td className="font-medium">{hit.title}</Td>
                <Td className="text-ink-soft">{hit.subtitle ?? '—'}</Td>
                <Td>
                  <Badge tone="accent">{hit.moduleKey}</Badge>
                </Td>
                <Td align="right">
                  <Link to={hit.routeUrl} className="text-xs font-medium text-accent hover:text-accent-ink">
                    Otvori
                  </Link>
                </Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
    </Card>
  );
}

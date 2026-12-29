import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type AccountNaturalSide, type CompanyAccount } from '../lib/api';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  ConfirmDialog,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar
} from '../components/ui';

export function ChartOfAccountsPage() {
  const queryClient = useQueryClient();
  const { activeTenantId, activeTenant } = useTenant();
  const { hasAnyPermission } = useAuth();
  const canWrite = hasAnyPermission(CorePermissions.AccountsAssignedWrite, CorePermissions.AccountsAllWrite);

  const [search, setSearch] = useState('');
  const [classDigit, setClassDigit] = useState<string>('');
  const [layerFilter, setLayerFilter] = useState<'all' | 'synthetic' | 'analytic'>('all');
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<CompanyAccount | null>(null);
  const [confirmDeactivate, setConfirmDeactivate] = useState<CompanyAccount | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [naturalSide, setNaturalSide] = useState<AccountNaturalSide>('Debit');
  const [isSynthetic, setIsSynthetic] = useState(false);

  const listQuery = useQuery({
    queryKey: ['core', 'accounts', activeTenantId, search, classDigit, layerFilter],
    queryFn: () =>
      coreApi.listAccounts(activeTenantId!, {
        search: search || undefined,
        classDigit: classDigit !== '' ? Number(classDigit) : undefined,
        isSynthetic: layerFilter === 'all' ? undefined : layerFilter === 'synthetic'
      }),
    enabled: Boolean(activeTenantId)
  });

  const saveMutation = useMutation({
    mutationFn: () => {
      const payload = { code, name, naturalSide, isSynthetic, isActive: true };
      return editing
        ? coreApi.updateAccount(activeTenantId!, editing.id, payload)
        : coreApi.createAccount(activeTenantId!, payload);
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'accounts', activeTenantId] });
      setModalOpen(false);
      setNotice({ tone: 'good', text: `Konto ${saved.code} — ${saved.name} je sačuvano.` });
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Snimanje konta nije uspjelo.' });
    }
  });

  const deactivateMutation = useMutation({
    mutationFn: (acc: CompanyAccount) => coreApi.deactivateAccount(activeTenantId!, acc.id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'accounts', activeTenantId] });
      setConfirmDeactivate(null);
      setNotice({ tone: 'good', text: 'Konto je deaktivirano.' });
    }
  });

  if (!activeTenantId) {
    return (
      <Card>
        <EmptyState
          title="Nije odabrana firma"
          description="Odaberite firmu za pregled i uređivanje njenog kontnog plana."
          action={
            <Link to="/firme">
              <Button variant="primary">Otvori Firme</Button>
            </Link>
          }
        />
      </Card>
    );
  }

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title={`Kontni plan — ${activeTenant?.name ?? ''}`}
          description="Dvoslojni model: Sloj 1 (naslijeđeni zakonski okvir jurisdikcije) + Sloj 2 (analitička konta firme)."
          actions={
            canWrite && (
              <Button
                variant="primary"
                onClick={() => {
                  setEditing(null);
                  setCode('');
                  setName('');
                  setNaturalSide('Debit');
                  setIsSynthetic(false);
                  setModalOpen(true);
                }}
              >
                Novo konto
              </Button>
            )
          }
        />

        <Toolbar>
          <div className="flex flex-wrap items-center gap-2">
            <Input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Pretraga po broju ili nazivu…"
              className="w-56"
            />
            <select
              value={classDigit}
              onChange={(e) => setClassDigit(e.target.value)}
              aria-label="Filter klase konta"
              className="rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
            >
              <option value="">Sve klase (0–8)</option>
              {[0, 1, 2, 3, 4, 5, 6, 7, 8].map((c) => (
                <option key={c} value={c}>
                  Klasa {c}
                </option>
              ))}
            </select>
            <select
              value={layerFilter}
              onChange={(e) => setLayerFilter(e.target.value as typeof layerFilter)}
              aria-label="Filter sloja konta"
              className="rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
            >
              <option value="all">Sintetička i analitička</option>
              <option value="synthetic">Samo sintetička (Sloj 1)</option>
              <option value="analytic">Samo analitička (Sloj 2)</option>
            </select>
          </div>
        </Toolbar>

        {listQuery.isLoading ? (
          <Spinner />
        ) : listQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={listQuery.error} onRetry={() => void listQuery.refetch()} />
          </div>
        ) : (listQuery.data?.length ?? 0) === 0 ? (
          <EmptyState
            title="Nema pronađenih konta"
            description="Promijenite filter ili dodajte novo analitičko konto."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Konto</Th>
                <Th>Naziv</Th>
                <Th>Sloj</Th>
                <Th>Prirodna strana</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {listQuery.data!.map((acc) => (
                <tr key={acc.id} className="hover:bg-surface-2">
                  <Td className="font-mono text-xs tabular font-semibold">{acc.code}</Td>
                  <Td>{acc.name}</Td>
                  <Td>
                    <Badge tone={acc.isSynthetic ? 'neutral' : 'accent'}>
                      {acc.isSynthetic ? 'Sintetika' : 'Analitika'}
                    </Badge>
                  </Td>
                  <Td className="text-ink-soft">{acc.naturalSide === 'Debit' ? 'Duguje' : 'Potražuje'}</Td>
                  <Td align="right">
                    {canWrite && (
                      <div className="inline-flex items-center gap-1.5">
                        <Button
                          variant="secondary"
                          onClick={() => {
                            setEditing(acc);
                            setCode(acc.code);
                            setName(acc.name);
                            setNaturalSide(acc.naturalSide);
                            setIsSynthetic(acc.isSynthetic);
                            setModalOpen(true);
                          }}
                        >
                          Uredi
                        </Button>
                        <Button variant="ghost" onClick={() => setConfirmDeactivate(acc)}>
                          Deaktiviraj
                        </Button>
                      </div>
                    )}
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <Modal
        open={modalOpen}
        title={editing ? `Uredi konto — ${editing.code}` : 'Novo analitičko konto'}
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>
              Odustani
            </Button>
            <Button variant="primary" onClick={() => saveMutation.mutate()} disabled={saveMutation.isPending}>
              {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Broj konta" required hint="2–20 cifara, npr. 2110">
            <Input value={code} onChange={(e) => setCode(e.target.value)} />
          </Field>
          <Field label="Prirodni saldo">
            <Select value={naturalSide} onChange={(e) => setNaturalSide(e.target.value as AccountNaturalSide)}>
              <option value="Debit">Duguje</option>
              <option value="Credit">Potražuje</option>
            </Select>
          </Field>
          <Field label="Naziv konta" required className="sm:col-span-2">
            <Input value={name} onChange={(e) => setName(e.target.value)} />
          </Field>
          <div className="sm:col-span-2">
            <Checkbox label="Sintetičko konto" checked={isSynthetic} onChange={setIsSynthetic} />
          </div>
        </div>
      </Modal>

      <ConfirmDialog
        open={Boolean(confirmDeactivate)}
        title="Deaktiviraj konto"
        message={`Konto "${confirmDeactivate?.code} — ${confirmDeactivate?.name}" će biti deaktivirano iz kontnog plana firme.`}
        confirmLabel="Deaktiviraj"
        busy={deactivateMutation.isPending}
        onConfirm={() => confirmDeactivate && deactivateMutation.mutate(confirmDeactivate)}
        onCancel={() => setConfirmDeactivate(null)}
      />
    </div>
  );
}

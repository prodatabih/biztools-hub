import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  coreApi,
  type EntitySizeCategory,
  type Jurisdiction,
  type TenantSummary
} from '../lib/api';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  ReasonDialog,
  Select,
  Spinner,
  Table,
  Td,
  Textarea,
  Th,
  Toolbar
} from '../components/ui';
import { TenantAiModal } from '../components/TenantAiModal';

export function TenantsPage() {
  const queryClient = useQueryClient();
  const { hasAnyPermission, hasPermission } = useAuth();
  const { activeTenantId, setActiveTenantId, refetchTenants } = useTenant();

  const canWrite = hasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite);
  const canManageModules = hasPermission(CorePermissions.ModulesAllManage);

  const [includeInactive, setIncludeInactive] = useState(false);
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<TenantSummary | null>(null);
  const [modulesTenant, setModulesTenant] = useState<TenantSummary | null>(null);
  const [aiTenant, setAiTenant] = useState<TenantSummary | null>(null);
  const [pendingToggle, setPendingToggle] = useState<{ moduleKey: string; nextEnabled: boolean } | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Form state
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [jib, setJib] = useState('');
  const [jurisdiction, setJurisdiction] = useState<Jurisdiction>('FBiH');
  const [sizeCategory, setSizeCategory] = useState<EntitySizeCategory>('Small');
  const [isVatPayer, setIsVatPayer] = useState(true);
  const [currency, setCurrency] = useState('BAM');
  const [address, setAddress] = useState('');
  const [city, setCity] = useState('');
  const [registrationNumberMb, setRegistrationNumberMb] = useState('');
  const [activityCodeKd, setActivityCodeKd] = useState('');
  const [municipality, setMunicipality] = useState('');
  const [directorName, setDirectorName] = useState('');
  const [accountantName, setAccountantName] = useState('');
  const [accountantLicenseNumber, setAccountantLicenseNumber] = useState('');
  const [bankAccountNumber, setBankAccountNumber] = useState('');
  const [isVip, setIsVip] = useState(false);
  const [isActive, setIsActive] = useState(true);
  const [internalNotes, setInternalNotes] = useState('');

  const listQuery = useQuery({
    queryKey: ['core', 'tenants', includeInactive],
    queryFn: () => coreApi.listTenants(includeInactive)
  });

  const modulesQuery = useQuery({
    queryKey: ['core', 'tenant-modules', modulesTenant?.id],
    queryFn: () => coreApi.getTenantModules(modulesTenant!.id),
    enabled: Boolean(modulesTenant)
  });

  const saveMutation = useMutation({
    mutationFn: () => {
      const payload = {
        code,
        name,
        taxIdJib: jib,
        jurisdiction,
        sizeCategory,
        isVatPayer,
        currency,
        address: address || null,
        city: city || null,
        registrationNumberMb: registrationNumberMb || null,
        activityCodeKd: activityCodeKd || null,
        municipality: municipality || null,
        directorName: directorName || null,
        accountantName: accountantName || null,
        accountantLicenseNumber: accountantLicenseNumber || null,
        bankAccountNumber: bankAccountNumber || null,
        isVip,
        isActive,
        internalNotes: internalNotes || null
      };
      return editing ? coreApi.updateTenant(editing.id, payload) : coreApi.createTenant(payload);
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'tenants'] });
      void queryClient.invalidateQueries({ queryKey: ['statement'] });
      void queryClient.invalidateQueries({ queryKey: ['official-statement'] });
      void queryClient.invalidateQueries({ queryKey: ['aop-schemas'] });
      void queryClient.invalidateQueries({ queryKey: ['mappings'] });
      void queryClient.invalidateQueries({ queryKey: ['unmapped'] });
      void queryClient.invalidateQueries({ queryKey: ['trial-balance'] });
      void queryClient.invalidateQueries({ queryKey: ['snapshots'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-flow'] });
      void queryClient.invalidateQueries({ queryKey: ['equity-changes'] });
      void queryClient.invalidateQueries({ queryKey: ['financial-notes'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'dashboard'] });
      refetchTenants();
      setModalOpen(false);
      setNotice({
        tone: 'good',
        text: editing
          ? `Firma "${saved.name}" je uspješno ažurirana (${saved.jurisdiction}).`
          : `Firma "${saved.name}" je kreirana i naslijedila je zakonski kontni okvir (${saved.jurisdiction}). Kliknite „Aktiviraj“ za rad u ovoj firmi.`
      });
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Snimanje firme nije uspjelo.' });
    }
  });

  const toggleModuleMutation = useMutation({
    mutationFn: ({ reason }: { reason: string }) =>
      coreApi.setTenantModule(modulesTenant!.id, {
        moduleKey: pendingToggle!.moduleKey,
        isEnabled: pendingToggle!.nextEnabled,
        reason
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'tenant-modules', modulesTenant?.id] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'tenants'] });
      refetchTenants();
      setPendingToggle(null);
      setNotice({ tone: 'good', text: 'Status modula je ažuriran i zabilježen u revizijskom logu.' });
    },
    onError: (err) => {
      setPendingToggle(null);
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Promjena statusa modula nije uspjela.' });
    }
  });

  const openCreate = () => {
    setEditing(null);
    setCode('');
    setName('');
    setJib('');
    setJurisdiction('FBiH');
    setSizeCategory('Small');
    setIsVatPayer(true);
    setCurrency('BAM');
    setAddress('');
    setCity('');
    setRegistrationNumberMb('');
    setActivityCodeKd('');
    setMunicipality('');
    setDirectorName('');
    setAccountantName('');
    setAccountantLicenseNumber('');
    setBankAccountNumber('');
    setIsVip(false);
    setIsActive(true);
    setInternalNotes('');
    setModalOpen(true);
  };

  const openEdit = async (t: TenantSummary) => {
    setEditing(t);
    setCode(t.code);
    setName(t.name);
    setJib(t.taxIdJib);
    setJurisdiction(t.jurisdiction);
    setSizeCategory(t.sizeCategory);
    setIsVatPayer(t.isVatPayer);
    setCurrency(t.currency);
    setCity(t.city ?? '');
    setIsVip(t.isVip);
    setIsActive(t.isActive);
    setAddress('');
    setRegistrationNumberMb('');
    setActivityCodeKd('');
    setMunicipality('');
    setDirectorName('');
    setAccountantName('');
    setAccountantLicenseNumber('');
    setBankAccountNumber('');
    setInternalNotes('');
    setModalOpen(true);
    try {
      const detail = await coreApi.getTenant(t.id);
      setAddress(detail.address ?? '');
      setRegistrationNumberMb(detail.registrationNumberMb ?? '');
      setActivityCodeKd(detail.activityCodeKd ?? '');
      setMunicipality(detail.municipality ?? '');
      setDirectorName(detail.directorName ?? '');
      setAccountantName(detail.accountantName ?? '');
      setAccountantLicenseNumber(detail.accountantLicenseNumber ?? '');
      setBankAccountNumber(detail.bankAccountNumber ?? '');
      setInternalNotes(detail.internalNotes ?? '');
    } catch {
      // Već imamo osnovne podatke
    }
  };

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Firme i moduli"
          actions={
            canWrite && (
              <Button variant="primary" onClick={openCreate}>
                Nova firma
              </Button>
            )
          }
        />

        <Toolbar>
          <Checkbox
            label="Prikaži i neaktivne firme"
            checked={includeInactive}
            onChange={setIncludeInactive}
          />
        </Toolbar>

        {listQuery.isLoading ? (
          <Spinner />
        ) : listQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={listQuery.error} onRetry={() => void listQuery.refetch()} />
          </div>
        ) : (listQuery.data?.length ?? 0) === 0 ? (
          <EmptyState
            title="Nema registrovanih firmi"
            description="Dodajte prvu firmu da započnete rad sa partnerima, kontnim planom i modulima."
            action={
              canWrite ? (
                <Button variant="primary" onClick={openCreate}>
                  Nova firma
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Šifra</Th>
                <Th>Naziv</Th>
                <Th>JIB</Th>
                <Th>Jurisdikcija</Th>
                <Th>Status</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {listQuery.data!.map((t) => (
                <tr key={t.id} className="hover:bg-surface-2">
                  <Td className="font-mono text-xs">{t.code}</Td>
                  <Td>
                    <div className="flex flex-wrap items-center gap-1.5">
                      <span className="font-medium text-ink">{t.name}</span>
                      {t.id === activeTenantId && (
                        <Badge tone="accent">Aktivna u radu</Badge>
                      )}
                    </div>
                    {t.city && <div className="text-xs text-ink-soft">{t.city}</div>}
                  </Td>
                  <Td className="font-mono text-xs tabular">{t.taxIdJib}</Td>
                  <Td>
                    <Badge tone="neutral">
                      {t.jurisdiction === 'BrckoDistrikt' ? 'Brčko distrikt' : t.jurisdiction}
                    </Badge>
                  </Td>
                  <Td>
                    <Badge tone={t.isActive ? 'good' : 'warn'}>
                      {t.isActive ? '✓ Aktivna' : 'Neaktivna'}
                    </Badge>
                  </Td>
                  <Td align="right">
                    <div className="inline-flex flex-wrap items-center justify-end gap-1.5">
                      {t.isActive && t.id !== activeTenantId && (
                        <Button
                          variant="primary"
                          onClick={() => {
                            setActiveTenantId(t.id);
                            setNotice({
                              tone: 'good',
                              text: `Aktivna firma je sada „${t.name}“ (${t.jurisdiction === 'BrckoDistrikt' ? 'Brčko distrikt' : t.jurisdiction}).`
                            });
                          }}
                        >
                          Aktiviraj
                        </Button>
                      )}
                      {canWrite && (
                        <Button variant="ghost" onClick={() => setAiTenant(t)}>
                          AI podešenja
                        </Button>
                      )}
                      <Button variant="ghost" onClick={() => setModulesTenant(t)}>
                        Moduli
                      </Button>
                      {canWrite && (
                        <Button variant="secondary" onClick={() => void openEdit(t)}>
                          Uredi
                        </Button>
                      )}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {/* Modal za kreiranje/uređivanje firme */}
      <Modal
        open={modalOpen}
        size="lg"
        title={editing ? `Uredi firmu — ${editing.code}` : 'Nova firma'}
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={saveMutation.isPending}>
              Odustani
            </Button>
            <Button variant="primary" onClick={() => saveMutation.mutate()} disabled={saveMutation.isPending}>
              {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Šifra firme" required>
            <Input value={code} onChange={(e) => setCode(e.target.value)} placeholder="npr. ALFA" />
          </Field>
          <Field label="JIB" required>
            <Input value={jib} onChange={(e) => setJib(e.target.value)} placeholder="4200000000001" />
          </Field>
          <Field label="Naziv pravnog lica" required className="sm:col-span-2">
            <Input value={name} onChange={(e) => setName(e.target.value)} />
          </Field>
          <Field label="Jurisdikcija" required>
            <Select value={jurisdiction} onChange={(e) => setJurisdiction(e.target.value as Jurisdiction)}>
              <option value="FBiH">FBiH</option>
              <option value="RS">Republika Srpska</option>
              <option value="BrckoDistrikt">Brčko distrikt</option>
            </Select>
          </Field>
          <Field label="Veličina pravnog lica">
            <Select value={sizeCategory} onChange={(e) => setSizeCategory(e.target.value as EntitySizeCategory)}>
              <option value="Micro">Mikro</option>
              <option value="Small">Malo</option>
              <option value="Medium">Srednje</option>
              <option value="Large">Veliko</option>
            </Select>
          </Field>
          <Field label="Valuta">
            <Input value={currency} onChange={(e) => setCurrency(e.target.value)} />
          </Field>
          <Field label="Grad">
            <Input value={city} onChange={(e) => setCity(e.target.value)} />
          </Field>
          <Field label="Adresa" className="sm:col-span-2">
            <Input value={address} onChange={(e) => setAddress(e.target.value)} />
          </Field>

          <div className="mt-1 border-t border-rule pt-3 sm:col-span-2">
            <div className="text-xs font-semibold uppercase tracking-wide text-ink-soft">
              Zaglavlje za zvanične zakonske obrasce (DFBD / FIA / APIF)
            </div>
          </div>
          <Field label="Matični broj (MB)">
            <Input value={registrationNumberMb} onChange={(e) => setRegistrationNumberMb(e.target.value)} placeholder="npr. 11234567" />
          </Field>
          <Field label="Šifra djelatnosti (KD BiH)">
            <Input value={activityCodeKd} onChange={(e) => setActivityCodeKd(e.target.value)} placeholder="npr. 46.90" />
          </Field>
          <Field label="Općina / Kanton / Distrikt">
            <Input value={municipality} onChange={(e) => setMunicipality(e.target.value)} placeholder="npr. Brčko distrikt BiH" />
          </Field>
          <Field label="Glavni transakcijski račun">
            <Input value={bankAccountNumber} onChange={(e) => setBankAccountNumber(e.target.value)} placeholder="npr. 1610000000000011" />
          </Field>
          <Field label="Ovlašteno lice (Direktor)">
            <Input value={directorName} onChange={(e) => setDirectorName(e.target.value)} placeholder="Ime i prezime" />
          </Field>
          <Field label="Certificirani računovođa">
            <Input value={accountantName} onChange={(e) => setAccountantName(e.target.value)} placeholder="Ime i prezime" />
          </Field>
          <Field label="Broj licence / certifikata računovođe" className="sm:col-span-2">
            <Input value={accountantLicenseNumber} onChange={(e) => setAccountantLicenseNumber(e.target.value)} placeholder="npr. CR-12345" />
          </Field>

          <Field label="Interne napomene (ne šalju se u chat)" className="sm:col-span-2">
            <Textarea rows={2} value={internalNotes} onChange={(e) => setInternalNotes(e.target.value)} />
          </Field>
          <div className="flex flex-wrap gap-4 sm:col-span-2">
            <Checkbox label="PDV obveznik" checked={isVatPayer} onChange={setIsVatPayer} />
            <Checkbox label="VIP klijent" checked={isVip} onChange={setIsVip} />
            <Checkbox label="Aktivna firma" checked={isActive} onChange={setIsActive} />
          </div>
        </div>
      </Modal>

      {/* Modal za upravljanje modulima firme */}
      <Modal
        open={Boolean(modulesTenant)}
        title={modulesTenant ? `Aktivacija modula — ${modulesTenant.name}` : 'Moduli'}
        description="Uključite ili isključite module dostupne za ovu firmu."
        onClose={() => setModulesTenant(null)}
        footer={
          <Button variant="secondary" onClick={() => setModulesTenant(null)}>
            Zatvori
          </Button>
        }
      >
        {modulesQuery.isLoading ? (
          <Spinner />
        ) : modulesQuery.isError ? (
          <ErrorNotice error={modulesQuery.error} onRetry={() => void modulesQuery.refetch()} />
        ) : (modulesQuery.data?.length ?? 0) === 0 ? (
          <EmptyState
            title="Nema dostupnih modula"
            description="Trenutno nema dodatnih modula za ovu firmu."
          />
        ) : (
          <div className="space-y-2">
            {modulesQuery.data!.map((m) => (
              <div key={m.moduleKey} className="flex items-center justify-between gap-3 rounded border border-rule p-3">
                <div>
                  <div className="font-medium text-ink">
                    {m.displayName} <span className="font-mono text-xs text-ink-faint">({m.moduleKey})</span>
                  </div>
                  <div className="text-xs text-ink-soft">{m.description}</div>
                </div>
                <div className="flex items-center gap-2">
                  <Badge tone={m.isEnabled ? 'good' : 'neutral'}>
                    {m.isEnabled ? '✓ Uključen' : 'Isključen'}
                  </Badge>
                  {canManageModules && (
                    <Button
                      variant="secondary"
                      onClick={() => setPendingToggle({ moduleKey: m.moduleKey, nextEnabled: !m.isEnabled })}
                    >
                      {m.isEnabled ? 'Isključi' : 'Uključi'}
                    </Button>
                  )}
                </div>
              </div>
            ))}
          </div>
        )}
      </Modal>

      <ReasonDialog
        open={Boolean(pendingToggle)}
        title={pendingToggle?.nextEnabled ? 'Uključenje modula' : 'Isključenje modula'}
        message={`Potvrdite promjenu za modul "${pendingToggle?.moduleKey ?? ''}" u firmi "${modulesTenant?.name ?? ''}".`}
        confirmLabel={pendingToggle?.nextEnabled ? 'Uključi modul' : 'Isključi modul'}
        busy={toggleModuleMutation.isPending}
        onConfirm={(reason) => toggleModuleMutation.mutate({ reason })}
        onCancel={() => setPendingToggle(null)}
      />
      <TenantAiModal
        tenant={aiTenant}
        onClose={() => setAiTenant(null)}
        onSaved={(msg) => setNotice({ tone: 'good', text: msg })}
      />
    </div>
  );
}

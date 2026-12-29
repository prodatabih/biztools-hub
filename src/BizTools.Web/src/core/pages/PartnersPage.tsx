import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type PartnerSummary } from '../lib/api';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import { registeredModules } from '../../modules';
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
  Spinner,
  Table,
  Td,
  Textarea,
  Th,
  Toolbar
} from '../components/ui';

export function PartnersPage() {
  const queryClient = useQueryClient();
  const [params, setParams] = useSearchParams();
  const { activeTenantId, activeTenant } = useTenant();
  const { hasAnyPermission } = useAuth();
  const canWrite = hasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite);

  const [search, setSearch] = useState('');
  const [roleFilter, setRoleFilter] = useState<'all' | 'customer' | 'supplier' | 'bank' | 'institution'>('all');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [modalOpen, setModalOpen] = useState(() => params.get('akcija') === 'novi');
  const [editing, setEditing] = useState<PartnerSummary | null>(null);
  const [confirmDeactivate, setConfirmDeactivate] = useState<PartnerSummary | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Form state
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [jib, setJib] = useState('');
  const [vatNumber, setVatNumber] = useState('');
  const [isCustomer, setIsCustomer] = useState(true);
  const [isSupplier, setIsSupplier] = useState(false);
  const [isBank, setIsBank] = useState(false);
  const [isInstitution, setIsInstitution] = useState(false);
  const [address, setAddress] = useState('');
  const [city, setCity] = useState('');
  const [country, setCountry] = useState('BiH');
  const [email, setEmail] = useState('');
  const [phone, setPhone] = useState('');
  const [paymentTerms, setPaymentTerms] = useState('');
  const [erpCode, setErpCode] = useState('');
  const [internalNotes, setInternalNotes] = useState('');
  const [duplicateByJib, setDuplicateByJib] = useState<PartnerSummary | null>(null);

  const listQuery = useQuery({
    queryKey: ['core', 'partners', activeTenantId, search, roleFilter, includeInactive],
    queryFn: () =>
      coreApi.listPartners(activeTenantId!, {
        search: search || undefined,
        isCustomer: roleFilter === 'customer' ? true : undefined,
        isSupplier: roleFilter === 'supplier' ? true : undefined,
        isBank: roleFilter === 'bank' ? true : undefined,
        isInstitution: roleFilter === 'institution' ? true : undefined,
        includeInactive
      }),
    enabled: Boolean(activeTenantId)
  });

  const saveMutation = useMutation({
    mutationFn: () => {
      const payload = {
        code,
        name,
        taxIdJib: jib || null,
        vatNumber: vatNumber || null,
        isCustomer,
        isSupplier,
        isBank,
        isInstitution,
        address: address || null,
        city: city || null,
        country: country || 'BiH',
        email: email || null,
        phone: phone || null,
        defaultPaymentTermsDays: paymentTerms ? Number(paymentTerms) : null,
        externalErpCode: erpCode || null,
        internalNotes: internalNotes || null,
        isActive: true
      };
      return editing
        ? coreApi.updatePartner(activeTenantId!, editing.id, payload)
        : coreApi.createPartner(activeTenantId!, payload);
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'partners', activeTenantId] });
      setModalOpen(false);
      if (params.has('akcija')) setParams({});
      setNotice({ tone: 'good', text: `Poslovni partner "${saved.name}" je sačuvan.` });
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Snimanje partnera nije uspjelo.' });
    }
  });

  const deactivateMutation = useMutation({
    mutationFn: (p: PartnerSummary) => coreApi.deactivatePartner(activeTenantId!, p.id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'partners', activeTenantId] });
      setConfirmDeactivate(null);
      setNotice({ tone: 'good', text: 'Partner je deaktiviran.' });
    },
    onError: (err) => {
      setConfirmDeactivate(null);
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Deaktivacija nije uspjela.' });
    }
  });

  const openCreate = () => {
    setEditing(null);
    setCode('');
    setName('');
    setJib('');
    setVatNumber('');
    setIsCustomer(true);
    setIsSupplier(false);
    setIsBank(false);
    setIsInstitution(false);
    setAddress('');
    setCity('');
    setCountry('BiH');
    setEmail('');
    setPhone('');
    setPaymentTerms('');
    setErpCode('');
    setInternalNotes('');
    setDuplicateByJib(null);
    setModalOpen(true);
  };

  const openEdit = async (p: PartnerSummary) => {
    setEditing(p);
    setCode(p.code);
    setName(p.name);
    setJib(p.taxIdJib ?? '');
    setVatNumber(p.vatNumber ?? '');
    setIsCustomer(p.isCustomer);
    setIsSupplier(p.isSupplier);
    setIsBank(p.isBank);
    setIsInstitution(p.isInstitution);
    setCity(p.city ?? '');
    setCountry(p.country ?? 'BiH');
    setPaymentTerms(p.defaultPaymentTermsDays?.toString() ?? '');
    setErpCode(p.externalErpCode ?? '');
    setDuplicateByJib(null);
    setModalOpen(true);

    try {
      const detail = await coreApi.getPartner(activeTenantId!, p.id);
      setAddress(detail.address ?? '');
      setEmail(detail.email ?? '');
      setPhone(detail.phone ?? '');
      setInternalNotes(detail.internalNotes ?? '');
    } catch {
      // Ignoriši ako je već popunjeno
    }
  };

  const checkJib = async () => {
    if (!activeTenantId || jib.trim().length < 6) {
      setDuplicateByJib(null);
      return;
    }
    try {
      const existing = await coreApi.findPartnerByJib(activeTenantId, jib.trim());
      if (existing && existing.id !== editing?.id) setDuplicateByJib(existing);
      else setDuplicateByJib(null);
    } catch {
      setDuplicateByJib(null);
    }
  };

  if (!activeTenantId) {
    return (
      <Card>
        <EmptyState
          title="Nije odabrana firma"
          description="Najprije kreirajte ili odaberite firmu da biste vodili šifarnik poslovnih partnera."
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
          title={`Poslovni partneri — ${activeTenant?.name ?? ''}`}
          description="Centralni šifarnik kupaca, dobavljača, banaka i institucija zajednički za sve module."
          actions={
            canWrite && (
              <Button variant="primary" onClick={openCreate}>
                Novi partner
              </Button>
            )
          }
        />

        <Toolbar>
          <div className="flex flex-wrap items-center gap-2">
            <Input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Pretraga po nazivu, šifri, JIB-u ili gradu…"
              className="w-64"
            />
            <select
              value={roleFilter}
              onChange={(e) => setRoleFilter(e.target.value as typeof roleFilter)}
              aria-label="Filter uloge partnera"
              className="rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
            >
              <option value="all">Sve uloge</option>
              <option value="customer">Kupci</option>
              <option value="supplier">Dobavljači</option>
              <option value="bank">Banke</option>
              <option value="institution">Institucije</option>
            </select>
            <Checkbox label="Neaktivni" checked={includeInactive} onChange={setIncludeInactive} />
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
            title="Nema pronađenih partnera"
            description="Dodajte prvog poslovnog partnera — isti šifarnik koriste svi moduli bez dupliranja."
            action={
              canWrite ? (
                <Button variant="primary" onClick={openCreate}>
                  Novi partner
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
                <Th>Uloge</Th>
                <Th>Grad</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {listQuery.data!.map((p) => (
                <tr key={p.id} className="hover:bg-surface-2">
                  <Td className="font-mono text-xs">{p.code}</Td>
                  <Td>
                    <Link to={`/partneri/${p.id}`} className="font-medium text-accent hover:text-accent-ink">
                      {p.name}
                    </Link>
                  </Td>
                  <Td className="font-mono text-xs tabular">{p.taxIdJib ?? '—'}</Td>
                  <Td>
                    <div className="flex flex-wrap gap-1">
                      {p.isCustomer && <Badge tone="accent">Kupac</Badge>}
                      {p.isSupplier && <Badge tone="neutral">Dobavljač</Badge>}
                      {p.isBank && <Badge tone="good">Banka</Badge>}
                      {p.isInstitution && <Badge tone="warn">Institucija</Badge>}
                    </div>
                  </Td>
                  <Td className="text-ink-soft">{p.city ?? '—'}</Td>
                  <Td align="right">
                    <div className="inline-flex items-center gap-1.5">
                      <Link to={`/partneri/${p.id}`}>
                        <Button variant="ghost">Detalji</Button>
                      </Link>
                      {canWrite && (
                        <>
                          <Button variant="secondary" onClick={() => void openEdit(p)}>
                            Uredi
                          </Button>
                          {p.isActive && (
                            <Button variant="ghost" onClick={() => setConfirmDeactivate(p)}>
                              Deaktiviraj
                            </Button>
                          )}
                        </>
                      )}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <Modal
        open={modalOpen}
        size="lg"
        title={editing ? `Uredi partnera — ${editing.code}` : 'Novi poslovni partner'}
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)} disabled={saveMutation.isPending}>
              Odustani
            </Button>
            <Button
              variant="primary"
              onClick={() => saveMutation.mutate()}
              disabled={saveMutation.isPending || Boolean(duplicateByJib)}
            >
              {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          {duplicateByJib && (
            <Notice tone="warn">
              Partner sa JIB-om {duplicateByJib.taxIdJib} već postoji ({duplicateByJib.code} · {duplicateByJib.name}).
              Otvorite postojećeg partnera i dopunite njegove uloge umjesto kreiranja duplikata.
            </Notice>
          )}
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Šifra partnera" required>
              <Input value={code} onChange={(e) => setCode(e.target.value)} placeholder="npr. P-0003" />
            </Field>
            <Field label="JIB" hint="Jedinstven po firmi.">
              <Input value={jib} onChange={(e) => setJib(e.target.value)} onBlur={checkJib} />
            </Field>
            <Field label="Naziv partnera" required className="sm:col-span-2">
              <Input value={name} onChange={(e) => setName(e.target.value)} />
            </Field>
            <Field label="PDV broj">
              <Input value={vatNumber} onChange={(e) => setVatNumber(e.target.value)} />
            </Field>
            <Field label="Eksterna ERP šifra">
              <Input value={erpCode} onChange={(e) => setErpCode(e.target.value)} />
            </Field>
            <Field label="Adresa">
              <Input value={address} onChange={(e) => setAddress(e.target.value)} />
            </Field>
            <Field label="Grad">
              <Input value={city} onChange={(e) => setCity(e.target.value)} />
            </Field>
            <Field label="Država">
              <Input value={country} onChange={(e) => setCountry(e.target.value)} />
            </Field>
            <Field label="Rok plaćanja (dana)">
              <Input type="number" value={paymentTerms} onChange={(e) => setPaymentTerms(e.target.value)} />
            </Field>
            <Field label="E-mail">
              <Input type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
            </Field>
            <Field label="Telefon">
              <Input value={phone} onChange={(e) => setPhone(e.target.value)} />
            </Field>
            <Field label="Interne napomene (ne šalju se u chat)" className="sm:col-span-2">
              <Textarea rows={2} value={internalNotes} onChange={(e) => setInternalNotes(e.target.value)} />
            </Field>
            <div className="flex flex-wrap gap-4 sm:col-span-2">
              <Checkbox label="Kupac" checked={isCustomer} onChange={setIsCustomer} />
              <Checkbox label="Dobavljač" checked={isSupplier} onChange={setIsSupplier} />
              <Checkbox label="Banka" checked={isBank} onChange={setIsBank} />
              <Checkbox label="Institucija" checked={isInstitution} onChange={setIsInstitution} />
            </div>
          </div>
        </div>
      </Modal>

      <ConfirmDialog
        open={Boolean(confirmDeactivate)}
        title="Deaktiviraj partnera"
        message={`Partner "${confirmDeactivate?.name ?? ''}" će biti označen neaktivnim i skriven iz standardnih izbora. Postojeći dokumenti ostaju sačuvani.`}
        confirmLabel="Deaktiviraj"
        busy={deactivateMutation.isPending}
        onConfirm={() => confirmDeactivate && deactivateMutation.mutate(confirmDeactivate)}
        onCancel={() => setConfirmDeactivate(null)}
      />
    </div>
  );
}

export function PartnerDetailPage() {
  const { partnerId } = useParams<{ partnerId: string }>();
  const queryClient = useQueryClient();
  const { activeTenantId, isModuleEnabled } = useTenant();
  const { hasAnyPermission } = useAuth();
  const canWrite = hasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite);

  const [activeTab, setActiveTab] = useState<string>('osnovno');
  const [bankModalOpen, setBankModalOpen] = useState(false);
  const [bankName, setBankName] = useState('');
  const [accountNumber, setAccountNumber] = useState('');
  const [iban, setIban] = useState('');
  const [swift, setSwift] = useState('');
  const [currency, setCurrency] = useState('BAM');
  const [isPrimary, setIsPrimary] = useState(false);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  const detailQuery = useQuery({
    queryKey: ['core', 'partner', activeTenantId, partnerId],
    queryFn: () => coreApi.getPartner(activeTenantId!, partnerId!),
    enabled: Boolean(activeTenantId && partnerId)
  });

  const addBankMutation = useMutation({
    mutationFn: () =>
      coreApi.addPartnerBankAccount(activeTenantId!, partnerId!, {
        bankName,
        accountNumber,
        iban: iban || null,
        swift: swift || null,
        currency,
        isPrimary
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'partner', activeTenantId, partnerId] });
      setBankModalOpen(false);
      setBankName('');
      setAccountNumber('');
      setIban('');
      setSwift('');
      setNotice({ tone: 'good', text: 'Žiro račun je dodan.' });
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodavanje računa nije uspjelo.' });
    }
  });

  const removeBankMutation = useMutation({
    mutationFn: (bankId: string) => coreApi.removePartnerBankAccount(activeTenantId!, partnerId!, bankId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'partner', activeTenantId, partnerId] });
      setNotice({ tone: 'good', text: 'Žiro račun je uklonjen.' });
    }
  });

  if (!activeTenantId || !partnerId) return <EmptyState title="Partner nije pronađen" description="Izaberite firmu i partnera." />;
  if (detailQuery.isLoading) return <Spinner />;
  if (detailQuery.isError) return <ErrorNotice error={detailQuery.error} onRetry={() => void detailQuery.refetch()} />;

  const p = detailQuery.data!;

  // Modulske sekcije proširenja (Extension Pattern iz 00_Specifikacija §1.3 i 02_Pravila §2.2)
  const extensionTabs = registeredModules
    .filter((m) => isModuleEnabled(m.key) && m.partnerExtensionTabs && m.partnerExtensionTabs.length > 0)
    .flatMap((m) => m.partnerExtensionTabs!.map((tab) => ({ ...tab, moduleKey: m.key })));

  return (
    <div className="space-y-4">
      <div>
        <Link to="/partneri" className="text-xs font-medium text-accent hover:text-accent-ink">
          ← Nazad na poslovne partnere
        </Link>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title={`${p.code} · ${p.name}`}
          description={`JIB: ${p.taxIdJib ?? '—'} · PDV: ${p.vatNumber ?? '—'} · ${p.city ?? '—'}`}
          actions={
            <div className="flex flex-wrap gap-1">
              {p.isCustomer && <Badge tone="accent">Kupac</Badge>}
              {p.isSupplier && <Badge tone="neutral">Dobavljač</Badge>}
              {p.isBank && <Badge tone="good">Banka</Badge>}
              {p.isInstitution && <Badge tone="warn">Institucija</Badge>}
            </div>
          }
        />

        {/* Tabovi: Osnovno + Žiro računi + Modulske sekcije proširenja */}
        <div className="flex flex-wrap gap-1 border-b border-rule px-4 py-2">
          <button
            type="button"
            onClick={() => setActiveTab('osnovno')}
            className={`rounded px-3 py-1 text-sm font-medium ${activeTab === 'osnovno' ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
          >
            Osnovni podaci i žiro računi
          </button>
          {extensionTabs.map((tab) => (
            <button
              key={`${tab.moduleKey}-${tab.key}`}
              type="button"
              onClick={() => setActiveTab(`${tab.moduleKey}:${tab.key}`)}
              className={`rounded px-3 py-1 text-sm font-medium ${activeTab === `${tab.moduleKey}:${tab.key}` ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
            >
              {tab.label}
            </button>
          ))}
        </div>

        {activeTab === 'osnovno' ? (
          <div className="space-y-6 p-4">
            <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-3">
              <div>
                <dt className="text-xs text-ink-soft">Adresa</dt>
                <dd className="text-ink">{p.address ?? '—'}</dd>
              </div>
              <div>
                <dt className="text-xs text-ink-soft">E-mail / Telefon</dt>
                <dd className="text-ink">{[p.email, p.phone].filter(Boolean).join(' · ') || '—'}</dd>
              </div>
              <div>
                <dt className="text-xs text-ink-soft">Rok plaćanja / ERP šifra</dt>
                <dd className="text-ink tabular">
                  {p.defaultPaymentTermsDays !== null && p.defaultPaymentTermsDays !== undefined
                    ? `${p.defaultPaymentTermsDays} dana`
                    : '—'}{' '}
                  · {p.externalErpCode ?? '—'}
                </dd>
              </div>
            </dl>

            <div className="space-y-2 border-t border-rule pt-4">
              <div className="flex items-center justify-between">
                <h3 className="text-sm font-semibold text-ink">Bankovni / žiro računi</h3>
                {canWrite && (
                  <Button variant="secondary" onClick={() => setBankModalOpen(true)}>
                    + Dodaj žiro račun
                  </Button>
                )}
              </div>

              {p.bankAccounts.length === 0 ? (
                <p className="text-sm text-ink-soft">Nema unesenih bankovnih računa za ovog partnera.</p>
              ) : (
                <Table>
                  <thead>
                    <tr>
                      <Th>Banka</Th>
                      <Th>Broj računa</Th>
                      <Th>IBAN / SWIFT</Th>
                      <Th>Valuta</Th>
                      <Th align="right">Akcije</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {p.bankAccounts.map((b) => (
                      <tr key={b.id}>
                        <Td>
                          {b.bankName} {b.isPrimary && <Badge tone="good">Primarni</Badge>}
                        </Td>
                        <Td className="font-mono text-xs tabular">{b.accountNumber}</Td>
                        <Td className="font-mono text-xs">{[b.iban, b.swift].filter(Boolean).join(' / ') || '—'}</Td>
                        <Td>{b.currency}</Td>
                        <Td align="right">
                          {canWrite && (
                            <Button variant="ghost" onClick={() => removeBankMutation.mutate(b.id)}>
                              Ukloni
                            </Button>
                          )}
                        </Td>
                      </tr>
                    ))}
                  </tbody>
                </Table>
              )}
            </div>
          </div>
        ) : (
          <div className="p-4">
            {extensionTabs
              .find((t) => `${t.moduleKey}:${t.key}` === activeTab)
              ?.render({ tenantId: activeTenantId, entityId: p.id })}
          </div>
        )}
      </Card>

      <Modal
        open={bankModalOpen}
        title="Dodaj žiro račun partnera"
        onClose={() => setBankModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setBankModalOpen(false)}>
              Odustani
            </Button>
            <Button variant="primary" onClick={() => addBankMutation.mutate()} disabled={addBankMutation.isPending}>
              {addBankMutation.isPending ? 'Snimam…' : 'Sačuvaj račun'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Naziv banke" required className="sm:col-span-2">
            <Input value={bankName} onChange={(e) => setBankName(e.target.value)} />
          </Field>
          <Field label="Broj računa" required className="sm:col-span-2">
            <Input value={accountNumber} onChange={(e) => setAccountNumber(e.target.value)} />
          </Field>
          <Field label="IBAN">
            <Input value={iban} onChange={(e) => setIban(e.target.value)} />
          </Field>
          <Field label="SWIFT / BIC">
            <Input value={swift} onChange={(e) => setSwift(e.target.value)} />
          </Field>
          <Field label="Valuta">
            <Input value={currency} onChange={(e) => setCurrency(e.target.value)} />
          </Field>
          <div className="flex items-end pb-1">
            <Checkbox label="Primarni račun" checked={isPrimary} onChange={setIsPrimary} />
          </div>
        </div>
      </Modal>
    </div>
  );
}

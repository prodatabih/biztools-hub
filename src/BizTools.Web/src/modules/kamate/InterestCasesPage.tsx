import { useState, type ChangeEvent } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTenant } from '../../core/lib/tenant';
import { useAuth } from '../../core/lib/auth';
import { formatDate, formatDecimal } from '../../core/lib/format';
import { DateInput } from '../../core/components/DateInput';
import { PartnerPicker } from '../../core/components/PartnerPicker';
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
} from '../../core/components/ui';
import {
  kamateApi,
  KamatePermissions,
  type DayCountConvention,
  type InterestCalculationMethod,
  type InterestCaseSummary,
  type InterestRateType,
  type PaymentAllocationOrder
} from './api';

export function InterestCasesPage() {
  const queryClient = useQueryClient();
  const { activeTenantId, activeTenant } = useTenant();
  const { hasAnyPermission } = useAuth();
  const canWrite = hasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite);

  const [search, setSearch] = useState('');
  const [selectedCaseId, setSelectedCaseId] = useState<string | null>(null);
  const [createModal, setCreateModal] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState<InterestCaseSummary | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Create case form
  const [caseNumber, setCaseNumber] = useState('');
  const [title, setTitle] = useState('');
  const [partnerId, setPartnerId] = useState<string | null>(null);
  const [partnerName, setPartnerName] = useState('');
  const [calculationDate, setCalculationDate] = useState('2026-12-29');
  const [rateType, setRateType] = useState<InterestRateType>('StatutoryFBiH');
  const [customRate, setCustomRate] = useState('');
  const [method, setMethod] = useState<InterestCalculationMethod>('Proportional');
  const [dayCount, setDayCount] = useState<DayCountConvention>('ActualActual');
  const [allocationOrder, setAllocationOrder] = useState<PaymentAllocationOrder>('PrincipalFirst');
  const [capAtPrincipal, setCapAtPrincipal] = useState(true);

  // Add invoice / payment quick form
  const [invNum, setInvNum] = useState('');
  const [invIssue, setInvIssue] = useState('');
  const [invDue, setInvDue] = useState('');
  const [invAmount, setInvAmount] = useState('');

  const [payRef, setPayRef] = useState('');
  const [payDate, setPayDate] = useState('');
  const [payAmount, setPayAmount] = useState('');

  // Open items import modal (pojavljuje se samo kad postoje aktivni IOpenItemsProvider-i)
  const [providerModal, setProviderModal] = useState(false);
  const [selectedProvider, setSelectedProvider] = useState('');
  const [providerPartnerId, setProviderPartnerId] = useState<string | null>(null);
  const [providerDateFrom, setProviderDateFrom] = useState<string>('');
  const [providerDateTo, setProviderDateTo] = useState<string>('');

  const casesQuery = useQuery({
    queryKey: ['kamate', 'cases', activeTenantId, search],
    queryFn: () => kamateApi.listCases(activeTenantId!, search || undefined),
    enabled: Boolean(activeTenantId)
  });

  const detailQuery = useQuery({
    queryKey: ['kamate', 'case', activeTenantId, selectedCaseId],
    queryFn: () => kamateApi.getCase(activeTenantId!, selectedCaseId!),
    enabled: Boolean(activeTenantId && selectedCaseId)
  });

  const calcQuery = useQuery({
    queryKey: ['kamate', 'calc', activeTenantId, selectedCaseId],
    queryFn: () => kamateApi.calculateCase(activeTenantId!, selectedCaseId!),
    enabled: Boolean(activeTenantId && selectedCaseId)
  });

  const providersQuery = useQuery({
    queryKey: ['kamate', 'open-items-providers', activeTenantId],
    queryFn: () => kamateApi.listOpenItemsProviders(activeTenantId!),
    enabled: Boolean(activeTenantId)
  });

  const previewOpenItemsQuery = useQuery({
    queryKey: ['kamate', 'open-items-preview', activeTenantId, selectedCaseId, selectedProvider, providerPartnerId, providerDateFrom, providerDateTo],
    queryFn: () =>
      kamateApi.previewOpenItems(activeTenantId!, selectedCaseId!, selectedProvider, {
        partnerId: providerPartnerId,
        dateFrom: providerDateFrom || null,
        dateTo: providerDateTo || null
      }),
    enabled: Boolean(activeTenantId && selectedCaseId && providerModal && selectedProvider)
  });

  const createCaseMutation = useMutation({
    mutationFn: () =>
      kamateApi.createCase(activeTenantId!, {
        caseNumber,
        title,
        partnerId,
        partnerName: partnerName || null,
        calculationDate,
        rateType,
        customAnnualRatePct: rateType === 'ContractualFixed' ? Number(customRate) : null,
        method,
        dayCount,
        allocationOrder,
        capInterestAtPrincipal: capAtPrincipal,
        currency: activeTenant?.currency ?? 'BAM'
      }),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'cases', activeTenantId] });
      setCreateModal(false);
      setSelectedCaseId(created.id);
      setNotice({ tone: 'good', text: `Kamatni list "${created.caseNumber}" je kreiran.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Kreiranje nije uspjelo.' })
  });

  const deleteCaseMutation = useMutation({
    mutationFn: (id: string) => kamateApi.deleteCase(activeTenantId!, id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'cases', activeTenantId] });
      if (confirmDelete?.id === selectedCaseId) setSelectedCaseId(null);
      setConfirmDelete(null);
      setNotice({ tone: 'good', text: 'Predmet je obrisan.' });
    }
  });

  const addInvoiceMutation = useMutation({
    mutationFn: () =>
      kamateApi.addInvoice(activeTenantId!, selectedCaseId!, {
        invoiceNumber: invNum,
        issueDate: invIssue || invDue,
        dueDate: invDue,
        amount: Number(invAmount)
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'case', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'calc', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'cases', activeTenantId] });
      setInvNum('');
      setInvIssue('');
      setInvDue('');
      setInvAmount('');
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodavanje računa nije uspjelo.' })
  });

  const addPaymentMutation = useMutation({
    mutationFn: () =>
      kamateApi.addPayment(activeTenantId!, selectedCaseId!, {
        referenceNumber: payRef || 'UPLATA',
        paymentDate: payDate,
        amount: Number(payAmount)
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'case', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'calc', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'cases', activeTenantId] });
      setPayRef('');
      setPayDate('');
      setPayAmount('');
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodavanje uplate nije uspjelo.' })
  });

  const importProviderMutation = useMutation({
    mutationFn: () =>
      kamateApi.importOpenItems(activeTenantId!, selectedCaseId!, {
        sourceModule: selectedProvider,
        partnerId: providerPartnerId,
        dateFrom: providerDateFrom || null,
        dateTo: providerDateTo || null
      }),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'case', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'calc', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'open-items-preview', activeTenantId, selectedCaseId] });
      setProviderModal(false);
      setNotice({
        tone: 'good',
        text: `Uvezeno ${res.invoicesAdded} računa i ${res.paymentsAdded} uplata (preskočeno duplikata: ${res.skippedDuplicates}).`
      });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Uvoz iz modula nije uspio.' })
  });

  const handleFileUpload = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file || !activeTenantId || !selectedCaseId) return;
    const fd = new FormData();
    fd.append('file', file);
    const resp = await fetch(`/api/v1/tenants/${activeTenantId}/kamate/cases/${selectedCaseId}/import`, {
      method: 'POST',
      body: fd,
      credentials: 'same-origin'
    });
    if (resp.ok) {
      const res = await resp.json();
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'case', activeTenantId, selectedCaseId] });
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'calc', activeTenantId, selectedCaseId] });
      setNotice({
        tone: 'good',
        text: `Uvezen fajl "${file.name}": ${res.invoicesAdded} računa, ${res.paymentsAdded} uplata, ${res.expensesAdded} troškova.`
      });
    } else {
      setNotice({ tone: 'bad', text: 'Uvoz XLSX/CSV fajla nije uspio.' });
    }
    e.target.value = '';
  };

  if (!activeTenantId) {
    return (
      <Card>
        <EmptyState
          title="Nije odabrana firma"
          description="Odaberite firmu da biste vodili predmete kamatnih listova."
          action={<Link to="/firme"><Button variant="primary">Otvori Firme</Button></Link>}
        />
      </Card>
    );
  }

  const providers = providersQuery.data ?? [];

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title={`Kamatni listovi — ${activeTenant?.name ?? ''}`}
          description="Deterministički obračun zatezne i ugovorne kamate povezan sa centralnim šifarnikom partnera i zakonskih stopa."
          actions={
            canWrite && (
              <Button variant="primary" onClick={() => setCreateModal(true)}>
                Novi kamatni list
              </Button>
            )
          }
        />
        <Toolbar>
          <Input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Pretraga po broju predmeta, nazivu ili partneru…"
            className="w-64"
          />
          <a
            href={`/api/v1/tenants/${activeTenantId}/kamate/cases/import-template`}
            className="text-xs font-medium text-accent hover:text-accent-ink"
          >
            Preuzmi Excel šablon
          </a>
        </Toolbar>

        {casesQuery.isLoading ? (
          <Spinner />
        ) : casesQuery.isError ? (
          <div className="p-4"><ErrorNotice error={casesQuery.error} onRetry={() => void casesQuery.refetch()} /></div>
        ) : (casesQuery.data?.length ?? 0) === 0 ? (
          <EmptyState
            title="Nema predmeta kamatnih listova"
            description="Kreirajte prvi kamatni list za nekog poslovnog partnera."
            action={canWrite ? <Button variant="primary" onClick={() => setCreateModal(true)}>Novi kamatni list</Button> : undefined}
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Broj</Th>
                <Th>Predmet / Partner</Th>
                <Th>Datum obračuna</Th>
                <Th align="right">Fakturisano</Th>
                <Th align="right">Uplaćeno</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {casesQuery.data!.map((c) => (
                <tr
                  key={c.id}
                  onClick={() => setSelectedCaseId(c.id)}
                  className={`cursor-pointer hover:bg-surface-2 ${selectedCaseId === c.id ? 'bg-accent-wash' : ''}`}
                >
                  <Td className="font-mono text-xs">{c.caseNumber}</Td>
                  <Td>
                    <div className="font-medium text-ink">{c.title}</div>
                    <div className="text-xs text-ink-soft">{c.partnerName}</div>
                  </Td>
                  <Td className="tabular text-xs">{formatDate(c.calculationDate)}</Td>
                  <Td numeric>{formatDecimal(c.totalInvoiced)} {c.currency}</Td>
                  <Td numeric>{formatDecimal(c.totalPaid)} {c.currency}</Td>
                  <Td align="right">
                    <div className="inline-flex gap-1" onClick={(e) => e.stopPropagation()}>
                      <Button variant="secondary" onClick={() => setSelectedCaseId(c.id)}>Otvori</Button>
                      {canWrite && (
                        <Button variant="ghost" onClick={() => setConfirmDelete(c)}>Obriši</Button>
                      )}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {selectedCaseId && detailQuery.data && (
        <Card>
          <CardHeader
            title={`${detailQuery.data.caseNumber} · ${detailQuery.data.title}`}
            description={`Dužnik: ${detailQuery.data.partnerName}${detailQuery.data.partnerJib ? ` (JIB ${detailQuery.data.partnerJib})` : ''}`}
            actions={
              <div className="flex flex-wrap items-center gap-2">
                {canWrite && providers.length > 0 && (
                  <Button
                    variant="secondary"
                    onClick={() => {
                      setSelectedProvider(providers[0].moduleKey);
                      setProviderPartnerId(detailQuery.data?.partnerId ?? null);
                      setProviderDateFrom('');
                      setProviderDateTo('');
                      setProviderModal(true);
                    }}
                  >
                    Preuzmi račune i uplate iz modula…
                  </Button>
                )}
                {canWrite && (
                  <label className="cursor-pointer rounded border border-rule-strong bg-surface px-3 py-1.5 text-sm font-medium text-ink hover:bg-surface-2">
                    Uvezi XLSX/CSV
                    <input type="file" accept=".xlsx,.csv,.txt" className="hidden" onChange={handleFileUpload} />
                  </label>
                )}
                <a href={`/api/v1/tenants/${activeTenantId}/kamate/cases/${selectedCaseId}/export/pdf`}>
                  <Button variant="secondary">PDF</Button>
                </a>
                <a href={`/api/v1/tenants/${activeTenantId}/kamate/cases/${selectedCaseId}/export/xlsx`}>
                  <Button variant="secondary">Excel</Button>
                </a>
              </div>
            }
          />

          {calcQuery.data && (
            <div className="grid grid-cols-2 gap-3 border-b border-rule bg-surface-2 px-4 py-3 sm:grid-cols-4">
              <div>
                <div className="text-xs text-ink-soft">Preostala glavnica</div>
                <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.remainingPrincipal)} {calcQuery.data.currency}</div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">Obračunata kamata</div>
                <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.totalAccruedInterest)} {calcQuery.data.currency}</div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">Preostala kamata</div>
                <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.remainingInterest)} {calcQuery.data.currency}</div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">UKUPAN DUG</div>
                <div className="text-base font-semibold text-accent tabular">{formatDecimal(calcQuery.data.grandTotalDue)} {calcQuery.data.currency}</div>
              </div>
            </div>
          )}

          {canWrite && (
            <div className="grid grid-cols-1 gap-4 border-b border-rule p-4 lg:grid-cols-2">
              <div className="space-y-2 rounded border border-rule p-3">
                <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">Dodaj račun</div>
                <div className="grid grid-cols-2 gap-2">
                  <Input value={invNum} onChange={(e) => setInvNum(e.target.value)} placeholder="Broj računa" />
                  <Input type="number" step="0.01" value={invAmount} onChange={(e) => setInvAmount(e.target.value)} placeholder="Iznos" />
                  <DateInput value={invIssue} onChange={setInvIssue} placeholder="Datum izdavanja" />
                  <DateInput value={invDue} onChange={setInvDue} placeholder="Datum dospijeća" />
                </div>
                <Button variant="secondary" disabled={!invNum || !invDue || !invAmount} onClick={() => addInvoiceMutation.mutate()}>
                  + Dodaj račun
                </Button>
              </div>

              <div className="space-y-2 rounded border border-rule p-3">
                <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">Dodaj uplatu</div>
                <div className="grid grid-cols-2 gap-2">
                  <Input value={payRef} onChange={(e) => setPayRef(e.target.value)} placeholder="Broj izvoda" />
                  <Input type="number" step="0.01" value={payAmount} onChange={(e) => setPayAmount(e.target.value)} placeholder="Iznos" />
                  <div className="col-span-2">
                    <DateInput value={payDate} onChange={setPayDate} placeholder="Datum uplate" />
                  </div>
                </div>
                <Button variant="secondary" disabled={!payDate || !payAmount} onClick={() => addPaymentMutation.mutate()}>
                  + Dodaj uplatu
                </Button>
              </div>
            </div>
          )}

          {calcQuery.data && calcQuery.data.timelineRows.length > 0 && (
            <Table>
              <thead>
                <tr>
                  <Th>Od – Do</Th>
                  <Th align="right">Dani</Th>
                  <Th>Dokument</Th>
                  <Th>Opis</Th>
                  <Th align="right">Osnovica</Th>
                  <Th align="right">Stopa</Th>
                  <Th align="right">Kamata</Th>
                  <Th align="right">Ukupno</Th>
                </tr>
              </thead>
              <tbody>
                {calcQuery.data.timelineRows.map((row) => (
                  <tr key={row.sequence}>
                    <Td className="tabular text-xs whitespace-nowrap">
                      {formatDate(row.periodFrom)} – {formatDate(row.periodTo)}
                    </Td>
                    <Td numeric>{row.days || '—'}</Td>
                    <Td className="font-mono text-xs">{row.documentNumber}</Td>
                    <Td className="text-xs">{row.description}</Td>
                    <Td numeric>{formatDecimal(row.principalBase)}</Td>
                    <Td numeric>{formatDecimal(row.annualRatePct, 2)} %</Td>
                    <Td numeric>{row.periodInterest > 0 ? formatDecimal(row.periodInterest) : '—'}</Td>
                    <Td numeric className="font-semibold">{formatDecimal(row.totalBalance)}</Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )}
        </Card>
      )}

      {/* Modal za novi kamatni list sa centralnim PartnerPicker-om */}
      <Modal
        open={createModal}
        size="lg"
        title="Novi kamatni list"
        description="Odaberite dužnika iz centralnog šifarnika partnera (ili ga brzo dodajte)."
        onClose={() => setCreateModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setCreateModal(false)}>Odustani</Button>
            <Button variant="primary" disabled={createCaseMutation.isPending} onClick={() => createCaseMutation.mutate()}>
              {createCaseMutation.isPending ? 'Snimam…' : 'Sačuvaj predmet'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Broj predmeta" required>
            <Input value={caseNumber} onChange={(e) => setCaseNumber(e.target.value)} placeholder="npr. KL-2026-001" />
          </Field>
          <Field label="Datum obračuna" required>
            <DateInput value={calculationDate} onChange={setCalculationDate} />
          </Field>
          <Field label="Naziv predmeta" required className="sm:col-span-2">
            <Input value={title} onChange={(e) => setTitle(e.target.value)} placeholder="npr. Naplata po ugovoru br. 12" />
          </Field>
          <Field label="Poslovni partner (centralni šifarnik)" className="sm:col-span-2">
            <PartnerPicker
              tenantId={activeTenantId}
              value={partnerId}
              onChange={(p) => {
                setPartnerId(p?.id ?? null);
                if (p) setPartnerName(p.name);
              }}
            />
          </Field>
          <Field label="Režim kamatne stope">
            <Select value={rateType} onChange={(e) => setRateType(e.target.value as InterestRateType)}>
              <option value="StatutoryFBiH">Zakonska — FBiH</option>
              <option value="StatutoryRS">Zakonska — RS</option>
              <option value="StatutoryBrcko">Zakonska — Brčko distrikt</option>
              <option value="ContractualFixed">Ugovorna fiksna</option>
            </Select>
          </Field>
          {rateType === 'ContractualFixed' ? (
            <Field label="Ugovorna godišnja stopa (%)" required>
              <Input type="number" step="0.01" value={customRate} onChange={(e) => setCustomRate(e.target.value)} />
            </Field>
          ) : (
            <Field label="Metod obračuna">
              <Select value={method} onChange={(e) => setMethod(e.target.value as InterestCalculationMethod)}>
                <option value="Proportional">Proporcionalni</option>
                <option value="Conformal">Konformni</option>
              </Select>
            </Field>
          )}
          <Field label="Konvencija dana">
            <Select value={dayCount} onChange={(e) => setDayCount(e.target.value as DayCountConvention)}>
              <option value="ActualActual">Actual / Actual (365/366)</option>
              <option value="Actual365">Actual / 365</option>
              <option value="Actual360">Actual / 360</option>
            </Select>
          </Field>
          <Field label="Redoslijed zatvaranja uplata">
            <Select value={allocationOrder} onChange={(e) => setAllocationOrder(e.target.value as PaymentAllocationOrder)}>
              <option value="PrincipalFirst">Prvo glavnica (FIFO)</option>
              <option value="LegalZoo313">ZOO čl. 313</option>
              <option value="LinkedInvoiceThenFifo">Vezani račun pa FIFO</option>
            </Select>
          </Field>
          <div className="sm:col-span-2">
            <Checkbox label="Ograniči kamatu na visinu glavnice (čl. 3. FBiH)" checked={capAtPrincipal} onChange={setCapAtPrincipal} />
          </div>
        </div>
      </Modal>

      {/* Modal za uvoz otvorenih stavki iz povezanog modula */}
      <Modal
        open={providerModal}
        size="lg"
        title="Preuzmi račune i uplate iz povezanog modula"
        onClose={() => setProviderModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setProviderModal(false)}>Odustani</Button>
            <Button
              variant="primary"
              disabled={
                importProviderMutation.isPending ||
                !(previewOpenItemsQuery.data?.some((r) => !r.alreadyImported))
              }
              onClick={() => importProviderMutation.mutate()}
            >
              {importProviderMutation.isPending ? 'Uvozim…' : 'Uvezi nove stavke'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Izvor podataka">
              <Select value={selectedProvider} onChange={(e) => setSelectedProvider(e.target.value)}>
                {providers.map((p) => (
                  <option key={p.moduleKey} value={p.moduleKey}>{p.displayName}</option>
                ))}
              </Select>
            </Field>
            <Field label="Partner (opciona izmjena filtera)">
              <PartnerPicker
                tenantId={activeTenantId}
                value={providerPartnerId}
                onChange={(p) => setProviderPartnerId(p?.id ?? null)}
              />
            </Field>
            <Field label="Datum dokumenta od">
              <DateInput value={providerDateFrom} onChange={setProviderDateFrom} />
            </Field>
            <Field label="Datum dokumenta do">
              <DateInput value={providerDateTo} onChange={setProviderDateTo} />
            </Field>
          </div>
          {previewOpenItemsQuery.isLoading ? (
            <Spinner />
          ) : previewOpenItemsQuery.isError ? (
            <ErrorNotice error={previewOpenItemsQuery.error} onRetry={() => void previewOpenItemsQuery.refetch()} />
          ) : (previewOpenItemsQuery.data?.length ?? 0) === 0 ? (
            <EmptyState title="Nema pronađenih stavki" description="Odabrani modul nema otvorenih stavki za odabranog partnera i period." />
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Tip</Th>
                  <Th>Dokument</Th>
                  <Th>Datum / Dospijeće</Th>
                  <Th align="right">Iznos</Th>
                  <Th>Status</Th>
                </tr>
              </thead>
              <tbody>
                {previewOpenItemsQuery.data!.map((row) => (
                  <tr key={`${row.sourceModule}-${row.sourceDocumentId}`}>
                    <Td><Badge tone="neutral">{row.itemType === 'Invoice' ? 'Račun' : 'Uplata'}</Badge></Td>
                    <Td className="font-mono text-xs">{row.documentNumber}</Td>
                    <Td className="tabular text-xs">{formatDate(row.documentDate)} / {formatDate(row.dueDate)}</Td>
                    <Td numeric>{formatDecimal(row.amount)} {row.currency}</Td>
                    <Td>
                      <Badge tone={row.alreadyImported ? 'neutral' : 'good'}>
                        {row.alreadyImported ? 'Već uvezeno' : 'Novo'}
                      </Badge>
                    </Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )}
        </div>
      </Modal>

      <ConfirmDialog
        open={Boolean(confirmDelete)}
        title="Obriši kamatni list"
        message={`Predmet "${confirmDelete?.caseNumber} — ${confirmDelete?.title}" se briše sa svim računima i uplatama. Ovo se ne može vratiti.`}
        confirmLabel="Obriši predmet"
        busy={deleteCaseMutation.isPending}
        onConfirm={() => confirmDelete && deleteCaseMutation.mutate(confirmDelete.id)}
        onCancel={() => setConfirmDelete(null)}
      />
    </div>
  );
}

import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AgingSummary,
  ApiError,
  apiFetch,
  CurrentUser,
  FiscalPeriodItem,
  ImportJobStatus,
  LedgerEntryItem,
  LedgerImportSummary,
  TopPartner,
} from './api';
import { hasAnyPermission, P } from './api';
import { useTenant } from '../../core/lib/tenant';
import { formatDate, formatDecimal, formatEmpty } from '../../core/lib/format';
import { DateInput } from '../../core/components/DateInput';
import {
  Button,
  Card,
  CardHeader,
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
  Toolbar,
  Tr,
} from '../../core/components/ui';

export function LedgerPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const { activeTenantId } = useTenant();
  const tenantId = activeTenantId ?? '';
  const canWrite = hasAnyPermission(user.permissions, [P.ImportsAssignedWrite, P.ImportsAllWrite]);
  const fileRef = useRef<HTMLInputElement>(null);

  const [periodId, setPeriodId] = useState('');
  const [tab, setTab] = useState<'entries' | 'aging' | 'partners'>('entries');
  const [accountCode, setAccountCode] = useState('');
  const [partner, setPartner] = useState('');
  const [dateFrom, setDateFrom] = useState<string | null>(null);
  const [dateTo, setDateTo] = useState<string | null>(null);
  const [limit, setLimit] = useState<number>(500);
  const [agingSide, setAgingSide] = useState<'Receivables' | 'Payables'>('Receivables');
  const [partnerSide, setPartnerSide] = useState<'Customers' | 'Suppliers'>('Customers');
  const [pendingFile, setPendingFile] = useState<File | null>(null);
  const [activeJobId, setActiveJobId] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  useEffect(() => {
    setPeriodId('');
    setNotice(null);
    setActiveJobId(null);
  }, [tenantId]);

  const periodsQuery = useQuery({
    queryKey: ['periods', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/bilans/periods?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (periodsQuery.data && periodsQuery.data.length > 0) {
      if (!periodsQuery.data.some((p) => p.id === periodId)) setPeriodId(periodsQuery.data[0].id);
    } else if (periodsQuery.isFetched) {
      setPeriodId('');
    }
  }, [periodsQuery.data, periodsQuery.isFetched, periodId]);

  const validPeriodId = periodsQuery.data?.some((p) => p.id === periodId) ? periodId : '';

  const entriesQuery = useQuery({
    queryKey: ['ledger-entries', tenantId, validPeriodId, accountCode, partner, dateFrom, dateTo, limit],
    enabled: Boolean(tenantId && validPeriodId && tab === 'entries'),
    queryFn: async () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId, limit: String(limit) });
      if (accountCode.trim()) qs.set('accountCode', accountCode.trim());
      if (partner.trim()) qs.set('partner', partner.trim());
      if (dateFrom) qs.set('dateFrom', dateFrom);
      if (dateTo) qs.set('dateTo', dateTo);
      const res = await fetch(`/api/v1/bilans/ledger?${qs.toString()}`, { credentials: 'same-origin' });
      if (!res.ok) {
        const problem = await res.json().catch(() => null);
        throw new ApiError(res.status, problem?.detail || 'Učitavanje kartice nije uspjelo.', problem?.code || `HTTP_${res.status}`);
      }
      const items = (await res.json()) as LedgerEntryItem[];
      const totalHeader = Number(res.headers.get('X-Total-Count'));
      const totalCount = Number.isFinite(totalHeader) && totalHeader >= items.length ? totalHeader : items.length;
      return { items, totalCount };
    },
  });

  const agingQuery = useQuery({
    queryKey: ['ledger-aging', tenantId, validPeriodId, agingSide],
    enabled: Boolean(tenantId && validPeriodId && tab === 'aging'),
    queryFn: () =>
      apiFetch<AgingSummary>(`/api/v1/bilans/ledger/aging?tenantId=${tenantId}&fiscalPeriodId=${validPeriodId}&side=${agingSide}`),
  });

  const partnersQuery = useQuery({
    queryKey: ['ledger-partners', tenantId, validPeriodId, partnerSide],
    enabled: Boolean(tenantId && validPeriodId && tab === 'partners'),
    queryFn: () =>
      apiFetch<TopPartner[]>(`/api/v1/bilans/ledger/top-partners?tenantId=${tenantId}&fiscalPeriodId=${validPeriodId}&side=${partnerSide}`),
  });

  const handleJobCompleted = useCallback(
    (job: ImportJobStatus) => {
      setActiveJobId(null);
      if (job.status === 'Failed') {
        setNotice({ tone: 'bad', text: job.errorMessage || 'Uvoz kartice nije uspio.' });
        return;
      }

      qc.invalidateQueries({ queryKey: ['ledger-entries'] });
      qc.invalidateQueries({ queryKey: ['ledger-aging'] });
      qc.invalidateQueries({ queryKey: ['ledger-partners'] });
      qc.invalidateQueries({ queryKey: ['periods'] });
      qc.invalidateQueries({ queryKey: ['trial-balance'] });
      qc.invalidateQueries({ queryKey: ['monthly-overview'] });
      qc.invalidateQueries({ queryKey: ['exec-kpis'] });
      qc.invalidateQueries({ queryKey: ['ctrl-pnl'] });
      qc.invalidateQueries({ queryKey: ['ctrl-wc'] });
      qc.invalidateQueries({ queryKey: ['core', 'partners'] });
      qc.invalidateQueries({ queryKey: ['core', 'accounts'] });

      const sum = (job.summary ?? null) as LedgerImportSummary | null;
      if (sum && typeof sum.importedCount === 'number') {
        const partnerNote =
          sum.matchedCorePartnersCount && sum.matchedCorePartnersCount > 0
            ? `, ${sum.matchedCorePartnersCount} u registru partnera`
            : '';
        const tbNote =
          sum.generatedTrialBalancesCount && sum.generatedTrialBalancesCount > 0
            ? ` Automatski generisani bruto bilansi za ${sum.generatedTrialBalancesCount} perioda (${(sum.generatedTrialBalancePeriods ?? []).join(', ')}).`
            : '';
        setNotice({
          tone: 'good',
          text: `✓ Uvezeno ${sum.importedCount.toLocaleString('bs-BA')} knjiženja (${sum.distinctAccounts} konta${partnerNote}) iz fajla „${sum.fileName}“.${tbNote}`,
        });
      } else {
        setNotice({
          tone: 'good',
          text: `✓ Uvoz fajla „${job.fileName}“ je završen (${job.processedRows.toLocaleString('bs-BA')} stavki).`,
        });
      }
    },
    [qc],
  );

  const jobQuery = useQuery({
    queryKey: ['import-job', activeJobId],
    enabled: Boolean(activeJobId),
    queryFn: () => apiFetch<ImportJobStatus>(`/api/v1/bilans/import-jobs/${activeJobId}`),
    refetchInterval: (query) => {
      const st = query.state.data?.status;
      return st === 'Completed' || st === 'Failed' ? false : 1200;
    },
  });

  useEffect(() => {
    const job = jobQuery.data;
    if (job && activeJobId && (job.status === 'Completed' || job.status === 'Failed')) {
      handleJobCompleted(job);
    }
  }, [jobQuery.data, activeJobId, handleJobCompleted]);

  const uploadMutation = useMutation({
    mutationFn: async ({ file, includesOpeningBalance }: { file: File; includesOpeningBalance: boolean }) => {
      const fd = new FormData();
      fd.append('tenantId', tenantId);
      fd.append('fiscalPeriodId', periodId);
      fd.append('file', file);
      fd.append('replaceExisting', 'true');
      fd.append('includesOpeningBalance', String(includesOpeningBalance));
      fd.append('waitSeconds', '2');
      return apiFetch<ImportJobStatus>('/api/v1/bilans/ledger/upload-async', {
        method: 'POST',
        body: fd,
      });
    },
    onSuccess: (job) => {
      setPendingFile(null);
      if (job.status === 'Completed' || job.status === 'Failed') {
        handleJobCompleted(job);
      } else {
        setActiveJobId(job.jobId);
      }
    },
    onError: (err) => {
      setPendingFile(null);
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Uvoz kartice nije uspio.' });
    },
    onSettled: () => {
      if (fileRef.current) fileRef.current.value = '';
    },
  });

  const handleFile = (e: React.ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0];
    if (!f || !tenantId || !periodId) return;
    setNotice(null);
    setPendingFile(f);
  };

  const isImporting = uploadMutation.isPending || Boolean(activeJobId);
  const activeJob = jobQuery.data;

  return (
    <>
      <div>
        <h1 className="text-xl font-semibold text-ink">Glavna knjiga i analitičke kartice konta</h1>
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      {activeJobId && (
        <div className="rounded-lg border border-accent bg-accent-wash px-4 py-3 text-sm text-ink">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="font-medium">
              Obrada fajla „{activeJob?.fileName ?? 'glavna knjiga'}“ — {activeJob?.stage ?? 'U toku…'}
            </div>
            <div className="tabular text-xs font-semibold text-ink-soft">
              {activeJob && activeJob.totalRows > 0
                ? `${activeJob.processedRows.toLocaleString('bs-BA')} / ${activeJob.totalRows.toLocaleString('bs-BA')} stavki · `
                : ''}
              {activeJob?.progressPct ?? 5}%
            </div>
          </div>
          <div className="mt-2 h-2 w-full overflow-hidden rounded-full bg-surface">
            <div
              className="h-full bg-accent transition-all duration-300"
              style={{ width: `${Math.max(5, Math.min(100, activeJob?.progressPct ?? 5))}%` }}
            />
          </div>
        </div>
      )}

      <Card>
        <CardHeader
          title="Izbor perioda i uvoz glavne knjige / kartice"
          actions={
            canWrite && tenantId && periodId ? (
              <>
                <input ref={fileRef} type="file" accept=".xlsx,.csv,.txt" onChange={handleFile} className="hidden" />
                <Button variant="primary" disabled={isImporting} onClick={() => fileRef.current?.click()}>
                  {isImporting ? 'Uvoz u toku…' : 'Uvezi XLSX / CSV'}
                </Button>
              </>
            ) : undefined
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Period" htmlFor="lg-period">
              <Select id="lg-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>
            <Field label="Prikaz" htmlFor="lg-tab">
              <Select id="lg-tab" value={tab} onChange={(e) => setTab(e.target.value as 'entries' | 'aging' | 'partners')}>
                <option value="entries">Knjiženja (kartica)</option>
                <option value="aging">Starosna struktura (Aging)</option>
                <option value="partners">Top 10 partnera</option>
              </Select>
            </Field>
          </div>
        </Toolbar>

        {tab === 'entries' && (
          <>
            <Toolbar>
              <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
                <Field label="Konto / prefiks" htmlFor="lg-acc">
                  <Input id="lg-acc" value={accountCode} onChange={(e) => setAccountCode(e.target.value)} placeholder="npr. 2110, 432" />
                </Field>
                <Field label="Partner (naziv ili šifra)" htmlFor="lg-partner">
                  <Input id="lg-partner" value={partner} onChange={(e) => setPartner(e.target.value)} placeholder="Naziv ili šifra…" />
                </Field>
                <Field label="Datum od" htmlFor="lg-from">
                  <DateInput id="lg-from" value={dateFrom} onChange={setDateFrom} />
                </Field>
                <Field label="Datum do" htmlFor="lg-to">
                  <DateInput id="lg-to" value={dateTo} onChange={setDateTo} />
                </Field>
                <Field label="Limit prikaza" htmlFor="lg-limit">
                  <Select id="lg-limit" value={String(limit)} onChange={(e) => setLimit(Number(e.target.value))}>
                    <option value="100">100 stavki</option>
                    <option value="250">250 stavki</option>
                    <option value="500">500 stavki</option>
                    <option value="1000">1.000 stavki</option>
                    <option value="2500">2.500 stavki</option>
                    <option value="5000">5.000 stavki</option>
                    <option value="10000">10.000 stavki (maks.)</option>
                  </Select>
                </Field>
              </div>
            </Toolbar>

            {entriesQuery.isLoading ? (
              <Spinner />
            ) : entriesQuery.isError ? (
              <div className="p-4"><ErrorNotice error={entriesQuery.error} onRetry={() => entriesQuery.refetch()} /></div>
            ) : !entriesQuery.data || entriesQuery.data.items.length === 0 ? (
              <EmptyState
                title="Nema knjiženja za odabrani filter"
                description="Uvezite XLSX ili CSV karticu konta ili proširite filter pretrage."
              />
            ) : (
              <>
                <div className="flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-surface-2 px-4 py-2 text-xs text-ink-soft">
                  <span className="tabular">
                    Prikazano <strong className="text-ink">{entriesQuery.data.items.length}</strong> od ukupno{' '}
                    <strong className="text-ink">{entriesQuery.data.totalCount}</strong> stavki
                  </span>
                  {entriesQuery.data.totalCount > entriesQuery.data.items.length && limit < 10000 && (
                    <Button
                      variant="ghost"
                      onClick={() => {
                        const target = [100, 250, 500, 1000, 2500, 5000, 10000].find(
                          (v) => v >= entriesQuery.data!.totalCount
                        ) ?? 10000;
                        setLimit(target);
                      }}
                    >
                      {entriesQuery.data.totalCount <= 10000
                        ? `Prikaži sve (${entriesQuery.data.totalCount})`
                        : 'Povećaj na 10.000'}
                    </Button>
                  )}
                </div>
                <Table>
                  <thead>
                    <tr>
                      <Th>Konto</Th>
                      <Th>Datum</Th>
                      <Th>Valuta</Th>
                      <Th>Nalog</Th>
                      <Th>Partner</Th>
                      <Th>Opis</Th>
                      <Th numeric>Duguje</Th>
                      <Th numeric>Potražuje</Th>
                    </tr>
                  </thead>
                  <tbody>
                    {entriesQuery.data.items.map((e) => (
                      <Tr key={e.id}>
                        <Td className="font-mono text-xs">{e.accountCode}</Td>
                        <Td className="tabular text-xs whitespace-nowrap">{formatDate(e.postingDate)}</Td>
                        <Td className="tabular text-xs whitespace-nowrap text-ink-soft">{formatDate(e.dueDate)}</Td>
                        <Td className="font-mono text-xs">{formatEmpty(e.documentNumber)}</Td>
                        <Td className="font-medium">{formatEmpty(e.partnerName || e.partnerId)}</Td>
                        <Td className="text-ink-soft">{formatEmpty(e.description)}</Td>
                        <Td numeric>{formatDecimal(e.debit)}</Td>
                        <Td numeric>{formatDecimal(e.credit)}</Td>
                      </Tr>
                    ))}
                  </tbody>
                </Table>
              </>
            )}
          </>
        )}

        {tab === 'aging' && (
          <>
            <Toolbar>
              <div className="w-60">
                <Field label="Vrsta" htmlFor="lg-aging-side">
                  <Select id="lg-aging-side" value={agingSide} onChange={(e) => setAgingSide(e.target.value as 'Receivables' | 'Payables')}>
                    <option value="Receivables">Potraživanja od kupaca</option>
                    <option value="Payables">Obaveze prema dobavljačima</option>
                  </Select>
                </Field>
              </div>
            </Toolbar>
            {agingQuery.isLoading ? (
              <Spinner />
            ) : agingQuery.isError ? (
              <div className="p-4"><ErrorNotice error={agingQuery.error} onRetry={() => agingQuery.refetch()} /></div>
            ) : !agingQuery.data || agingQuery.data.partners.length === 0 ? (
              <EmptyState title="Nema otvorenih stavki" description="Uvezite analitičke kartice kupaca ili dobavljača za obračun starosne strukture." />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Partner</Th>
                    <Th numeric>0–30 dana</Th>
                    <Th numeric>31–60 dana</Th>
                    <Th numeric>61–90 dana</Th>
                    <Th numeric>90+ dana</Th>
                    <Th numeric>Ukupno otvoreno</Th>
                  </tr>
                </thead>
                <tbody>
                  {agingQuery.data.partners.map((p) => (
                    <Tr key={p.partnerName}>
                      <Td className="font-medium">{p.partnerName}</Td>
                      <Td numeric>{formatDecimal(p.bucket0To30)}</Td>
                      <Td numeric>{formatDecimal(p.bucket31To60)}</Td>
                      <Td numeric>{formatDecimal(p.bucket61To90)}</Td>
                      <Td numeric className={p.bucketOver90 > 0 ? 'font-semibold text-bad' : ''}>{formatDecimal(p.bucketOver90)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(p.totalOpen)}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === 'partners' && (
          <>
            <Toolbar>
              <div className="w-60">
                <Field label="Strana" htmlFor="lg-partner-side">
                  <Select id="lg-partner-side" value={partnerSide} onChange={(e) => setPartnerSide(e.target.value as 'Customers' | 'Suppliers')}>
                    <option value="Customers">Top 10 kupaca</option>
                    <option value="Suppliers">Top 10 dobavljača</option>
                  </Select>
                </Field>
              </div>
            </Toolbar>
            {partnersQuery.isLoading ? (
              <Spinner />
            ) : !partnersQuery.data || partnersQuery.data.length === 0 ? (
              <EmptyState title="Nema podataka o partnerima" description="Uvezite kartice konta sa kolonom Partner." />
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Partner</Th>
                    <Th numeric>Duguje</Th>
                    <Th numeric>Potražuje</Th>
                    <Th numeric>Saldo</Th>
                    <Th numeric>Transakcija</Th>
                  </tr>
                </thead>
                <tbody>
                  {partnersQuery.data.map((p) => (
                    <Tr key={p.partnerName}>
                      <Td className="font-medium">{p.partnerName}</Td>
                      <Td numeric>{formatDecimal(p.totalDebit)}</Td>
                      <Td numeric>{formatDecimal(p.totalCredit)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(p.netBalance)}</Td>
                      <Td numeric>{p.transactionCount}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}
      </Card>

      <Modal
        open={Boolean(pendingFile)}
        title="Da li glavna knjiga uključuje početno stanje?"
        onClose={() => {
          if (!uploadMutation.isPending) {
            setPendingFile(null);
            if (fileRef.current) fileRef.current.value = '';
          }
        }}
        footer={
          <div className="flex flex-wrap justify-end gap-2">
            <Button
              variant="secondary"
              disabled={uploadMutation.isPending}
              onClick={() => {
                if (pendingFile) uploadMutation.mutate({ file: pendingFile, includesOpeningBalance: false });
              }}
            >
              {uploadMutation.isPending ? 'Uvozim…' : 'Ne — samo promet glavne knjige'}
            </Button>
            <Button
              variant="primary"
              disabled={uploadMutation.isPending}
              onClick={() => {
                if (pendingFile) uploadMutation.mutate({ file: pendingFile, includesOpeningBalance: true });
              }}
            >
              {uploadMutation.isPending ? 'Uvozim i generišem bilanse…' : 'Da — generiši i bruto bilanse'}
            </Button>
          </div>
        }
      >
        <div className="space-y-2 text-sm text-ink">
          <p>
            Odabrani fajl: <span className="font-mono text-xs font-semibold">{pendingFile?.name}</span>
          </p>
          <p className="text-ink-soft">
            Ako fajl sadrži kompletnu glavnu knjigu <strong>sa početnim stanjem</strong>, aplikacija će automatski otvoriti mjesečne i godišnji period i generisati bruto bilanse — tako da odmah rade Bilans stanja, Bilans uspjeha, Cash Flow, Executive KPI i Board Pack bez zasebnog uvoza bilansa.
          </p>
          <p className="text-xs text-ink-faint">
            Ako fajl sadrži samo tekući promet ili pojedinačnu karticu bez početnog stanja, izaberite „Ne“ pa bruto bilanse uvozite posebno po periodima.
          </p>
        </div>
      </Modal>
    </>
  );
}

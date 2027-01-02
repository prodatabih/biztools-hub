import { Fragment, useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  ApiError,
  apiFetch,
  CashFlowResult,
  CurrentUser,
  EquityChangesResult,
  FinancialNotesItem,
  FinancialStatementResult,
  FiscalPeriodItem,
  OfficialStatutoryStatementResult,
  ReportSnapshotItem,
  StatementType,
} from './api';
import { hasPermission, P } from './api';
import { useTenant } from '../../core/lib/tenant';
import { formatDateTime, formatDecimal, formatPercent } from '../../core/lib/format';
import { DrillDownModal, DrillDownTarget } from './DrillDownModal';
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
  Notice,
  Select,
  Spinner,
  Table,
  Td,
  Textarea,
  Th,
  Toolbar,
  Tr,
} from '../../core/components/ui';

type ReportView =
  | 'BalanceSheet'
  | 'IncomeStatement'
  | 'CashFlowIndirect'
  | 'CashFlowDirect'
  | 'EquityChanges'
  | 'Notes';

type StatementDisplayMode = 'official' | 'summary';

export function StatementsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const { activeTenantId, activeTenant } = useTenant();
  const tenantId = activeTenantId ?? '';
  const tenantJurisdiction = activeTenant?.jurisdiction ?? 'FBiH';
  const canGenerate = hasPermission(user.permissions, P.ReportsAssignedGenerate);
  const canApprove = hasPermission(user.permissions, P.ReportsAssignedApprove);
  const canExport = hasPermission(user.permissions, P.ReportsAssignedExport);
  const canDrillDown = hasPermission(user.permissions, P.ControllingAssignedRead);

  const [periodId, setPeriodId] = useState('');
  const [comparePeriodId, setComparePeriodId] = useState('');
  const [reclassifyOverdraft, setReclassifyOverdraft] = useState(false);
  const [formMode, setFormMode] = useState<StatementDisplayMode>('official');
  const [hideZeroRows, setHideZeroRows] = useState(false);
  const [view, setView] = useState<ReportView>('BalanceSheet');
  const [expandedAop, setExpandedAop] = useState<string | null>(null);
  const [drillTarget, setDrillTarget] = useState<DrillDownTarget | null>(null);
  const [notesDraftText, setNotesDraftText] = useState('');
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [finalizeTarget, setFinalizeTarget] = useState<ReportSnapshotItem | null>(null);
  const [deleteSnapshotTarget, setDeleteSnapshotTarget] = useState<ReportSnapshotItem | null>(null);
  const [fiaUploading, setFiaUploading] = useState(false);
  const fiaFileInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    setPeriodId('');
    setComparePeriodId('');
    setReclassifyOverdraft(false);
    setExpandedAop(null);
    setNotice(null);
  }, [tenantId]);

  const periodsQuery = useQuery({
    queryKey: ['periods', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/bilans/periods?tenantId=${tenantId}`),
  });

  useEffect(() => {
    if (periodsQuery.data && periodsQuery.data.length > 0) {
      if (!periodsQuery.data.some((p) => p.id === periodId)) {
        setPeriodId(periodsQuery.data[0].id);
        setComparePeriodId('');
      }
    } else if (periodsQuery.isFetched) {
      setPeriodId('');
      setComparePeriodId('');
    }
  }, [periodsQuery.data, periodsQuery.isFetched, periodId]);

  const validPeriodId = periodsQuery.data?.some((p) => p.id === periodId) ? periodId : '';
  const isBsOrBu = view === 'BalanceSheet' || view === 'IncomeStatement';
  const compareParam =
    comparePeriodId && comparePeriodId !== validPeriodId && periodsQuery.data?.some((p) => p.id === comparePeriodId)
      ? comparePeriodId
      : '';

  const buildOfficialQueryString = (stType: StatementType) => {
    const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId, statementType: stType });
    if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
    if (reclassifyOverdraft) qs.set('reclassifyOverdraft', 'true');
    return qs.toString();
  };

  const officialQuery = useQuery({
    queryKey: ['official-statement', tenantId, tenantJurisdiction, validPeriodId, compareParam, view, reclassifyOverdraft],
    enabled: Boolean(tenantId && validPeriodId && isBsOrBu && formMode === 'official'),
    queryFn: () =>
      apiFetch<OfficialStatutoryStatementResult>(
        `/api/v1/bilans/reports/official?${buildOfficialQueryString(view as StatementType)}`
      ),
  });

  const statementQuery = useQuery({
    queryKey: ['statement', tenantId, tenantJurisdiction, validPeriodId, compareParam, view, reclassifyOverdraft],
    enabled: Boolean(tenantId && validPeriodId && isBsOrBu && formMode === 'summary'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId, statementType: view });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      if (view === 'BalanceSheet' && reclassifyOverdraft) qs.set('reclassifyOverdraft', 'true');
      return apiFetch<FinancialStatementResult>(`/api/v1/bilans/reports/statement?${qs.toString()}`);
    },
  });

  const handleFiaTemplateUpload = async (file: File) => {
    if (!tenantId || !validPeriodId) return;
    setFiaUploading(true);
    setNotice(null);
    try {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      if (reclassifyOverdraft) qs.set('reclassifyOverdraft', 'true');
      const formData = new FormData();
      formData.append('file', file);

      const res = await fetch(`/api/v1/bilans/reports/official/fill-fia-template?${qs.toString()}`, {
        method: 'POST',
        body: formData,
        credentials: 'include',
      });
      if (!res.ok) {
        const errText = await res.text();
        let msg = `Popunjavanje FIA predloška nije uspjelo (${res.status}).`;
        try {
          const parsed = JSON.parse(errText) as { message?: string; detail?: string };
          if (parsed.message || parsed.detail) msg = parsed.message || parsed.detail || msg;
        } catch {
          // Zadrži osnovnu poruku
        }
        throw new Error(msg);
      }

      const filledCells = res.headers.get('X-Fia-Filled-Cells') ?? '?';
      const blob = await res.blob();
      const disp = res.headers.get('Content-Disposition') ?? '';
      const fnMatch = disp.match(/filename\*?=(?:UTF-8''|")?([^";]+)/i);
      const downloadName = fnMatch ? decodeURIComponent(fnMatch[1].replace(/"/g, '')) : `${file.name.replace(/\.xlsx$/i, '')}_POPUNJENO.xlsx`;

      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = downloadName;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);

      setNotice({
        tone: 'good',
        text: `✓ FIA predložak je uspješno popunjen (upisano ${filledCells} otključanih AOP ćelija, sve FIA formule i barkodovi su očuvani).`,
      });
    } catch (err) {
      setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Popunjavanje FIA predloška nije uspjelo.' });
    } finally {
      setFiaUploading(false);
      if (fiaFileInputRef.current) fiaFileInputRef.current.value = '';
    }
  };

  const cashFlowQuery = useQuery({
    queryKey: ['cash-flow', tenantId, tenantJurisdiction, validPeriodId, compareParam, view],
    enabled: Boolean(tenantId && validPeriodId && (view === 'CashFlowIndirect' || view === 'CashFlowDirect')),
    queryFn: () => {
      const method = view === 'CashFlowDirect' ? 'direct' : 'indirect';
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId, method });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<CashFlowResult>(`/api/v1/bilans/management/cash-flow?${qs.toString()}`);
    },
  });

  const equityQuery = useQuery({
    queryKey: ['equity-changes', tenantId, tenantJurisdiction, validPeriodId, compareParam],
    enabled: Boolean(tenantId && validPeriodId && view === 'EquityChanges'),
    queryFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: validPeriodId });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<EquityChangesResult>(`/api/v1/bilans/management/equity-changes?${qs.toString()}`);
    },
  });

  const notesQuery = useQuery({
    queryKey: ['financial-notes', tenantId, tenantJurisdiction, validPeriodId],
    enabled: Boolean(tenantId && validPeriodId && view === 'Notes'),
    queryFn: () => apiFetch<FinancialNotesItem | null>(`/api/v1/bilans/management/notes?tenantId=${tenantId}&fiscalPeriodId=${validPeriodId}`),
  });

  useEffect(() => {
    if (notesQuery.data) {
      setNotesDraftText(notesQuery.data.markdownContent);
    } else {
      setNotesDraftText('');
    }
  }, [notesQuery.data]);

  const snapshotsQuery = useQuery({
    queryKey: ['snapshots', tenantId, validPeriodId],
    enabled: Boolean(tenantId && validPeriodId),
    queryFn: () => apiFetch<ReportSnapshotItem[]>(`/api/v1/bilans/reports/snapshots?tenantId=${tenantId}&fiscalPeriodId=${validPeriodId}`),
  });

  const draftMutation = useMutation({
    mutationFn: () =>
      apiFetch<ReportSnapshotItem>('/api/v1/bilans/reports/snapshots', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          fiscalPeriodId: periodId,
          statementType: view as StatementType,
          compareFiscalPeriodId: compareParam || null,
          reclassifyNegativeCashOverdraft: view === 'BalanceSheet' ? reclassifyOverdraft : null,
        }),
      }),
    onSuccess: (snap) => {
      qc.invalidateQueries({ queryKey: ['snapshots', tenantId, periodId] });
      setNotice({ tone: 'good', text: `✓ Sačuvan nacrt izvještaja (verzija v${snap.version}).` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje nacrta nije uspjelo.' }),
  });

  const finalizeMutation = useMutation({
    mutationFn: (id: string) => apiFetch<ReportSnapshotItem>(`/api/v1/bilans/reports/snapshots/${id}/finalize`, { method: 'POST' }),
    onSuccess: (snap) => {
      qc.invalidateQueries({ queryKey: ['snapshots', tenantId, periodId] });
      setNotice({ tone: 'good', text: `✓ Izvještaj v${snap.version} je zvanično finalizovan.` });
      setFinalizeTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Finalizacija nije uspjela.' });
      setFinalizeTarget(null);
    },
  });

  const deleteSnapshotMutation = useMutation({
    mutationFn: (id: string) =>
      apiFetch<{ version: number; statementType: StatementType }>(`/api/v1/bilans/reports/snapshots/${id}`, {
        method: 'DELETE',
      }),
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['snapshots', tenantId, validPeriodId] });
      setDeleteSnapshotTarget(null);
      setNotice({
        tone: 'good',
        text: `✓ Nacrt izvještaja (${res.statementType === 'BalanceSheet' ? 'Bilans stanja' : 'Bilans uspjeha'} v${res.version}) je obrisan.`,
      });
    },
    onError: (err) => {
      setDeleteSnapshotTarget(null);
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Brisanje nacrta nije uspjelo.' });
    },
  });

  const generateNotesMutation = useMutation({
    mutationFn: () => {
      const qs = new URLSearchParams({ tenantId, fiscalPeriodId: periodId });
      if (compareParam) qs.set('compareFiscalPeriodId', compareParam);
      return apiFetch<FinancialNotesItem>(`/api/v1/bilans/management/notes/generate?${qs.toString()}`, { method: 'POST' });
    },
    onSuccess: (draft) => {
      qc.invalidateQueries({ queryKey: ['financial-notes', tenantId, periodId] });
      setNotesDraftText(draft.markdownContent);
      setNotice({ tone: 'good', text: `✓ Generisan AI nacrt Bilješki uz FI (v${draft.version}) na osnovu poslovne politike i bilansa.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Generisanje Bilješki nije uspjelo.' }),
  });

  const saveNotesMutation = useMutation({
    mutationFn: (approve: boolean) =>
      apiFetch<FinancialNotesItem>(`/api/v1/bilans/management/notes/${notesQuery.data!.id}`, {
        method: 'PUT',
        body: JSON.stringify({ markdownContent: notesDraftText, approve }),
      }),
    onSuccess: (saved) => {
      qc.invalidateQueries({ queryKey: ['financial-notes', tenantId, periodId] });
      setNotice({
        tone: 'good',
        text: saved.status === 'Approved' ? `✓ Bilješke v${saved.version} su odobrene.` : `✓ Izmjene Bilješki v${saved.version} su sačuvane.`,
      });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Čuvanje Bilješki nije uspjelo.' }),
  });

  const st = statementQuery.data;
  const off = officialQuery.data;
  const cf = cashFlowQuery.data;
  const eq = equityQuery.data;
  const notes = notesQuery.data;

  const officialXlsxUrl =
    tenantId && validPeriodId && isBsOrBu
      ? `/api/v1/bilans/reports/official/export/xlsx?${buildOfficialQueryString(view as StatementType)}`
      : null;
  const officialPdfUrl =
    tenantId && validPeriodId && isBsOrBu
      ? `/api/v1/bilans/reports/official/export/pdf?${buildOfficialQueryString(view as StatementType)}`
      : null;

  const visibleOfficialLines = off
    ? hideZeroRows
      ? off.lines.filter(
          (l) =>
            l.kind === 'Total' ||
            l.kind === 'Subtotal' ||
            l.grossAmount !== 0 ||
            l.allowanceAmount !== 0 ||
            l.netAmount !== 0 ||
            (l.priorAmount ?? 0) !== 0
        )
      : off.lines
    : [];

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold text-ink">Zakonski finansijski izvještaji</h1>
        {activeTenant && (
          <Badge tone="neutral">
            {activeTenant.name} · {activeTenant.jurisdiction === 'BrckoDistrikt' ? 'Brčko distrikt (DFBD)' : activeTenant.jurisdiction === 'RS' ? 'Republika Srpska (APIF)' : 'FBiH (FIA)'}
          </Badge>
        )}
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <input
        ref={fiaFileInputRef}
        type="file"
        accept=".xlsx"
        className="hidden"
        onChange={(e) => {
          const f = e.target.files?.[0];
          if (f) void handleFiaTemplateUpload(f);
        }}
      />

      <Card>
        <CardHeader
          title="Parametri obračuna"
          actions={
            <div className="flex flex-wrap items-center gap-2">
              {isBsOrBu && formMode === 'official' && canExport && off && officialXlsxUrl && officialPdfUrl && (
                <>
                  {off.jurisdiction === 'FBiH' && (
                    <Button
                      variant="primary"
                      disabled={fiaUploading}
                      onClick={() => fiaFileInputRef.current?.click()}
                    >
                      {fiaUploading ? 'Popunjavam FIA…' : 'Popuni moj FIA predložak (.xlsx)'}
                    </Button>
                  )}
                  <a
                    href={officialXlsxUrl}
                    className={`inline-flex items-center rounded px-3 py-1.5 text-xs font-medium ${
                      off.jurisdiction === 'FBiH'
                        ? 'border border-rule-strong bg-surface text-ink hover:bg-surface-2'
                        : 'bg-accent text-on-accent hover:opacity-90'
                    }`}
                  >
                    {off.jurisdiction === 'RS'
                      ? 'Preuzmi RS APIF 2025 (.xlsx)'
                      : off.jurisdiction === 'BrckoDistrikt'
                        ? 'Preuzmi DFBD obrazac (.xlsx)'
                        : 'Zvanični FIA XLSX'}
                  </a>
                  <a
                    href={officialPdfUrl}
                    className="inline-flex items-center rounded border border-rule-strong bg-surface px-3 py-1.5 text-xs font-medium text-ink hover:bg-surface-2"
                  >
                    Zvanični PDF
                  </a>
                </>
              )}
              {canGenerate && isBsOrBu && (formMode === 'summary' ? st : off) ? (
                <Button variant={formMode === 'summary' ? 'primary' : 'secondary'} disabled={draftMutation.isPending} onClick={() => draftMutation.mutate()}>
                  {draftMutation.isPending ? 'Čuvam nacrt…' : 'Sačuvaj nacrt'}
                </Button>
              ) : canGenerate && view === 'Notes' && periodId ? (
                <Button variant="primary" disabled={generateNotesMutation.isPending} onClick={() => generateNotesMutation.mutate()}>
                  {generateNotesMutation.isPending ? 'Generišem…' : 'Generiši AI nacrt Bilješki'}
                </Button>
              ) : null}
            </div>
          }
        />

        <Toolbar>
          <div className="grid w-full grid-cols-1 gap-3 sm:grid-cols-3">
            <Field label="Tekući period" htmlFor="st-period">
              <Select id="st-period" value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                {periodsQuery.data?.map((p) => (
                  <option key={p.id} value={p.id}>{p.label}</option>
                ))}
              </Select>
            </Field>

            <Field label="Uporedni / prethodni period" htmlFor="st-compare">
              <Select id="st-compare" value={comparePeriodId} onChange={(e) => setComparePeriodId(e.target.value)}>
                <option value="">Bez poređenja (početno stanje za BS)</option>
                {periodsQuery.data
                  ?.filter((p) => p.id !== periodId)
                  .map((p) => (
                    <option key={p.id} value={p.id}>{p.label}</option>
                  ))}
              </Select>
            </Field>

            <Field label="Izvještaj" htmlFor="st-type">
              <Select
                id="st-type"
                value={view}
                onChange={(e) => {
                  setView(e.target.value as ReportView);
                  setExpandedAop(null);
                }}
              >
                <option value="BalanceSheet">Bilans stanja</option>
                <option value="IncomeStatement">Bilans uspjeha</option>
                <option value="CashFlowIndirect">Novčani tokovi (Indirektni)</option>
                <option value="CashFlowDirect">Novčani tokovi (Direktni)</option>
                <option value="EquityChanges">Promjene na kapitalu</option>
                <option value="Notes">Bilješke uz FI (AI nacrt)</option>
              </Select>
            </Field>
          </div>
          {isBsOrBu && (
            <div className="mt-3 flex w-full flex-wrap items-center justify-between gap-3 border-t border-rule pt-2.5">
              <div className="inline-flex rounded border border-rule-strong bg-ground p-0.5 text-xs">
                <button
                  type="button"
                  onClick={() => {
                    setFormMode('official');
                    setExpandedAop(null);
                  }}
                  className={`rounded px-3 py-1 font-medium transition ${
                    formMode === 'official' ? 'bg-accent text-on-accent' : 'text-ink-soft hover:text-ink'
                  }`}
                >
                  Zvanični zakonski obrazac (DFBD / FIA / APIF)
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setFormMode('summary');
                    setExpandedAop(null);
                  }}
                  className={`rounded px-3 py-1 font-medium transition ${
                    formMode === 'summary' ? 'bg-accent text-on-accent' : 'text-ink-soft hover:text-ink'
                  }`}
                >
                  Analitički sažetak
                </button>
              </div>
              <div className="flex flex-wrap items-center gap-4">
                {formMode === 'official' && (
                  <Checkbox
                    label="Sakrij prazne detaljne redove"
                    checked={hideZeroRows}
                    onChange={(checked) => setHideZeroRows(checked)}
                  />
                )}
                {view === 'BalanceSheet' && (
                  <Checkbox
                    label="Reklasifikuj minus po računu (overdraft) u kratkoročne obaveze"
                    checked={reclassifyOverdraft}
                    onChange={(checked) => setReclassifyOverdraft(checked)}
                  />
                )}
              </div>
            </div>
          )}
        </Toolbar>

        {!periodId ? (
          <EmptyState
            title="Izaberite firmu i fiskalni period"
            description="Otvorite fiskalni period i uvezite bruto bilans kako bi se izvještaj izračunao."
          />
        ) : isBsOrBu && formMode === 'official' ? (
          officialQuery.isLoading ? (
            <Spinner />
          ) : officialQuery.isError ? (
            <div className="p-4"><ErrorNotice error={officialQuery.error} onRetry={() => officialQuery.refetch()} /></div>
          ) : off ? (
            <>
              {/* Zvanično zaglavlje obrasca */}
              <div className="space-y-2 border-b border-rule bg-ground px-4 py-3 text-xs">
                <div className="flex flex-wrap items-start justify-between gap-2">
                  <div>
                    <div className="font-semibold uppercase tracking-wide text-accent">{off.header.authorityName}</div>
                    <div className="text-sm font-semibold text-ink">{off.officialFormTitle}</div>
                    <div className="text-ink-soft">{off.header.legalBasis}</div>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    {off.statementType === 'BalanceSheet' && (
                      <Badge tone={off.isBalanced ? 'good' : 'bad'}>
                        {off.isBalanced
                          ? `✓ Aktiva = Pasiva (${formatDecimal(off.totalAssets)} ${off.header.currency})`
                          : `✕ Razlika Aktiva − Pasiva: ${formatDecimal(off.balanceDifference)} ${off.header.currency}`}
                      </Badge>
                    )}
                    <Badge tone={off.unmappedAccountsCount === 0 ? 'good' : 'warn'}>
                      {off.unmappedAccountsCount === 0
                        ? `✓ ${off.lines.length} zvaničnih AOP pozicija`
                        : `⚠ ${off.unmappedAccountsCount} nemapiranih konta`}
                    </Badge>
                  </div>
                </div>
                <div className="grid grid-cols-1 gap-x-4 gap-y-1 rounded border border-rule bg-surface p-2.5 sm:grid-cols-3">
                  <div><span className="text-ink-soft">Obveznik:</span> <span className="font-medium text-ink">{off.header.tenantName}</span></div>
                  <div><span className="text-ink-soft">JIB:</span> <span className="font-mono font-medium text-ink">{off.header.taxIdJib}</span></div>
                  <div><span className="text-ink-soft">Matični broj (MB):</span> <span className="font-mono text-ink">{off.header.registrationNumberMb ?? '—'}</span></div>
                  <div><span className="text-ink-soft">Šifra djelatnosti (KD):</span> <span className="font-mono text-ink">{off.header.activityCodeKd ?? '—'}</span></div>
                  <div><span className="text-ink-soft">Sjedište / Općina:</span> <span className="text-ink">{[off.header.address, off.header.city, off.header.municipality].filter(Boolean).join(', ') || '—'}</span></div>
                  <div><span className="text-ink-soft">Transakcijski račun:</span> <span className="font-mono text-ink">{off.header.bankAccountNumber ?? '—'}</span></div>
                  <div><span className="text-ink-soft">Direktor:</span> <span className="text-ink">{off.header.directorName ?? '—'}</span></div>
                  <div><span className="text-ink-soft">Certificirani računovođa:</span> <span className="text-ink">{off.header.accountantName ?? '—'}</span></div>
                  <div><span className="text-ink-soft">Broj licence:</span> <span className="font-mono text-ink">{off.header.accountantLicenseNumber ?? '—'}</span></div>
                </div>
              </div>

              {off.warnings && off.warnings.length > 0 && (
                <div className="space-y-1.5 border-b border-rule bg-surface px-4 py-3">
                  <div className="text-xs font-semibold uppercase tracking-wide text-ink-soft">
                    Kontrole prije zvanične predaje ({off.warnings.length})
                  </div>
                  {off.warnings.map((w, idx) => (
                    <Notice
                      key={`${w.code}-${idx}`}
                      tone={w.severity === 'error' ? 'bad' : w.severity === 'warning' ? 'warn' : 'neutral'}
                    >
                      <span className="font-semibold">
                        {w.aopCode ? `[AOP ${w.aopCode}] ` : ''}
                        {w.title}:
                      </span>{' '}
                      {w.message}
                    </Notice>
                  ))}
                </div>
              )}

              <Table>
                <thead>
                  <tr>
                    <Th>Konta</Th>
                    <Th>Pozicija</Th>
                    <Th>AOP</Th>
                    {off.hasGrossAllowanceColumns ? (
                      <>
                        <Th numeric>Bruto</Th>
                        <Th numeric>Ispravka vr.</Th>
                        <Th numeric>Neto tekuća</Th>
                        <Th numeric>{off.header.comparePeriodLabel ?? 'Prethodna'}</Th>
                      </>
                    ) : (
                      <>
                        <Th numeric>Tekuća ({off.header.periodLabel})</Th>
                        <Th numeric>{off.header.comparePeriodLabel ?? 'Prethodna'}</Th>
                        {off.header.comparePeriodLabel && <Th numeric>Promjena</Th>}
                      </>
                    )}
                  </tr>
                </thead>
                <tbody>
                  {visibleOfficialLines.map((line) => {
                    const isBold = line.kind === 'Subtotal' || line.kind === 'Total';
                    const hasBreakdown = line.accounts.length > 0;
                    const isOpen = expandedAop === line.aopCode;
                    const isAktiva = line.section === 'AKTIVA';

                    return (
                      <Fragment key={line.aopCode}>
                        <Tr
                          clickable={hasBreakdown}
                          onClick={hasBreakdown ? () => setExpandedAop(isOpen ? null : line.aopCode) : undefined}
                          className={
                            line.kind === 'Total'
                              ? 'bg-accent-wash font-semibold'
                              : line.kind === 'Subtotal'
                                ? 'bg-surface-2 font-semibold'
                                : ''
                          }
                        >
                          <Td className="max-w-[130px] truncate font-mono text-[11px] text-ink-soft">
                            <span title={line.accountGroupNote}>{line.accountGroupNote || '—'}</span>
                          </Td>
                          <Td className={isBold ? 'font-semibold' : ''}>
                            <span style={{ paddingLeft: `${line.indentLevel * 14}px` }}>
                              {hasBreakdown && <span className="mr-1.5 text-xs text-ink-faint">{isOpen ? '▾' : '▸'}</span>}
                              {line.label}
                            </span>
                          </Td>
                          <Td className="font-mono text-xs">{line.aopCode}</Td>
                          {off.hasGrossAllowanceColumns ? (
                            <>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{isAktiva ? formatDecimal(line.grossAmount) : '—'}</Td>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{isAktiva ? formatDecimal(line.allowanceAmount) : '—'}</Td>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.netAmount)}</Td>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{line.priorAmount != null ? formatDecimal(line.priorAmount) : '—'}</Td>
                            </>
                          ) : (
                            <>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.netAmount)}</Td>
                              <Td numeric className={isBold ? 'font-semibold' : ''}>{line.priorAmount != null ? formatDecimal(line.priorAmount) : '—'}</Td>
                              {off.header.comparePeriodLabel && (
                                <Td numeric className="text-xs text-ink-soft">{formatDecimal(line.changeAmount)}</Td>
                              )}
                            </>
                          )}
                        </Tr>
                        {isOpen &&
                          line.accounts.map((acc) => (
                            <Tr key={`${line.aopCode}-${acc.accountCode}`} className="bg-ground text-xs">
                              <Td className="font-mono text-xs text-ink-faint">{acc.accountCode}</Td>
                              <Td className="text-ink-soft">
                                <span style={{ paddingLeft: `${(line.indentLevel + 2) * 14}px` }}>
                                  {acc.accountName}
                                  {canDrillDown && acc.accountCode !== 'KLASA 5/6/7' && (
                                    <button
                                      type="button"
                                      className="ml-2 font-medium text-accent hover:underline"
                                      onClick={(ev) => {
                                        ev.stopPropagation();
                                        setDrillTarget({
                                          title: `${acc.accountCode} — ${acc.accountName}`,
                                          accountPrefixes: acc.accountCode,
                                        });
                                      }}
                                    >
                                      Stavke (GL)
                                    </button>
                                  )}
                                </span>
                              </Td>
                              <Td className="font-mono text-[11px] text-ink-faint">→ {line.aopCode}</Td>
                              {off.hasGrossAllowanceColumns ? (
                                <>
                                  <Td numeric className="text-ink-soft">{isAktiva ? formatDecimal(acc.grossAmount) : '—'}</Td>
                                  <Td numeric className="text-ink-soft">{isAktiva ? formatDecimal(acc.allowanceAmount) : '—'}</Td>
                                  <Td numeric className="text-ink-soft">{formatDecimal(acc.netAmount)}</Td>
                                  <Td numeric className="text-ink-soft">{formatDecimal(acc.priorAmount)}</Td>
                                </>
                              ) : (
                                <>
                                  <Td numeric className="text-ink-soft">{formatDecimal(acc.netAmount)}</Td>
                                  <Td numeric className="text-ink-soft">{formatDecimal(acc.priorAmount)}</Td>
                                  {off.header.comparePeriodLabel && <Td numeric>—</Td>}
                                </>
                              )}
                            </Tr>
                          ))}
                      </Fragment>
                    );
                  })}
                </tbody>
              </Table>
            </>
          ) : null
        ) : isBsOrBu ? (
          statementQuery.isLoading ? (
            <Spinner />
          ) : statementQuery.isError ? (
            <div className="p-4"><ErrorNotice error={statementQuery.error} onRetry={() => statementQuery.refetch()} /></div>
          ) : st ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-ground px-4 py-2.5 text-sm">
                <div className="font-medium text-ink">
                  {st.schemaName} <span className="font-mono text-xs text-ink-faint">({st.schemaCode})</span>
                </div>
                <div className="flex flex-wrap gap-2">
                  {st.statementType === 'BalanceSheet' && (
                    <Badge tone={st.isStatementBalanced ? 'good' : 'bad'}>
                      {st.isStatementBalanced
                        ? `✓ Aktiva = Pasiva (${formatDecimal(st.totalAssets)} ${st.currency})`
                        : `✕ Razlika Aktiva − Pasiva: ${formatDecimal(st.balanceDifference)} ${st.currency}`}
                    </Badge>
                  )}
                  <Badge tone={st.unmappedAccountsCount === 0 ? 'good' : 'warn'}>
                    {st.unmappedAccountsCount === 0 ? '✓ Sva konta mapirana' : `⚠ ${st.unmappedAccountsCount} nemapiranih konta`}
                  </Badge>
                </div>
              </div>

              {st.validationWarnings && st.validationWarnings.length > 0 && (
                <div className="space-y-1.5 border-b border-rule bg-surface px-4 py-3">
                  <div className="text-xs font-semibold uppercase tracking-wide text-ink-soft">
                    Pred-predajne računovodstvene i tehničke kontrole ({st.validationWarnings.length})
                  </div>
                  {st.validationWarnings.map((w, idx) => (
                    <Notice
                      key={`${w.code}-${idx}`}
                      tone={w.severity === 'error' ? 'bad' : w.severity === 'warning' ? 'warn' : 'neutral'}
                    >
                      <span className="font-semibold">
                        {w.aopCode ? `[AOP ${w.aopCode}] ` : ''}
                        {w.title}:
                      </span>{' '}
                      {w.message}
                    </Notice>
                  ))}
                </div>
              )}

              <Table>
                <thead>
                  <tr>
                    <Th>AOP</Th>
                    <Th>Pozicija</Th>
                    <Th numeric>Tekući ({st.periodLabel})</Th>
                    {st.comparePeriodLabel && <Th numeric>Uporedni ({st.comparePeriodLabel})</Th>}
                    {st.comparePeriodLabel && <Th numeric>Promjena</Th>}
                    {st.comparePeriodLabel && <Th numeric>%</Th>}
                  </tr>
                </thead>
                <tbody>
                  {st.lines.map((line) => {
                    const isBold = line.lineType === 'Subtotal' || line.lineType === 'Total';
                    const hasBreakdown = line.accounts.length > 0;
                    const isOpen = expandedAop === line.aopCode;

                    return (
                      <Fragment key={line.aopCode}>
                        <Tr
                          clickable={hasBreakdown}
                          onClick={hasBreakdown ? () => setExpandedAop(isOpen ? null : line.aopCode) : undefined}
                          className={
                            line.lineType === 'Total'
                              ? 'bg-accent-wash font-semibold'
                              : line.lineType === 'Subtotal'
                                ? 'bg-surface-2 font-semibold'
                                : ''
                          }
                        >
                          <Td className="font-mono text-xs">{line.aopCode}</Td>
                          <Td className={isBold ? 'font-semibold' : ''}>
                            <span style={{ paddingLeft: `${line.indentLevel * 16}px` }}>
                              {hasBreakdown && <span className="mr-1.5 text-xs text-ink-faint">{isOpen ? '▾' : '▸'}</span>}
                              {line.label}
                            </span>
                          </Td>
                          <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.currentAmount)}</Td>
                          {st.comparePeriodLabel && <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.compareAmount)}</Td>}
                          {st.comparePeriodLabel && <Td numeric className={isBold ? 'font-semibold' : ''}>{formatDecimal(line.changeAmount)}</Td>}
                          {st.comparePeriodLabel && <Td numeric className="text-xs text-ink-soft">{formatPercent(line.changePercent)}</Td>}
                        </Tr>
                        {isOpen &&
                          line.accounts.map((acc) => (
                            <Tr key={`${line.aopCode}-${acc.accountCode}`} className="bg-ground text-xs">
                              <Td className="font-mono text-xs text-ink-faint">{acc.accountCode}</Td>
                              <Td className="text-ink-soft">
                                <span style={{ paddingLeft: `${(line.indentLevel + 2) * 16}px` }}>
                                  {acc.accountName}
                                  {canDrillDown && (
                                    <button
                                      type="button"
                                      className="ml-2 font-medium text-accent hover:underline"
                                      onClick={(ev) => {
                                        ev.stopPropagation();
                                        setDrillTarget({
                                          title: `${acc.accountCode} — ${acc.accountName}`,
                                          accountPrefixes: acc.accountCode,
                                        });
                                      }}
                                    >
                                      Stavke (GL)
                                    </button>
                                  )}
                                </span>
                              </Td>
                              <Td numeric className="text-ink-soft">{formatDecimal(acc.currentAmount)}</Td>
                              {st.comparePeriodLabel && <Td numeric className="text-ink-soft">{formatDecimal(acc.compareAmount)}</Td>}
                              {st.comparePeriodLabel && <Td numeric>—</Td>}
                              {st.comparePeriodLabel && <Td numeric>—</Td>}
                            </Tr>
                          ))}
                      </Fragment>
                    );
                  })}
                </tbody>
              </Table>
            </>
          ) : null
        ) : view === 'CashFlowIndirect' || view === 'CashFlowDirect' ? (
          cashFlowQuery.isLoading ? (
            <Spinner />
          ) : cashFlowQuery.isError ? (
            <div className="p-4"><ErrorNotice error={cashFlowQuery.error} onRetry={() => cashFlowQuery.refetch()} /></div>
          ) : cf ? (
            <>
              <div className="flex flex-wrap items-center justify-between gap-2 border-b border-rule bg-ground px-4 py-2.5 text-sm">
                <div className="font-medium text-ink">
                  Izvještaj o novčanim tokovima ({cf.method === 'Direct' ? 'Direktna metoda' : 'Indirektna metoda'})
                </div>
                <Badge tone={cf.isCashReconciled ? 'good' : 'warn'}>
                  {cf.isCashReconciled
                    ? `✓ Gotovina usklađena sa Bilansom stanja (${formatDecimal(cf.closingCashBalance)} ${cf.currency})`
                    : `⚠ Odstupanje usklađenja: ${formatDecimal(cf.reconciliationDifference)} ${cf.currency}`}
                </Badge>
              </div>
              <Table>
                <thead>
                  <tr>
                    <Th>Oznaka</Th>
                    <Th>Pozicija novčanog toka</Th>
                    <Th numeric>Iznos ({cf.currency})</Th>
                  </tr>
                </thead>
                <tbody>
                  {cf.lines.map((l) => (
                    <Tr key={l.code} className={l.isSubtotal ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className="font-mono text-xs">{l.code}</Td>
                      <Td className={l.isSubtotal ? 'font-semibold' : ''}>{l.label}</Td>
                      <Td numeric className={l.isSubtotal ? 'font-semibold' : ''}>{formatDecimal(l.amount)}</Td>
                    </Tr>
                  ))}
                </tbody>
              </Table>
            </>
          ) : null
        ) : view === 'EquityChanges' ? (
          equityQuery.isLoading ? (
            <Spinner />
          ) : equityQuery.isError ? (
            <div className="p-4"><ErrorNotice error={equityQuery.error} onRetry={() => equityQuery.refetch()} /></div>
          ) : eq ? (
            <Table>
              <thead>
                <tr>
                  <Th>Opis promjene</Th>
                  <Th numeric>Osnovni kapital</Th>
                  <Th numeric>Rezerve</Th>
                  <Th numeric>Neraspoređena dobit</Th>
                  <Th numeric>Gubitak</Th>
                  <Th numeric>Tekući rezultat</Th>
                  <Th numeric>Ukupno kapital</Th>
                </tr>
              </thead>
              <tbody>
                {eq.rows.map((r, idx) => {
                  const isEdge = idx === 0 || idx === eq.rows.length - 1;
                  return (
                    <Tr key={r.description} className={isEdge ? 'bg-surface-2 font-semibold' : ''}>
                      <Td className={isEdge ? 'font-semibold' : ''}>{r.description}</Td>
                      <Td numeric>{formatDecimal(r.shareCapital)}</Td>
                      <Td numeric>{formatDecimal(r.reserves)}</Td>
                      <Td numeric>{formatDecimal(r.retainedEarnings)}</Td>
                      <Td numeric>{formatDecimal(r.accumulatedLoss)}</Td>
                      <Td numeric>{formatDecimal(r.currentResult)}</Td>
                      <Td numeric className="font-semibold">{formatDecimal(r.totalEquity)}</Td>
                    </Tr>
                  );
                })}
              </tbody>
            </Table>
          ) : null
        ) : notesQuery.isLoading ? (
          <Spinner />
        ) : notesQuery.isError ? (
          <div className="p-4"><ErrorNotice error={notesQuery.error} onRetry={() => notesQuery.refetch()} /></div>
        ) : !notes ? (
          <EmptyState
            title="Nacrt Bilješki uz FI još nije generisan"
            description="Nacrt zabilješki na osnovu poslovne politike i podataka bilansa."
            action={
              canGenerate ? (
                <Button variant="primary" disabled={generateNotesMutation.isPending} onClick={() => generateNotesMutation.mutate()}>
                  {generateNotesMutation.isPending ? 'Generišem…' : 'Generiši AI nacrt Bilješki'}
                </Button>
              ) : undefined
            }
          />
        ) : (
          <div className="space-y-3 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="text-xs text-ink-soft">
                Verzija v{notes.version} · Zadnja izmjena: {formatDateTime(notes.updatedAt)}
              </div>
              <Badge tone={notes.status === 'Approved' ? 'good' : 'warn'}>
                {notes.status === 'Approved' ? '✓ Odobrene Bilješke' : '⚠ Nacrt za reviziju'}
              </Badge>
            </div>
            <Field label="Sadržaj Bilješki uz finansijske izvještaje (Markdown)">
              <Textarea
                rows={16}
                value={notesDraftText}
                disabled={!canGenerate}
                onChange={(e) => setNotesDraftText(e.target.value)}
                className="font-mono text-xs"
              />
            </Field>
            {canGenerate && (
              <div className="flex justify-end gap-2">
                <Button variant="secondary" disabled={saveNotesMutation.isPending} onClick={() => saveNotesMutation.mutate(false)}>
                  Sačuvaj izmjene
                </Button>
                <Button variant="primary" disabled={saveNotesMutation.isPending} onClick={() => saveNotesMutation.mutate(true)}>
                  Odobri Bilješke
                </Button>
              </div>
            )}
          </div>
        )}
      </Card>

      {/* Sačuvane verzije (snapshots) i izvoz XLSX/PDF/FIA-APIF XML/JSON */}
      <Card>
        <CardHeader
          title="Sačuvane verzije i zakonski izvoz (XLSX / PDF / FIA-APIF-DFBD XML & JSON)"
          description="Nepromjenjive verzionisane kopije Bilansa stanja i Bilansa uspjeha spremne za predaju nadležnim agencijama."
        />
        {snapshotsQuery.isLoading ? (
          <Spinner />
        ) : !snapshotsQuery.data || snapshotsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema sačuvanih verzija"
            description="Odaberite Bilans stanja ili Bilans uspjeha i kliknite „Sačuvaj nacrt“ iznad."
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Verzija</Th>
                <Th>Izvještaj</Th>
                <Th>Status</Th>
                <Th>Kontrola</Th>
                <Th>Kreirano</Th>
                <Th numeric>Izvoz i radnje</Th>
              </tr>
            </thead>
            <tbody>
              {snapshotsQuery.data.map((snap) => (
                <Tr key={snap.id}>
                  <Td className="font-mono text-xs">v{snap.version}</Td>
                  <Td className="font-medium">
                    {snap.statementType === 'BalanceSheet' ? 'Bilans stanja' : 'Bilans uspjeha'}
                  </Td>
                  <Td>
                    <Badge tone={snap.status === 'Finalized' ? 'good' : 'accent'}>
                      {snap.status === 'Finalized' ? '✓ Finalizovan' : 'Nacrt'}
                    </Badge>
                  </Td>
                  <Td>
                    <Badge tone={snap.isBalanced && snap.unmappedAccountsCount === 0 ? 'good' : 'warn'}>
                      {snap.isBalanced && snap.unmappedAccountsCount === 0 ? '✓ Spreman' : '⚠ Provjeri mapiranje'}
                    </Badge>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(snap.createdAt)}</Td>
                  <Td numeric>
                    <div className="inline-flex flex-wrap justify-end gap-1">
                      {canExport && (
                        <>
                          <a href={`/api/v1/bilans/reports/snapshots/${snap.id}/export/xlsx`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">XLSX</a>
                          <a href={`/api/v1/bilans/reports/snapshots/${snap.id}/export/pdf`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">PDF</a>
                          <a href={`/api/v1/bilans/reports/snapshots/${snap.id}/export/xml`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">Agencijski XML</a>
                          <a href={`/api/v1/bilans/reports/snapshots/${snap.id}/export/json`} className="inline-flex items-center rounded border border-rule-strong bg-surface px-2 py-1 text-xs font-medium text-ink hover:bg-surface-2">JSON</a>
                        </>
                      )}
                      {snap.status === 'Draft' && canApprove && (
                        <Button variant="secondary" onClick={() => setFinalizeTarget(snap)}>Finalizuj</Button>
                      )}
                      {snap.status === 'Draft' && canGenerate && (
                        <Button variant="ghost" onClick={() => setDeleteSnapshotTarget(snap)}>Obriši</Button>
                      )}
                    </div>
                  </Td>
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <ConfirmDialog
        open={Boolean(finalizeTarget)}
        title="Finalizacija izvještaja"
        message={`Nacrt v${finalizeTarget?.version} postaje konačan odobreni izvještaj. Server će ponovo provjeriti ravnotežu i da li su sva konta mapirana.`}
        confirmLabel="Finalizuj izvještaj"
        busy={finalizeMutation.isPending}
        onCancel={() => setFinalizeTarget(null)}
        onConfirm={() => finalizeTarget && finalizeMutation.mutate(finalizeTarget.id)}
      />

      <ConfirmDialog
        open={Boolean(deleteSnapshotTarget)}
        title="Brisanje sačuvanog nacrta"
        message={`Da li ste sigurni da želite trajno obrisati nacrt v${deleteSnapshotTarget?.version} (${deleteSnapshotTarget?.statementType === 'BalanceSheet' ? 'Bilans stanja' : 'Bilans uspjeha'})?`}
        confirmLabel="Obriši nacrt"
        busy={deleteSnapshotMutation.isPending}
        onCancel={() => setDeleteSnapshotTarget(null)}
        onConfirm={() => deleteSnapshotTarget && deleteSnapshotMutation.mutate(deleteSnapshotTarget.id)}
      />

      <DrillDownModal
        tenantId={tenantId}
        periodId={periodId}
        currency={off?.header.currency ?? st?.currency ?? 'BAM'}
        target={drillTarget}
        onClose={() => setDrillTarget(null)}
      />
    </>
  );
}

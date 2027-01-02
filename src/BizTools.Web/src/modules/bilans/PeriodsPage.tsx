import React, { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, apiFetch, BulkCreatePeriodsResult, BulkDeletePeriodsResult, CurrentUser, FiscalPeriodItem } from './api';
import { hasPermission, P } from './api';
import { useTenant } from '../../core/lib/tenant';
import { formatDateTime } from '../../core/lib/format';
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
  ReasonDialog,
  Select,
  Spinner,
  Table,
  Td,
  Th,
  Tr,
} from '../../core/components/ui';

type PeriodFrequency = 'Annual' | 'Monthly' | 'Quarterly';

function buildPreviewLabels(
  frequency: PeriodFrequency,
  startYear: number,
  startPeriod: number,
  count: number,
  includeAnnual: boolean,
): string[] {
  const labels: string[] = [];
  const safeCount = Math.max(1, Math.min(frequency === 'Annual' ? 10 : frequency === 'Quarterly' ? 12 : 24, count || 1));
  const years = new Set<number>();

  if (frequency === 'Annual') {
    for (let i = 0; i < safeCount; i++) {
      const y = startYear + i;
      labels.push(`${y} (Godišnji)`);
    }
  } else if (frequency === 'Quarterly') {
    let y = startYear;
    let q = Math.max(1, Math.min(4, startPeriod || 1));
    for (let i = 0; i < safeCount; i++) {
      const m = q * 3;
      labels.push(`${String(m).padStart(2, '0')}/${y} (Q${q})`);
      years.add(y);
      q++;
      if (q > 4) {
        q = 1;
        y++;
      }
    }
  } else {
    let y = startYear;
    let m = Math.max(1, Math.min(12, startPeriod || 1));
    for (let i = 0; i < safeCount; i++) {
      labels.push(`${String(m).padStart(2, '0')}/${y}`);
      years.add(y);
      m++;
      if (m > 12) {
        m = 1;
        y++;
      }
    }
  }

  if (includeAnnual && frequency !== 'Annual') {
    years.forEach((y) => labels.push(`${y} (Godišnji)`));
  }

  return labels;
}

export function PeriodsPage({ user }: { user: CurrentUser }) {
  const qc = useQueryClient();
  const { activeTenantId, activeTenant } = useTenant();
  const tenantId = activeTenantId ?? '';
  const canLock = hasPermission(user.permissions, P.PeriodsAssignedLock);
  const canUnlock = hasPermission(user.permissions, P.PeriodsAllUnlock);

  const [modalOpen, setModalOpen] = useState(false);
  const [frequency, setFrequency] = useState<PeriodFrequency>('Monthly');
  const [startYear, setStartYear] = useState(new Date().getFullYear());
  const [startPeriod, setStartPeriod] = useState(1);
  const [count, setCount] = useState(12);
  const [includeAnnual, setIncludeAnnual] = useState(true);
  const [formError, setFormError] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [lockTarget, setLockTarget] = useState<FiscalPeriodItem | null>(null);
  const [unlockTarget, setUnlockTarget] = useState<FiscalPeriodItem | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<FiscalPeriodItem | null>(null);
  const [forceDeleteTarget, setForceDeleteTarget] = useState<{ period: FiscalPeriodItem; message: string } | null>(null);
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [bulkDeleteConfirmOpen, setBulkDeleteConfirmOpen] = useState(false);
  const [bulkForceDeleteMessage, setBulkForceDeleteMessage] = useState<string | null>(null);

  useEffect(() => {
    setNotice(null);
    setFormError(null);
    setSelectedIds(new Set());
  }, [tenantId]);

  const periodsQuery = useQuery({
    queryKey: ['periods', tenantId],
    enabled: Boolean(tenantId),
    queryFn: () => apiFetch<FiscalPeriodItem[]>(`/api/v1/bilans/periods?tenantId=${tenantId}`),
  });

  const openPeriods = useMemo(
    () => (periodsQuery.data ?? []).filter((p) => p.status === 'Open'),
    [periodsQuery.data],
  );

  useEffect(() => {
    if (!periodsQuery.data) return;
    const validOpen = new Set(openPeriods.map((p) => p.id));
    setSelectedIds((prev) => {
      let changed = false;
      const next = new Set<string>();
      prev.forEach((id) => {
        if (validOpen.has(id)) next.add(id);
        else changed = true;
      });
      return changed ? next : prev;
    });
  }, [periodsQuery.data, openPeriods]);

  const selectedPeriods = useMemo(
    () => openPeriods.filter((p) => selectedIds.has(p.id)),
    [openPeriods, selectedIds],
  );

  const allOpenSelected = openPeriods.length > 0 && selectedPeriods.length === openPeriods.length;

  const togglePeriod = (id: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  };

  const toggleAllOpen = () => {
    if (allOpenSelected) setSelectedIds(new Set());
    else setSelectedIds(new Set(openPeriods.map((p) => p.id)));
  };

  const handleFrequencyChange = (next: PeriodFrequency) => {
    setFrequency(next);
    setStartPeriod(1);
    if (next === 'Annual') {
      setCount(1);
      setIncludeAnnual(false);
    } else if (next === 'Quarterly') {
      setCount(4);
      setIncludeAnnual(true);
    } else {
      setCount(12);
      setIncludeAnnual(true);
    }
  };

  const previewLabels = useMemo(
    () => buildPreviewLabels(frequency, startYear, startPeriod, count, includeAnnual),
    [frequency, startYear, startPeriod, count, includeAnnual],
  );

  const bulkCreateMutation = useMutation({
    mutationFn: () =>
      apiFetch<BulkCreatePeriodsResult>('/api/v1/bilans/periods/bulk', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          startYear,
          frequency,
          count,
          startPeriod,
          includeAnnual: frequency !== 'Annual' && includeAnnual,
        }),
      }),
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setModalOpen(false);
      if (res.createdCount === 0) {
        setNotice({ tone: 'good', text: `Svi odabrani periodi (${res.skippedExistingCount}) su već bili otvoreni.` });
      } else {
        const skippedNote = res.skippedExistingCount > 0 ? ` (${res.skippedExistingCount} već postojećih preskočeno)` : '';
        setNotice({ tone: 'good', text: `✓ Otvoreno ${res.createdCount} fiskalnih perioda${skippedNote}.` });
      }
    },
    onError: (err) => setFormError(err instanceof ApiError ? err.message : 'Kreiranje perioda nije uspjelo.'),
  });

  const lockMutation = useMutation({
    mutationFn: (id: string) => apiFetch<FiscalPeriodItem>(`/api/v1/bilans/periods/${id}/lock`, { method: 'POST' }),
    onSuccess: (locked) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setNotice({ tone: 'good', text: `Period „${locked.label}“ je zaključan.` });
      setLockTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Zaključavanje nije uspjelo.' });
      setLockTarget(null);
    },
  });

  const unlockMutation = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) =>
      apiFetch<FiscalPeriodItem>(`/api/v1/bilans/periods/${id}/unlock`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      }),
    onSuccess: (unlocked) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      setNotice({ tone: 'good', text: `Period „${unlocked.label}“ je otključan, a obrazloženje je upisano u revizijski log.` });
      setUnlockTarget(null);
    },
    onError: (err) => {
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Otključavanje nije uspjelo.' });
      setUnlockTarget(null);
    },
  });

  const deleteMutation = useMutation({
    mutationFn: ({ period, force, reason }: { period: FiscalPeriodItem; force: boolean; reason?: string }) => {
      const qs = new URLSearchParams();
      if (force) qs.set('force', 'true');
      if (reason) qs.set('reason', reason);
      const suffix = qs.toString() ? `?${qs.toString()}` : '';
      return apiFetch<{ label: string; deletedLedgerEntries: number; deletedTrialBalanceImports: number }>(
        `/api/v1/bilans/periods/${period.id}${suffix}`,
        { method: 'DELETE' },
      );
    },
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      qc.invalidateQueries({ queryKey: ['ledger-entries'] });
      qc.invalidateQueries({ queryKey: ['trial-balance'] });
      qc.invalidateQueries({ queryKey: ['statement'] });
      qc.invalidateQueries({ queryKey: ['snapshots'] });
      setDeleteTarget(null);
      setForceDeleteTarget(null);
      const extras =
        res.deletedLedgerEntries > 0 || res.deletedTrialBalanceImports > 0
          ? ` (uklonjeno ${res.deletedLedgerEntries.toLocaleString('bs-BA')} knjiženja i ${res.deletedTrialBalanceImports} bruto bilansa)`
          : '';
      setNotice({ tone: 'good', text: `✓ Fiskalni period „${res.label}“ je obrisan${extras}.` });
    },
    onError: (err, vars) => {
      setDeleteTarget(null);
      if (err instanceof ApiError && err.code === 'PERIOD_HAS_DATA' && !vars.force) {
        setForceDeleteTarget({ period: vars.period, message: err.message });
        return;
      }
      setForceDeleteTarget(null);
      setNotice({ tone: 'bad', text: err instanceof ApiError ? err.message : 'Brisanje perioda nije uspjelo.' });
    },
  });

  const bulkDeleteMutation = useMutation({
    mutationFn: ({ periodIds, force, reason }: { periodIds: string[]; force: boolean; reason?: string }) =>
      apiFetch<BulkDeletePeriodsResult>('/api/v1/bilans/periods/bulk-delete', {
        method: 'POST',
        body: JSON.stringify({
          tenantId,
          periodIds,
          force,
          reason: reason ?? null,
        }),
      }),
    onSuccess: (res) => {
      qc.invalidateQueries({ queryKey: ['periods', tenantId] });
      qc.invalidateQueries({ queryKey: ['ledger-entries'] });
      qc.invalidateQueries({ queryKey: ['trial-balance'] });
      qc.invalidateQueries({ queryKey: ['statement'] });
      qc.invalidateQueries({ queryKey: ['snapshots'] });
      setBulkDeleteConfirmOpen(false);
      setBulkForceDeleteMessage(null);
      setSelectedIds(new Set());
      const skippedNote =
        res.skippedMessages.length > 0 ? ` (${res.skippedMessages.join(' ')})` : '';
      setNotice({
        tone: 'good',
        text: `✓ Obrisano ${res.deletedCount} fiskalnih perioda${skippedNote}.`,
      });
    },
    onError: (err, vars) => {
      setBulkDeleteConfirmOpen(false);
      if (err instanceof ApiError && err.code === 'PERIODS_HAVE_DATA' && !vars.force) {
        setBulkForceDeleteMessage(err.message);
        return;
      }
      setBulkForceDeleteMessage(null);
      setNotice({
        tone: 'bad',
        text: err instanceof ApiError ? err.message : 'Masovno brisanje perioda nije uspjelo.',
      });
    },
  });

  const handleCreate = (e: React.FormEvent) => {
    e.preventDefault();
    setFormError(null);
    bulkCreateMutation.mutate();
  };

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-xl font-semibold text-ink">Fiskalni periodi</h1>
        {activeTenant && (
          <Badge tone="neutral">
            {activeTenant.name} · {activeTenant.jurisdiction === 'BrckoDistrikt' ? 'Brčko distrikt' : activeTenant.jurisdiction}
          </Badge>
        )}
      </div>

      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title={`Fiskalni periodi${activeTenant ? ` — ${activeTenant.name}` : ''}`}
          actions={
            canLock && tenantId ? (
              <div className="flex flex-wrap items-center gap-2">
                {selectedPeriods.length > 0 && (
                  <Button
                    variant="secondary"
                    onClick={() => setBulkDeleteConfirmOpen(true)}
                  >
                    Obriši odabrane ({selectedPeriods.length})
                  </Button>
                )}
                <Button
                  variant="primary"
                  onClick={() => {
                    setFormError(null);
                    setModalOpen(true);
                  }}
                >
                  Otvori periode
                </Button>
              </div>
            ) : undefined
          }
        />

        {periodsQuery.isLoading ? (
          <Spinner />
        ) : periodsQuery.isError ? (
          <div className="p-4">
            <ErrorNotice error={periodsQuery.error} onRetry={() => periodsQuery.refetch()} />
          </div>
        ) : !periodsQuery.data || periodsQuery.data.length === 0 ? (
          <EmptyState
            title="Nema otvorenih perioda"
            description="Otvorite fiskalne periode za odabranu firmu."
            action={
              canLock && tenantId ? (
                <Button variant="primary" onClick={() => setModalOpen(true)}>
                  Otvori periode
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table>
            <thead>
              <tr>
                {canLock && (
                  <Th className="w-10">
                    <input
                      type="checkbox"
                      aria-label="Označi sve otvorene periode"
                      checked={allOpenSelected}
                      disabled={openPeriods.length === 0}
                      onChange={toggleAllOpen}
                      className="h-4 w-4 rounded border-rule-strong text-accent focus:ring-accent"
                    />
                  </Th>
                )}
                <Th>Period</Th>
                <Th numeric>Godina</Th>
                <Th>Tip</Th>
                <Th>Status</Th>
                <Th>Zaključano</Th>
                {(canLock || canUnlock) && <Th numeric>Radnje</Th>}
              </tr>
            </thead>
            <tbody>
              {periodsQuery.data.map((p) => (
                <Tr key={p.id}>
                  {canLock && (
                    <Td className="w-10">
                      {p.status === 'Open' ? (
                        <input
                          type="checkbox"
                          aria-label={`Označi period ${p.label}`}
                          checked={selectedIds.has(p.id)}
                          onChange={() => togglePeriod(p.id)}
                          className="h-4 w-4 rounded border-rule-strong text-accent focus:ring-accent"
                        />
                      ) : (
                        <span className="text-xs text-ink-faint" title="Zaključani period se ne može obrisati">—</span>
                      )}
                    </Td>
                  )}
                  <Td className="font-medium">{p.label}</Td>
                  <Td numeric>{p.year}</Td>
                  <Td>{p.month === 0 ? 'Godišnji' : 'Mjesečni'}</Td>
                  <Td>
                    <Badge tone={p.status === 'Locked' ? 'good' : 'accent'}>
                      {p.status === 'Locked' ? '✓ Zaključan' : 'Otvoren'}
                    </Badge>
                  </Td>
                  <Td className="tabular text-xs text-ink-soft">{formatDateTime(p.lockedAt)}</Td>
                  {(canLock || canUnlock) && (
                    <Td numeric>
                      <div className="inline-flex flex-wrap items-center justify-end gap-1.5">
                        {p.status === 'Open' && canLock && (
                          <>
                            <Button variant="secondary" onClick={() => setLockTarget(p)}>
                              Zaključaj
                            </Button>
                            <Button variant="ghost" onClick={() => setDeleteTarget(p)}>
                              Obriši
                            </Button>
                          </>
                        )}
                        {p.status === 'Locked' && canUnlock && (
                          <Button variant="ghost" onClick={() => setUnlockTarget(p)}>
                            Otključaj
                          </Button>
                        )}
                      </div>
                    </Td>
                  )}
                </Tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <Modal
        open={modalOpen}
        title="Otvaranje fiskalnih perioda"
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button type="submit" form="period-form" variant="primary" disabled={bulkCreateMutation.isPending}>
              {bulkCreateMutation.isPending ? 'Otvaram…' : `Otvori (${previewLabels.length})`}
            </Button>
          </>
        }
      >
        {formError && <Notice tone="bad" className="mb-3">{formError}</Notice>}
        <form id="period-form" onSubmit={handleCreate} className="space-y-3">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Tip perioda" htmlFor="pf-freq" required>
              <Select
                id="pf-freq"
                value={frequency}
                onChange={(e) => handleFrequencyChange(e.target.value as PeriodFrequency)}
              >
                <option value="Monthly">Mjesečni (npr. svih 12 mjeseci)</option>
                <option value="Quarterly">Kvartalni (Q1, Q2, Q3, Q4)</option>
                <option value="Annual">Godišnji</option>
              </Select>
            </Field>
            <Field label="Početna fiskalna godina" htmlFor="pf-year" required>
              <Input
                id="pf-year"
                type="number"
                min={2000}
                max={2100}
                value={startYear}
                onChange={(e) => setStartYear(Number(e.target.value))}
                required
              />
            </Field>
          </div>

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            {frequency !== 'Annual' && (
              <Field
                label={frequency === 'Quarterly' ? 'Početni kvartal (1–4)' : 'Početni mjesec (1–12)'}
                htmlFor="pf-start"
              >
                <Select id="pf-start" value={startPeriod} onChange={(e) => setStartPeriod(Number(e.target.value))}>
                  {frequency === 'Quarterly'
                    ? [1, 2, 3, 4].map((q) => (
                        <option key={q} value={q}>Q{q} (mjesec {String(q * 3).padStart(2, '0')})</option>
                      ))
                    : [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12].map((m) => (
                        <option key={m} value={m}>Mjesec {String(m).padStart(2, '0')}</option>
                      ))}
                </Select>
              </Field>
            )}
            <Field label="Broj perioda" htmlFor="pf-count" required>
              <Input
                id="pf-count"
                type="number"
                min={1}
                max={frequency === 'Annual' ? 10 : frequency === 'Quarterly' ? 12 : 24}
                value={count}
                onChange={(e) => setCount(Number(e.target.value))}
                required
              />
            </Field>
          </div>

          {frequency !== 'Annual' && (
            <Checkbox
              label="Otvori i godišnji period za obuhvaćene godine"
              checked={includeAnnual}
              onChange={(checked) => setIncludeAnnual(checked)}
            />
          )}

          <div className="rounded border border-rule bg-ground p-3 text-xs text-ink-soft">
            <div className="font-medium text-ink">Periodi koji će biti otvoreni ({previewLabels.length}):</div>
            <div className="mt-1 leading-relaxed">
              {previewLabels.slice(0, 14).join(', ')}
              {previewLabels.length > 14 ? ` … (+${previewLabels.length - 14})` : ''}
            </div>
            <div className="mt-1 text-ink-faint">Već postojeći periodi će automatski biti preskočeni bez greške.</div>
          </div>
        </form>
      </Modal>

      <ConfirmDialog
        open={Boolean(lockTarget)}
        title="Zaključavanje perioda"
        message={`Period „${lockTarget?.label}“ se zaključava. Novi uvozi bruto bilansa neće biti mogući dok ovlaštena osoba ne otključa period uz obrazloženje.`}
        confirmLabel="Zaključaj period"
        busy={lockMutation.isPending}
        onCancel={() => setLockTarget(null)}
        onConfirm={() => lockTarget && lockMutation.mutate(lockTarget.id)}
      />

      <ReasonDialog
        open={Boolean(unlockTarget)}
        title="Otključavanje zaključanog perioda"
        message={`Otključavanjem perioda „${unlockTarget?.label}“ omogućavate izmjene podataka koje su drugi već vidjeli.`}
        confirmLabel="Otključaj period"
        busy={unlockMutation.isPending}
        onCancel={() => setUnlockTarget(null)}
        onConfirm={(reason) => unlockTarget && unlockMutation.mutate({ id: unlockTarget.id, reason })}
      />

      <ConfirmDialog
        open={Boolean(deleteTarget)}
        title="Brisanje fiskalnog perioda"
        message={`Da li ste sigurni da želite trajno obrisati fiskalni period „${deleteTarget?.label}“?`}
        confirmLabel="Obriši period"
        busy={deleteMutation.isPending}
        onCancel={() => setDeleteTarget(null)}
        onConfirm={() => deleteTarget && deleteMutation.mutate({ period: deleteTarget, force: false })}
      />

      <ReasonDialog
        open={Boolean(forceDeleteTarget)}
        title="Potvrda brisanja perioda sa podacima"
        message={forceDeleteTarget?.message ?? ''}
        confirmLabel="Obriši period i sve podatke"
        busy={deleteMutation.isPending}
        onCancel={() => setForceDeleteTarget(null)}
        onConfirm={(reason) =>
          forceDeleteTarget &&
          deleteMutation.mutate({ period: forceDeleteTarget.period, force: true, reason })
        }
      />

      <ConfirmDialog
        open={bulkDeleteConfirmOpen}
        title={`Masovno brisanje perioda (${selectedPeriods.length})`}
        message={`Da li ste sigurni da želite obrisati ${selectedPeriods.length} odabranih perioda: ${selectedPeriods.slice(0, 8).map((p) => p.label).join(', ')}${selectedPeriods.length > 8 ? ` i još ${selectedPeriods.length - 8}` : ''}?`}
        confirmLabel={`Obriši odabrane (${selectedPeriods.length})`}
        busy={bulkDeleteMutation.isPending}
        onCancel={() => setBulkDeleteConfirmOpen(false)}
        onConfirm={() =>
          bulkDeleteMutation.mutate({
            periodIds: selectedPeriods.map((p) => p.id),
            force: false,
          })
        }
      />

      <ReasonDialog
        open={Boolean(bulkForceDeleteMessage)}
        title="Potvrda masovnog brisanja perioda sa podacima"
        message={bulkForceDeleteMessage ?? ''}
        confirmLabel={`Obriši periode i podatke (${selectedPeriods.length})`}
        busy={bulkDeleteMutation.isPending}
        onCancel={() => setBulkForceDeleteMessage(null)}
        onConfirm={(reason) =>
          bulkDeleteMutation.mutate({
            periodIds: selectedPeriods.map((p) => p.id),
            force: true,
            reason,
          })
        }
      />
    </>
  );
}

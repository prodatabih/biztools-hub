import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTenant } from '../../core/lib/tenant';
import { useAuth } from '../../core/lib/auth';
import { coreApi } from '../../core/lib/api';
import { formatDate, formatDecimal } from '../../core/lib/format';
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
  Th
} from '../../core/components/ui';
import {
  kamateApi,
  KamatePermissions,
  type LoanPlanSummary,
  type LoanRepaymentType
} from './api';

export function LoanPlannerPage() {
  const queryClient = useQueryClient();
  const { activeTenantId, activeTenant } = useTenant();
  const { hasAnyPermission } = useAuth();
  const canWrite = hasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite);

  const [selectedPlanId, setSelectedPlanId] = useState<string | null>(null);
  const [createModal, setCreateModal] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState<LoanPlanSummary | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  const [name, setName] = useState('');
  const [bankPartnerId, setBankPartnerId] = useState<string | null>(null);
  const [bankName, setBankName] = useState('');
  const [principal, setPrincipal] = useState('100000');
  const [termMonths, setTermMonths] = useState('60');
  const [nks, setNks] = useState('5.45');
  const [bankEks, setBankEks] = useState('');
  const [repaymentType, setRepaymentType] = useState<LoanRepaymentType>('Annuity');
  const [processingFeePct, setProcessingFeePct] = useState('1.00');
  const [monthlyFee, setMonthlyFee] = useState('6.00');
  const [upfrontCosts, setUpfrontCosts] = useState('250');
  const [isApprovedActive, setIsApprovedActive] = useState(false);

  const plansQuery = useQuery({
    queryKey: ['kamate', 'loans', activeTenantId],
    queryFn: () => kamateApi.listLoans(activeTenantId!),
    enabled: Boolean(activeTenantId)
  });

  const calcQuery = useQuery({
    queryKey: ['kamate', 'loan-calc', activeTenantId, selectedPlanId],
    queryFn: () => kamateApi.calculateLoan(activeTenantId!, selectedPlanId!),
    enabled: Boolean(activeTenantId && selectedPlanId)
  });

  const createMutation = useMutation({
    mutationFn: () =>
      kamateApi.createLoan(activeTenantId!, {
        name,
        bankPartnerId,
        bankName,
        currency: activeTenant?.currency ?? 'BAM',
        principalAmount: Number(principal),
        termMonths: Number(termMonths),
        nominalAnnualRatePct: Number(nks),
        bankQuotedEksPct: bankEks ? Number(bankEks) : null,
        repaymentType,
        processingFeePct: Number(processingFeePct || 0),
        monthlyAccountFee: Number(monthlyFee || 0),
        upfrontOtherCosts: Number(upfrontCosts || 0),
        isApprovedActive
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'loans', activeTenantId] });
      setCreateModal(false);
      setNotice({ tone: 'good', text: 'Kreditni plan je sačuvan.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Snimanje plana nije uspjelo.' })
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => kamateApi.deleteLoan(activeTenantId!, id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['kamate', 'loans', activeTenantId] });
      if (confirmDelete?.id === selectedPlanId) setSelectedPlanId(null);
      setConfirmDelete(null);
      setNotice({ tone: 'good', text: 'Kreditni plan je obrisan.' });
    }
  });

  if (!activeTenantId) {
    return (
      <Card>
        <EmptyState
          title="Nije odabrana firma"
          description="Odaberite firmu za rad sa kreditnim planovima."
          action={<Link to="/firme"><Button variant="primary">Otvori Firme</Button></Link>}
        />
      </Card>
    );
  }

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title={`Planer kredita i EKS — ${activeTenant?.name ?? ''}`}
          description="Upravljanje ponudama banaka, stvarni XIRR EKS, stres-test i otplatni plan."
          actions={
            <div className="flex gap-2">
              <Link to="/kamate/poredjenje">
                <Button variant="secondary">Uporedi ponude</Button>
              </Link>
              {canWrite && (
                <Button variant="primary" onClick={() => setCreateModal(true)}>
                  Novi kreditni plan
                </Button>
              )}
            </div>
          }
        />

        {plansQuery.isLoading ? (
          <Spinner />
        ) : plansQuery.isError ? (
          <div className="p-4"><ErrorNotice error={plansQuery.error} onRetry={() => void plansQuery.refetch()} /></div>
        ) : (plansQuery.data?.length ?? 0) === 0 ? (
          <EmptyState
            title="Nema sačuvanih kreditnih planova"
            description="Dodajte prvu ponudu banke da izračunate stvarni EKS i uporedite uslove."
            action={canWrite ? <Button variant="primary" onClick={() => setCreateModal(true)}>Novi kreditni plan</Button> : undefined}
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Ponuda / Banka</Th>
                <Th align="right">Glavnica</Th>
                <Th align="right">Rok</Th>
                <Th align="right">NKS</Th>
                <Th>Status</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {plansQuery.data!.map((p) => (
                <tr
                  key={p.id}
                  onClick={() => setSelectedPlanId(p.id)}
                  className={`cursor-pointer hover:bg-surface-2 ${selectedPlanId === p.id ? 'bg-accent-wash' : ''}`}
                >
                  <Td>
                    <div className="font-medium text-ink">{p.name}</div>
                    <div className="text-xs text-ink-soft">{p.bankName}</div>
                  </Td>
                  <Td numeric>{formatDecimal(p.principalAmount)} {p.currency}</Td>
                  <Td numeric>{p.termMonths} mj.</Td>
                  <Td numeric>{formatDecimal(p.nominalAnnualRatePct, 2)} %</Td>
                  <Td>
                    <Badge tone={p.isApprovedActive ? 'good' : 'neutral'}>
                      {p.isApprovedActive ? '✓ Aktivan kredit' : 'Ponuda'}
                    </Badge>
                  </Td>
                  <Td align="right">
                    <div className="inline-flex gap-1" onClick={(e) => e.stopPropagation()}>
                      <Button variant="secondary" onClick={() => setSelectedPlanId(p.id)}>Otplatni plan</Button>
                      {canWrite && <Button variant="ghost" onClick={() => setConfirmDelete(p)}>Obriši</Button>}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      {selectedPlanId && calcQuery.data && (
        <Card>
          <CardHeader
            title={`${calcQuery.data.name} · ${calcQuery.data.bankName}`}
            description={calcQuery.data.assessmentSummary}
            actions={
              <div className="flex gap-2">
                <a href={`/api/v1/tenants/${activeTenantId}/kamate/loans/${selectedPlanId}/export/pdf`}>
                  <Button variant="secondary">PDF</Button>
                </a>
                <a href={`/api/v1/tenants/${activeTenantId}/kamate/loans/${selectedPlanId}/export/xlsx`}>
                  <Button variant="secondary">Excel</Button>
                </a>
              </div>
            }
          />
          <div className="grid grid-cols-2 gap-3 border-b border-rule bg-surface-2 px-4 py-3 sm:grid-cols-4">
            <div>
              <div className="text-xs text-ink-soft">Mjesečna rata</div>
              <div className="text-base font-semibold text-accent tabular">{formatDecimal(calcQuery.data.firstRegularInstallment)} {calcQuery.data.currency}</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Stvarni EKS</div>
              <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.computedEksPct, 2)} %</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Ukupna kamata</div>
              <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.totalInterest)} {calcQuery.data.currency}</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Ukupno za vratiti</div>
              <div className="text-base font-semibold tabular">{formatDecimal(calcQuery.data.totalAmountRepaid)} {calcQuery.data.currency}</div>
            </div>
          </div>

          <Table>
            <thead>
              <tr>
                <Th align="right">Mj.</Th>
                <Th>Datum</Th>
                <Th align="right">Rata</Th>
                <Th align="right">Glavnica</Th>
                <Th align="right">Kamata</Th>
                <Th align="right">Troškovi</Th>
                <Th align="right">Preostalo</Th>
              </tr>
            </thead>
            <tbody>
              {calcQuery.data.schedule.slice(0, 120).map((row) => (
                <tr key={row.monthNumber}>
                  <Td numeric>{row.monthNumber}</Td>
                  <Td className="tabular text-xs">{formatDate(row.paymentDate)}</Td>
                  <Td numeric>{formatDecimal(row.regularInstallment)}</Td>
                  <Td numeric>{formatDecimal(row.principalPaid)}</Td>
                  <Td numeric>{formatDecimal(row.interestPaid)}</Td>
                  <Td numeric>{formatDecimal(row.monthlyFee + row.insuranceCost)}</Td>
                  <Td numeric className="font-semibold">{formatDecimal(row.endingBalance)}</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        </Card>
      )}

      <Modal
        open={createModal}
        size="lg"
        title="Novi kreditni plan / ponuda banke"
        onClose={() => setCreateModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setCreateModal(false)}>Odustani</Button>
            <Button variant="primary" disabled={createMutation.isPending} onClick={() => createMutation.mutate()}>
              {createMutation.isPending ? 'Snimam…' : 'Sačuvaj plan'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Naziv plana / ponude" required className="sm:col-span-2">
            <Input value={name} onChange={(e) => setName(e.target.value)} placeholder="npr. Investicijski kredit — Ponuda A" />
          </Field>
          <Field label="Banka iz šifarnika partnera (opciono)" className="sm:col-span-2">
            <PartnerPicker
              tenantId={activeTenantId}
              roleFilter="bank"
              value={bankPartnerId}
              onChange={(p) => {
                setBankPartnerId(p?.id ?? null);
                if (p) setBankName(p.name);
              }}
            />
          </Field>
          <Field label="Naziv banke" required className="sm:col-span-2">
            <Input value={bankName} onChange={(e) => setBankName(e.target.value)} placeholder="npr. Banka Alfa d.d." />
          </Field>
          <Field label="Glavnica" required>
            <Input type="number" value={principal} onChange={(e) => setPrincipal(e.target.value)} />
          </Field>
          <Field label="Rok (mjeseci)" required>
            <Input type="number" value={termMonths} onChange={(e) => setTermMonths(e.target.value)} />
          </Field>
          <Field label="Nominalna stopa NKS (%)" required>
            <Input type="number" step="0.01" value={nks} onChange={(e) => setNks(e.target.value)} />
          </Field>
          <Field label="Tip otplate">
            <Select value={repaymentType} onChange={(e) => setRepaymentType(e.target.value as LoanRepaymentType)}>
              <option value="Annuity">Jednaki anuiteti</option>
              <option value="Linear">Jednake glavnice</option>
            </Select>
          </Field>
          <Field label="Obrada kredita (%)">
            <Input type="number" step="0.01" value={processingFeePct} onChange={(e) => setProcessingFeePct(e.target.value)} />
          </Field>
          <Field label="Mjesečna naknada">
            <Input type="number" step="0.01" value={monthlyFee} onChange={(e) => setMonthlyFee(e.target.value)} />
          </Field>
          <Field label="Jednokratni troškovi">
            <Input type="number" step="0.01" value={upfrontCosts} onChange={(e) => setUpfrontCosts(e.target.value)} />
          </Field>
          <Field label="Bankarski EKS (%, opciono)">
            <Input type="number" step="0.01" value={bankEks} onChange={(e) => setBankEks(e.target.value)} />
          </Field>
          <div className="sm:col-span-2">
            <Checkbox
              label="Odobren i aktivan kredit (uključi u projekcije novčanih tokova za Analizu bilansa)"
              checked={isApprovedActive}
              onChange={setIsApprovedActive}
            />
          </div>
        </div>
      </Modal>

      <ConfirmDialog
        open={Boolean(confirmDelete)}
        title="Obriši kreditni plan"
        message={`Kreditni plan "${confirmDelete?.name ?? ''}" se trajno briše. Ovo se ne može vratiti.`}
        confirmLabel="Obriši plan"
        busy={deleteMutation.isPending}
        onConfirm={() => confirmDelete && deleteMutation.mutate(confirmDelete.id)}
        onCancel={() => setConfirmDelete(null)}
      />
    </div>
  );
}

export function LoanComparisonPage() {
  const { activeTenantId } = useTenant();

  const query = useQuery({
    queryKey: ['kamate', 'loans-compare', activeTenantId],
    queryFn: () => kamateApi.compareLoans(activeTenantId!, []),
    enabled: Boolean(activeTenantId)
  });

  if (!activeTenantId) return <EmptyState title="Nije odabrana firma" description="Odaberite firmu." />;
  if (query.isLoading) return <Spinner />;
  if (query.isError) return <ErrorNotice error={query.error} onRetry={() => void query.refetch()} />;

  const data = query.data!;

  return (
    <div className="space-y-4">
      <Notice tone="accent">{data.summary}</Notice>
      <Card>
        <CardHeader
          title="Uporedni pregled ponuda banaka"
          description="Automatska preporuka najpovoljnije ponude po ukupnom trošku i stvarnom EKS-u."
        />
        {data.items.length === 0 ? (
          <EmptyState
            title="Nema ponuda za poređenje"
            description="Sačuvajte bar dva kreditna plana na ekranu Planer kredita."
            action={<Link to="/kamate/krediti"><Button variant="primary">Otvori Planer kredita</Button></Link>}
          />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Ponuda / Banka</Th>
                <Th align="right">Rata</Th>
                <Th align="right">NKS</Th>
                <Th align="right">Stvarni EKS</Th>
                <Th align="right">Ukupan trošak</Th>
                <Th align="right">Skuplje od najbolje</Th>
                <Th>Ocjena</Th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((item) => (
                <tr key={item.planId}>
                  <Td>
                    <div className="font-medium text-ink">{item.name}</div>
                    <div className="text-xs text-ink-soft">{item.bankName}</div>
                  </Td>
                  <Td numeric>{formatDecimal(item.firstRegularInstallment)}</Td>
                  <Td numeric>{formatDecimal(item.nominalAnnualRatePct, 2)} %</Td>
                  <Td numeric className="font-semibold">{formatDecimal(item.computedEksPct, 2)} %</Td>
                  <Td numeric className="font-semibold">{formatDecimal(item.totalCreditCost)}</Td>
                  <Td numeric className={item.extraCostVsBest > 0 ? 'text-bad' : 'text-good'}>
                    {item.extraCostVsBest > 0 ? `+${formatDecimal(item.extraCostVsBest)}` : '0,00'}
                  </Td>
                  <Td>
                    <div className="flex flex-wrap gap-1">
                      {item.isBestByTotalCost && <Badge tone="good">✓ Najniži trošak</Badge>}
                      {item.isBestByEks && <Badge tone="accent">✓ Najniži EKS</Badge>}
                    </div>
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>
    </div>
  );
}

export function StatutoryRatesPage() {
  const query = useQuery({
    queryKey: ['kamate', 'statutory-rates'],
    queryFn: () => coreApi.listRates(undefined, 'StatutoryInterest')
  });

  return (
    <Card>
      <CardHeader
        title="Zakonske stope zatezne kamate (FBiH / RS / Brčko distrikt)"
        description="Čita se direktno iz centralnog regulatornog registra platforme (core.regulatory_rates)."
      />
      {query.isLoading ? (
        <Spinner />
      ) : query.isError ? (
        <div className="p-4"><ErrorNotice error={query.error} onRetry={() => void query.refetch()} /></div>
      ) : (
        <Table>
          <thead>
            <tr>
              <Th>Jurisdikcija</Th>
              <Th>Period važenja</Th>
              <Th align="right">Godišnja stopa</Th>
              <Th>Pravni osnov</Th>
            </tr>
          </thead>
          <tbody>
            {(query.data ?? []).map((r) => (
              <tr key={r.id}>
                <Td><Badge tone="neutral">{r.jurisdiction}</Badge></Td>
                <Td className="tabular text-xs">
                  {formatDate(r.effectiveFrom)} – {r.effectiveTo ? formatDate(r.effectiveTo) : 'aktuelno'}
                </Td>
                <Td numeric className="font-semibold">
                  {r.ratePct !== null && r.ratePct !== undefined ? `${formatDecimal(r.ratePct, 2)} %` : '—'}
                </Td>
                <Td className="text-xs text-ink-soft">{r.legalBasis}</Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
    </Card>
  );
}

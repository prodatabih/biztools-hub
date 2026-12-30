import { useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { useMutation } from '@tanstack/react-query';
import { useTheme, type ThemeMode } from '../../core/theme';
import { useAuth } from '../../core/lib/auth';
import { formatDate, formatDecimal } from '../../core/lib/format';
import { DateInput } from '../../core/components/DateInput';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  Field,
  Input,
  Notice,
  Select,
  Table,
  Td,
  Th
} from '../../core/components/ui';
import {
  kamateApi,
  type DayCountConvention,
  type InterestCalculationMethod,
  type InterestRateType,
  type InterestStatementResult,
  type LoanCalculationResult,
  type LoanRepaymentType,
  type PaymentAllocationOrder
} from './api';

const THEME_OPTIONS: readonly { value: ThemeMode; label: string }[] = [
  { value: 'system', label: 'Sistem' },
  { value: 'light', label: 'Svijetla' },
  { value: 'dark', label: 'Tamna' }
];

function PublicToolShell({ title, subtitle, children }: { title: string; subtitle?: string; children: ReactNode }) {
  const { mode, setMode } = useTheme();
  const { user } = useAuth();

  return (
    <div className="min-h-screen bg-ground text-ink print:bg-surface">
      <header className="border-b border-rule bg-surface print:hidden">
        <div className="mx-auto flex max-w-5xl flex-wrap items-center justify-between gap-3 px-4 py-3">
          <div className="flex items-center gap-3">
            <Link to="/" className="text-lg font-bold tracking-tight text-ink">
              BizTools OS
            </Link>
            <span className="text-xs text-ink-faint">·</span>
            <nav className="flex items-center gap-2 text-xs">
              <Link to="/kamate/kalkulator" className="font-medium text-ink-soft hover:text-ink">
                Zatezna kamata
              </Link>
              <Link to="/kamate/kredit-kalkulator" className="font-medium text-ink-soft hover:text-ink">
                Kredit i EKS
              </Link>
            </nav>
          </div>
          <div className="flex flex-wrap items-center gap-2">
            <div className="inline-flex rounded border border-rule bg-surface p-0.5" role="group" aria-label="Izbor teme">
              {THEME_OPTIONS.map((opt) => (
                <button
                  key={opt.value}
                  type="button"
                  onClick={() => setMode(opt.value)}
                  className={
                    mode === opt.value
                      ? 'rounded bg-accent-wash px-2 py-1 text-xs font-semibold text-accent-ink'
                      : 'rounded px-2 py-1 text-xs font-medium text-ink-soft hover:bg-surface-2'
                  }
                >
                  {opt.label}
                </button>
              ))}
            </div>
            <Link to={user ? '/kamate/predmeti' : '/prijava'}>
              <Button variant="primary">{user ? 'Otvori radni prostor' : 'Prijava'}</Button>
            </Link>
          </div>
        </div>
      </header>

      <main className="mx-auto max-w-5xl space-y-4 p-4 print:max-w-none print:p-0">
        <div className="print:hidden">
          <h1 className="text-xl font-semibold text-ink">{title}</h1>
          {subtitle && <p className="text-sm text-ink-soft">{subtitle}</p>}
        </div>
        {children}
      </main>
    </div>
  );
}

export function PublicInterestCalculatorPage() {
  const [calculationDate, setCalculationDate] = useState(() => new Date().toISOString().slice(0, 10));
  const [creditorName, setCreditorName] = useState('');
  const [debtorName, setDebtorName] = useState('');
  const [rateType, setRateType] = useState<InterestRateType>('StatutoryFBiH');
  const [customRate, setCustomRate] = useState('10');
  const [method, setMethod] = useState<InterestCalculationMethod>('Proportional');
  const [dayCount, setDayCount] = useState<DayCountConvention>('ActualActual');
  const [allocationOrder, setAllocationOrder] = useState<PaymentAllocationOrder>('PrincipalFirst');
  const [capAtPrincipal, setCapAtPrincipal] = useState(true);

  const [invoices, setInvoices] = useState([
    { invoiceNumber: 'RN-2026-001', issueDate: '2026-01-15', dueDate: '2026-02-15', amount: '5000' }
  ]);
  const [payments, setPayments] = useState<Array<{ referenceNumber: string; paymentDate: string; amount: string }>>([]);
  const [result, setResult] = useState<InterestStatementResult | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const buildPayload = () => ({
    calculationDate,
    creditorName: creditorName.trim() || null,
    debtorName: debtorName.trim() || null,
    rateType,
    customAnnualRatePct: rateType === 'ContractualFixed' ? Number(customRate) : null,
    method,
    dayCount,
    allocationOrder,
    capInterestAtPrincipal: capAtPrincipal,
    currency: 'BAM',
    invoices: invoices
      .filter((i) => Number(i.amount) > 0 && i.dueDate)
      .map((i) => ({
        invoiceNumber: i.invoiceNumber || 'RN',
        issueDate: i.issueDate || i.dueDate,
        dueDate: i.dueDate,
        amount: Number(i.amount)
      })),
    payments: payments
      .filter((p) => Number(p.amount) > 0 && p.paymentDate)
      .map((p) => ({
        referenceNumber: p.referenceNumber || 'UPL',
        paymentDate: p.paymentDate,
        amount: Number(p.amount)
      }))
  });

  const calcMutation = useMutation({
    mutationFn: () => kamateApi.publicCalculateInterest(buildPayload()),
    onSuccess: (res) => {
      setResult(res);
      setErrorMsg(null);
    },
    onError: (err) => setErrorMsg(err instanceof Error ? err.message : 'Obračun nije uspio.')
  });

  const pdfMutation = useMutation({
    mutationFn: () => kamateApi.publicExportInterestPdf(buildPayload()),
    onSuccess: (blob) => {
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `kamatni_list_${calculationDate.replaceAll('-', '')}.pdf`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      setErrorMsg(null);
    },
    onError: (err) => setErrorMsg(err instanceof Error ? err.message : 'Izvoz PDF kamatnog lista nije uspio.')
  });

  return (
    <PublicToolShell title="Kalkulator zatezne kamate (FBiH / RS / Brčko distrikt)">
      {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

      <Card className="print:hidden">
        <CardHeader title="Parametri obračuna" />
        <div className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-3">
          <Field label="Datum obračuna" required>
            <DateInput value={calculationDate} onChange={setCalculationDate} />
          </Field>
          <Field label="Povjerilac (opciono, za štampu)">
            <Input value={creditorName} onChange={(e) => setCreditorName(e.target.value)} placeholder="Naziv povjerioca" />
          </Field>
          <Field label="Dužnik (opciono, za štampu)">
            <Input value={debtorName} onChange={(e) => setDebtorName(e.target.value)} placeholder="Naziv dužnika" />
          </Field>
          <Field label="Režim kamatne stope">
            <Select value={rateType} onChange={(e) => setRateType(e.target.value as InterestRateType)}>
              <option value="StatutoryFBiH">Zakonska — FBiH</option>
              <option value="StatutoryRS">Zakonska — Republika Srpska</option>
              <option value="StatutoryBrcko">Zakonska — Brčko distrikt</option>
              <option value="ContractualFixed">Ugovorna fiksna stopa</option>
            </Select>
          </Field>
          {rateType === 'ContractualFixed' && (
            <Field label="Godišnja stopa (%)">
              <Input type="number" step="0.01" value={customRate} onChange={(e) => setCustomRate(e.target.value)} />
            </Field>
          )}
          <Field label="Metod obračuna">
            <Select value={method} onChange={(e) => setMethod(e.target.value as InterestCalculationMethod)}>
              <option value="Proportional">Proporcionalni (prosti)</option>
              <option value="Conformal">Konformni (složeni)</option>
            </Select>
          </Field>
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
              <option value="LegalZoo313">ZOO čl. 313 (troškovi → kamata → glavnica)</option>
            </Select>
          </Field>
          <div className="sm:col-span-3">
            <Checkbox
              label="Ograniči zateznu kamatu do visine glavnice (čl. 3. Zakona FBiH)"
              checked={capAtPrincipal}
              onChange={setCapAtPrincipal}
            />
          </div>
        </div>
      </Card>

      <Card className="print:hidden">
        <CardHeader
          title="Računi i uplate"
          actions={
            <div className="flex gap-2">
              <Button
                variant="secondary"
                onClick={() => setInvoices((prev) => [...prev, { invoiceNumber: `RN-${prev.length + 1}`, issueDate: '', dueDate: '', amount: '' }])}
              >
                + Račun
              </Button>
              <Button
                variant="secondary"
                onClick={() => setPayments((prev) => [...prev, { referenceNumber: `UPL-${prev.length + 1}`, paymentDate: '', amount: '' }])}
              >
                + Uplata
              </Button>
            </div>
          }
        />
        <div className="space-y-4 p-4">
          <div className="space-y-2">
            <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">Računi</div>
            {invoices.map((inv, idx) => (
              <div key={idx} className="grid grid-cols-1 gap-2 sm:grid-cols-4">
                <Input
                  value={inv.invoiceNumber}
                  placeholder="Broj računa"
                  onChange={(e) => setInvoices((rows) => rows.map((r, i) => (i === idx ? { ...r, invoiceNumber: e.target.value } : r)))}
                />
                <DateInput
                  value={inv.dueDate}
                  placeholder="Dospijeće (dd.mm.gggg)"
                  onChange={(v) => setInvoices((rows) => rows.map((r, i) => (i === idx ? { ...r, dueDate: v, issueDate: r.issueDate || v } : r)))}
                />
                <Input
                  type="number"
                  step="0.01"
                  value={inv.amount}
                  placeholder="Iznos (BAM)"
                  onChange={(e) => setInvoices((rows) => rows.map((r, i) => (i === idx ? { ...r, amount: e.target.value } : r)))}
                />
                <Button variant="ghost" onClick={() => setInvoices((rows) => rows.filter((_, i) => i !== idx))}>
                  Ukloni
                </Button>
              </div>
            ))}
          </div>

          {payments.length > 0 && (
            <div className="space-y-2 border-t border-rule pt-3">
              <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">Uplate</div>
              {payments.map((pay, idx) => (
                <div key={idx} className="grid grid-cols-1 gap-2 sm:grid-cols-4">
                  <Input
                    value={pay.referenceNumber}
                    placeholder="Broj izvoda"
                    onChange={(e) => setPayments((rows) => rows.map((r, i) => (i === idx ? { ...r, referenceNumber: e.target.value } : r)))}
                  />
                  <DateInput
                    value={pay.paymentDate}
                    placeholder="Datum uplate"
                    onChange={(v) => setPayments((rows) => rows.map((r, i) => (i === idx ? { ...r, paymentDate: v } : r)))}
                  />
                  <Input
                    type="number"
                    step="0.01"
                    value={pay.amount}
                    placeholder="Iznos (BAM)"
                    onChange={(e) => setPayments((rows) => rows.map((r, i) => (i === idx ? { ...r, amount: e.target.value } : r)))}
                  />
                  <Button variant="ghost" onClick={() => setPayments((rows) => rows.filter((_, i) => i !== idx))}>
                    Ukloni
                  </Button>
                </div>
              ))}
            </div>
          )}

          <div className="flex justify-end border-t border-rule pt-3">
            <Button variant="primary" disabled={calcMutation.isPending} onClick={() => calcMutation.mutate()}>
              {calcMutation.isPending ? 'Obračunavam…' : 'Izračunaj kamatu'}
            </Button>
          </div>
        </div>
      </Card>

      {result && (
        <Card className="print:border-0 print:shadow-none">
          <CardHeader
            title="Kamatni list — Obračun zatezne kamate"
            description={`Na dan ${formatDate(result.calculationDate)}${result.creditorName && result.creditorName !== 'Povjerilac' ? ` · Povjerilac: ${result.creditorName}` : ''}${result.partnerName && result.partnerName !== 'Dužnik' ? ` · Dužnik: ${result.partnerName}` : ''}`}
            actions={
              <div className="flex flex-wrap items-center gap-2 print:hidden">
                <Button variant="secondary" disabled={pdfMutation.isPending} onClick={() => pdfMutation.mutate()}>
                  {pdfMutation.isPending ? 'Generišem PDF…' : 'Preuzmi PDF'}
                </Button>
                <Button variant="primary" onClick={() => window.print()}>
                  Štampaj
                </Button>
              </div>
            }
          />
          <div className="grid grid-cols-2 gap-3 border-b border-rule p-4 sm:grid-cols-4">
            <div>
              <div className="text-xs text-ink-soft">Preostala glavnica</div>
              <div className="text-base font-semibold tabular">{formatDecimal(result.remainingPrincipal)} {result.currency}</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Obračunata kamata</div>
              <div className="text-base font-semibold tabular">{formatDecimal(result.totalAccruedInterest)} {result.currency}</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Preostala kamata</div>
              <div className="text-base font-semibold tabular">{formatDecimal(result.remainingInterest)} {result.currency}</div>
            </div>
            <div>
              <div className="text-xs text-ink-soft">Ukupan dug</div>
              <div className="text-base font-semibold text-accent tabular">{formatDecimal(result.grandTotalDue)} {result.currency}</div>
            </div>
          </div>

          <Table>
            <thead>
              <tr>
                <Th>Period</Th>
                <Th align="right">Dani</Th>
                <Th>Opis</Th>
                <Th align="right">Osnovica</Th>
                <Th align="right">Stopa</Th>
                <Th align="right">Kamata</Th>
                <Th align="right">Ukupno</Th>
              </tr>
            </thead>
            <tbody>
              {result.timelineRows.map((row) => (
                <tr key={row.sequence}>
                  <Td className="tabular text-xs whitespace-nowrap">
                    {formatDate(row.periodFrom)} – {formatDate(row.periodTo)}
                  </Td>
                  <Td numeric>{row.days || '—'}</Td>
                  <Td className="text-xs">{row.description}</Td>
                  <Td numeric>{formatDecimal(row.principalBase)}</Td>
                  <Td numeric>{formatDecimal(row.annualRatePct, 2)} %</Td>
                  <Td numeric>{row.periodInterest > 0 ? formatDecimal(row.periodInterest) : '—'}</Td>
                  <Td numeric className="font-semibold">{formatDecimal(row.totalBalance)}</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        </Card>
      )}
    </PublicToolShell>
  );
}

export function PublicLoanCalculatorPage() {
  const [principal, setPrincipal] = useState('50000');
  const [termMonths, setTermMonths] = useState('60');
  const [nks, setNks] = useState('5.90');
  const [repaymentType, setRepaymentType] = useState<LoanRepaymentType>('Annuity');
  const [processingFeePct, setProcessingFeePct] = useState('1.00');
  const [monthlyFee, setMonthlyFee] = useState('6.00');
  const [upfrontCosts, setUpfrontCosts] = useState('200');
  const [bankQuotedEks, setBankQuotedEks] = useState('');
  const [result, setResult] = useState<LoanCalculationResult | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const simMutation = useMutation({
    mutationFn: () =>
      kamateApi.publicSimulateLoan({
        name: 'Brza simulacija',
        bankName: 'Ponuda banke',
        currency: 'BAM',
        principalAmount: Number(principal),
        termMonths: Number(termMonths),
        nominalAnnualRatePct: Number(nks),
        bankQuotedEksPct: bankQuotedEks ? Number(bankQuotedEks) : null,
        repaymentType,
        processingFeePct: Number(processingFeePct || 0),
        monthlyAccountFee: Number(monthlyFee || 0),
        upfrontOtherCosts: Number(upfrontCosts || 0)
      }),
    onSuccess: (res) => {
      setResult(res);
      setErrorMsg(null);
    },
    onError: (err) => setErrorMsg(err instanceof Error ? err.message : 'Simulacija nije uspjela.')
  });

  return (
    <PublicToolShell title="Kalkulator kredita i efektivne kamatne stope (EKS)">
      {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

      <Card>
        <CardHeader title="Parametri kredita i troškovi banke" />
        <div className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-4">
          <Field label="Iznos kredita (BAM)" required>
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
              <option value="Linear">Jednake glavnice (linearno)</option>
            </Select>
          </Field>
          <Field label="Obrada kredita (%)">
            <Input type="number" step="0.01" value={processingFeePct} onChange={(e) => setProcessingFeePct(e.target.value)} />
          </Field>
          <Field label="Vođenje računa (mjesečno)">
            <Input type="number" step="0.01" value={monthlyFee} onChange={(e) => setMonthlyFee(e.target.value)} />
          </Field>
          <Field label="Jednokratni troškovi (mjenice, notar…)">
            <Input type="number" step="0.01" value={upfrontCosts} onChange={(e) => setUpfrontCosts(e.target.value)} />
          </Field>
          <Field label="EKS po ponudi banke (%, opciono)">
            <Input type="number" step="0.01" value={bankQuotedEks} onChange={(e) => setBankQuotedEks(e.target.value)} />
          </Field>
          <div className="flex justify-end sm:col-span-4">
            <Button variant="primary" disabled={simMutation.isPending} onClick={() => simMutation.mutate()}>
              {simMutation.isPending ? 'Računam…' : 'Izračunaj ratu i EKS'}
            </Button>
          </div>
        </div>
      </Card>

      {result && (
        <div className="space-y-4">
          <Notice tone="accent">{result.assessmentSummary}</Notice>

          <Card>
            <CardHeader title="Sažetak kredita" />
            <div className="grid grid-cols-2 gap-3 p-4 sm:grid-cols-4">
              <div>
                <div className="text-xs text-ink-soft">Mjesečna rata</div>
                <div className="text-base font-semibold text-accent tabular">
                  {formatDecimal(result.firstRegularInstallment)} {result.currency}
                </div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">Stvarni EKS (XIRR)</div>
                <div className="text-base font-semibold tabular">
                  <Badge tone="accent">{formatDecimal(result.computedEksPct, 2)} %</Badge>
                </div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">Ukupna kamata</div>
                <div className="text-base font-semibold tabular">
                  {formatDecimal(result.totalInterest)} {result.currency}
                </div>
              </div>
              <div>
                <div className="text-xs text-ink-soft">Ukupan trošak kredita</div>
                <div className="text-base font-semibold tabular">
                  {formatDecimal(result.totalCreditCost)} {result.currency}
                </div>
              </div>
            </div>
          </Card>

          <Card>
            <CardHeader title="Stres-test kamatnog rizika (+1 / +2 / +3 p.p.)" />
            <Table>
              <thead>
                <tr>
                  <Th>Scenarij</Th>
                  <Th align="right">Nova NKS</Th>
                  <Th align="right">Nova rata</Th>
                  <Th align="right">Razlika mjesečno</Th>
                  <Th align="right">Dodatna kamata</Th>
                  <Th align="right">Novi EKS</Th>
                </tr>
              </thead>
              <tbody>
                {result.stressScenarios.map((s) => (
                  <tr key={s.rateDeltaPct}>
                    <Td>+{formatDecimal(s.rateDeltaPct, 0)} p.p.</Td>
                    <Td numeric>{formatDecimal(s.effectiveNominalRatePct, 2)} %</Td>
                    <Td numeric>{formatDecimal(s.firstRegularInstallment)}</Td>
                    <Td numeric className="text-bad">+{formatDecimal(s.monthlyDelta)}</Td>
                    <Td numeric className="text-bad">+{formatDecimal(s.interestDelta)}</Td>
                    <Td numeric>{formatDecimal(s.computedEksPct, 2)} %</Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          </Card>
        </div>
      )}
    </PublicToolShell>
  );
}

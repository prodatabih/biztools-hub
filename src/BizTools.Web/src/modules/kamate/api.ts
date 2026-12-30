import { apiRequest, type RegulatoryRate } from '../../core/lib/api';

export const KamatePermissions = {
  InterestAssignedRead: 'kamate.assigned.read',
  InterestAssignedWrite: 'kamate.assigned.write',
  InterestAssignedExport: 'kamate.assigned.export',
  InterestAllRead: 'kamate.all.read',
  InterestAllWrite: 'kamate.all.write',
  LoansAssignedRead: 'krediti.assigned.read',
  LoansAssignedWrite: 'krediti.assigned.write',
  LoansAssignedExport: 'krediti.assigned.export',
  LoansAllRead: 'krediti.all.read',
  LoansAllWrite: 'krediti.all.write'
} as const;

export type InterestRateType = 'StatutoryFBiH' | 'StatutoryRS' | 'StatutoryBrcko' | 'ContractualFixed';
export type InterestCalculationMethod = 'Proportional' | 'Conformal';
export type DayCountConvention = 'ActualActual' | 'Actual365' | 'Actual360';
export type PaymentAllocationOrder = 'LegalZoo313' | 'PrincipalFirst' | 'LinkedInvoiceThenFifo';

export type LoanRepaymentType = 'Annuity' | 'Linear';
export type LoanFeeHandling = 'DeductedUpfront' | 'CapitalizedIntoPrincipal';
export type GracePeriodMode = 'InterestOnly' | 'CapitalizeInterest';
export type ExtraPaymentEffect = 'ShortenTerm' | 'ReduceInstallment';

export interface InterestTimelineRow {
  sequence: number;
  periodFrom: string;
  periodTo: string;
  days: number;
  eventType: string;
  documentNumber: string;
  description: string;
  debitAmount: number;
  creditAmount: number;
  principalBase: number;
  annualRatePct: number;
  daysInYear: number;
  periodInterest: number;
  interestPaidInEvent: number;
  cumulativeUnpaidInterest: number;
  remainingPrincipal: number;
  totalBalance: number;
}

export interface InterestInvoiceSummary {
  invoiceId: string;
  invoiceNumber: string;
  issueDate: string;
  dueDate: string;
  originalAmount: number;
  paidPrincipal: number;
  remainingPrincipal: number;
  accruedInterest: number;
  cappedInterestReduction: number;
  paidInterest: number;
  remainingInterest: number;
  delayDays: number;
  wasCapped: boolean;
  status: string;
}

export interface InterestStatementResult {
  caseId?: string | null;
  caseNumber: string;
  title: string;
  creditorName: string;
  creditorJib: string;
  partnerName: string;
  partnerJib?: string | null;
  currency: string;
  calculationDate: string;
  rateType: InterestRateType;
  customAnnualRatePct?: number | null;
  method: InterestCalculationMethod;
  dayCount: DayCountConvention;
  allocationOrder: PaymentAllocationOrder;
  capInterestAtPrincipal: boolean;
  totalInvoiced: number;
  totalExpenses: number;
  totalPaid: number;
  paidPrincipal: number;
  remainingPrincipal: number;
  paidExpenses: number;
  remainingExpenses: number;
  totalAccruedInterest: number;
  totalCappedReduction: number;
  paidInterest: number;
  remainingInterest: number;
  overpaymentCredit: number;
  grandTotalDue: number;
  totalOverdueDays: number;
  weightedAverageRatePct: number;
  invoiceSummaries: InterestInvoiceSummary[];
  timelineRows: InterestTimelineRow[];
}

export interface InterestCaseSummary {
  id: string;
  tenantId: string;
  caseNumber: string;
  title: string;
  partnerId?: string | null;
  partnerName: string;
  partnerJib?: string | null;
  currency: string;
  calculationDate: string;
  rateType: InterestRateType;
  customAnnualRatePct?: number | null;
  invoiceCount: number;
  paymentCount: number;
  totalInvoiced: number;
  totalPaid: number;
  updatedAt: string;
}

export interface InterestCaseDetail {
  id: string;
  tenantId: string;
  caseNumber: string;
  title: string;
  partnerId?: string | null;
  partnerName: string;
  partnerJib?: string | null;
  partnerAddress?: string | null;
  currency: string;
  calculationDate: string;
  rateType: InterestRateType;
  customAnnualRatePct?: number | null;
  method: InterestCalculationMethod;
  dayCount: DayCountConvention;
  allocationOrder: PaymentAllocationOrder;
  capInterestAtPrincipal: boolean;
  notes?: string | null;
  invoices: {
    id: string;
    invoiceNumber: string;
    issueDate: string;
    dueDate: string;
    amount: number;
    description?: string | null;
    sourceModule?: string | null;
    sourceDocumentId?: string | null;
  }[];
  payments: {
    id: string;
    referenceNumber: string;
    paymentDate: string;
    amount: number;
    linkedInvoiceId?: string | null;
    description?: string | null;
    sourceModule?: string | null;
    sourceDocumentId?: string | null;
  }[];
  expenses: {
    id: string;
    expenseDate: string;
    amount: number;
    description: string;
  }[];
}

export interface OpenItemsProviderDescriptor {
  moduleKey: string;
  displayName: string;
}

export interface OpenItemPreviewRow {
  sourceModule: string;
  sourceDocumentId: string;
  itemType: string;
  direction: string;
  documentNumber: string;
  documentDate: string;
  dueDate?: string | null;
  amount: number;
  currency: string;
  partnerName?: string | null;
  partnerJib?: string | null;
  description?: string | null;
  alreadyImported: boolean;
}

export interface LoanInstallmentRow {
  monthNumber: number;
  paymentDate: string;
  isGracePeriod: boolean;
  annualRatePct: number;
  openingBalance: number;
  regularInstallment: number;
  principalPaid: number;
  interestPaid: number;
  monthlyFee: number;
  insuranceCost: number;
  extraPayment: number;
  extraPaymentFee: number;
  totalCashOutflow: number;
  endingBalance: number;
  cumulativeInterest: number;
  cumulativePrincipal: number;
}

export interface LoanStressScenario {
  rateDeltaPct: number;
  effectiveNominalRatePct: number;
  firstRegularInstallment: number;
  monthlyDelta: number;
  totalInterest: number;
  interestDelta: number;
  computedEksPct: number;
}

export interface LoanCalculationResult {
  planId?: string | null;
  name: string;
  bankName: string;
  currency: string;
  disbursementDate: string;
  firstPaymentDate: string;
  principalAmount: number;
  amortizedPrincipal: number;
  netDisbursedAmount: number;
  termMonths: number;
  actualMonths: number;
  nominalAnnualRatePct: number;
  bankQuotedEksPct?: number | null;
  computedEksPct: number;
  eksDifferenceVsBankPct?: number | null;
  repaymentType: LoanRepaymentType;
  processingFeeTotal: number;
  upfrontFeesTotal: number;
  intercalaryInterest: number;
  totalMonthlyFees: number;
  totalInsuranceCosts: number;
  totalFeesAndCosts: number;
  firstRegularInstallment: number;
  minInstallment: number;
  maxInstallment: number;
  totalInterest: number;
  totalPrincipalRepaid: number;
  totalCreditCost: number;
  totalAmountRepaid: number;
  costToPrincipalRatioPct: number;
  assessmentSummary: string;
  extraPaymentSavings?: {
    baselineTotalInterest: number;
    interestSaved: number;
    baselineMonths: number;
    actualMonths: number;
    monthsSaved: number;
    totalExtraPayments: number;
    totalExtraPaymentFees: number;
  } | null;
  stressScenarios: LoanStressScenario[];
  schedule: LoanInstallmentRow[];
}

export interface ReverseSolveResult {
  mode: string;
  targetValue: number;
  solvedNominalAnnualRatePct: number;
  calculation: LoanCalculationResult;
}

export interface LoanPlanSummary {
  id: string;
  tenantId: string;
  name: string;
  bankPartnerId?: string | null;
  bankName: string;
  currency: string;
  disbursementDate: string;
  principalAmount: number;
  termMonths: number;
  nominalAnnualRatePct: number;
  bankQuotedEksPct?: number | null;
  repaymentType: LoanRepaymentType;
  isApprovedActive: boolean;
  updatedAt: string;
}

export interface LoanComparisonResult {
  items: {
    planId: string;
    name: string;
    bankName: string;
    currency: string;
    principalAmount: number;
    termMonths: number;
    actualMonths: number;
    nominalAnnualRatePct: number;
    computedEksPct: number;
    bankQuotedEksPct?: number | null;
    firstRegularInstallment: number;
    totalInterest: number;
    totalFeesAndCosts: number;
    totalCreditCost: number;
    totalAmountRepaid: number;
    extraCostVsBest: number;
    isBestByTotalCost: boolean;
    isBestByEks: boolean;
  }[];
  recommendedByTotalCostName?: string | null;
  recommendedByEksName?: string | null;
  summary: string;
}

export const kamateApi = {
  // Public stateless calculators
  publicCalculateInterest: (body: Record<string, unknown>) =>
    apiRequest<InterestStatementResult>('/api/v1/public/kamate/interest/calculate', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),
  publicExportInterestPdf: async (body: Record<string, unknown>): Promise<Blob> => {
    const resp = await fetch('/api/v1/public/kamate/interest/export/pdf', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body)
    });
    if (!resp.ok) {
      let msg = 'Izvoz PDF kamatnog lista nije uspio.';
      try {
        const err = await resp.json();
        if (err?.detail) msg = err.detail;
      } catch {
        // zadrži podrazumijevanu poruku
      }
      throw new Error(msg);
    }
    return resp.blob();
  },
  publicSimulateLoan: (body: Record<string, unknown>) =>
    apiRequest<LoanCalculationResult>('/api/v1/public/kamate/loans/simulate', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),
  publicReverseSolveLoan: (body: Record<string, unknown>) =>
    apiRequest<ReverseSolveResult>('/api/v1/public/kamate/loans/reverse-solve', { method: 'POST', body: JSON.stringify(body) }, { suppressAuthRedirect: true }),
  publicStatutoryRates: () =>
    apiRequest<RegulatoryRate[]>('/api/v1/public/kamate/rates', {}, { suppressAuthRedirect: true }),

  // Workspace Interest Cases
  listCases: (tenantId: string, search?: string) =>
    apiRequest<InterestCaseSummary[]>(`/api/v1/tenants/${tenantId}/kamate/cases${search ? `?search=${encodeURIComponent(search)}` : ''}`),
  getCase: (tenantId: string, caseId: string) =>
    apiRequest<InterestCaseDetail>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}`),
  createCase: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest<InterestCaseDetail>(`/api/v1/tenants/${tenantId}/kamate/cases`, { method: 'POST', body: JSON.stringify(body) }),
  updateCase: (tenantId: string, caseId: string, body: Record<string, unknown>) =>
    apiRequest<InterestCaseDetail>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}`, { method: 'PUT', body: JSON.stringify(body) }),
  deleteCase: (tenantId: string, caseId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}`, { method: 'DELETE' }),
  addInvoice: (tenantId: string, caseId: string, body: Record<string, unknown>) =>
    apiRequest(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/invoices`, { method: 'POST', body: JSON.stringify(body) }),
  deleteInvoice: (tenantId: string, caseId: string, invoiceId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/invoices/${invoiceId}`, { method: 'DELETE' }),
  addPayment: (tenantId: string, caseId: string, body: Record<string, unknown>) =>
    apiRequest(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/payments`, { method: 'POST', body: JSON.stringify(body) }),
  deletePayment: (tenantId: string, caseId: string, paymentId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/payments/${paymentId}`, { method: 'DELETE' }),
  addExpense: (tenantId: string, caseId: string, body: Record<string, unknown>) =>
    apiRequest(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/expenses`, { method: 'POST', body: JSON.stringify(body) }),
  deleteExpense: (tenantId: string, caseId: string, expenseId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/expenses/${expenseId}`, { method: 'DELETE' }),
  calculateCase: (tenantId: string, caseId: string, calculationDate?: string) =>
    apiRequest<InterestStatementResult>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/calculate${calculationDate ? `?calculationDate=${calculationDate}` : ''}`),
  listOpenItemsProviders: (tenantId: string) =>
    apiRequest<OpenItemsProviderDescriptor[]>(`/api/v1/tenants/${tenantId}/kamate/cases/open-items-providers`),
  previewOpenItems: (
    tenantId: string,
    caseId: string,
    sourceModule: string,
    filters?: { partnerId?: string | null; dateFrom?: string | null; dateTo?: string | null }
  ) => {
    const qs = new URLSearchParams({ sourceModule });
    if (filters?.partnerId) qs.set('partnerId', filters.partnerId);
    if (filters?.dateFrom) qs.set('dateFrom', filters.dateFrom);
    if (filters?.dateTo) qs.set('dateTo', filters.dateTo);
    return apiRequest<OpenItemPreviewRow[]>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/open-items/preview?${qs.toString()}`);
  },
  importOpenItems: (tenantId: string, caseId: string, body: Record<string, unknown>) =>
    apiRequest<{ invoicesAdded: number; paymentsAdded: number; skippedDuplicates: number }>(`/api/v1/tenants/${tenantId}/kamate/cases/${caseId}/open-items/import`, { method: 'POST', body: JSON.stringify(body) }),

  // Workspace Loan Plans
  listLoans: (tenantId: string) =>
    apiRequest<LoanPlanSummary[]>(`/api/v1/tenants/${tenantId}/kamate/loans`),
  createLoan: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest(`/api/v1/tenants/${tenantId}/kamate/loans`, { method: 'POST', body: JSON.stringify(body) }),
  deleteLoan: (tenantId: string, planId: string) =>
    apiRequest<void>(`/api/v1/tenants/${tenantId}/kamate/loans/${planId}`, { method: 'DELETE' }),
  calculateLoan: (tenantId: string, planId: string) =>
    apiRequest<LoanCalculationResult>(`/api/v1/tenants/${tenantId}/kamate/loans/${planId}/calculate`),
  simulateLoan: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest<LoanCalculationResult>(`/api/v1/tenants/${tenantId}/kamate/loans/simulate`, { method: 'POST', body: JSON.stringify(body) }),
  reverseSolveLoan: (tenantId: string, body: Record<string, unknown>) =>
    apiRequest<ReverseSolveResult>(`/api/v1/tenants/${tenantId}/kamate/loans/reverse-solve`, { method: 'POST', body: JSON.stringify(body) }),
  compareLoans: (tenantId: string, planIds: string[] = []) =>
    apiRequest<LoanComparisonResult>(`/api/v1/tenants/${tenantId}/kamate/loans/compare`, { method: 'POST', body: JSON.stringify({ planIds }) })
};

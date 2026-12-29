import type { ModuleManifest } from '../types';
import { KamatePermissions } from './api';
import { PublicInterestCalculatorPage, PublicLoanCalculatorPage } from './PublicCalculatorsPages';
import { InterestCasesPage } from './InterestCasesPage';
import { LoanComparisonPage, LoanPlannerPage, StatutoryRatesPage } from './LoanPlannerPages';

export const kamateModule: ModuleManifest = {
  key: 'kamate',
  displayName: 'Kamatni list i Planer kredita',
  description: 'Obračun zakonske i ugovorne zatezne kamate (FBiH/RS/BD) i planer kredita sa stvarnim EKS-om.',
  publicCard: {
    title: 'Kalkulator zatezne kamate i EKS kredita',
    description: 'Trenutni deterministički obračun zatezne kamate za FBiH, RS i Brčko distrikt te stvarnog EKS-a kredita bez prijave.',
    publicRoute: '/kamate/kalkulator',
    actionLabel: 'Otvori kalkulator →'
  },
  publicRoutes: [
    { path: '/kamate/kalkulator', element: <PublicInterestCalculatorPage /> },
    { path: '/kamate/kredit-kalkulator', element: <PublicLoanCalculatorPage /> }
  ],
  routes: [
    { path: '/kamate/predmeti', element: <InterestCasesPage /> },
    { path: '/kamate/krediti', element: <LoanPlannerPage /> },
    { path: '/kamate/poredjenje', element: <LoanComparisonPage /> },
    { path: '/kamate/stope', element: <StatutoryRatesPage /> }
  ],
  menuItems: [
    {
      group: 'Kamate i krediti',
      label: 'Kamatni listovi',
      to: '/kamate/predmeti',
      permissions: [KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead]
    },
    {
      group: 'Kamate i krediti',
      label: 'Planer kredita',
      to: '/kamate/krediti',
      permissions: [KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead]
    },
    {
      group: 'Kamate i krediti',
      label: 'Poređenje ponuda',
      to: '/kamate/poredjenje',
      permissions: [KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead]
    },
    {
      group: 'Kamate i krediti',
      label: 'Zakonske stope',
      to: '/kamate/stope',
      permissions: [KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead]
    }
  ]
};

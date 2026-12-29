import type { ComponentType } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuth } from '../../core/lib/auth';
import type { ModuleManifest } from '../types';
import { BilansPermissions, type CurrentUser } from './api';
import { AskDataPage } from './AskDataPage';
import { BudgetAndForecastPage } from './BudgetAndForecastPage';
import { ControllingPage } from './ControllingPage';
import { DimensionsPage } from './DimensionsPage';
import { LedgerPage } from './LedgerPage';
import { MappingsPage } from './MappingsPage';
import { MonthlyOverviewPage } from './MonthlyOverviewPage';
import { PeriodsPage } from './PeriodsPage';
import { PolicyPage } from './PolicyPage';
import { StatementsPage } from './StatementsPage';
import { TrialBalancePage } from './TrialBalancePage';

function WithUser({ Page }: { Page: ComponentType<{ user: CurrentUser }> }) {
  const { user } = useAuth();
  if (!user) return null;
  return <Page user={user} />;
}

export const bilansModule: ModuleManifest = {
  key: 'bilans',
  displayName: 'Analiza bilansa i BI/Kontroling',
  description: 'Zakonski bilansi (FBiH/RS/BD), bruto bilansi, analitičke kartice, BI kontroling, budžeti, What-If i AI analitika.',
  routes: [
    { path: '/bilans', element: <Navigate to="/bilans/kontroling" replace /> },
    { path: '/bilans/kontroling', element: <WithUser Page={ControllingPage} /> },
    { path: '/bilans/mjesecni', element: <WithUser Page={MonthlyOverviewPage} /> },
    { path: '/bilans/izvjestaji', element: <WithUser Page={StatementsPage} /> },
    { path: '/bilans/budzet', element: <WithUser Page={BudgetAndForecastPage} /> },
    { path: '/bilans/dimenzije', element: <WithUser Page={DimensionsPage} /> },
    { path: '/bilans/analitika', element: <WithUser Page={AskDataPage} /> },
    { path: '/bilans/bruto-bilans', element: <WithUser Page={TrialBalancePage} /> },
    { path: '/bilans/kartice', element: <WithUser Page={LedgerPage} /> },
    { path: '/bilans/mapiranja', element: <WithUser Page={MappingsPage} /> },
    { path: '/bilans/politika', element: <WithUser Page={PolicyPage} /> },
    { path: '/bilans/periodi', element: <WithUser Page={PeriodsPage} /> }
  ],
  menuItems: [
    {
      group: 'BI i kontroling',
      label: 'Kontroling i Board Pack',
      to: '/bilans/kontroling',
      permissions: [BilansPermissions.ControllingAssignedRead]
    },
    {
      group: 'BI i kontroling',
      label: 'Mjesečni pregled',
      to: '/bilans/mjesecni',
      permissions: [BilansPermissions.ReportsAssignedRead]
    },
    {
      group: 'BI i kontroling',
      label: 'Budžet, Forecast i What-If',
      to: '/bilans/budzet',
      permissions: [BilansPermissions.ControllingAssignedRead]
    },
    {
      group: 'BI i kontroling',
      label: 'Profitni i troškovni centri',
      to: '/bilans/dimenzije',
      permissions: [BilansPermissions.ControllingAssignedRead]
    },
    {
      group: 'BI i kontroling',
      label: 'Pitaj podatke (AI)',
      to: '/bilans/analitika',
      permissions: [BilansPermissions.AnalyticsAssignedQuery]
    },
    {
      group: 'Analiza bilansa',
      label: 'Zakonski izvještaji',
      to: '/bilans/izvjestaji',
      permissions: [BilansPermissions.ReportsAssignedRead]
    },
    {
      group: 'Analiza bilansa',
      label: 'Bruto bilans',
      to: '/bilans/bruto-bilans',
      permissions: [BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead]
    },
    {
      group: 'Analiza bilansa',
      label: 'Kartice konta',
      to: '/bilans/kartice',
      permissions: [BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead]
    },
    {
      group: 'Analiza bilansa',
      label: 'AOP mapiranja',
      to: '/bilans/mapiranja',
      permissions: [BilansPermissions.MappingsAssignedRead]
    },
    {
      group: 'Analiza bilansa',
      label: 'Poslovna politika',
      to: '/bilans/politika',
      permissions: [BilansPermissions.PoliciesAssignedRead]
    },
    {
      group: 'Analiza bilansa',
      label: 'Fiskalni periodi',
      to: '/bilans/periodi',
      permissions: [BilansPermissions.PeriodsAssignedRead]
    }
  ]
};

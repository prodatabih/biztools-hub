import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { coreApi, type CompanyAccount } from '../lib/api';
import { Input } from './ui';

export interface AccountPickerProps {
  tenantId: string;
  value: string | null; // Account code (npr. '2110')
  onChange: (account: CompanyAccount | null) => void;
  classDigit?: number;
  codePrefix?: string;
  disabled?: boolean;
}

/**
 * Centralni selektor konta iz dvoslojnog kontnog plana firme (core.company_accounts).
 */
export function AccountPicker({
  tenantId,
  value,
  onChange,
  classDigit,
  codePrefix,
  disabled = false
}: AccountPickerProps) {
  const [search, setSearch] = useState('');

  const accountsQuery = useQuery({
    queryKey: ['core', 'accounts', tenantId, classDigit ?? 'all', codePrefix ?? '', search],
    queryFn: () =>
      coreApi.listAccounts(tenantId, {
        search: search || undefined,
        classDigit,
        codePrefix
      }),
    enabled: Boolean(tenantId)
  });

  const accounts = accountsQuery.data ?? [];

  return (
    <div className="space-y-1.5">
      <Input
        value={search}
        onChange={(e) => setSearch(e.target.value)}
        placeholder="Pretraga konta (broj ili naziv)…"
        disabled={disabled}
      />
      <select
        value={value ?? ''}
        disabled={disabled || accountsQuery.isLoading}
        onChange={(e) => {
          const found = accounts.find((a) => a.code === e.target.value) ?? null;
          onChange(found);
        }}
        className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink tabular disabled:bg-surface-2"
      >
        <option value="">— Izaberite konto —</option>
        {accounts.map((a) => (
          <option key={a.id} value={a.code}>
            {a.code} — {a.name}
          </option>
        ))}
      </select>
    </div>
  );
}

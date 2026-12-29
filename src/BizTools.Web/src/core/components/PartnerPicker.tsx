import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type PartnerSummary } from '../lib/api';
import { useAuth } from '../lib/auth';
import { CorePermissions } from '../lib/permissions';
import { Badge, Button, Checkbox, Field, Input, Modal, Notice } from './ui';

export interface PartnerPickerProps {
  tenantId: string;
  value: string | null;
  onChange: (partner: PartnerSummary | null) => void;
  roleFilter?: 'customer' | 'supplier' | 'bank' | 'institution';
  disabled?: boolean;
}

/**
 * Centralni selektor poslovnih partnera firme sa ugrađenim QuickPartnerModal-om
 * i automatskim prepoznavanjem postojećeg JIB-a (bez dupliranja formi po modulima).
 */
export function PartnerPicker({
  tenantId,
  value,
  onChange,
  roleFilter,
  disabled = false
}: PartnerPickerProps) {
  const queryClient = useQueryClient();
  const { hasAnyPermission } = useAuth();
  const canCreate = hasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite);

  const [search, setSearch] = useState('');
  const [modalOpen, setModalOpen] = useState(false);

  const partnersQuery = useQuery({
    queryKey: ['core', 'partners', tenantId, roleFilter ?? 'all', search],
    queryFn: () =>
      coreApi.listPartners(tenantId, {
        search: search || undefined,
        isCustomer: roleFilter === 'customer' ? true : undefined,
        isSupplier: roleFilter === 'supplier' ? true : undefined,
        isBank: roleFilter === 'bank' ? true : undefined,
        isInstitution: roleFilter === 'institution' ? true : undefined
      }),
    enabled: Boolean(tenantId)
  });

  const partners = partnersQuery.data ?? [];

  return (
    <div className="space-y-1.5">
      <div className="flex flex-wrap items-center gap-2">
        <Input
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          placeholder="Filtriraj partnera po nazivu, šifri ili JIB-u…"
          disabled={disabled}
          className="flex-1 min-w-44"
        />
        {canCreate && (
          <Button variant="secondary" disabled={disabled} onClick={() => setModalOpen(true)}>
            + Novi partner
          </Button>
        )}
      </div>

      <select
        value={value ?? ''}
        disabled={disabled || partnersQuery.isLoading}
        onChange={(e) => {
          const found = partners.find((p) => p.id === e.target.value) ?? null;
          onChange(found);
        }}
        className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink disabled:bg-surface-2"
      >
        <option value="">— Izaberite partnera —</option>
        {partners.map((p) => (
          <option key={p.id} value={p.id}>
            {p.code} · {p.name}
            {p.taxIdJib ? ` (JIB: ${p.taxIdJib})` : ''}
          </option>
        ))}
      </select>

      <QuickPartnerModal
        tenantId={tenantId}
        open={modalOpen}
        defaultRole={roleFilter}
        onClose={() => setModalOpen(false)}
        onCreated={(created) => {
          void queryClient.invalidateQueries({ queryKey: ['core', 'partners', tenantId] });
          onChange(created);
          setModalOpen(false);
        }}
        onSelectExisting={(existing) => {
          onChange(existing);
          setModalOpen(false);
        }}
      />
    </div>
  );
}

function QuickPartnerModal({
  tenantId,
  open,
  defaultRole,
  onClose,
  onCreated,
  onSelectExisting
}: {
  tenantId: string;
  open: boolean;
  defaultRole?: 'customer' | 'supplier' | 'bank' | 'institution';
  onClose: () => void;
  onCreated: (partner: PartnerSummary) => void;
  onSelectExisting: (partner: PartnerSummary) => void;
}) {
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [jib, setJib] = useState('');
  const [city, setCity] = useState('');
  const [isCustomer, setIsCustomer] = useState(defaultRole !== 'supplier' && defaultRole !== 'bank' && defaultRole !== 'institution');
  const [isSupplier, setIsSupplier] = useState(defaultRole === 'supplier');
  const [isBank, setIsBank] = useState(defaultRole === 'bank');
  const [isInstitution, setIsInstitution] = useState(defaultRole === 'institution');
  const [existingByJib, setExistingByJib] = useState<PartnerSummary | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const createMutation = useMutation({
    mutationFn: () =>
      coreApi.createPartner(tenantId, {
        code,
        name,
        taxIdJib: jib || null,
        city: city || null,
        isCustomer,
        isSupplier,
        isBank,
        isInstitution,
        isActive: true
      }),
    onSuccess: (created) => {
      setCode('');
      setName('');
      setJib('');
      setCity('');
      setExistingByJib(null);
      setErrorMsg(null);
      onCreated(created);
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Kreiranje partnera nije uspjelo.');
    }
  });

  const handleJibBlur = async () => {
    const trimmed = jib.trim();
    if (trimmed.length < 6) {
      setExistingByJib(null);
      return;
    }
    try {
      const found = await coreApi.findPartnerByJib(tenantId, trimmed);
      setExistingByJib(found);
    } catch {
      setExistingByJib(null);
    }
  };

  return (
    <Modal
      open={open}
      title="Brzi unos poslovnog partnera"
      description="Partner se dodaje u centralni šifarnik firme i odmah je dostupan u svim modulima."
      onClose={onClose}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={createMutation.isPending}>
            Odustani
          </Button>
          <Button
            variant="primary"
            disabled={createMutation.isPending || Boolean(existingByJib)}
            onClick={() => {
              setErrorMsg(null);
              createMutation.mutate();
            }}
          >
            {createMutation.isPending ? 'Snimam…' : 'Sačuvaj partnera'}
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

        {existingByJib && (
          <Notice tone="warn" title="Partner sa ovim JIB-om već postoji">
            <div className="mt-1 flex flex-wrap items-center justify-between gap-2">
              <span>
                {existingByJib.code} · {existingByJib.name} <Badge tone="neutral">JIB {existingByJib.taxIdJib}</Badge>
              </span>
              <Button variant="secondary" onClick={() => onSelectExisting(existingByJib)}>
                Izaberi postojećeg
              </Button>
            </div>
          </Notice>
        )}

        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Šifra partnera" required>
            <Input value={code} onChange={(e) => setCode(e.target.value)} placeholder="npr. P-0010" />
          </Field>
          <Field label="JIB" hint="Automatski provjerava duplikat po firmi.">
            <Input value={jib} onChange={(e) => setJib(e.target.value)} onBlur={handleJibBlur} placeholder="420..." />
          </Field>
          <Field label="Naziv partnera" required className="sm:col-span-2">
            <Input value={name} onChange={(e) => setName(e.target.value)} placeholder="Pun naziv pravnog lica" />
          </Field>
          <Field label="Grad" className="sm:col-span-2">
            <Input value={city} onChange={(e) => setCity(e.target.value)} placeholder="npr. Sarajevo" />
          </Field>
        </div>

        <div className="space-y-1.5 border-t border-rule pt-3">
          <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">Uloge partnera</div>
          <div className="flex flex-wrap gap-4">
            <Checkbox label="Kupac" checked={isCustomer} onChange={setIsCustomer} />
            <Checkbox label="Dobavljač" checked={isSupplier} onChange={setIsSupplier} />
            <Checkbox label="Banka" checked={isBank} onChange={setIsBank} />
            <Checkbox label="Institucija" checked={isInstitution} onChange={setIsInstitution} />
          </div>
        </div>
      </div>
    </Modal>
  );
}

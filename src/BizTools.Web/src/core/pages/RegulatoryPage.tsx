import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type Jurisdiction, type RegulatoryRateCategory } from '../lib/api';
import { useAuth } from '../lib/auth';
import { CorePermissions } from '../lib/permissions';
import { formatDate, formatDecimal } from '../lib/format';
import { DateInput } from '../components/DateInput';
import {
  Badge,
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
  Th
} from '../components/ui';

export function RegulatoryPage() {
  const queryClient = useQueryClient();
  const { hasPermission } = useAuth();
  const canWrite = hasPermission(CorePermissions.RegulatoryAllWrite);

  const [tab, setTab] = useState<'rates' | 'holidays' | 'coa'>('rates');
  const [coaJurisdiction, setCoaJurisdiction] = useState<Jurisdiction>('FBiH');
  const [rateModal, setRateModal] = useState(false);
  const [holidayModal, setHolidayModal] = useState(false);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Rate form
  const [jurisdiction, setJurisdiction] = useState<Jurisdiction>('FBiH');
  const [category, setCategory] = useState<RegulatoryRateCategory>('StatutoryInterest');
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [effectiveFrom, setEffectiveFrom] = useState('');
  const [effectiveTo, setEffectiveTo] = useState('');
  const [ratePct, setRatePct] = useState('');
  const [legalBasis, setLegalBasis] = useState('');

  // Holiday form
  const [hDate, setHDate] = useState('');
  const [hName, setHName] = useState('');
  const [hJurisdiction, setHJurisdiction] = useState<string>('');

  const ratesQuery = useQuery({
    queryKey: ['core', 'regulatory', 'rates'],
    queryFn: () => coreApi.listRates()
  });

  const holidaysQuery = useQuery({
    queryKey: ['core', 'regulatory', 'holidays'],
    queryFn: () => coreApi.listHolidays(),
    enabled: tab === 'holidays'
  });

  const templatesQuery = useQuery({
    queryKey: ['core', 'regulatory', 'coa-templates', coaJurisdiction],
    queryFn: () => coreApi.listChartTemplates(coaJurisdiction),
    enabled: tab === 'coa'
  });

  const createRateMutation = useMutation({
    mutationFn: () =>
      coreApi.createRate({
        jurisdiction,
        category,
        code,
        name,
        effectiveFrom,
        effectiveTo: effectiveTo || null,
        ratePct: ratePct ? Number(ratePct) : null,
        fixedAmount: null,
        legalBasis
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'regulatory', 'rates'] });
      setRateModal(false);
      setNotice({ tone: 'good', text: 'Regulatorna stopa je dodana.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodavanje nije uspjelo.' })
  });

  const createHolidayMutation = useMutation({
    mutationFn: () =>
      coreApi.createHoliday({
        date: hDate,
        name: hName,
        jurisdiction: hJurisdiction ? (hJurisdiction as Jurisdiction) : null
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'regulatory', 'holidays'] });
      setHolidayModal(false);
      setNotice({ tone: 'good', text: 'Praznik je dodan u globalni kalendar.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodavanje nije uspjelo.' })
  });

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Regulatorni registar BiH"
          actions={
            canWrite && (
              tab === 'rates' ? (
                <Button variant="primary" onClick={() => setRateModal(true)}>
                  Nova stopa
                </Button>
              ) : tab === 'holidays' ? (
                <Button variant="primary" onClick={() => setHolidayModal(true)}>
                  Novi praznik
                </Button>
              ) : undefined
            )
          }
        />

        <div className="flex flex-wrap gap-1 border-b border-rule px-4 py-2">
          {[
            { id: 'rates', label: 'Zakonske stope' },
            { id: 'holidays', label: 'Kalendar praznika BiH' },
            { id: 'coa', label: 'Zakonski kontni okvir' }
          ].map((t) => (
            <button
              key={t.id}
              type="button"
              onClick={() => setTab(t.id as typeof tab)}
              className={`rounded px-3 py-1 text-sm font-medium ${tab === t.id ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
            >
              {t.label}
            </button>
          ))}
        </div>

        {tab === 'rates' && (
          ratesQuery.isLoading ? (
            <Spinner />
          ) : ratesQuery.isError ? (
            <div className="p-4"><ErrorNotice error={ratesQuery.error} onRetry={() => void ratesQuery.refetch()} /></div>
          ) : (ratesQuery.data?.length ?? 0) === 0 ? (
            <EmptyState title="Nema stopa" description="Regulatorni registar je prazan." />
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Jurisdikcija</Th>
                  <Th>Kategorija</Th>
                  <Th>Naziv</Th>
                  <Th>Važi od – do</Th>
                  <Th align="right">Stopa (%)</Th>
                  <Th>Pravni osnov</Th>
                </tr>
              </thead>
              <tbody>
                {ratesQuery.data!.map((r) => (
                  <tr key={r.id}>
                    <Td><Badge tone="neutral">{r.jurisdiction}</Badge></Td>
                    <Td><Badge tone="accent">{r.category}</Badge></Td>
                    <Td className="font-medium">{r.name}</Td>
                    <Td className="tabular text-xs">
                      {formatDate(r.effectiveFrom)} – {r.effectiveTo ? formatDate(r.effectiveTo) : 'aktuelno'}
                    </Td>
                    <Td numeric>{r.ratePct !== null && r.ratePct !== undefined ? `${formatDecimal(r.ratePct, 2)} %` : '—'}</Td>
                    <Td className="text-xs text-ink-soft">{r.legalBasis}</Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )
        )}

        {tab === 'holidays' && (
          holidaysQuery.isLoading ? (
            <Spinner />
          ) : holidaysQuery.isError ? (
            <div className="p-4"><ErrorNotice error={holidaysQuery.error} onRetry={() => void holidaysQuery.refetch()} /></div>
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Datum</Th>
                  <Th>Naziv praznika</Th>
                  <Th>Područje</Th>
                </tr>
              </thead>
              <tbody>
                {(holidaysQuery.data ?? []).map((h) => (
                  <tr key={h.id}>
                    <Td className="tabular font-medium">{formatDate(h.date)}</Td>
                    <Td>{h.name}</Td>
                    <Td><Badge tone="neutral">{h.jurisdiction ?? 'Cijela BiH'}</Badge></Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )
        )}

        {tab === 'coa' && (
          <>
            <div className="flex flex-wrap items-center gap-3 border-b border-rule px-4 py-3">
              <div className="w-60">
                <Field label="Jurisdikcija kontnog okvira" htmlFor="reg-coa-jur">
                  <Select
                    id="reg-coa-jur"
                    value={coaJurisdiction}
                    onChange={(e) => setCoaJurisdiction(e.target.value as Jurisdiction)}
                  >
                    <option value="FBiH">FBiH (FIA)</option>
                    <option value="RS">Republika Srpska (APIF)</option>
                    <option value="BrckoDistrikt">Brčko distrikt BiH (DFBD)</option>
                  </Select>
                </Field>
              </div>
            </div>
            {templatesQuery.isLoading ? (
              <Spinner />
            ) : templatesQuery.isError ? (
              <div className="p-4"><ErrorNotice error={templatesQuery.error} onRetry={() => void templatesQuery.refetch()} /></div>
            ) : (
              <Table>
                <thead>
                  <tr>
                    <Th>Konto</Th>
                    <Th>Naziv</Th>
                    <Th>Prirodna strana</Th>
                    <Th>Kategorija</Th>
                  </tr>
                </thead>
                <tbody>
                  {(templatesQuery.data ?? []).map((t) => (
                    <tr key={t.id}>
                      <Td className="font-mono text-xs tabular font-semibold">{t.accountCode}</Td>
                      <Td>{t.name}</Td>
                      <Td>{t.naturalSide === 'Debit' ? 'Duguje' : 'Potražuje'}</Td>
                      <Td><Badge tone="neutral">{t.category}</Badge></Td>
                    </tr>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}
      </Card>

      <Modal
        open={rateModal}
        title="Nova regulatorna stopa"
        onClose={() => setRateModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setRateModal(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => createRateMutation.mutate()} disabled={createRateMutation.isPending}>
              {createRateMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Field label="Jurisdikcija" required>
            <Select value={jurisdiction} onChange={(e) => setJurisdiction(e.target.value as Jurisdiction)}>
              <option value="FBiH">FBiH</option>
              <option value="RS">RS</option>
              <option value="BrckoDistrikt">Brčko distrikt</option>
            </Select>
          </Field>
          <Field label="Kategorija" required>
            <Select value={category} onChange={(e) => setCategory(e.target.value as RegulatoryRateCategory)}>
              <option value="StatutoryInterest">Zakonska zatezna kamata</option>
              <option value="Vat">PDV</option>
              <option value="PayrollContribution">Doprinosi na plate</option>
              <option value="IncomeTax">Porez na dohodak</option>
              <option value="Other">Ostalo</option>
            </Select>
          </Field>
          <Field label="Šifra" required>
            <Input value={code} onChange={(e) => setCode(e.target.value)} />
          </Field>
          <Field label="Stopa (%)" required>
            <Input type="number" step="0.01" value={ratePct} onChange={(e) => setRatePct(e.target.value)} />
          </Field>
          <Field label="Naziv" required className="sm:col-span-2">
            <Input value={name} onChange={(e) => setName(e.target.value)} />
          </Field>
          <Field label="Važi od" required>
            <DateInput value={effectiveFrom} onChange={setEffectiveFrom} />
          </Field>
          <Field label="Važi do (prazno = aktuelno)">
            <DateInput value={effectiveTo} onChange={setEffectiveTo} />
          </Field>
          <Field label="Pravni osnov" required className="sm:col-span-2">
            <Input value={legalBasis} onChange={(e) => setLegalBasis(e.target.value)} />
          </Field>
        </div>
      </Modal>

      <Modal
        open={holidayModal}
        title="Novi praznik"
        onClose={() => setHolidayModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setHolidayModal(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => createHolidayMutation.mutate()} disabled={createHolidayMutation.isPending}>
              {createHolidayMutation.isPending ? 'Snimam…' : 'Sačuvaj'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Datum" required>
            <DateInput value={hDate} onChange={setHDate} />
          </Field>
          <Field label="Naziv praznika" required>
            <Input value={hName} onChange={(e) => setHName(e.target.value)} />
          </Field>
          <Field label="Područje">
            <Select value={hJurisdiction} onChange={(e) => setHJurisdiction(e.target.value)}>
              <option value="">Cijela BiH</option>
              <option value="FBiH">FBiH</option>
              <option value="RS">RS</option>
              <option value="BrckoDistrikt">Brčko distrikt</option>
            </Select>
          </Field>
        </div>
      </Modal>
    </div>
  );
}

import { useEffect, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type AiConnectionTestResult } from '../lib/api';
import { formatDateTime } from '../lib/format';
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
  Spinner
} from '../components/ui';

const MODEL_PRESETS: Record<string, { value: string; label: string }[]> = {
  Gemini: [
    { value: 'gemini-2.5-flash', label: 'gemini-2.5-flash (preporučeno — brz i povoljan)' },
    { value: 'gemini-2.5-pro', label: 'gemini-2.5-pro (najprecizniji za složene analize)' },
    { value: 'gemini-2.0-flash', label: 'gemini-2.0-flash' }
  ],
  OpenAI: [
    { value: 'gpt-4o-mini', label: 'gpt-4o-mini (brz i povoljan)' },
    { value: 'gpt-4o', label: 'gpt-4o' }
  ],
  Anthropic: [
    { value: 'claude-sonnet-4-5', label: 'claude-sonnet-4-5' },
    { value: 'claude-3-5-haiku-latest', label: 'claude-3-5-haiku-latest' }
  ],
  Mock: [{ value: 'mock', label: 'Isključeno' }]
};

export function AiSettingsPage() {
  const queryClient = useQueryClient();
  const settingsQuery = useQuery({
    queryKey: ['core', 'admin', 'ai-settings'],
    queryFn: coreApi.getAiSettings
  });

  const [provider, setProvider] = useState('Gemini');
  const [model, setModel] = useState('gemini-2.5-flash');
  const [apiKey, setApiKey] = useState('');
  const [clearApiKey, setClearApiKey] = useState(false);
  const [baseUrl, setBaseUrl] = useState('');
  const [isChatEnabled, setIsChatEnabled] = useState(true);
  const [dailyLimit, setDailyLimit] = useState('100');
  const [saveNotice, setSaveNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [testResult, setTestResult] = useState<AiConnectionTestResult | null>(null);

  useEffect(() => {
    const data = settingsQuery.data;
    if (!data) return;
    setProvider(data.provider || 'Gemini');
    setModel(data.model || MODEL_PRESETS[data.provider || 'Gemini']?.[0]?.value || 'gemini-2.5-flash');
    setBaseUrl(data.baseUrl ?? '');
    setIsChatEnabled(data.isChatEnabled);
    setDailyLimit(String(data.dailyMessageLimitPerUser));
  }, [settingsQuery.data]);

  const saveMutation = useMutation({
    mutationFn: () =>
      coreApi.saveAiSettings({
        provider,
        apiKey: apiKey.trim() || null,
        clearApiKey,
        model: model.trim() || null,
        baseUrl: baseUrl.trim() || null,
        isChatEnabled,
        dailyMessageLimitPerUser: Math.max(1, Number(dailyLimit) || 100)
      }),
    onSuccess: () => {
      setApiKey('');
      setClearApiKey(false);
      setSaveNotice({ tone: 'good', text: 'AI postavke su sačuvane.' });
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'ai-settings'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'status'] });
    },
    onError: (err) => {
      setSaveNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Snimanje nije uspjelo.' });
    }
  });

  const testMutation = useMutation({
    mutationFn: () =>
      coreApi.testAiConnection({
        provider,
        apiKey: apiKey.trim() || null,
        model: model.trim() || null,
        baseUrl: baseUrl.trim() || null
      }),
    onSuccess: (res) => setTestResult(res),
    onError: (err) =>
      setTestResult({
        ok: false,
        provider,
        model,
        message: err instanceof Error ? err.message : 'Test konekcije nije uspio.'
      })
  });

  const handleProviderChange = (nextProvider: string) => {
    setProvider(nextProvider);
    const defaultModel = MODEL_PRESETS[nextProvider]?.[0]?.value ?? '';
    setModel(defaultModel);
    setTestResult(null);
  };

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault();
    setSaveNotice(null);
    saveMutation.mutate();
  };

  if (settingsQuery.isLoading) {
    return (
      <Card>
        <Spinner />
      </Card>
    );
  }

  const data = settingsQuery.data;
  const presets = MODEL_PRESETS[provider] ?? [];

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title="AI postavke"
          description="Povežite Google Gemini, OpenAI ili Anthropic API ključ za ugrađeni AI asistent i AI funkcije u Bilansu."
          actions={
            data ? (
              <Badge tone={data.isEffectiveConfigured ? 'good' : 'warn'}>
                {data.isEffectiveConfigured ? `✓ Aktivno (${data.provider})` : 'Nije povezano'}
              </Badge>
            ) : undefined
          }
        />

        <form onSubmit={handleSubmit} className="space-y-4 p-4">
          {saveNotice && <Notice tone={saveNotice.tone}>{saveNotice.text}</Notice>}
          {testResult && (
            <Notice tone={testResult.ok ? 'good' : 'bad'} title={testResult.ok ? 'Test uspješan' : 'Test nije uspio'}>
              {testResult.message}
            </Notice>
          )}

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Field label="AI provajder" htmlFor="ai-provider">
              <Select id="ai-provider" value={provider} onChange={(e) => handleProviderChange(e.target.value)}>
                <option value="Gemini">Google Gemini (preporučeno)</option>
                <option value="OpenAI">OpenAI (ChatGPT)</option>
                <option value="Anthropic">Anthropic (Claude)</option>
                <option value="Mock">Isključeno</option>
              </Select>
            </Field>

            <Field
              label="Model"
              htmlFor="ai-model"
              hint={presets.length > 0 ? 'Odaberite preporučeni model ili upišite tačan naziv.' : undefined}
            >
              <Input
                id="ai-model"
                list="ai-model-presets"
                value={model}
                onChange={(e) => setModel(e.target.value)}
                disabled={provider === 'Mock'}
                placeholder="gemini-2.5-flash"
              />
              <datalist id="ai-model-presets">
                {presets.map((p) => (
                  <option key={p.value} value={p.value}>
                    {p.label}
                  </option>
                ))}
              </datalist>
            </Field>
          </div>

          {provider !== 'Mock' && (
            <div className="space-y-3 rounded border border-rule bg-surface-2 p-3.5">
              <Field
                label="API ključ"
                htmlFor="ai-api-key"
                hint={
                  data?.hasSavedApiKey
                    ? `Sačuvani ključ je aktivan (${data.apiKeyMasked}). Ostavite prazno da zadržite postojeći ili upišite novi ključ za zamjenu.`
                    : provider === 'Gemini'
                      ? 'Ključ možete besplatno kreirati na Google AI Studio (aistudio.google.com/apikey).'
                      : 'Ključ se čuva šifrovan na serveru i nikada se ne prikazuje nakon snimanja.'
                }
              >
                <Input
                  id="ai-api-key"
                  type="password"
                  autoComplete="new-password"
                  value={apiKey}
                  onChange={(e) => {
                    setApiKey(e.target.value);
                    if (e.target.value) setClearApiKey(false);
                  }}
                  placeholder={data?.hasSavedApiKey ? 'Ostavite prazno za postojeći ključ' : 'Zalijepite API ključ…'}
                />
              </Field>

              {provider === 'Gemini' && (
                <div className="text-xs text-ink-soft">
                  Nemate ključ? Otvorite{' '}
                  <a
                    href="https://aistudio.google.com/apikey"
                    target="_blank"
                    rel="noreferrer"
                    className="font-medium text-accent underline hover:text-accent-ink"
                  >
                    Google AI Studio (aistudio.google.com/apikey)
                  </a>{' '}
                  → kliknite <strong>Create API key</strong> → zalijepite ključ iznad.
                </div>
              )}

              {data?.hasSavedApiKey && (
                <Checkbox
                  label="Ukloni sačuvani API ključ"
                  checked={clearApiKey}
                  onChange={(v) => {
                    setClearApiKey(v);
                    if (v) setApiKey('');
                  }}
                />
              )}
            </div>
          )}

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <Field
              label="Dnevni limit poruka po korisniku"
              htmlFor="ai-daily-limit"
              hint="Štiti od prekomjerne potrošnje tokena."
            >
              <Input
                id="ai-daily-limit"
                type="number"
                min={1}
                max={5000}
                value={dailyLimit}
                onChange={(e) => setDailyLimit(e.target.value)}
              />
            </Field>

            <Field
              label="Prilagođena adresa (opcionalno)"
              htmlFor="ai-base-url"
              hint="Ostavite prazno za zvaničnu adresu provajdera."
            >
              <Input
                id="ai-base-url"
                value={baseUrl}
                onChange={(e) => setBaseUrl(e.target.value)}
                placeholder="https://..."
                disabled={provider === 'Mock'}
              />
            </Field>
          </div>

          <Checkbox
            label="Omogući ugrađeni AI asistent u aplikaciji"
            checked={isChatEnabled}
            onChange={setIsChatEnabled}
          />

          <div className="flex flex-wrap items-center justify-between gap-2 border-t border-rule pt-3">
            <div className="text-xs text-ink-faint">
              {data?.updatedAt
                ? `Posljednja izmjena: ${formatDateTime(data.updatedAt)} (${data.updatedByEmail ?? '—'})`
                : 'Još nije sačuvano u bazi.'}
            </div>
            <div className="flex flex-wrap gap-2">
              {provider !== 'Mock' && (
                <Button
                  type="button"
                  variant="secondary"
                  disabled={testMutation.isPending}
                  onClick={() => {
                    setTestResult(null);
                    testMutation.mutate();
                  }}
                >
                  {testMutation.isPending ? 'Testiram…' : 'Testiraj vezu'}
                </Button>
              )}
              <Button type="submit" variant="primary" disabled={saveMutation.isPending}>
                {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj postavke'}
              </Button>
            </div>
          </div>
        </form>
      </Card>
    </div>
  );
}

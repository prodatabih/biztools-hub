import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type AiConnectionTestResult, type AiModelOption } from '../lib/api';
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

export function AiSettingsPage() {
  const queryClient = useQueryClient();
  const settingsQuery = useQuery({
    queryKey: ['core', 'admin', 'ai-settings'],
    queryFn: coreApi.getAiSettings
  });

  const [provider, setProvider] = useState('Gemini');
  const [model, setModel] = useState('');
  const [customModelMode, setCustomModelMode] = useState(false);
  const [apiKey, setApiKey] = useState('');
  const [clearApiKey, setClearApiKey] = useState(false);
  const [baseUrl, setBaseUrl] = useState('');
  const [isChatEnabled, setIsChatEnabled] = useState(true);
  const [dailyLimit, setDailyLimit] = useState('100');

  const [models, setModels] = useState<AiModelOption[]>([]);
  const [modelsSource, setModelsSource] = useState<'LiveApi' | 'Default' | string>('Default');
  const [modelsMessage, setModelsMessage] = useState<string | null>(null);
  const [modelsOk, setModelsOk] = useState(true);

  const [saveNotice, setSaveNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);
  const [testResult, setTestResult] = useState<AiConnectionTestResult | null>(null);
  const initializedRef = useRef(false);
  const providerRef = useRef(provider);
  providerRef.current = provider;

  const fetchModelsMutation = useMutation({
    mutationFn: (vars: { provider: string; apiKey?: string | null; baseUrl?: string | null }) =>
      coreApi.listAiModels(vars),
    onSuccess: (res, vars) => {
      if (vars.provider !== providerRef.current) return;
      setModels(res.models);
      setModelsSource(res.source);
      setModelsMessage(res.message ?? null);
      setModelsOk(res.ok);

      if (res.models.length > 0 && !customModelMode) {
        setModel((prev) => {
          const exists = res.models.some((m) => m.id === prev);
          return exists ? prev : res.models[0].id;
        });
      }
    },
    onError: (err) => {
      setModelsOk(false);
      setModelsMessage(err instanceof Error ? err.message : 'Učitavanje modela nije uspjelo.');
    }
  });

  const triggerFetchModels = useCallback(
    (nextProvider: string, nextApiKey: string, nextBaseUrl: string) => {
      if (nextProvider === 'Mock') {
        setModels([]);
        setModelsSource('Default');
        setModelsMessage(null);
        setModelsOk(true);
        return;
      }
      fetchModelsMutation.mutate({
        provider: nextProvider,
        apiKey: nextApiKey.trim() || null,
        baseUrl: nextBaseUrl.trim() || null
      });
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    []
  );

  useEffect(() => {
    const data = settingsQuery.data;
    if (!data || initializedRef.current) return;
    initializedRef.current = true;

    const initialProvider = data.provider || 'Mock';
    providerRef.current = initialProvider;
    setProvider(initialProvider);
    setModel(data.model || '');
    setBaseUrl(data.baseUrl ?? '');
    setIsChatEnabled(data.isChatEnabled);
    setDailyLimit(String(data.dailyMessageLimitPerUser));

    if (initialProvider !== 'Mock') {
      fetchModelsMutation.mutate({
        provider: initialProvider,
        apiKey: null,
        baseUrl: data.baseUrl ?? null
      });
    } else {
      setModels([]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settingsQuery.data]);

  // Automatski učitaj stvarnu listu modela kada korisnik zalijepi/unese API ključ (nakon kratke pauze)
  useEffect(() => {
    if (provider === 'Mock') return;
    const trimmed = apiKey.trim();
    if (trimmed.length < 15) return;

    const timer = window.setTimeout(() => {
      fetchModelsMutation.mutate({
        provider,
        apiKey: trimmed,
        baseUrl: baseUrl.trim() || null
      });
    }, 650);

    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [apiKey, provider, baseUrl]);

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
    onSuccess: (saved) => {
      setApiKey('');
      setClearApiKey(false);
      setModel(saved.model);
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
    providerRef.current = nextProvider;
    setProvider(nextProvider);
    setModel('');
    setCustomModelMode(false);
    setTestResult(null);
    setSaveNotice(null);
    setModelsMessage(null);
    if (nextProvider !== 'Mock') {
      fetchModelsMutation.mutate({
        provider: nextProvider,
        apiKey: apiKey.trim() || null,
        baseUrl: baseUrl.trim() || null
      });
    } else {
      setModels([]);
    }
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
  const selectedModelMeta = models.find((m) => m.id === model);
  const canLoadLiveModels =
    provider !== 'Mock' &&
    (apiKey.trim().length > 0 || (Boolean(data?.hasSavedApiKey) && data?.provider === provider && !clearApiKey));

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title="AI postavke (zajednički AI)"
          description="Globalni API ključ platforme za firme kojima odobrite zajednički AI. Svaka firma može unijeti i vlastiti ključ na ekranu Firme i moduli."
          actions={
            data ? (
              <Badge tone={data.isEffectiveConfigured ? 'good' : 'warn'}>
                {data.isEffectiveConfigured ? `✓ Aktivno (${data.provider} · ${data.model})` : 'Nije povezano'}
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

          {/* Korak 1: AI provajder */}
          <Field label="1. AI provajder" htmlFor="ai-provider">
            <Select id="ai-provider" value={provider} onChange={(e) => handleProviderChange(e.target.value)}>
              <option value="Gemini">Google Gemini</option>
              <option value="OpenAI">OpenAI (ChatGPT)</option>
              <option value="Anthropic">Anthropic (Claude)</option>
              <option value="Mock">Isključeno</option>
            </Select>
          </Field>

          {/* Korak 2: API ključ + automatsko učitavanje dostupnih modela */}
          {provider !== 'Mock' && (
            <div className="space-y-3 rounded border border-rule bg-surface-2 p-3.5">
              <Field
                label="2. API ključ"
                htmlFor="ai-api-key"
                hint={
                  data?.hasSavedApiKey && data.provider === provider
                    ? `Sačuvani ključ je aktivan (${data.apiKeyMasked}). Ostavite prazno da zadržite postojeći ili zalijepite novi ključ.`
                    : 'Nakon unosa ključa automatski će se učitati lista dostupnih modela za vaš nalog.'
                }
              >
                <div className="flex flex-wrap gap-2">
                  <div className="min-w-[220px] flex-1">
                    <Input
                      id="ai-api-key"
                      type="password"
                      autoComplete="new-password"
                      value={apiKey}
                      onChange={(e) => {
                        setApiKey(e.target.value);
                        if (e.target.value) setClearApiKey(false);
                      }}
                      placeholder={
                        data?.hasSavedApiKey && data.provider === provider
                          ? 'Ostavite prazno za postojeći ključ'
                          : 'Zalijepite API ključ…'
                      }
                    />
                  </div>
                  <Button
                    type="button"
                    variant="secondary"
                    disabled={fetchModelsMutation.isPending}
                    onClick={() => triggerFetchModels(provider, apiKey, baseUrl)}
                  >
                    {fetchModelsMutation.isPending ? 'Učitavam modele…' : 'Učitaj dostupne modele'}
                  </Button>
                </div>
              </Field>

              {provider === 'Gemini' && (
                <div className="text-xs text-ink-soft">
                  Ključ možete kreirati na{' '}
                  <a
                    href="https://aistudio.google.com/apikey"
                    target="_blank"
                    rel="noreferrer"
                    className="font-medium text-accent underline hover:text-accent-ink"
                  >
                    Google AI Studio (aistudio.google.com/apikey)
                  </a>
                  .
                </div>
              )}

              {data?.hasSavedApiKey && data.provider === provider && (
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

          {/* Korak 3: Lista trenutno aktivnih modela */}
          {provider !== 'Mock' && (
            <div className="space-y-2 rounded border border-rule bg-surface p-3.5">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="text-xs font-semibold text-ink">3. Model</span>
                <div className="flex items-center gap-2">
                  {fetchModelsMutation.isPending ? (
                    <Badge tone="neutral">Učitavanje modela…</Badge>
                  ) : modelsSource === 'LiveApi' ? (
                    <Badge tone="good">✓ Uživo sa {provider} API ({models.length})</Badge>
                  ) : (
                    <Badge tone="neutral">
                      {canLoadLiveModels ? 'Kliknite „Učitaj dostupne modele“' : 'Preporučeni aktivni modeli'}
                    </Badge>
                  )}
                </div>
              </div>

              {modelsMessage && !modelsOk && <Notice tone="bad">{modelsMessage}</Notice>}
              {modelsMessage && modelsOk && modelsSource === 'LiveApi' && (
                <div className="text-xs text-ink-soft">{modelsMessage}</div>
              )}

              {!customModelMode && models.length > 0 ? (
                <Field
                  label="Izaberite model sa liste"
                  htmlFor="ai-model-select"
                  hint={selectedModelMeta?.description ?? undefined}
                >
                  <Select id="ai-model-select" value={model} onChange={(e) => setModel(e.target.value)}>
                    {model && !models.some((m) => m.id === model) && (
                      <option value={model}>{model} (trenutno sačuvan)</option>
                    )}
                    {models.map((m) => (
                      <option key={m.id} value={m.id}>
                        {m.displayName === m.id ? m.id : `${m.displayName} (${m.id})`}
                      </option>
                    ))}
                  </Select>
                </Field>
              ) : (
                <Field
                  label="Naziv modela"
                  htmlFor="ai-model-input"
                  hint="Upišite tačan ID modela (npr. gemini-helium)."
                >
                  <Input
                    id="ai-model-input"
                    value={model}
                    onChange={(e) => setModel(e.target.value)}
                    placeholder="gemini-helium"
                  />
                </Field>
              )}

              {models.length > 0 && (
                <Checkbox
                  label="Ručni unos ID-a modela"
                  checked={customModelMode}
                  onChange={setCustomModelMode}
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
                : 'Još nije sačuvano.'}
            </div>
            <div className="flex flex-wrap gap-2">
              {provider !== 'Mock' && (
                <Button
                  type="button"
                  variant="secondary"
                  disabled={testMutation.isPending || !model.trim()}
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

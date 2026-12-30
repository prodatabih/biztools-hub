import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  coreApi,
  type AiConnectionTestResult,
  type AiModelOption,
  type TenantSummary
} from '../lib/api';
import {
  Badge,
  Button,
  Checkbox,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  Select,
  Spinner
} from './ui';

interface TenantAiModalProps {
  tenant: TenantSummary | null;
  onClose: () => void;
  onSaved?: (message: string) => void;
}

export function TenantAiModal({ tenant, onClose, onSaved }: TenantAiModalProps) {
  const queryClient = useQueryClient();

  const [provider, setProvider] = useState('Mock');
  const [model, setModel] = useState('');
  const [customModelMode, setCustomModelMode] = useState(false);
  const [apiKey, setApiKey] = useState('');
  const [clearApiKey, setClearApiKey] = useState(false);
  const [baseUrl, setBaseUrl] = useState('');
  const [isChatEnabled, setIsChatEnabled] = useState(true);
  const [allowSharedPlatformAi, setAllowSharedPlatformAi] = useState(false);

  const [models, setModels] = useState<AiModelOption[]>([]);
  const [modelsSource, setModelsSource] = useState('Default');
  const [modelsMessage, setModelsMessage] = useState<string | null>(null);
  const [modelsOk, setModelsOk] = useState(true);
  const [testResult, setTestResult] = useState<AiConnectionTestResult | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const providerRef = useRef(provider);
  providerRef.current = provider;
  const loadedTenantIdRef = useRef<string | null>(null);

  const settingsQuery = useQuery({
    queryKey: ['core', 'tenant-ai-settings', tenant?.id],
    queryFn: () => coreApi.getTenantAiSettings(tenant!.id),
    enabled: Boolean(tenant)
  });

  const fetchModelsMutation = useMutation({
    mutationFn: (vars: { tenantId: string; provider: string; apiKey?: string | null; baseUrl?: string | null }) =>
      coreApi.listTenantAiModels(vars.tenantId, {
        provider: vars.provider,
        apiKey: vars.apiKey,
        baseUrl: vars.baseUrl
      }),
    onSuccess: (res, vars) => {
      if (vars.provider !== providerRef.current) return;
      setModels(res.models);
      setModelsSource(res.source);
      setModelsMessage(res.message ?? null);
      setModelsOk(res.ok);
      if (res.models.length > 0 && !customModelMode) {
        setModel((prev) => (res.models.some((m) => m.id === prev) ? prev : res.models[0].id));
      }
    },
    onError: (err) => {
      setModelsOk(false);
      setModelsMessage(err instanceof Error ? err.message : 'Učitavanje modela nije uspjelo.');
    }
  });

  useEffect(() => {
    if (!tenant) {
      loadedTenantIdRef.current = null;
      return;
    }
    const data = settingsQuery.data;
    if (!data || loadedTenantIdRef.current === tenant.id) return;
    loadedTenantIdRef.current = tenant.id;

    providerRef.current = data.provider || 'Mock';
    setProvider(data.provider || 'Mock');
    setModel(data.model || '');
    setCustomModelMode(false);
    setApiKey('');
    setClearApiKey(false);
    setBaseUrl(data.baseUrl ?? '');
    setIsChatEnabled(data.isChatEnabled);
    setAllowSharedPlatformAi(data.allowSharedPlatformAi);
    setTestResult(null);
    setErrorMsg(null);
    setModelsMessage(null);

    if (data.provider && data.provider !== 'Mock') {
      fetchModelsMutation.mutate({
        tenantId: tenant.id,
        provider: data.provider,
        apiKey: null,
        baseUrl: data.baseUrl ?? null
      });
    } else {
      setModels([]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tenant, settingsQuery.data]);

  // Automatski učitaj listu modela nakon unosa API ključa
  useEffect(() => {
    if (!tenant || provider === 'Mock') return;
    const trimmed = apiKey.trim();
    if (trimmed.length < 15) return;

    const timer = window.setTimeout(() => {
      fetchModelsMutation.mutate({
        tenantId: tenant.id,
        provider,
        apiKey: trimmed,
        baseUrl: baseUrl.trim() || null
      });
    }, 650);

    return () => window.clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tenant, apiKey, provider, baseUrl]);

  const saveMutation = useMutation({
    mutationFn: () =>
      coreApi.saveTenantAiSettings(tenant!.id, {
        provider,
        apiKey: apiKey.trim() || null,
        clearApiKey,
        model: model.trim() || null,
        baseUrl: baseUrl.trim() || null,
        isChatEnabled,
        allowSharedPlatformAi: settingsQuery.data?.canManageSharedPlatformAi ? allowSharedPlatformAi : null
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'tenant-ai-settings', tenant?.id] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'status'] });
      onSaved?.(`AI podešenja za firmu "${tenant!.name}" su sačuvana.`);
      onClose();
    },
    onError: (err) => setErrorMsg(err instanceof Error ? err.message : 'Snimanje AI podešenja nije uspjelo.')
  });

  const testMutation = useMutation({
    mutationFn: () =>
      coreApi.testTenantAiConnection(tenant!.id, {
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
        message: err instanceof Error ? err.message : 'Test veze nije uspio.'
      })
  });

  const handleProviderChange = (nextProvider: string) => {
    providerRef.current = nextProvider;
    setProvider(nextProvider);
    setModel('');
    setCustomModelMode(false);
    setTestResult(null);
    setModelsMessage(null);
    if (tenant && nextProvider !== 'Mock') {
      fetchModelsMutation.mutate({
        tenantId: tenant.id,
        provider: nextProvider,
        apiKey: apiKey.trim() || null,
        baseUrl: baseUrl.trim() || null
      });
    } else {
      setModels([]);
    }
  };

  const data = settingsQuery.data;

  return (
    <Modal
      open={Boolean(tenant)}
      size="lg"
      title={tenant ? `AI podešenja — ${tenant.name}` : 'AI podešenja firme'}
      description="Podesite vlastiti API ključ i model za ovu firmu (Gemini, OpenAI ili Anthropic)."
      onClose={onClose}
      footer={
        <>
          <Button variant="secondary" onClick={onClose}>
            Zatvori
          </Button>
          {provider !== 'Mock' && (
            <Button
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
          <Button
            variant="primary"
            disabled={saveMutation.isPending || settingsQuery.isLoading}
            onClick={() => {
              setErrorMsg(null);
              saveMutation.mutate();
            }}
          >
            {saveMutation.isPending ? 'Snimam…' : 'Sačuvaj AI podešenja'}
          </Button>
        </>
      }
    >
      {settingsQuery.isLoading ? (
        <Spinner />
      ) : settingsQuery.isError ? (
        <ErrorNotice error={settingsQuery.error} onRetry={() => void settingsQuery.refetch()} />
      ) : (
        <div className="space-y-4">
          {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}
          {testResult && (
            <Notice tone={testResult.ok ? 'good' : 'bad'} title={testResult.ok ? 'Test uspješan' : 'Test nije uspio'}>
              {testResult.message}
            </Notice>
          )}

          {/* Trenutni aktivni status firme */}
          {data && (
            <div className="flex flex-wrap items-center justify-between gap-2 rounded border border-rule bg-surface-2 px-3 py-2 text-xs">
              <span className="font-medium text-ink">Aktivni izvor AI-ja za ovu firmu:</span>
              {data.effectiveSource === 'Tenant' ? (
                <Badge tone="good">✓ Vlastiti ključ firme ({data.effectiveProvider} · {data.effectiveModel})</Badge>
              ) : data.effectiveSource === 'SharedPlatform' ? (
                <Badge tone="accent">✓ Zajednički AI platforme ({data.effectiveProvider} · {data.effectiveModel})</Badge>
              ) : (
                <Badge tone="warn">Nije aktivan (unesite ključ firme)</Badge>
              )}
            </div>
          )}

          {/* Zajednički AI — mijenja isključivo Glavni administrator */}
          {data && (
            <div className="rounded border border-rule bg-surface p-3">
              {data.canManageSharedPlatformAi ? (
                <div className="space-y-1">
                  <Checkbox
                    label="Dozvoli korištenje zajedničkog AI platforme za ovu firmu"
                    checked={allowSharedPlatformAi}
                    onChange={setAllowSharedPlatformAi}
                  />
                  <div className="text-xs text-ink-soft">
                    Ako firma unese vlastiti API ključ ispod, uvijek ima prednost njen ključ. Zajednički AI se koristi
                    samo kada firma nema svoj ključ.
                    {!data.sharedPlatformAiAvailable && ' (Napomena: zajednički AI ključ još nije unesen u Sistem → AI postavke.)'}
                  </div>
                </div>
              ) : (
                <div className="flex items-center justify-between gap-2 text-xs">
                  <span className="text-ink-soft">Zajednički AI platforme (odobrava glavni administrator):</span>
                  <Badge tone={data.allowSharedPlatformAi ? 'good' : 'neutral'}>
                    {data.allowSharedPlatformAi ? 'Odobren' : 'Nije odobren'}
                  </Badge>
                </div>
              )}
            </div>
          )}

          {/* 1. Provajder */}
          <Field label="1. Vlastiti AI provajder firme" htmlFor="tenant-ai-provider">
            <Select id="tenant-ai-provider" value={provider} onChange={(e) => handleProviderChange(e.target.value)}>
              <option value="Mock">Bez vlastitog API ključa</option>
              <option value="Gemini">Google Gemini</option>
              <option value="OpenAI">OpenAI (ChatGPT)</option>
              <option value="Anthropic">Anthropic (Claude)</option>
            </Select>
          </Field>

          {/* 2. API ključ */}
          {provider !== 'Mock' && (
            <div className="space-y-3 rounded border border-rule bg-surface-2 p-3">
              <Field
                label="2. API ključ firme"
                htmlFor="tenant-ai-key"
                hint={
                  data?.hasSavedApiKey && data.provider === provider
                    ? `Sačuvani ključ firme je aktivan (${data.apiKeyMasked}). Ostavite prazno da zadržite postojeći ili zalijepite novi.`
                    : 'Nakon unosa ključa automatski se učitavaju dostupni modeli za ovaj ključ.'
                }
              >
                <div className="flex flex-wrap gap-2">
                  <div className="min-w-[200px] flex-1">
                    <Input
                      id="tenant-ai-key"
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
                          : 'Zalijepite API ključ firme…'
                      }
                    />
                  </div>
                  <Button
                    variant="secondary"
                    disabled={fetchModelsMutation.isPending}
                    onClick={() =>
                      tenant &&
                      fetchModelsMutation.mutate({
                        tenantId: tenant.id,
                        provider,
                        apiKey: apiKey.trim() || null,
                        baseUrl: baseUrl.trim() || null
                      })
                    }
                  >
                    {fetchModelsMutation.isPending ? 'Učitavam…' : 'Učitaj modele'}
                  </Button>
                </div>
              </Field>

              {provider === 'Gemini' && (
                <div className="text-xs text-ink-soft">
                  Ključ kreirajte na{' '}
                  <a
                    href="https://aistudio.google.com/apikey"
                    target="_blank"
                    rel="noreferrer"
                    className="font-medium text-accent underline hover:text-accent-ink"
                  >
                    aistudio.google.com/apikey
                  </a>
                  .
                </div>
              )}

              {data?.hasSavedApiKey && data.provider === provider && (
                <Checkbox
                  label="Ukloni sačuvani API ključ firme"
                  checked={clearApiKey}
                  onChange={(v) => {
                    setClearApiKey(v);
                    if (v) setApiKey('');
                  }}
                />
              )}
            </div>
          )}

          {/* 3. Model */}
          {provider !== 'Mock' && (
            <div className="space-y-2 rounded border border-rule bg-surface p-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span className="text-xs font-semibold text-ink">3. Model</span>
                {fetchModelsMutation.isPending ? (
                  <Badge tone="neutral">Učitavanje…</Badge>
                ) : modelsSource === 'LiveApi' ? (
                  <Badge tone="good">✓ Uživo sa {provider} API ({models.length})</Badge>
                ) : (
                  <Badge tone="neutral">Preporučeni aktivni modeli</Badge>
                )}
              </div>

              {modelsMessage && !modelsOk && <Notice tone="bad">{modelsMessage}</Notice>}

              {!customModelMode && models.length > 0 ? (
                <Field label="Izaberite model" htmlFor="tenant-ai-model-select">
                  <Select id="tenant-ai-model-select" value={model} onChange={(e) => setModel(e.target.value)}>
                    {model && !models.some((m) => m.id === model) && (
                      <option value={model}>{model} (sačuvan)</option>
                    )}
                    {models.map((m) => (
                      <option key={m.id} value={m.id}>
                        {m.displayName === m.id ? m.id : `${m.displayName} (${m.id})`}
                      </option>
                    ))}
                  </Select>
                </Field>
              ) : (
                <Field label="Naziv modela" htmlFor="tenant-ai-model-input">
                  <Input
                    id="tenant-ai-model-input"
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

          <Checkbox
            label="Omogući ugrađeni AI asistent za ovu firmu"
            checked={isChatEnabled}
            onChange={setIsChatEnabled}
          />
        </div>
      )}
    </Modal>
  );
}

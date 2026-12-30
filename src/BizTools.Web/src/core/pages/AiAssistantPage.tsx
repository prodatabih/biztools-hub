import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi } from '../lib/api';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import { formatDateTime } from '../lib/format';
import { Badge, Button, Card, CardHeader, EmptyState, Notice, Spinner } from '../components/ui';

const STARTER_PROMPTS = [
  'Prikaži sažetak aktivne firme i uključene module.',
  'Koji su posljednji fiskalni periodi i ima li otvorenih anomalija?',
  'Prikaži aktivne kamatne listove i ukupno potraživanje.',
  'Koje su trenutno važeće zakonske stope zatezne kamate u BiH?'
];

export function AiAssistantPage() {
  const { hasPermission, hasAnyPermission } = useAuth();
  const { activeTenant } = useTenant();
  const queryClient = useQueryClient();

  const canConfigureGlobalAi = hasPermission(CorePermissions.AdminUsersWrite);
  const canConfigureTenantAi = hasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite);
  const [selectedSessionId, setSelectedSessionId] = useState<string | null>(null);
  const [draft, setDraft] = useState('');
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [historyOpen, setHistoryOpen] = useState(false);
  const bottomRef = useRef<HTMLDivElement>(null);

  const statusQuery = useQuery({
    queryKey: ['core', 'ai', 'status', activeTenant?.id ?? ''],
    queryFn: () => coreApi.getAiChatStatus(activeTenant?.id ?? null)
  });

  const sessionsQuery = useQuery({
    queryKey: ['core', 'ai', 'sessions'],
    queryFn: coreApi.listAiChatSessions
  });

  const sessionDetailQuery = useQuery({
    queryKey: ['core', 'ai', 'session', selectedSessionId],
    queryFn: () => coreApi.getAiChatSession(selectedSessionId!),
    enabled: Boolean(selectedSessionId)
  });

  useEffect(() => {
    if (!selectedSessionId && sessionsQuery.data && sessionsQuery.data.length > 0) {
      setSelectedSessionId(sessionsQuery.data[0].id);
    }
  }, [selectedSessionId, sessionsQuery.data]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [sessionDetailQuery.data?.messages.length]);

  const createSessionMutation = useMutation({
    mutationFn: () => coreApi.createAiChatSession({ tenantId: activeTenant?.id ?? null }),
    onSuccess: (created) => {
      setSelectedSessionId(created.id);
      setHistoryOpen(false);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
    }
  });

  const deleteSessionMutation = useMutation({
    mutationFn: (id: string) => coreApi.deleteAiChatSession(id),
    onSuccess: (_, deletedId) => {
      if (selectedSessionId === deletedId) setSelectedSessionId(null);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
    }
  });

  const sendMutation = useMutation({
    mutationFn: async (text: string) => {
      let sid = selectedSessionId;
      if (!sid) {
        const created = await coreApi.createAiChatSession({ tenantId: activeTenant?.id ?? null });
        sid = created.id;
        setSelectedSessionId(sid);
      }
      await coreApi.sendAiChatMessage(sid, { content: text, tenantId: activeTenant?.id ?? null });
      return sid;
    },
    onSuccess: (sid) => {
      setDraft('');
      setErrorMsg(null);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', sid] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'status'] });
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Slanje poruke nije uspjelo.');
    }
  });

  const handleSend = (e?: FormEvent) => {
    e?.preventDefault();
    const text = draft.trim();
    if (!text || sendMutation.isPending) return;
    setErrorMsg(null);
    sendMutation.mutate(text);
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      handleSend();
    }
  };

  const status = statusQuery.data;
  const sessions = sessionsQuery.data ?? [];
  const messages = sessionDetailQuery.data?.messages ?? [];

  return (
    <div className="space-y-4">
      {status && !status.isConfigured && (
        <Notice tone="warn" title="AI asistent nije podešen za aktivnu firmu">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>
              {activeTenant
                ? `Za firmu "${activeTenant.name}" još nije unesen vlastiti AI API ključ niti je odobren zajednički AI.`
                : 'Odaberite aktivnu firmu na Komandnoj tabli i podesite AI ključ u postavkama firme.'}
            </span>
            <div className="flex flex-wrap gap-2">
              {canConfigureTenantAi && (
                <Link to="/firme">
                  <Button variant="primary">AI podešenja firme</Button>
                </Link>
              )}
              {canConfigureGlobalAi && (
                <Link to="/ai-postavke">
                  <Button variant="secondary">Zajednički AI</Button>
                </Link>
              )}
            </div>
          </div>
        </Notice>
      )}

      {status && status.isConfigured && !status.isChatEnabled && (
        <Notice tone="warn" title="AI asistent je isključen">
          Ugrađeni AI asistent je privremeno isključen u postavkama.
        </Notice>
      )}

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-12">
        {/* Lista razgovora */}
        <Card className={`lg:col-span-4 ${historyOpen ? 'block' : 'hidden lg:block'}`}>
          <CardHeader
            title="Razgovori"
            actions={
              <Button
                variant="primary"
                disabled={createSessionMutation.isPending}
                onClick={() => createSessionMutation.mutate()}
              >
                + Novi
              </Button>
            }
          />
          {sessionsQuery.isLoading ? (
            <Spinner />
          ) : sessions.length === 0 ? (
            <EmptyState
              title="Nema razgovora"
              description="Pošaljite prvo pitanje i razgovor će biti dostupan sa svih vaših uređaja."
            />
          ) : (
            <div className="max-h-[540px] divide-y divide-rule overflow-y-auto">
              {sessions.map((s) => {
                const active = s.id === selectedSessionId;
                return (
                  <div
                    key={s.id}
                    className={`flex items-center justify-between gap-2 px-3 py-2.5 ${
                      active ? 'bg-accent-wash' : 'hover:bg-surface-2'
                    }`}
                  >
                    <button
                      type="button"
                      className="min-w-0 flex-1 text-left"
                      onClick={() => {
                        setSelectedSessionId(s.id);
                        setHistoryOpen(false);
                      }}
                    >
                      <div className={`truncate text-sm ${active ? 'font-semibold text-accent-ink' : 'text-ink'}`}>
                        {s.title}
                      </div>
                      <div className="mt-0.5 text-[11px] text-ink-faint tabular">
                        {formatDateTime(s.updatedAt)} · {s.messageCount} por.
                      </div>
                    </button>
                    <Button
                      variant="ghost"
                      title="Obriši razgovor"
                      onClick={() => deleteSessionMutation.mutate(s.id)}
                    >
                      ✕
                    </Button>
                  </div>
                );
              })}
            </div>
          )}
        </Card>

        {/* Aktivni razgovor */}
        <Card className="flex min-h-[540px] flex-col lg:col-span-8">
          <CardHeader
            title="AI asistent"
            description={activeTenant ? `Aktivna firma: ${activeTenant.name}` : 'Odaberite aktivnu firmu na Komandnoj tabli'}
            actions={
              <div className="flex flex-wrap items-center gap-2">
                <Button variant="secondary" className="lg:hidden" onClick={() => setHistoryOpen((v) => !v)}>
                  {historyOpen ? 'Sakrij razgovore' : `Razgovori (${sessions.length})`}
                </Button>
                {status?.isConfigured && (
                  <Badge tone="good">
                    {status.provider}
                    {status.source === 'Tenant'
                      ? ' · Vlastiti AI'
                      : status.source === 'SharedPlatform'
                        ? ' · Zajednički AI'
                        : ''}{' '}
                    · {status.usedToday}/{status.dailyLimit} danas
                  </Badge>
                )}
              </div>
            }
          />

          <div className="flex-1 space-y-3 overflow-y-auto p-4" style={{ maxHeight: '520px' }}>
            {sessionDetailQuery.isLoading ? (
              <Spinner />
            ) : messages.length === 0 ? (
              <div className="space-y-4 py-4">
                <div className="text-sm text-ink-soft">
                  Postavite pitanje o podacima odabrane firme — bilansima, karticama, partnerima, kamatama ili
                  kreditima. Svi brojevi se povlače direktno iz vaših obračuna.
                </div>
                <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                  {STARTER_PROMPTS.map((p) => (
                    <button
                      key={p}
                      type="button"
                      disabled={!status?.isConfigured || !status?.isChatEnabled || sendMutation.isPending}
                      onClick={() => sendMutation.mutate(p)}
                      className="rounded border border-rule bg-surface-2 px-3 py-2.5 text-left text-xs text-ink hover:bg-accent-wash disabled:opacity-50"
                    >
                      {p}
                    </button>
                  ))}
                </div>
              </div>
            ) : (
              messages.map((m) => (
                <div
                  key={m.id}
                  className={`flex flex-col ${m.role === 'user' ? 'items-end' : 'items-start'}`}
                >
                  <div
                    className={`max-w-[90%] whitespace-pre-wrap rounded-lg border px-3.5 py-2.5 text-sm leading-relaxed ${
                      m.role === 'user'
                        ? 'border-accent bg-accent-wash text-ink'
                        : 'border-rule bg-surface-2 text-ink'
                    }`}
                  >
                    {m.content}
                  </div>
                  <div className="mt-1 flex flex-wrap items-center gap-1.5 text-[11px] text-ink-faint">
                    <span>{m.role === 'user' ? 'Vi' : m.provider ? `${m.provider}` : 'AI'}</span>
                    <span>·</span>
                    <span className="tabular">{formatDateTime(m.createdAt)}</span>
                    {m.toolsUsed.length > 0 && (
                      <>
                        <span>·</span>
                        <span>Provjereni podaci: {m.toolsUsed.join(', ')}</span>
                      </>
                    )}
                  </div>
                </div>
              ))
            )}

            {sendMutation.isPending && (
              <div className="flex items-center gap-2 text-xs text-ink-soft">
                <Spinner label="AI provjerava podatke i priprema odgovor…" />
              </div>
            )}
            <div ref={bottomRef} />
          </div>

          <form onSubmit={handleSend} className="space-y-2 border-t border-rule p-3">
            {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}
            <div className="flex items-end gap-2">
              <textarea
                rows={2}
                value={draft}
                onChange={(e) => setDraft(e.target.value)}
                onKeyDown={handleKeyDown}
                disabled={!status?.isConfigured || !status?.isChatEnabled || sendMutation.isPending}
                placeholder={
                  status?.isConfigured
                    ? 'Postavite pitanje… (Enter za slanje, Shift+Enter za novi red)'
                    : 'AI nije podešen za aktivnu firmu — otvorite Firme i moduli → AI podešenja…'
                }
                className="flex-1 resize-none rounded border border-rule-strong bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-faint focus:border-accent focus:outline-none disabled:opacity-60"
              />
              <Button
                type="submit"
                variant="primary"
                disabled={!draft.trim() || !status?.isConfigured || !status?.isChatEnabled || sendMutation.isPending}
              >
                {sendMutation.isPending ? 'Šaljem…' : 'Pošalji'}
              </Button>
            </div>
          </form>
        </Card>
      </div>
    </div>
  );
}

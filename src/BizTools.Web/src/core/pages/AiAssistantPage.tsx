import { useEffect, useRef, useState, type ChangeEvent, type DragEvent, type FormEvent, type KeyboardEvent } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type ChatUploadedFileInfo } from '../lib/api';
import { useAuth } from '../lib/auth';
import { useTenant } from '../lib/tenant';
import { CorePermissions } from '../lib/permissions';
import { formatDateTime } from '../lib/format';
import { Badge, Button, Card, CardHeader, EmptyState, Notice, Spinner } from '../components/ui';

const STARTER_PROMPTS = [
  'Prikaži sažetak aktivne firme, fiskalne periode i uključene module.',
  'Otvori fiskalni period za 2025. godinu i pripremi ga za uvoz glavne knjige.',
  'Prikaži aktivne kamatne listove i ukupno potraživanje.',
  'Koje su trenutno važeće zakonske stope zatezne kamate u BiH?'
];

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function AiAssistantPage() {
  const { hasPermission, hasAnyPermission } = useAuth();
  const { activeTenant } = useTenant();
  const queryClient = useQueryClient();

  const canConfigureGlobalAi = hasPermission(CorePermissions.AdminUsersWrite);
  const canConfigureTenantAi = hasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite);
  const [selectedSessionId, setSelectedSessionId] = useState<string | null>(null);
  const [draft, setDraft] = useState('');
  const [pendingFiles, setPendingFiles] = useState<ChatUploadedFileInfo[]>([]);
  const [isDragging, setIsDragging] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [historyOpen, setHistoryOpen] = useState(false);
  const bottomRef = useRef<HTMLDivElement>(null);
  const fileInputRef = useRef<HTMLInputElement>(null);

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
  }, [sessionDetailQuery.data?.messages.length, sessionDetailQuery.data?.pendingActions?.length]);

  const createSessionMutation = useMutation({
    mutationFn: () => coreApi.createAiChatSession({ tenantId: activeTenant?.id ?? null }),
    onSuccess: (created) => {
      setSelectedSessionId(created.id);
      setPendingFiles([]);
      setHistoryOpen(false);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
    }
  });

  const deleteSessionMutation = useMutation({
    mutationFn: (id: string) => coreApi.deleteAiChatSession(id),
    onSuccess: (_, deletedId) => {
      if (selectedSessionId === deletedId) {
        setSelectedSessionId(null);
        setPendingFiles([]);
      }
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
    }
  });

  const uploadFileMutation = useMutation({
    mutationFn: async (file: File) => {
      let sid = selectedSessionId;
      if (!sid) {
        const created = await coreApi.createAiChatSession({ tenantId: activeTenant?.id ?? null });
        sid = created.id;
        setSelectedSessionId(sid);
        void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
      }
      const uploaded = await coreApi.uploadChatFile(file, activeTenant?.id ?? null, sid);
      return { uploaded, sid };
    },
    onSuccess: ({ uploaded, sid }) => {
      setErrorMsg(null);
      setPendingFiles((prev) => (prev.some((f) => f.id === uploaded.id) ? prev : [...prev, uploaded]));
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', sid] });
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Učitavanje fajla nije uspjelo.');
    }
  });

  const deleteFileMutation = useMutation({
    mutationFn: (fileId: string) => coreApi.deleteChatFile(fileId),
    onSuccess: (_, fileId) => {
      setPendingFiles((prev) => prev.filter((f) => f.id !== fileId));
      if (selectedSessionId) {
        void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', selectedSessionId] });
      }
    }
  });

  const sendMutation = useMutation({
    mutationFn: async ({ text, fileIds }: { text: string; fileIds: string[] }) => {
      let sid = selectedSessionId;
      if (!sid) {
        const created = await coreApi.createAiChatSession({ tenantId: activeTenant?.id ?? null });
        sid = created.id;
        setSelectedSessionId(sid);
      }
      await coreApi.sendAiChatMessage(sid, {
        content: text,
        tenantId: activeTenant?.id ?? null,
        fileIds: fileIds.length > 0 ? fileIds : undefined
      });
      return sid;
    },
    onSuccess: (sid) => {
      setDraft('');
      setPendingFiles([]);
      setErrorMsg(null);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', sid] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'status'] });
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Slanje poruke nije uspjelo.');
    }
  });

  const confirmActionMutation = useMutation({
    mutationFn: ({ sessionId, actionId }: { sessionId: string; actionId: string }) =>
      coreApi.confirmAiChatAction(sessionId, actionId),
    onSuccess: (_, vars) => {
      setErrorMsg(null);
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', vars.sessionId] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'sessions'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'tenants'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'dashboard'] });
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Izvršavanje akcije nije uspjelo.');
    }
  });

  const cancelActionMutation = useMutation({
    mutationFn: ({ sessionId, actionId }: { sessionId: string; actionId: string }) =>
      coreApi.cancelAiChatAction(sessionId, actionId),
    onSuccess: (_, vars) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'ai', 'session', vars.sessionId] });
    }
  });

  const handleFilesSelected = (files: FileList | null) => {
    if (!files || files.length === 0) return;
    setErrorMsg(null);
    for (const file of Array.from(files)) {
      uploadFileMutation.mutate(file);
    }
  };

  const handleFileInputChange = (e: ChangeEvent<HTMLInputElement>) => {
    handleFilesSelected(e.target.files);
    e.target.value = '';
  };

  const handleDragOver = (e: DragEvent) => {
    e.preventDefault();
    setIsDragging(true);
  };

  const handleDragLeave = (e: DragEvent) => {
    e.preventDefault();
    setIsDragging(false);
  };

  const handleDrop = (e: DragEvent) => {
    e.preventDefault();
    setIsDragging(false);
    handleFilesSelected(e.dataTransfer.files);
  };

  const handleSend = (e?: FormEvent) => {
    e?.preventDefault();
    const text = draft.trim() || (pendingFiles.length > 0 ? `Priložio sam fajl ${pendingFiles.map((f) => f.fileName).join(', ')}. Šta želiš da uradimo sa njim?` : '');
    if (!text || sendMutation.isPending || uploadFileMutation.isPending) return;
    setErrorMsg(null);
    sendMutation.mutate({ text, fileIds: pendingFiles.map((f) => f.id) });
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
  const pendingActions = (sessionDetailQuery.data?.pendingActions ?? []).filter((a) => a.status === 'Pending');
  const sessionAttachedFiles = sessionDetailQuery.data?.attachedFiles ?? [];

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
              description="Pošaljite prvo pitanje ili priložite Excel fajl i nastavite rad sa svih vaših uređaja."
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
                        setPendingFiles([]);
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
        <div
          className="lg:col-span-8"
          onDragOver={handleDragOver}
          onDragLeave={handleDragLeave}
          onDrop={handleDrop}
        >
          <Card className={`flex min-h-[540px] flex-col ${isDragging ? 'ring-2 ring-accent' : ''}`}>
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

          {sessionAttachedFiles.length > 0 && (
            <div className="flex flex-wrap items-center gap-1.5 border-b border-rule bg-surface-2 px-4 py-2 text-xs">
              <span className="font-medium text-ink-soft">Fajlovi u razgovoru:</span>
              {sessionAttachedFiles.map((f) => (
                <span
                  key={f.id}
                  className="inline-flex items-center gap-1.5 rounded border border-rule bg-surface px-2 py-0.5 text-ink"
                >
                  <span>📎 {f.fileName}</span>
                  <span className="text-ink-faint">({formatBytes(f.sizeBytes)})</span>
                  {f.processedAt && <Badge tone="good">✓ Uvezeno</Badge>}
                  <button
                    type="button"
                    title="Ukloni fajl"
                    onClick={() => deleteFileMutation.mutate(f.id)}
                    className="ml-0.5 text-ink-faint hover:text-ink"
                  >
                    ✕
                  </button>
                </span>
              ))}
            </div>
          )}

          <div className="flex-1 space-y-3 overflow-y-auto p-4" style={{ maxHeight: '520px' }}>
            {sessionDetailQuery.isLoading ? (
              <Spinner />
            ) : messages.length === 0 ? (
              <div className="space-y-4 py-4">
                <div className="text-sm text-ink-soft">
                  Upravljajte podacima firme kroz razgovor — pregledajte bilanse, otvarajte periode, priložite Excel
                  glavnu knjigu ili bruto bilans (📎 ili prevucite fajl ovdje) i potvrđujte svaku izmjenu jednim klikom.
                </div>
                <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                  {STARTER_PROMPTS.map((p) => (
                    <button
                      key={p}
                      type="button"
                      disabled={!status?.isConfigured || !status?.isChatEnabled || sendMutation.isPending}
                      onClick={() => sendMutation.mutate({ text: p, fileIds: [] })}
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
                        <span>Alati: {m.toolsUsed.join(', ')}</span>
                      </>
                    )}
                  </div>
                </div>
              ))
            )}

            {/* Kartice potvrde za pripremljene akcije upisa/izmjene (Human-in-the-loop) */}
            {pendingActions.length > 0 && (
              <div className="space-y-2.5 pt-2">
                {pendingActions.map((action) => (
                  <div
                    key={action.id}
                    className="rounded-lg border border-accent bg-accent-wash p-3.5 text-sm shadow-sm"
                  >
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <div className="font-semibold text-ink">
                        Potvrda akcije: {action.toolTitle}
                      </div>
                      <Badge tone={action.isDestructive ? 'bad' : 'warn'}>
                        {action.isDestructive ? 'Trajna izmjena' : 'Čeka vašu potvrdu'}
                      </Badge>
                    </div>
                    <p className="mt-1.5 text-xs text-ink-soft">{action.summary}</p>
                    <div className="mt-3 flex flex-wrap items-center gap-2">
                      <Button
                        variant={action.isDestructive ? 'danger' : 'primary'}
                        disabled={confirmActionMutation.isPending || cancelActionMutation.isPending}
                        onClick={() =>
                          confirmActionMutation.mutate({ sessionId: action.sessionId, actionId: action.id })
                        }
                      >
                        {confirmActionMutation.isPending ? 'Izvršavam…' : '✓ Potvrdi i izvrši'}
                      </Button>
                      <Button
                        variant="secondary"
                        disabled={confirmActionMutation.isPending || cancelActionMutation.isPending}
                        onClick={() =>
                          cancelActionMutation.mutate({ sessionId: action.sessionId, actionId: action.id })
                        }
                      >
                        Odustani
                      </Button>
                    </div>
                  </div>
                ))}
              </div>
            )}

            {sendMutation.isPending && (
              <div className="flex items-center gap-2 text-xs text-ink-soft">
                <Spinner label="AI obrađuje zahtjev i provjerava podatke…" />
              </div>
            )}
            <div ref={bottomRef} />
          </div>

          <form onSubmit={handleSend} className="space-y-2 border-t border-rule p-3">
            {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

            {isDragging && (
              <div className="rounded border border-dashed border-accent bg-accent-wash px-3 py-2 text-center text-xs font-medium text-accent-ink">
                Spustite Excel (.xlsx), CSV, XML ili PDF fajl ovdje…
              </div>
            )}

            {pendingFiles.length > 0 && (
              <div className="flex flex-wrap items-center gap-1.5 text-xs">
                {pendingFiles.map((f) => (
                  <span
                    key={f.id}
                    className="inline-flex items-center gap-1.5 rounded border border-accent bg-accent-wash px-2 py-1 text-accent-ink"
                  >
                    <span>📎 {f.fileName}</span>
                    <span className="opacity-75">({formatBytes(f.sizeBytes)})</span>
                    <button
                      type="button"
                      onClick={() => setPendingFiles((prev) => prev.filter((x) => x.id !== f.id))}
                      className="ml-0.5 hover:opacity-75"
                      title="Ukloni prilog iz poruke"
                    >
                      ✕
                    </button>
                  </span>
                ))}
              </div>
            )}

            <input
              ref={fileInputRef}
              type="file"
              accept=".xlsx,.xls,.csv,.xml,.pdf,.txt,.json"
              multiple
              onChange={handleFileInputChange}
              className="hidden"
            />

            <div className="flex items-end gap-2">
              <Button
                type="button"
                variant="secondary"
                title="Priloži Excel (.xlsx), CSV, XML ili PDF fajl"
                disabled={uploadFileMutation.isPending || sendMutation.isPending}
                onClick={() => fileInputRef.current?.click()}
              >
                {uploadFileMutation.isPending ? 'Učitavam…' : '📎 Fajl'}
              </Button>
              <textarea
                rows={2}
                value={draft}
                onChange={(e) => setDraft(e.target.value)}
                onKeyDown={handleKeyDown}
                disabled={!status?.isConfigured || !status?.isChatEnabled || sendMutation.isPending}
                placeholder={
                  status?.isConfigured
                    ? 'Napišite zadatak ili priložite Excel fajl (📎)… (Enter za slanje)'
                    : 'AI nije podešen za aktivnu firmu — otvorite Firme i moduli → AI podešenja…'
                }
                className="flex-1 resize-none rounded border border-rule-strong bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-faint focus:border-accent focus:outline-none disabled:opacity-60"
              />
              <Button
                type="submit"
                variant="primary"
                disabled={
                  (!draft.trim() && pendingFiles.length === 0) ||
                  !status?.isConfigured ||
                  !status?.isChatEnabled ||
                  sendMutation.isPending ||
                  uploadFileMutation.isPending
                }
              >
                {sendMutation.isPending ? 'Šaljem…' : 'Pošalji'}
              </Button>
            </div>
          </form>
        </Card>
        </div>
      </div>
    </div>
  );
}

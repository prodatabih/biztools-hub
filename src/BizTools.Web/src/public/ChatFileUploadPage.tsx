import { useRef, useState, type ChangeEvent, type DragEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery } from '@tanstack/react-query';
import { coreApi, type ChatUploadedFileInfo } from '../core/lib/api';
import { Badge, Button, Card, CardHeader, Notice, Spinner } from '../core/components/ui';

function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function ChatFileUploadPage() {
  const { token = '' } = useParams<{ token: string }>();
  const inputRef = useRef<HTMLInputElement>(null);
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [uploaded, setUploaded] = useState<ChatUploadedFileInfo | null>(null);
  const [isDragging, setIsDragging] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const statusQuery = useQuery({
    queryKey: ['public', 'chat-upload', token],
    queryFn: () => coreApi.getPublicChatUploadStatus(token),
    enabled: Boolean(token)
  });

  const uploadMutation = useMutation({
    mutationFn: (file: File) => coreApi.uploadPublicChatFile(token, file),
    onSuccess: (res) => {
      setUploaded(res);
      setErrorMsg(null);
      void statusQuery.refetch();
    },
    onError: (err) => {
      setErrorMsg(err instanceof Error ? err.message : 'Učitavanje fajla nije uspjelo.');
    }
  });

  const pickFile = (file: File | null) => {
    if (!file) return;
    setSelectedFile(file);
    setErrorMsg(null);
  };

  const handleFileChange = (e: ChangeEvent<HTMLInputElement>) => {
    pickFile(e.target.files?.[0] ?? null);
    e.target.value = '';
  };

  const handleDrop = (e: DragEvent) => {
    e.preventDefault();
    setIsDragging(false);
    pickFile(e.dataTransfer.files?.[0] ?? null);
  };

  const status = statusQuery.data;

  return (
    <div className="flex min-h-screen items-center justify-center bg-ground px-4 py-8 text-ink">
      <div className="w-full max-w-lg space-y-4">
        <div className="text-center">
          <Link to="/" className="text-xl font-bold tracking-tight text-ink">
            BizTools OS
          </Link>
          <p className="mt-1 text-xs text-ink-soft">Sigurno učitavanje dokumenta za AI chat</p>
        </div>

        <Card>
          <CardHeader
            title="Učitavanje fajla u BizTools"
            description={
              status?.tenantName
                ? `Firma: ${status.tenantName}${status.purposeHint ? ` · ${status.purposeHint}` : ''}`
                : status?.purposeHint ?? 'Excel (.xlsx, .xls), CSV, XML ili PDF fajl (maks. 100 MB)'
            }
          />

          <div className="space-y-4 p-4">
            {statusQuery.isLoading ? (
              <Spinner label="Provjeravam link…" />
            ) : uploaded ? (
              <div className="space-y-3">
                <Notice tone="good" title="Fajl je uspješno učitan">
                  <div className="space-y-1.5">
                    <div>
                      <strong>{uploaded.fileName}</strong> ({formatBytes(uploaded.sizeBytes)}) je spreman na BizTools
                      serveru za deterministički uvoz.
                    </div>
                    <div className="pt-1 font-medium">
                      Sada se vratite u svoj AI chat (Gemini, ChatGPT ili Claude) i napišite:
                      <div className="mt-1 rounded border border-rule bg-surface px-2.5 py-1.5 font-mono text-xs text-ink">
                        Učitano, nastavi sa uvozom.
                      </div>
                    </div>
                  </div>
                </Notice>
              </div>
            ) : !status || !status.isValid ? (
              <Notice
                tone="warn"
                title={
                  status?.isConsumed
                    ? 'Link je već iskorišten'
                    : status?.isExpired
                      ? 'Link je istekao'
                      : 'Link nije ispravan'
                }
              >
                {status?.isConsumed && status.uploadedFileName ? (
                  <span>
                    Fajl <strong>{status.uploadedFileName}</strong> je već učitan putem ovog linka. Vratite se u chat i
                    nastavite sa uvozom, ili zatražite novi link za drugi fajl.
                  </span>
                ) : (
                  <span>
                    Ovaj jednokratni link više nije aktivan (važi 60 minuta). Zatražite novi link u svom AI chatu.
                  </span>
                )}
              </Notice>
            ) : (
              <>
                {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

                <input
                  ref={inputRef}
                  type="file"
                  accept=".xlsx,.xls,.csv,.xml,.pdf,.txt,.json"
                  onChange={handleFileChange}
                  className="hidden"
                />

                <div
                  onDragOver={(e) => {
                    e.preventDefault();
                    setIsDragging(true);
                  }}
                  onDragLeave={(e) => {
                    e.preventDefault();
                    setIsDragging(false);
                  }}
                  onDrop={handleDrop}
                  onClick={() => inputRef.current?.click()}
                  className={`cursor-pointer rounded-lg border-2 border-dashed p-6 text-center transition-colors ${
                    isDragging ? 'border-accent bg-accent-wash' : 'border-rule-strong bg-surface-2 hover:border-accent'
                  }`}
                >
                  <div className="text-sm font-medium text-ink">
                    {selectedFile ? `📎 ${selectedFile.name}` : 'Kliknite ili spustite fajl ovdje'}
                  </div>
                  <div className="mt-1 text-xs text-ink-soft">
                    {selectedFile
                      ? `${formatBytes(selectedFile.size)} · Kliknite ponovo za promjenu fajla`
                      : 'Podržani formati: .xlsx, .xls, .csv, .xml, .pdf (do 100 MB)'}
                  </div>
                </div>

                <div className="flex flex-wrap items-center justify-between gap-2">
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge tone="neutral">Jednokratni sigurni link</Badge>
                    {status.expiresAtLocal && (
                      <span className="text-xs text-ink-soft">
                        Važi do: <strong className="text-ink">{status.expiresAtLocal}</strong>
                        {typeof status.expiresInMinutes === 'number' && status.expiresInMinutes > 0
                          ? ` (${status.expiresInMinutes} min)`
                          : ''}
                      </span>
                    )}
                  </div>
                  <Button
                    variant="primary"
                    disabled={!selectedFile || uploadMutation.isPending}
                    onClick={() => selectedFile && uploadMutation.mutate(selectedFile)}
                  >
                    {uploadMutation.isPending ? 'Učitavam na server…' : 'Učitaj fajl'}
                  </Button>
                </div>
              </>
            )}
          </div>
        </Card>
      </div>
    </div>
  );
}

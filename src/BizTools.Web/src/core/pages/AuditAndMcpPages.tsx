import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type CreatedMcpToken, type McpTokenItem } from '../lib/api';
import { formatDateTime } from '../lib/format';
import { DateInput } from '../components/DateInput';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  ConfirmDialog,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  Spinner,
  Table,
  Td,
  Th,
  Toolbar
} from '../components/ui';

export function AuditLogPage() {
  const [search, setSearch] = useState('');
  const [moduleKey, setModuleKey] = useState('');

  const query = useQuery({
    queryKey: ['core', 'audit', search, moduleKey],
    queryFn: () => coreApi.listAuditLogs({ search: search || undefined, moduleKey: moduleKey || undefined })
  });

  return (
    <Card>
      <CardHeader
        title="Revizijski log (Audit Log)"
        description="Jedinstveni revizorski trag svih ključnih poslovnih i sigurnosnih radnji u platformi."
      />
      <Toolbar>
        <div className="flex flex-wrap gap-2">
          <Input
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            placeholder="Pretraga po korisniku, opisu ili obrazloženju…"
            className="w-64"
          />
          <Input
            value={moduleKey}
            onChange={(e) => setModuleKey(e.target.value)}
            placeholder="Modul (npr. core, kamate, bilans)"
            className="w-48"
          />
        </div>
      </Toolbar>

      {query.isLoading ? (
        <Spinner />
      ) : query.isError ? (
        <div className="p-4"><ErrorNotice error={query.error} onRetry={() => void query.refetch()} /></div>
      ) : (query.data?.length ?? 0) === 0 ? (
        <EmptyState title="Nema zapisa" description="Za odabrane filtere nema zabilježenih revizijskih događaja." />
      ) : (
        <Table>
          <thead>
            <tr>
              <Th>Vrijeme</Th>
              <Th>Korisnik</Th>
              <Th>Modul / Radnja</Th>
              <Th>Sažetak</Th>
              <Th>Oznaka</Th>
            </tr>
          </thead>
          <tbody>
            {query.data!.map((row) => (
              <tr key={row.id}>
                <Td className="tabular text-xs whitespace-nowrap">{formatDateTime(row.occurredAt)}</Td>
                <Td className="text-xs">{row.userEmail}</Td>
                <Td>
                  <Badge tone="neutral">{row.moduleKey}</Badge>{' '}
                  <span className="font-mono text-xs text-ink-soft">{row.action}</span>
                </Td>
                <Td>
                  <div>{row.summary}</div>
                  {row.reason && <div className="text-xs text-ink-soft">Obrazloženje: {row.reason}</div>}
                </Td>
                <Td className="font-mono text-xs text-ink-faint">{row.correlationId}</Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
    </Card>
  );
}

export function McpAccessPage() {
  const queryClient = useQueryClient();
  const [tokenName, setTokenName] = useState('');
  const [createdToken, setCreatedToken] = useState<CreatedMcpToken | null>(null);
  const [confirmRevoke, setConfirmRevoke] = useState<McpTokenItem | null>(null);
  const [copied, setCopied] = useState<string | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const tokensQuery = useQuery({
    queryKey: ['core', 'mcp', 'tokens'],
    queryFn: () => coreApi.listMcpTokens(false)
  });

  const toolsQuery = useQuery({
    queryKey: ['core', 'mcp', 'tools'],
    queryFn: coreApi.listAvailableMcpTools
  });

  const createMutation = useMutation({
    mutationFn: () => coreApi.createMcpToken(tokenName),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'mcp', 'tokens'] });
      setTokenName('');
      setErrorMsg(null);
      setCreatedToken(res);
    },
    onError: (err) => setErrorMsg(err instanceof Error ? err.message : 'Kreiranje tokena nije uspjelo.')
  });

  const revokeMutation = useMutation({
    mutationFn: (id: string) => coreApi.revokeMcpToken(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'mcp', 'tokens'] });
      setConfirmRevoke(null);
    }
  });

  const origin = typeof window !== 'undefined' ? window.location.origin : 'https://biztools.ba';

  const copyText = async (label: string, text: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setCopied(label);
      setTimeout(() => setCopied(null), 2000);
    } catch {
      // Ignoriši ako clipboard nije dostupan
    }
  };

  const mcpUrl = `${origin}/mcp`;

  const geminiCliCmd = createdToken
    ? `gemini mcp add --transport http biztools ${mcpUrl} --header "Authorization: Bearer ${createdToken.plaintextToken}"`
    : '';

  const claudeCodeCmd = createdToken
    ? `claude mcp add --scope user --transport http biztools ${mcpUrl} --header "Authorization: Bearer ${createdToken.plaintextToken}"`
    : '';

  const claudeDesktopJson = createdToken
    ? JSON.stringify(
        {
          mcpServers: {
            biztools: {
              command: 'npx',
              args: ['-y', 'mcp-remote', mcpUrl, '--header', 'Authorization:${BIZTOOLS_AUTH}'],
              env: {
                BIZTOOLS_AUTH: `Bearer ${createdToken.plaintextToken}`
              }
            }
          }
        },
        null,
        2
      )
    : '';

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title="Povezivanje bez instalacije (web i mobitel — Gemini, Claude, ChatGPT)"
          description="Dodajte ovu jednu adresu u svoj AI chat, prijavite se BizTools nalogom i koristite ga sa svakog uređaja."
          actions={
            <Button variant="primary" onClick={() => void copyText('mcp-url', mcpUrl)}>
              {copied === 'mcp-url' ? '✓ Kopirano' : 'Kopiraj MCP adresu'}
            </Button>
          }
        />
        <div className="space-y-3 p-4 text-sm text-ink-soft">
          <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink">
            {mcpUrl}
          </pre>
          <div className="grid grid-cols-1 gap-3 md:grid-cols-3">
            <div className="rounded border border-rule bg-surface p-3">
              <div className="text-xs font-semibold text-ink">Google Gemini (web i mobitel)</div>
              <ol className="mt-1.5 list-decimal space-y-1 pl-4 text-xs">
                <li>
                  Otvorite <strong className="text-ink">gemini.google.com</strong> →{' '}
                  <em>Customize → Connectors → + Custom</em> (ili <em>Settings → Connected Apps → Add a custom app</em>,
                  odnosno <span className="font-mono">gemini.google.com/devmode</span>).
                </li>
                <li>Zalijepite adresu iznad, ostavite Client ID/Secret prazno i kliknite <em>Next</em>.</li>
                <li>Prijavite se BizTools nalogom i odobrite pristup. Zatim u chatu (i na mobitelu) kucajte <span className="font-mono">@BizTools</span>.</li>
              </ol>
            </div>
            <div className="rounded border border-rule bg-surface p-3">
              <div className="text-xs font-semibold text-ink">Claude (web i mobitel)</div>
              <ol className="mt-1.5 list-decimal space-y-1 pl-4 text-xs">
                <li>
                  Otvorite <strong className="text-ink">claude.ai</strong> → <em>Settings → Connectors → Add custom connector</em>.
                </li>
                <li>Zalijepite adresu iznad i kliknite <em>Add</em>.</li>
                <li>Prijavite se BizTools nalogom i odobrite pristup.</li>
              </ol>
            </div>
            <div className="rounded border border-rule bg-surface p-3">
              <div className="text-xs font-semibold text-ink">ChatGPT (web i mobitel)</div>
              <ol className="mt-1.5 list-decimal space-y-1 pl-4 text-xs">
                <li>
                  Otvorite <strong className="text-ink">chatgpt.com</strong> → <em>Settings → Apps &amp; Connectors → Add custom MCP server</em>.
                </li>
                <li>Zalijepite adresu iznad, odaberite <em>OAuth</em> i sačuvajte.</li>
                <li>Prijavite se BizTools nalogom i odobrite pristup.</li>
              </ol>
            </div>
          </div>
          <p className="text-xs text-ink-faint">
            AI klijent ima ista prava i izolaciju firmi kao vaš korisnički nalog. Aktivne OAuth veze prikazuju se ispod
            u listi tokena i možete ih opozvati jednim klikom.
          </p>
        </div>
      </Card>

      {errorMsg && <Notice tone="bad">{errorMsg}</Notice>}

      {createdToken && (
        <Card>
          <CardHeader
            title="Novi lični token — sačuvajte ga sada (prikazuje se samo jednom)"
            description={`Naziv: ${createdToken.token.name} · Važi do ${formatDateTime(createdToken.token.expiresAt)}`}
            actions={
              <Button variant="ghost" onClick={() => setCreatedToken(null)}>
                Zatvori prikaz
              </Button>
            }
          />
          <div className="space-y-4 p-4">
            <div className="space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-ink-soft">Token</span>
                <Button variant="secondary" onClick={() => void copyText('token', createdToken.plaintextToken)}>
                  {copied === 'token' ? '✓ Kopirano' : 'Kopiraj'}
                </Button>
              </div>
              <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink">
                {createdToken.plaintextToken}
              </pre>
            </div>

            <div className="space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-ink-soft">Gemini CLI naredba</span>
                <Button variant="secondary" onClick={() => void copyText('gemini-cli', geminiCliCmd)}>
                  {copied === 'gemini-cli' ? '✓ Kopirano' : 'Kopiraj'}
                </Button>
              </div>
              <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink">
                {geminiCliCmd}
              </pre>
            </div>

            <div className="space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-ink-soft">Claude Code naredba</span>
                <Button variant="secondary" onClick={() => void copyText('cli', claudeCodeCmd)}>
                  {copied === 'cli' ? '✓ Kopirano' : 'Kopiraj'}
                </Button>
              </div>
              <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink">
                {claudeCodeCmd}
              </pre>
            </div>

            <div className="space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-ink-soft">Claude Desktop (`claude_desktop_config.json`)</span>
                <Button variant="secondary" onClick={() => void copyText('desktop', claudeDesktopJson)}>
                  {copied === 'desktop' ? '✓ Kopirano' : 'Kopiraj'}
                </Button>
              </div>
              <pre className="overflow-x-auto rounded border border-rule bg-surface-2 p-2.5 font-mono text-xs text-ink">
                {claudeDesktopJson}
              </pre>
            </div>
          </div>
        </Card>
      )}

      <Card>
        <CardHeader
          title="Moji MCP tokeni"
          description="Token važi 90 dana. Možete imati najviše 10 aktivnih tokena; opoziv važi odmah."
        />
        <Toolbar>
          <div className="flex w-full flex-wrap items-end gap-2">
            <Field label="Gdje se koristi" className="flex-1 min-w-56">
              <Input
                value={tokenName}
                onChange={(e) => setTokenName(e.target.value)}
                placeholder="npr. Laptop, Claude Desktop"
              />
            </Field>
            <Button
              variant="primary"
              disabled={tokenName.trim().length < 2 || createMutation.isPending}
              onClick={() => createMutation.mutate()}
            >
              {createMutation.isPending ? 'Generišem…' : 'Generiši token'}
            </Button>
          </div>
        </Toolbar>

        {tokensQuery.isLoading ? (
          <Spinner />
        ) : tokensQuery.isError ? (
          <div className="p-4"><ErrorNotice error={tokensQuery.error} onRetry={() => void tokensQuery.refetch()} /></div>
        ) : (tokensQuery.data?.length ?? 0) === 0 ? (
          <EmptyState title="Nema aktivnih tokena" description="Generišite lični token za spajanje AI klijenta na /mcp." />
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Naziv</Th>
                <Th>Prefiks</Th>
                <Th>Kreiran / Važi do</Th>
                <Th>Zadnja upotreba</Th>
                <Th>Stanje</Th>
                <Th align="right">Akcije</Th>
              </tr>
            </thead>
            <tbody>
              {tokensQuery.data!.map((t) => (
                <tr key={t.id}>
                  <Td className="font-medium">{t.name}</Td>
                  <Td className="font-mono text-xs">{t.tokenPrefix}…</Td>
                  <Td className="tabular text-xs">
                    {formatDateTime(t.createdAt)} → {formatDateTime(t.expiresAt)}
                  </Td>
                  <Td className="tabular text-xs">{formatDateTime(t.lastUsedAt)}</Td>
                  <Td>
                    <Badge tone={t.status === 'aktivan' ? 'good' : t.status === 'opozvan' ? 'bad' : 'warn'}>
                      {t.status}
                    </Badge>
                  </Td>
                  <Td align="right">
                    {t.status === 'aktivan' && (
                      <Button variant="ghost" onClick={() => setConfirmRevoke(t)}>
                        Opozovi
                      </Button>
                    )}
                  </Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <Card>
        <CardHeader
          title="Dostupni alati za chat"
        />
        {toolsQuery.isLoading ? (
          <Spinner />
        ) : toolsQuery.isError ? (
          <div className="p-4"><ErrorNotice error={toolsQuery.error} /></div>
        ) : (
          <Table>
            <thead>
              <tr>
                <Th>Alat</Th>
                <Th>Vrsta</Th>
                <Th>Opis</Th>
              </tr>
            </thead>
            <tbody>
              {(toolsQuery.data ?? []).map((tool) => (
                <tr key={tool.name}>
                  <Td>
                    <div className="font-mono text-xs font-semibold text-ink">{tool.name}</div>
                    <div className="text-xs text-ink-soft">{tool.title}</div>
                  </Td>
                  <Td>
                    <Badge tone={tool.readOnly ? 'good' : tool.destructive ? 'bad' : 'warn'}>
                      {tool.readOnly ? 'čita' : tool.destructive ? 'briše' : 'upisuje'}
                    </Badge>
                  </Td>
                  <Td className="text-xs text-ink-soft">{tool.description}</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <ConfirmDialog
        open={Boolean(confirmRevoke)}
        title="Opozovi MCP token"
        message={`Token "${confirmRevoke?.name ?? ''}" će odmah prestati važiti. AI klijenti koji ga koriste više neće imati pristup.`}
        confirmLabel="Opozovi token"
        busy={revokeMutation.isPending}
        onConfirm={() => confirmRevoke && revokeMutation.mutate(confirmRevoke.id)}
        onCancel={() => setConfirmRevoke(null)}
      />
    </div>
  );
}

export function McpCallsPage() {
  const [toolName, setToolName] = useState('');
  const query = useQuery({
    queryKey: ['core', 'mcp-calls', toolName],
    queryFn: () => coreApi.listMcpCalls({ toolName: toolName || undefined })
  });

  return (
    <Card>
      <CardHeader
        title="Log poziva iz chata (MCP)"
        description="Evidencija svih poziva MCP alata iz eksternih AI klijenata (čuva se 90 dana)."
      />
      <Toolbar>
        <Input
          value={toolName}
          onChange={(e) => setToolName(e.target.value)}
          placeholder="Filtriraj po nazivu alata…"
          className="w-64"
        />
      </Toolbar>

      {query.isLoading ? (
        <Spinner />
      ) : query.isError ? (
        <div className="p-4"><ErrorNotice error={query.error} onRetry={() => void query.refetch()} /></div>
      ) : (query.data?.length ?? 0) === 0 ? (
        <EmptyState title="Nema zabilježenih poziva" description="Kada AI klijent pozove neki MCP alat, poziv će se pojaviti ovdje." />
      ) : (
        <Table>
          <thead>
            <tr>
              <Th>Vrijeme</Th>
              <Th>Korisnik / Token</Th>
              <Th>Alat</Th>
              <Th align="right">Trajanje</Th>
              <Th align="right">Redova</Th>
              <Th>Ishod</Th>
            </tr>
          </thead>
          <tbody>
            {query.data!.map((c) => (
              <tr key={c.id}>
                <Td className="tabular text-xs">{formatDateTime(c.calledAt)}</Td>
                <Td className="text-xs">
                  <div>{c.userEmail}</div>
                  <div className="text-ink-faint">{c.tokenName ?? '—'}</div>
                </Td>
                <Td className="font-mono text-xs">{c.toolName}</Td>
                <Td numeric>{c.durationMs} ms</Td>
                <Td numeric>{c.rowCount}</Td>
                <Td>
                  <Badge tone={c.outcome === 'ok' ? 'good' : 'bad'}>{c.outcome}</Badge>
                </Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
    </Card>
  );
}

export function HelpPage() {
  return (
    <Card>
      <CardHeader title="Pomoć" />
      <div className="space-y-3 p-4 text-sm text-ink-soft">
        <p>
          <strong className="text-ink">Aktivna firma:</strong> Na Komandnoj tabli odaberite firmu za koju radite.
          Svi moduli automatski prikazuju podatke odabrane firme.
        </p>
        <p>
          <strong className="text-ink">Šifarnici:</strong> Poslovni partneri i kontni plan vode se na jednom mjestu i
          dostupni su u svim uključenim modulima firme.
        </p>
        <p>
          <strong className="text-ink">Pristup iz chata (MCP):</strong> Na ekranu „Pristup iz chata“ generišite lični
          token i povežite AI klijent na <code className="font-mono text-xs">/mcp</code> adresu.
        </p>
      </div>
    </Card>
  );
}

export function DesignPreviewPage() {
  const [sampleDate, setSampleDate] = useState('2026-05-01');
  const [checked, setChecked] = useState(true);
  const [modalOpen, setModalOpen] = useState(false);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader
          title="Pregled dizajna (skill-neapp)"
          description="Provjera svih osnovnih komponenti i tokena u svijetloj i tamnoj temi."
        />
        <div className="space-y-5 p-4">
          <div className="flex flex-wrap gap-2">
            <Button variant="primary">Sačuvaj</Button>
            <Button variant="secondary">Odustani</Button>
            <Button variant="ghost">Detalji</Button>
            <Button variant="danger">Obriši</Button>
            <Button variant="primary" disabled>Onemogućeno</Button>
          </div>

          <div className="flex flex-wrap gap-2">
            <Badge tone="neutral">Neutralno</Badge>
            <Badge tone="accent">U toku</Badge>
            <Badge tone="good">✓ Završeno</Badge>
            <Badge tone="warn">! Pažnja</Badge>
            <Badge tone="bad">✕ Greška</Badge>
          </div>

          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Field label="Datum (centralni DateInput)" hint="dd.mm.gggg sa BiH praznicima">
              <DateInput value={sampleDate} onChange={setSampleDate} />
            </Field>
            <Field label="Polje sa greškom" error="Šifra već postoji — izaberite drugu.">
              <Input defaultValue="ALFA" />
            </Field>
          </div>

          <Checkbox label="Primjer kvačice (klik na tekst mijenja stanje)" checked={checked} onChange={setChecked} />

          <div className="space-y-2">
            <Notice tone="good">Zapis je uspješno sačuvan.</Notice>
            <Notice tone="warn">Obratite pažnju na nepopunjena polja.</Notice>
            <Notice tone="bad">Greška pri validaciji unosa.</Notice>
          </div>

          <Button variant="secondary" onClick={() => setModalOpen(true)}>
            Otvori primjer Modal-a
          </Button>
        </div>
      </Card>

      <Modal
        open={modalOpen}
        title="Primjer dijaloga"
        description="Klik izvan dijaloga ne zatvara prozor; Escape zatvara."
        onClose={() => setModalOpen(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setModalOpen(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => setModalOpen(false)}>Sačuvaj</Button>
          </>
        }
      >
        <p className="text-sm text-ink-soft">Sadržaj dijaloga u mreži formi.</p>
      </Modal>
    </div>
  );
}

import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi } from '../lib/api';
import { useAuth } from '../lib/auth';
import { CorePermissions } from '../lib/permissions';
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  EmptyState,
  ErrorNotice,
  Field,
  Input,
  Modal,
  Notice,
  Spinner,
  Table,
  Td,
  Th
} from '../components/ui';

export function UsersAndRolesPage() {
  const queryClient = useQueryClient();
  const { hasPermission } = useAuth();
  const canReadUsers = hasPermission(CorePermissions.AdminUsersRead);
  const canWriteUsers = hasPermission(CorePermissions.AdminUsersWrite);
  const canReadRoles = hasPermission(CorePermissions.AdminRolesRead);
  const canWriteRoles = hasPermission(CorePermissions.AdminRolesWrite);

  const [tab, setTab] = useState<'users' | 'roles'>(canReadUsers ? 'users' : 'roles');
  const [userModal, setUserModal] = useState(false);
  const [roleModal, setRoleModal] = useState(false);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Create user form
  const [email, setEmail] = useState('');
  const [fullName, setFullName] = useState('');
  const [tempPassword, setTempPassword] = useState('');
  const [selectedRole, setSelectedRole] = useState('Računovođa');

  // Create role form
  const [roleName, setRoleName] = useState('');
  const [roleDesc, setRoleDesc] = useState('');
  const [selectedPerms, setSelectedPerms] = useState<string[]>([]);

  const usersQuery = useQuery({
    queryKey: ['core', 'admin', 'users'],
    queryFn: coreApi.listUsers,
    enabled: canReadUsers && tab === 'users'
  });

  const rolesQuery = useQuery({
    queryKey: ['core', 'admin', 'roles'],
    queryFn: coreApi.listRoles,
    enabled: canReadRoles
  });

  const permsQuery = useQuery({
    queryKey: ['core', 'admin', 'permissions'],
    queryFn: coreApi.listPermissions,
    enabled: canReadRoles && roleModal
  });

  const createUserMutation = useMutation({
    mutationFn: () =>
      coreApi.createUser({
        email,
        fullName,
        temporaryPassword: tempPassword,
        roles: [selectedRole],
        maxTenantsAllowed: 5
      }),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'users'] });
      setUserModal(false);
      setEmail('');
      setFullName('');
      setTempPassword('');
      setNotice({ tone: 'good', text: `Korisnik "${created.email}" je kreiran.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Kreiranje korisnika nije uspjelo.' })
  });

  const createRoleMutation = useMutation({
    mutationFn: () =>
      coreApi.createRole({
        name: roleName,
        description: roleDesc,
        permissions: selectedPerms
      }),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'roles'] });
      setRoleModal(false);
      setRoleName('');
      setRoleDesc('');
      setSelectedPerms([]);
      setNotice({ tone: 'good', text: `Uloga "${created.name}" je kreirana.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Kreiranje uloge nije uspjelo.' })
  });

  return (
    <div className="space-y-4">
      {notice && <Notice tone={notice.tone}>{notice.text}</Notice>}

      <Card>
        <CardHeader
          title="Korisnici i dinamičke uloge (RBAC)"
          description="Granularne permisije (oblast.opseg.radnja), dodjela firmi i pojedinačne iznimke."
          actions={
            tab === 'users' && canWriteUsers ? (
              <Button variant="primary" onClick={() => setUserModal(true)}>
                Novi korisnik
              </Button>
            ) : tab === 'roles' && canWriteRoles ? (
              <Button variant="primary" onClick={() => setRoleModal(true)}>
                Nova uloga
              </Button>
            ) : undefined
          }
        />

        <div className="flex gap-1 border-b border-rule px-4 py-2">
          {canReadUsers && (
            <button
              type="button"
              onClick={() => setTab('users')}
              className={`rounded px-3 py-1 text-sm font-medium ${tab === 'users' ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
            >
              Korisnici
            </button>
          )}
          {canReadRoles && (
            <button
              type="button"
              onClick={() => setTab('roles')}
              className={`rounded px-3 py-1 text-sm font-medium ${tab === 'roles' ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
            >
              Uloge i permisije
            </button>
          )}
        </div>

        {tab === 'users' && (
          usersQuery.isLoading ? (
            <Spinner />
          ) : usersQuery.isError ? (
            <div className="p-4"><ErrorNotice error={usersQuery.error} onRetry={() => void usersQuery.refetch()} /></div>
          ) : (usersQuery.data?.length ?? 0) === 0 ? (
            <EmptyState title="Nema korisnika" description="Kreirajte prvog korisnika." />
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Korisnik</Th>
                  <Th>Uloge</Th>
                  <Th>Dodijeljene firme</Th>
                  <Th>Status</Th>
                </tr>
              </thead>
              <tbody>
                {usersQuery.data!.map((u) => (
                  <tr key={u.id}>
                    <Td>
                      <div className="font-medium text-ink">{u.fullName}</div>
                      <div className="text-xs text-ink-soft">{u.email}</div>
                    </Td>
                    <Td>
                      <div className="flex flex-wrap gap-1">
                        {u.roles.map((r) => (
                          <Badge key={r} tone="accent">{r}</Badge>
                        ))}
                      </div>
                    </Td>
                    <Td>
                      {u.tenantAssignments.length === 0 ? (
                        <span className="text-xs text-ink-soft">—</span>
                      ) : (
                        <div className="flex flex-wrap gap-1">
                          {u.tenantAssignments.map((a) => (
                            <Badge key={a.tenantId} tone="neutral">
                              {a.tenantCode} ({a.accessLevel})
                            </Badge>
                          ))}
                        </div>
                      )}
                    </Td>
                    <Td>
                      <Badge tone={u.isActive ? 'good' : 'bad'}>
                        {u.isActive ? '✓ Aktivan' : '✕ Neaktivan'}
                      </Badge>
                    </Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )
        )}

        {tab === 'roles' && (
          rolesQuery.isLoading ? (
            <Spinner />
          ) : rolesQuery.isError ? (
            <div className="p-4"><ErrorNotice error={rolesQuery.error} onRetry={() => void rolesQuery.refetch()} /></div>
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Uloga</Th>
                  <Th>Opis</Th>
                  <Th>Permisije</Th>
                </tr>
              </thead>
              <tbody>
                {(rolesQuery.data ?? []).map((r) => (
                  <tr key={r.id}>
                    <Td>
                      <div className="font-medium text-ink">{r.name}</div>
                      {r.isSystem && <Badge tone="neutral">Sistemska</Badge>}
                    </Td>
                    <Td className="text-xs text-ink-soft">{r.description}</Td>
                    <Td>
                      <div className="flex flex-wrap gap-1">
                        {r.permissions.map((p) => (
                          <span key={p} className="rounded border border-rule bg-surface-2 px-1.5 py-0.5 font-mono text-[11px] text-ink-soft">
                            {p}
                          </span>
                        ))}
                      </div>
                    </Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )
        )}
      </Card>

      <Modal
        open={userModal}
        title="Novi korisnik"
        description="Korisnik će morati promijeniti privremenu lozinku pri prvoj prijavi."
        onClose={() => setUserModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setUserModal(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => createUserMutation.mutate()} disabled={createUserMutation.isPending}>
              {createUserMutation.isPending ? 'Snimam…' : 'Kreiraj korisnika'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="E-mail adresa" required>
            <Input type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <Field label="Ime i prezime" required>
            <Input value={fullName} onChange={(e) => setFullName(e.target.value)} />
          </Field>
          <Field label="Privremena lozinka" required hint="Min. 8 znakova, veliko, malo slovo i cifra.">
            <Input type="password" value={tempPassword} onChange={(e) => setTempPassword(e.target.value)} />
          </Field>
          <Field label="Početna uloga" required>
            <select
              value={selectedRole}
              onChange={(e) => setSelectedRole(e.target.value)}
              className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
            >
              {(rolesQuery.data ?? []).map((r) => (
                <option key={r.id} value={r.name}>
                  {r.name}
                </option>
              ))}
            </select>
          </Field>
        </div>
      </Modal>

      <Modal
        open={roleModal}
        size="lg"
        title="Nova uloga"
        onClose={() => setRoleModal(false)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setRoleModal(false)}>Odustani</Button>
            <Button variant="primary" onClick={() => createRoleMutation.mutate()} disabled={createRoleMutation.isPending}>
              {createRoleMutation.isPending ? 'Snimam…' : 'Sačuvaj ulogu'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Naziv uloge" required>
            <Input value={roleName} onChange={(e) => setRoleName(e.target.value)} />
          </Field>
          <Field label="Opis uloge">
            <Input value={roleDesc} onChange={(e) => setRoleDesc(e.target.value)} />
          </Field>
          <div className="space-y-1.5">
            <div className="text-sm font-medium text-ink">Permisije</div>
            <div className="grid max-h-56 grid-cols-1 gap-1.5 overflow-y-auto rounded border border-rule p-3 sm:grid-cols-2">
              {(permsQuery.data ?? []).map((perm) => (
                <Checkbox
                  key={perm}
                  label={perm}
                  checked={selectedPerms.includes(perm)}
                  onChange={(checked) =>
                    setSelectedPerms((prev) => (checked ? [...prev, perm] : prev.filter((x) => x !== perm)))
                  }
                />
              ))}
            </div>
          </div>
        </div>
      </Modal>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { coreApi, type AdminUser, type TenantAccessLevel } from '../lib/api';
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
  const { hasPermission, hasAnyPermission } = useAuth();
  const isGlobalAdmin = hasPermission(CorePermissions.AdminUsersWrite);
  const canReadUsers = hasAnyPermission(CorePermissions.AdminUsersRead, CorePermissions.AdminOwnUsersRead);
  const canWriteUsers = hasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite);
  const canReadRoles = hasPermission(CorePermissions.AdminRolesRead);
  const canWriteRoles = hasPermission(CorePermissions.AdminRolesWrite);
  const showRolesTab = canReadRoles && (isGlobalAdmin || hasPermission(CorePermissions.AdminUsersRead) || !canReadUsers);

  const [tab, setTab] = useState<'users' | 'roles'>(canReadUsers ? 'users' : 'roles');
  const [userModal, setUserModal] = useState(false);
  const [roleModal, setRoleModal] = useState(false);
  const [editingUser, setEditingUser] = useState<AdminUser | null>(null);
  const [tenantsModalUserId, setTenantsModalUserId] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ tone: 'good' | 'bad'; text: string } | null>(null);

  // Create user form
  const [email, setEmail] = useState('');
  const [fullName, setFullName] = useState('');
  const [tempPassword, setTempPassword] = useState('');
  const [selectedRole, setSelectedRole] = useState('Računovođa');
  const [maxTenantsAllowed, setMaxTenantsAllowed] = useState(5);

  // Edit user form
  const [editFullName, setEditFullName] = useState('');
  const [editIsActive, setEditIsActive] = useState(true);
  const [editMustChangePassword, setEditMustChangePassword] = useState(false);
  const [editRoles, setEditRoles] = useState<string[]>([]);
  const [editMaxTenants, setEditMaxTenants] = useState(5);

  // Assign tenant form
  const [assignTenantId, setAssignTenantId] = useState('');
  const [assignAccessLevel, setAssignAccessLevel] = useState<TenantAccessLevel>('Full');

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

  const tenantsQuery = useQuery({
    queryKey: ['core', 'tenants', 'for-assign'],
    queryFn: () => coreApi.listTenants(false),
    enabled: Boolean(tenantsModalUserId)
  });

  useEffect(() => {
    const roles = rolesQuery.data;
    if (!roles || roles.length === 0) return;
    if (!roles.some((r) => r.name === selectedRole)) {
      const preferred = roles.find((r) => r.name === 'Računovođa') ?? roles[0];
      setSelectedRole(preferred.name);
    }
  }, [rolesQuery.data, selectedRole]);

  const tenantsModalUser = tenantsModalUserId
    ? usersQuery.data?.find((u) => u.id === tenantsModalUserId) ?? null
    : null;

  const openEditUser = (u: AdminUser) => {
    setEditingUser(u);
    setEditFullName(u.fullName);
    setEditIsActive(u.isActive);
    setEditMustChangePassword(u.mustChangePassword);
    setEditRoles(u.roles);
    setEditMaxTenants(u.maxTenantsAllowed);
  };

  const createUserMutation = useMutation({
    mutationFn: () =>
      coreApi.createUser({
        email,
        fullName,
        temporaryPassword: tempPassword,
        roles: [selectedRole],
        maxTenantsAllowed: isGlobalAdmin ? maxTenantsAllowed : 0
      }),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'users'] });
      setUserModal(false);
      setEmail('');
      setFullName('');
      setTempPassword('');
      setMaxTenantsAllowed(5);
      setNotice({ tone: 'good', text: `Korisnik "${created.email}" je kreiran.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Kreiranje korisnika nije uspjelo.' })
  });

  const updateUserMutation = useMutation({
    mutationFn: () => {
      if (!editingUser) throw new Error('Korisnik nije odabran.');
      return coreApi.updateUser(editingUser.id, {
        fullName: editFullName,
        isActive: editIsActive,
        mustChangePassword: editMustChangePassword,
        maxTenantsAllowed: isGlobalAdmin ? editMaxTenants : editingUser.maxTenantsAllowed,
        roles: editRoles,
        permissionOverrides: editingUser.permissionOverrides ?? []
      });
    },
    onSuccess: (updated) => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'users'] });
      setEditingUser(null);
      setNotice({ tone: 'good', text: `Podaci korisnika "${updated.email}" su ažurirani.` });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Ažuriranje korisnika nije uspjelo.' })
  });

  const assignTenantMutation = useMutation({
    mutationFn: () => {
      if (!tenantsModalUserId || !assignTenantId) throw new Error('Odaberite firmu.');
      return coreApi.assignUserTenant(tenantsModalUserId, {
        tenantId: assignTenantId,
        accessLevel: assignAccessLevel
      });
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'users'] });
      setAssignTenantId('');
      setNotice({ tone: 'good', text: 'Firma je dodijeljena korisniku.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Dodjela firme nije uspjela.' })
  });

  const removeTenantMutation = useMutation({
    mutationFn: ({ userId, tenantId }: { userId: string; tenantId: string }) =>
      coreApi.removeUserTenant(userId, tenantId),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['core', 'admin', 'users'] });
      setNotice({ tone: 'good', text: 'Pristup firmi je uklonjen.' });
    },
    onError: (err) => setNotice({ tone: 'bad', text: err instanceof Error ? err.message : 'Uklanjanje firme nije uspjelo.' })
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
          title={showRolesTab ? 'Korisnici i uloge' : 'Moji korisnici'}
          description={
            showRolesTab
              ? undefined
              : 'Otvarajte svoje korisnike i dodjeljujte im pristup vašim firmama.'
          }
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

        {showRolesTab && (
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
            <button
              type="button"
              onClick={() => setTab('roles')}
              className={`rounded px-3 py-1 text-sm font-medium ${tab === 'roles' ? 'bg-accent-wash text-accent-ink' : 'text-ink-soft hover:bg-surface-2'}`}
            >
              Uloge i permisije
            </button>
          </div>
        )}

        {tab === 'users' && (
          usersQuery.isLoading ? (
            <Spinner />
          ) : usersQuery.isError ? (
            <div className="p-4"><ErrorNotice error={usersQuery.error} onRetry={() => void usersQuery.refetch()} /></div>
          ) : (usersQuery.data?.length ?? 0) === 0 ? (
            <EmptyState title="Nema korisnika" description="Kreirajte prvog korisnika i dodijelite mu firmu." />
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Korisnik</Th>
                  <Th>Uloge</Th>
                  <Th>Dodijeljene firme</Th>
                  <Th>Status</Th>
                  {canWriteUsers && <Th align="right">Akcije</Th>}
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
                              {a.tenantCode} ({a.accessLevel === 'Full' ? 'Puni' : 'Pregled'})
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
                    {canWriteUsers && (
                      <Td align="right">
                        <div className="flex justify-end gap-1.5">
                          <Button
                            variant="secondary"
                            onClick={() => {
                              setTenantsModalUserId(u.id);
                              setAssignTenantId('');
                              setAssignAccessLevel('Full');
                            }}
                          >
                            Firme
                          </Button>
                          <Button variant="ghost" onClick={() => openEditUser(u)}>
                            Uredi
                          </Button>
                        </div>
                      </Td>
                    )}
                  </tr>
                ))}
              </tbody>
            </Table>
          )
        )}

        {tab === 'roles' && showRolesTab && (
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

      {/* Modal: Novi korisnik */}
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
          <Field
            label="Početna uloga"
            required
            hint={
              selectedRole === 'Administrator firme'
                ? 'Administrator firme može otvarati vlastite firme i svoje korisnike te ih vezati za svoje firme.'
                : undefined
            }
          >
            <select
              value={selectedRole}
              onChange={(e) => {
                const next = e.target.value;
                setSelectedRole(next);
                if (isGlobalAdmin && next === 'Administrator firme' && maxTenantsAllowed < 10) {
                  setMaxTenantsAllowed(10);
                }
              }}
              className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
            >
              {(rolesQuery.data ?? []).map((r) => (
                <option key={r.id} value={r.name}>
                  {r.name}
                </option>
              ))}
            </select>
          </Field>
          {isGlobalAdmin && (
            <Field label="Maksimalan broj firmi" hint="Koliko vlastitih firmi ovaj korisnik može otvoriti.">
              <Input
                type="number"
                min={0}
                max={500}
                value={maxTenantsAllowed}
                onChange={(e) => setMaxTenantsAllowed(Math.max(0, Number(e.target.value) || 0))}
              />
            </Field>
          )}
        </div>
      </Modal>

      {/* Modal: Uredi korisnika */}
      <Modal
        open={Boolean(editingUser)}
        title={editingUser ? `Uredi korisnika — ${editingUser.email}` : 'Uredi korisnika'}
        onClose={() => setEditingUser(null)}
        footer={
          <>
            <Button variant="secondary" onClick={() => setEditingUser(null)}>Odustani</Button>
            <Button variant="primary" onClick={() => updateUserMutation.mutate()} disabled={updateUserMutation.isPending}>
              {updateUserMutation.isPending ? 'Snimam…' : 'Sačuvaj izmjene'}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Ime i prezime" required>
            <Input value={editFullName} onChange={(e) => setEditFullName(e.target.value)} />
          </Field>
          <div className="space-y-1.5">
            <div className="text-sm font-medium text-ink">Uloge</div>
            <div className="space-y-1 rounded border border-rule p-2.5">
              {(rolesQuery.data ?? []).map((r) => (
                <Checkbox
                  key={r.id}
                  label={r.name}
                  checked={editRoles.includes(r.name)}
                  onChange={(checked) =>
                    setEditRoles((prev) => (checked ? [...prev, r.name] : prev.filter((x) => x !== r.name)))
                  }
                />
              ))}
            </div>
          </div>
          {isGlobalAdmin && (
            <Field label="Maksimalan broj firmi">
              <Input
                type="number"
                min={0}
                max={500}
                value={editMaxTenants}
                onChange={(e) => setEditMaxTenants(Math.max(0, Number(e.target.value) || 0))}
              />
            </Field>
          )}
          <Checkbox label="Korisnički nalog je aktivan" checked={editIsActive} onChange={setEditIsActive} />
          <Checkbox
            label="Traži promjenu lozinke pri sljedećoj prijavi"
            checked={editMustChangePassword}
            onChange={setEditMustChangePassword}
          />
        </div>
      </Modal>

      {/* Modal: Dodjela firmi korisniku */}
      <Modal
        open={Boolean(tenantsModalUser)}
        title={tenantsModalUser ? `Firme korisnika — ${tenantsModalUser.fullName}` : 'Firme korisnika'}
        description={tenantsModalUser?.email}
        onClose={() => setTenantsModalUserId(null)}
        footer={
          <Button variant="secondary" onClick={() => setTenantsModalUserId(null)}>
            Zatvori
          </Button>
        }
      >
        {tenantsModalUser && (
          <div className="space-y-4">
            <div className="space-y-2">
              <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">
                Trenutno dodijeljene firme
              </div>
              {tenantsModalUser.tenantAssignments.length === 0 ? (
                <div className="rounded border border-rule bg-surface-2 px-3 py-2 text-xs text-ink-soft">
                  Korisnik još nema dodijeljenu nijednu firmu.
                </div>
              ) : (
                <div className="divide-y divide-rule rounded border border-rule">
                  {tenantsModalUser.tenantAssignments.map((a) => (
                    <div key={a.tenantId} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
                      <div>
                        <span className="font-medium text-ink">{a.tenantName}</span>{' '}
                        <span className="text-xs text-ink-soft">({a.tenantCode})</span>{' '}
                        <Badge tone="neutral">{a.accessLevel === 'Full' ? 'Puni pristup' : 'Samo pregled'}</Badge>
                      </div>
                      <Button
                        variant="ghost"
                        disabled={removeTenantMutation.isPending}
                        onClick={() =>
                          removeTenantMutation.mutate({ userId: tenantsModalUser.id, tenantId: a.tenantId })
                        }
                      >
                        Ukloni
                      </Button>
                    </div>
                  ))}
                </div>
              )}
            </div>

            <div className="space-y-3 rounded border border-rule bg-surface-2 p-3">
              <div className="text-xs font-semibold uppercase tracking-wider text-ink-faint">
                Dodijeli firmu
              </div>
              {tenantsQuery.isLoading ? (
                <Spinner />
              ) : (
                <>
                  <Field label="Firma">
                    <select
                      value={assignTenantId}
                      onChange={(e) => setAssignTenantId(e.target.value)}
                      className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
                    >
                      <option value="">— Odaberite firmu —</option>
                      {(tenantsQuery.data ?? []).map((t) => (
                        <option key={t.id} value={t.id}>
                          {t.name} ({t.code})
                        </option>
                      ))}
                    </select>
                  </Field>
                  <Field label="Nivo pristupa">
                    <select
                      value={assignAccessLevel}
                      onChange={(e) => setAssignAccessLevel(e.target.value as TenantAccessLevel)}
                      className="w-full rounded border border-rule bg-surface px-2.5 py-1.5 text-sm text-ink"
                    >
                      <option value="Full">Puni pristup (unos i izmjena)</option>
                      <option value="ReadOnly">Samo pregled</option>
                    </select>
                  </Field>
                  <div className="flex justify-end">
                    <Button
                      variant="primary"
                      disabled={!assignTenantId || assignTenantMutation.isPending}
                      onClick={() => assignTenantMutation.mutate()}
                    >
                      {assignTenantMutation.isPending ? 'Dodjeljujem…' : 'Dodijeli firmu'}
                    </Button>
                  </div>
                </>
              )}
            </div>
          </div>
        )}
      </Modal>

      {/* Modal: Nova uloga */}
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

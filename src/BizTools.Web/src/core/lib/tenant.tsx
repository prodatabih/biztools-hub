import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { coreApi, type TenantSummary } from './api';
import { useAuth } from './auth';
import { CorePermissions } from './permissions';

interface TenantContextValue {
  tenants: TenantSummary[];
  activeTenant: TenantSummary | null;
  activeTenantId: string | null;
  setActiveTenantId: (id: string) => void;
  isLoading: boolean;
  isModuleEnabled: (moduleKey: string) => boolean;
  refetchTenants: () => void;
}

const STORAGE_KEY = 'biztools.activeTenantId';
const TenantContext = createContext<TenantContextValue | null>(null);

function readSavedTenantId(): string | null {
  try {
    return localStorage.getItem(STORAGE_KEY);
  } catch {
    return null;
  }
}

export function TenantProvider({ children }: { children: ReactNode }) {
  const { user, hasAnyPermission } = useAuth();
  const canReadTenants = hasAnyPermission(
    CorePermissions.TenantsAssignedRead,
    CorePermissions.TenantsAllRead
  );

  const [selectedId, setSelectedId] = useState<string | null>(readSavedTenantId);

  const query = useQuery({
    queryKey: ['core', 'tenants'],
    queryFn: () => coreApi.listTenants(false),
    enabled: Boolean(user && !user.mustChangePassword && canReadTenants)
  });

  const tenants = query.data ?? [];

  const activeTenant = useMemo(() => {
    if (tenants.length === 0) return null;
    if (selectedId) {
      const found = tenants.find((t) => t.id === selectedId);
      if (found) return found;
    }
    return tenants[0];
  }, [tenants, selectedId]);

  useEffect(() => {
    if (activeTenant && activeTenant.id !== selectedId) {
      setSelectedId(activeTenant.id);
      try {
        localStorage.setItem(STORAGE_KEY, activeTenant.id);
      } catch {
        // Ignoriši u privatnom režimu
      }
    }
  }, [activeTenant, selectedId]);

  const setActiveTenantId = (id: string) => {
    setSelectedId(id);
    try {
      localStorage.setItem(STORAGE_KEY, id);
    } catch {
      // Ignoriši u privatnom režimu
    }
  };

  const isModuleEnabled = (moduleKey: string) => {
    if (!activeTenant) return false;
    return activeTenant.enabledModules.some((m) => m.toLowerCase() === moduleKey.toLowerCase());
  };

  return (
    <TenantContext.Provider
      value={{
        tenants,
        activeTenant,
        activeTenantId: activeTenant?.id ?? null,
        setActiveTenantId,
        isLoading: query.isLoading,
        isModuleEnabled,
        refetchTenants: () => {
          void query.refetch();
        }
      }}
    >
      {children}
    </TenantContext.Provider>
  );
}

export function useTenant(): TenantContextValue {
  const ctx = useContext(TenantContext);
  if (!ctx) throw new Error('useTenant se mora koristiti unutar TenantProvider.');
  return ctx;
}

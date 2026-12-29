import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { coreApi, registerSessionExpiredHandler, type AuthUser } from './api';

interface AuthContextValue {
  user: AuthUser | null;
  isLoading: boolean;
  sessionExpired: boolean;
  setUser: (user: AuthUser | null) => void;
  refresh: () => Promise<void>;
  logout: () => Promise<void>;
  hasPermission: (permission: string) => boolean;
  hasAnyPermission: (...permissions: string[]) => boolean;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [user, setUser] = useState<AuthUser | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [sessionExpired, setSessionExpired] = useState(false);

  const refresh = useCallback(async () => {
    try {
      const me = await coreApi.me();
      setUser(me);
      setSessionExpired(false);
    } catch {
      setUser(null);
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh]);

  useEffect(() => {
    registerSessionExpiredHandler(() => {
      queryClient.clear();
      setUser(null);
      setSessionExpired(true);
    });
  }, [queryClient]);

  const logout = useCallback(async () => {
    try {
      await coreApi.logout();
    } finally {
      queryClient.clear();
      setUser(null);
      setSessionExpired(false);
    }
  }, [queryClient]);

  const hasPermission = useCallback(
    (permission: string) => Boolean(user?.permissions.includes(permission)),
    [user]
  );

  const hasAnyPermission = useCallback(
    (...permissions: string[]) => Boolean(user && permissions.some((p) => user.permissions.includes(p))),
    [user]
  );

  return (
    <AuthContext.Provider
      value={{
        user,
        isLoading,
        sessionExpired,
        setUser,
        refresh,
        logout,
        hasPermission,
        hasAnyPermission
      }}
    >
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth se mora koristiti unutar AuthProvider.');
  return ctx;
}

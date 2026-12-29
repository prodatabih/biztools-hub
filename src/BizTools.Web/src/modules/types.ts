import type { ReactNode } from 'react';

export interface ModuleRouteDefinition {
  path: string;
  element: ReactNode;
}

export interface ModuleMenuItem {
  group: string;
  label: string;
  to: string;
  permissions?: string[];
  alwaysVisible?: boolean;
}

export interface ModuleManifest {
  key: string;
  displayName: string;
  description: string;
  routes: ModuleRouteDefinition[];
  publicRoutes?: ModuleRouteDefinition[];
  menuItems: ModuleMenuItem[];
}

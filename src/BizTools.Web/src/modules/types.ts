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
  hiddenWith?: string[];
}

export interface ModulePublicCard {
  title: string;
  description: string;
  publicRoute: string;
  actionLabel: string;
}

export interface ModuleExtensionTab {
  key: string;
  label: string;
  render: (context: { tenantId: string; entityId: string }) => ReactNode;
}

export interface ModuleManifest {
  key: string;
  displayName: string;
  description: string;
  routes: ModuleRouteDefinition[];
  publicRoutes?: ModuleRouteDefinition[];
  menuItems: ModuleMenuItem[];
  publicCard?: ModulePublicCard;
  partnerExtensionTabs?: ModuleExtensionTab[];
  accountExtensionTabs?: ModuleExtensionTab[];
}

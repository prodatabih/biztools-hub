import type { ModuleManifest } from './types';
import { bilansModule } from './bilans/manifest';
import { kamateModule } from './kamate/manifest';

/**
 * Centralni registar frontend modula BizTools OS platforme (1 linija po modulu).
 */
export const registeredModules: readonly ModuleManifest[] = [
  bilansModule,
  kamateModule
];

import type { ModuleManifest } from './types';

/**
 * Centralni registar frontend modula BizTools OS platforme (1 linija po modulu).
 * Moduli se dodaju u Fazi 2 (kamate) i Fazi 3 (bilans).
 */
export const registeredModules: readonly ModuleManifest[] = [];

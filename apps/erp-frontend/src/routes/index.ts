/**
 * Pharmacy ERP — Routes Barrel Export
 */

export {
  PATHS,
  ROUTE_ALIASES,
  isExcludedFromRedirect,
  normalizePathname,
  resolveRedirectPath,
} from './paths';
export { LocalNodeBootGuard } from './LocalNodeBootGuard';
export { ProtectedRoute } from './ProtectedRoute';
export { PublicOnlyRoute } from './PublicOnlyRoute';
export { RootEntryRoute } from './RootEntryRoute';
export { RoleGate } from './RoleGate';
export { RuntimeGate } from './RuntimeGate';
export { ScopeGate } from './ScopeGate';
export { router, routes } from './router';

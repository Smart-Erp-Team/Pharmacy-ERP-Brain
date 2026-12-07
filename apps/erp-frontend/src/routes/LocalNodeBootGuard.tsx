import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuth } from '../hooks/useAuth';
import { useLocalNodeStatusQuery } from '../lib/api/useLocalNode';
import { PATHS } from './paths';

export interface LocalNodeBootGuardProps {
  children: ReactNode;
}

/**
 * Guards routes when `activeNode === 'branchLocal'` by checking local-node
 * enrollment status and redirecting unenrolled devices to `/activate-branch`.
 * On `cloud`, renders children immediately with zero network requests.
 */
export function LocalNodeBootGuard({ children }: LocalNodeBootGuardProps) {
  const { activeNode } = useAuth();
  const statusQuery = useLocalNodeStatusQuery({
    enabled: activeNode === 'branchLocal',
  });

  if (activeNode === 'branchLocal' && statusQuery.data?.is_enrolled === false) {
    return <Navigate to={PATHS.ACTIVATE_BRANCH} replace />;
  }

  return <>{children}</>;
}

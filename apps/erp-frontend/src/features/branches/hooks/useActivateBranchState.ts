import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../../hooks/useAuth';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import {
  useActivateLocalNodeMutation,
  useLocalNodeStatusQuery,
} from '../../../lib/api/useLocalNode';
import { canAccessEnrolledBranch } from '../../../lib/auth/permissions';
import type { ApiNodeTarget } from '../../../types/ui';

export function useActivateBranchState(loginPath: string) {
  const { activeNode, switchNode, isAuthenticated, currentUser, hasRole } =
    useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const isBranchLocal = activeNode === 'branchLocal';
  const statusQuery = useLocalNodeStatusQuery({ enabled: isBranchLocal });
  const activateMutation = useActivateLocalNodeMutation();
  const activationResult = activateMutation.data;
  const [isSwitchingNode, setIsSwitchingNode] = useState(false);
  const [reauthorized, setReauthorized] = useState(false);

  const allowEnrolledStatusView =
    typeof location.state === 'object' &&
    location.state !== null &&
    'allowEnrolledStatusView' in location.state &&
    location.state.allowEnrolledStatusView === true;

  const status = statusQuery.data;
  const statusError = statusQuery.isError
    ? queryErrorFeedback(statusQuery.error, {
        fallbackTitle: 'Unable to reach Branch Terminal',
        fallbackMessage: 'Unable to load Branch Terminal status.',
      })
    : null;
  const isEnrolled = status?.is_enrolled === true;
  const needsReauth = isEnrolled && status?.auth_failed === true;
  const canReauthorize =
    isAuthenticated &&
    hasRole('Admin') &&
    canAccessEnrolledBranch(currentUser, status);

  const shouldRedirectEnrolled =
    isBranchLocal &&
    !statusQuery.isPending &&
    !statusQuery.isError &&
    isEnrolled &&
    !needsReauth &&
    !reauthorized &&
    !activationResult &&
    !allowEnrolledStatusView;

  const handleSwitchNode = async (target: ApiNodeTarget) => {
    if (isSwitchingNode || activateMutation.isPending) return;
    setIsSwitchingNode(true);
    try {
      activateMutation.reset();
      await switchNode(target);
      if (target === 'cloud') navigate(loginPath);
    } finally {
      setIsSwitchingNode(false);
    }
  };

  return {
    activeNode,
    isAuthenticated,
    isBranchLocal,
    statusQuery,
    activateMutation,
    activationResult,
    isSwitchingNode,
    reauthorized,
    setReauthorized,
    status,
    statusError,
    isEnrolled,
    needsReauth,
    canReauthorize,
    shouldRedirectEnrolled,
    handleSwitchNode,
  };
}

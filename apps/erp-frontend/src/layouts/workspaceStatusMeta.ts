export interface WorkspaceStatusSummaryInput {
  readonly isLocal: boolean;
  readonly online: boolean;
  readonly statusError: boolean;
  readonly authorizedBranch: boolean;
  readonly branchName?: string | null;
  readonly branchCode?: string | null;
  readonly pendingCount: number;
  readonly organizationCode?: string | null;
  readonly canRetrySync: boolean;
  readonly conflictCount: number;
}

export interface WorkspaceStatusSummary {
  readonly heading: string;
  readonly pillLabel: string;
  readonly dotClass: string;
  readonly statusText: string;
}

export function buildWorkspaceStatusSummary(
  input: WorkspaceStatusSummaryInput
): WorkspaceStatusSummary {
  const {
    isLocal,
    online,
    statusError,
    authorizedBranch,
    branchName,
    branchCode,
    pendingCount,
    organizationCode,
    canRetrySync,
    conflictCount,
  } = input;

  if (isLocal) {
    const branchShortName =
      (authorizedBranch && branchName?.trim()) ||
      (authorizedBranch && branchCode?.trim()) ||
      'Branch Terminal';

    if (statusError || !online) {
      return {
        heading: branchShortName,
        pillLabel: `${branchShortName} · Offline`,
        dotClass: 'bg-warning',
        statusText: statusError
          ? 'Branch terminal service is currently unreachable.'
          : 'Offline — local POS continues working and will sync when reconnected.',
      };
    }

    if (authorizedBranch && pendingCount > 0) {
      return {
        heading: branchShortName,
        pillLabel: `${branchShortName} · ${pendingCount} pending`,
        dotClass: 'bg-warning',
        statusText: `${pendingCount} update${pendingCount === 1 ? '' : 's'} waiting to sync with Central Office.`,
      };
    }

    return {
      heading: branchShortName,
      pillLabel: `${branchShortName} · Synced`,
      dotClass: 'bg-success',
      statusText: 'All branch updates are synced with Central Office.',
    };
  }

  const orgName = organizationCode?.trim() || 'Workspace';
  const heading = `${orgName} · Central Office`;

  if (!online) {
    return {
      heading,
      pillLabel: heading,
      dotClass: 'bg-danger',
      statusText: 'No internet connection detected. Changes may not save.',
    };
  }

  if (canRetrySync && conflictCount > 0) {
    const badgeCount = conflictCount > 99 ? '99+' : String(conflictCount);
    return {
      heading,
      pillLabel: `${heading} · ${badgeCount} sync issue${conflictCount === 1 ? '' : 's'}`,
      dotClass: 'bg-warning',
      statusText: `${conflictCount} branch update${conflictCount === 1 ? '' : 's'} need admin review.`,
    };
  }

  return {
    heading,
    pillLabel: heading,
    dotClass: 'bg-success',
    statusText: 'Connected to Central Office.',
  };
}

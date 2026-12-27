export interface WorkspaceStatusSummaryInput {
  readonly isLocal: boolean;
  readonly online: boolean;
  readonly statusError: boolean;
  readonly authorizedBranch: boolean;
  readonly branchName?: string | null;
  readonly branchCode?: string | null;
  readonly pendingCount: number;
  readonly parkedCount?: number;
  readonly authFailed?: boolean;
  readonly conflictHalted?: boolean;
  readonly lastSyncErrorMessage?: string | null;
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
    parkedCount = 0,
    authFailed = false,
    conflictHalted = false,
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

    if (authorizedBranch && authFailed) {
      const parkedNote =
        parkedCount > 0
          ? ` ${parkedCount} parked awaiting Central Office review.`
          : '';
      return {
        heading: branchShortName,
        pillLabel: `${branchShortName} · Re-auth needed`,
        dotClass: 'bg-danger',
        statusText: `Terminal sync authorization expired. Re-authorize this terminal with a new activation code.${parkedNote}`,
      };
    }

    if (authorizedBranch && (pendingCount > 0 || parkedCount > 0)) {
      const parts: string[] = [];
      if (pendingCount > 0) parts.push(`${pendingCount} pending`);
      if (parkedCount > 0) parts.push(`${parkedCount} parked`);
      const detailParts: string[] = [];
      if (pendingCount > 0) {
        detailParts.push(
          `${pendingCount} update${pendingCount === 1 ? '' : 's'} waiting to sync with Central Office.`
        );
      }
      if (parkedCount > 0) {
        detailParts.push(
          `${parkedCount} parked awaiting Central Office review.`
        );
      }
      if (conflictHalted) {
        detailParts.push(
          'Sync is paused due to a conflict awaiting Central Office review.'
        );
      }
      return {
        heading: branchShortName,
        pillLabel: `${branchShortName} · ${parts.join(' · ')}`,
        dotClass: 'bg-warning',
        statusText: detailParts.join(' '),
      };
    }

    if (authorizedBranch && conflictHalted) {
      return {
        heading: branchShortName,
        pillLabel: `${branchShortName} · Sync paused`,
        dotClass: 'bg-warning',
        statusText:
          'Sync paused due to a conflict. An admin can review it from Sync Issues on Central Office.',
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

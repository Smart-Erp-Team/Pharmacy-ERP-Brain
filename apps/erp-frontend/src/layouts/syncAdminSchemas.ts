import { z } from 'zod';
import type { BadgeVariant } from '../components/ui/Badge';
import type { SelectOption } from '../components/ui/Select';
import { ApiClientError } from '../lib/api/client';
import {
  formatFriendlyApiErrorMessage,
  formatRuntimeModeMismatchMessage,
  getRuntimeModeMismatchKind,
  getServerSupportTraceId,
  sanitizeRawUuids,
  type ErrorFeedback,
} from '../lib/api/errorFormatting';
import { isPlainRecord } from '../lib/api/normalizers';
import type {
  SyncConflictStatusFilter,
  SyncOperationReconciliationState,
  SyncProcessingStatus,
  SyncReconciliationStatus,
} from '../types/api';

export const SYNC_OTHER_SENTINEL = 'OTHER' as const;
export const SYNC_MIN_REASON_LENGTH = 3;
export const SYNC_MAX_REASON_LENGTH = 500;
export const SYNC_MAX_REASON_CODE_LENGTH = 100;

export const CONFLICT_STATUS_FILTER_OPTIONS: readonly SelectOption[] = [
  { value: 'CONFLICT', label: 'Conflicts' },
  { value: 'PARKED', label: 'Parked (Bypassed)' },
  { value: 'FAILED', label: 'Failed' },
  { value: 'DISCARDED', label: 'Discarded' },
  { value: 'ALL', label: 'All statuses' },
];

export const RECONCILIATION_STATUS_FILTER_OPTIONS: readonly SelectOption[] = [
  { value: 'PENDING_REVIEW', label: 'Pending Review' },
  { value: 'RESOLVED_ADJUSTED', label: 'Resolved (Adjusted)' },
  { value: 'RESOLVED_NO_ACTION', label: 'Resolved (No Action)' },
  { value: 'ALL', label: 'All statuses' },
];

export const RETRY_REASON_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select a reason...' },
  {
    value: 'Stock or batch issue resolved in Central Office',
    label: 'Stock or batch issue resolved in Central Office',
  },
  {
    value: 'Catalog or pricing data synced and ready',
    label: 'Catalog or pricing data synced and ready',
  },
  {
    value: 'Temporary conflict cleared — safe to reprocess',
    label: 'Temporary conflict cleared — safe to reprocess',
  },
  {
    value: 'Verified with branch pharmacist',
    label: 'Verified with branch pharmacist',
  },
  { value: SYNC_OTHER_SENTINEL, label: 'Other (enter custom reason)' },
];

export const PARK_REASON_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select a reason...' },
  {
    value: 'Bypass temporarily so newer branch sales can keep syncing',
    label: 'Bypass temporarily so newer branch sales can keep syncing',
  },
  {
    value: 'Awaiting stock count or batch verification from branch',
    label: 'Awaiting stock count or batch verification from branch',
  },
  {
    value: 'Escalated to Central Office pharmacist for review',
    label: 'Escalated to Central Office pharmacist for review',
  },
  { value: SYNC_OTHER_SENTINEL, label: 'Other (enter custom reason)' },
];

export const DISCARD_REASON_CODE_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select a reason code...' },
  {
    value: 'DUPLICATE_OPERATION',
    label: 'Duplicate operation already recorded',
  },
  {
    value: 'UNRECOVERABLE_STOCK_CONFLICT',
    label: 'Unrecoverable stock or batch conflict',
  },
  {
    value: 'CORRUPT_OR_STALE_PAYLOAD',
    label: 'Unreadable or outdated offline record',
  },
  {
    value: 'SUPERSEDED_BY_MANUAL_ENTRY',
    label: 'Already entered manually in Central Office',
  },
  { value: 'CANCELLED_AT_BRANCH', label: 'Cancelled at the branch' },
  { value: SYNC_OTHER_SENTINEL, label: 'Other (enter custom code)' },
];

export const DISCARD_REASON_DETAIL_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select an explanation...' },
  {
    value: 'Confirmed duplicate entry; original transaction already posted',
    label: 'Confirmed duplicate entry; original transaction already posted',
  },
  {
    value: 'Branch stock conflict cannot be replayed automatically',
    label: 'Branch stock conflict cannot be replayed automatically',
  },
  {
    value: 'Skipped and flagged for manual review',
    label: 'Skipped and flagged for manual review',
  },
  {
    value: 'Transaction was entered manually in Central Office and verified',
    label: 'Transaction was entered manually in Central Office and verified',
  },
  { value: SYNC_OTHER_SENTINEL, label: 'Other (enter custom explanation)' },
];

export const RESOLUTION_STATUS_OPTIONS: readonly SelectOption[] = [
  {
    value: 'RESOLVED_ADJUSTED',
    label: 'Adjusted manually (inventory or cash updated)',
  },
  {
    value: 'RESOLVED_NO_ACTION',
    label: 'No adjustment needed',
  },
];

export const RESOLUTION_NOTE_OPTIONS: readonly SelectOption[] = [
  { value: '', label: 'Select a resolution note...' },
  {
    value: 'Inventory adjustment posted to match physical count',
    label: 'Inventory adjustment posted to match physical count',
  },
  {
    value: 'Cash and sales records verified and reconciled',
    label: 'Cash and sales records verified and reconciled',
  },
  {
    value: 'Duplicate operation — no inventory or cash impact',
    label: 'Duplicate operation — no inventory or cash impact',
  },
  { value: SYNC_OTHER_SENTINEL, label: 'Other (enter custom note)' },
];

const OPERATION_TYPE_LABELS: Readonly<Record<string, string>> = {
  COMPLETE_SALES_ORDER: 'Sales Checkout',
  POST_SALES_RETURN: 'Sales Return',
  POST_INVENTORY_ADJUSTMENT: 'Inventory Adjustment',
  RECEIVE_PURCHASE_ORDER: 'Purchase Receipt',
  CANCEL_REMAINING_PURCHASE_ORDER: 'Cancel PO Remaining',
  POST_VENDOR_RETURN: 'Vendor Return',
  SETTLE_SALES_RETURN_REFUND: 'Refund Settlement',
};

export function formatSyncOperationType(
  operationType: string | null | undefined
): string {
  const key = operationType?.trim();
  if (!key) return 'Unknown operation';
  return OPERATION_TYPE_LABELS[key] ?? 'Branch operation';
}

export function processingStatusVariant(
  status: SyncProcessingStatus
): BadgeVariant {
  switch (status) {
    case 'APPLIED':
      return 'success';
    case 'CONFLICT':
    case 'FAILED':
      return 'danger';
    case 'PARKED':
      return 'warning';
    case 'DISCARDED':
    case 'RECEIVED':
      return 'neutral';
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function reconciliationBadgeMeta(
  status: SyncOperationReconciliationState | SyncReconciliationStatus
): { label: string; variant: BadgeVariant } {
  switch (status) {
    case 'PENDING_REVIEW':
      return { label: 'Pending Review', variant: 'warning' };
    case 'RESOLVED_ADJUSTED':
      return { label: 'Resolved · Adjusted', variant: 'success' };
    case 'RESOLVED_NO_ACTION':
      return { label: 'Resolved · No Action', variant: 'info' };
    case 'NONE':
      return { label: 'None', variant: 'neutral' };
    default: {
      const exhaustive: never = status;
      return exhaustive;
    }
  }
}

export function isConflictStatusFilter(
  value: string
): value is SyncConflictStatusFilter {
  return (
    value === 'CONFLICT' ||
    value === 'PARKED' ||
    value === 'DISCARDED' ||
    value === 'FAILED' ||
    value === 'ALL'
  );
}

export type ReconciliationStatusFilter = SyncReconciliationStatus | 'ALL';

export function isReconciliationStatusFilter(
  value: string
): value is ReconciliationStatusFilter {
  return (
    value === 'ALL' ||
    value === 'PENDING_REVIEW' ||
    value === 'RESOLVED_ADJUSTED' ||
    value === 'RESOLVED_NO_ACTION'
  );
}

function validateReasonPair(
  choice: string,
  custom: string,
  choiceField: string,
  customField: string,
  label: string,
  ctx: z.RefinementCtx
): void {
  if (!choice.trim()) {
    ctx.addIssue({
      code: 'custom',
      path: [choiceField],
      message: `Select a ${label} or choose Other.`,
    });
    return;
  }
  const effective = choice === SYNC_OTHER_SENTINEL ? custom.trim() : choice;
  if (effective.length < SYNC_MIN_REASON_LENGTH) {
    ctx.addIssue({
      code: 'custom',
      path: [choice === SYNC_OTHER_SENTINEL ? customField : choiceField],
      message: `${label[0].toUpperCase() + label.slice(1)} must be at least ${SYNC_MIN_REASON_LENGTH} characters.`,
    });
  } else if (effective.length > SYNC_MAX_REASON_LENGTH) {
    ctx.addIssue({
      code: 'custom',
      path: [choice === SYNC_OTHER_SENTINEL ? customField : choiceField],
      message: `${label[0].toUpperCase() + label.slice(1)} must be at most ${SYNC_MAX_REASON_LENGTH} characters.`,
    });
  }
}

export const retrySyncFormSchema = z
  .object({
    reason_choice: z.string(),
    custom_reason: z.string(),
  })
  .superRefine((values, ctx) => {
    validateReasonPair(
      values.reason_choice,
      values.custom_reason,
      'reason_choice',
      'custom_reason',
      'retry reason',
      ctx
    );
  });

export type RetrySyncFormValues = z.infer<typeof retrySyncFormSchema>;

export const parkSyncFormSchema = z
  .object({
    reason_choice: z.string(),
    custom_reason: z.string(),
    allow_opaque_park: z.boolean(),
  })
  .superRefine((values, ctx) => {
    validateReasonPair(
      values.reason_choice,
      values.custom_reason,
      'reason_choice',
      'custom_reason',
      'park reason',
      ctx
    );
  });

export type ParkSyncFormValues = z.infer<typeof parkSyncFormSchema>;

export function resolveReasonValue(choice: string, custom: string): string {
  return choice === SYNC_OTHER_SENTINEL ? custom.trim() : choice.trim();
}

export const discardSyncFormSchema = z
  .object({
    reason_code_choice: z.string(),
    custom_reason_code: z.string(),
    reason_choice: z.string(),
    custom_reason: z.string(),
    requires_reconciliation: z.boolean(),
  })
  .superRefine((values, ctx) => {
    const codeChoice = values.reason_code_choice.trim();
    if (!codeChoice) {
      ctx.addIssue({
        code: 'custom',
        path: ['reason_code_choice'],
        message: 'Select a reason code or choose Other.',
      });
    } else if (codeChoice === SYNC_OTHER_SENTINEL) {
      const customCode = values.custom_reason_code.trim();
      if (!customCode) {
        ctx.addIssue({
          code: 'custom',
          path: ['custom_reason_code'],
          message: 'Enter a custom reason code.',
        });
      } else if (customCode.toUpperCase() === SYNC_OTHER_SENTINEL) {
        ctx.addIssue({
          code: 'custom',
          path: ['custom_reason_code'],
          message: 'Enter a specific reason code instead of "OTHER".',
        });
      } else if (customCode.length > SYNC_MAX_REASON_CODE_LENGTH) {
        ctx.addIssue({
          code: 'custom',
          path: ['custom_reason_code'],
          message: `Reason code must be at most ${SYNC_MAX_REASON_CODE_LENGTH} characters.`,
        });
      }
    }

    validateReasonPair(
      values.reason_choice,
      values.custom_reason,
      'reason_choice',
      'custom_reason',
      'explanation',
      ctx
    );
  });

export type DiscardSyncFormValues = z.infer<typeof discardSyncFormSchema>;

export const resolveReconciliationFormSchema = z
  .object({
    status: z.enum(['RESOLVED_ADJUSTED', 'RESOLVED_NO_ACTION']),
    note_choice: z.string(),
    custom_note: z.string(),
  })
  .superRefine((values, ctx) => {
    validateReasonPair(
      values.note_choice,
      values.custom_note,
      'note_choice',
      'custom_note',
      'resolution note',
      ctx
    );
  });

export type ResolveReconciliationFormValues = z.infer<
  typeof resolveReconciliationFormSchema
>;

export interface ParsedExtractedSummary {
  readonly isAvailable: boolean;
  readonly isPayloadCorrupt: boolean;
  readonly documentNo: string | null;
  readonly lineCount: number | null;
  readonly totalAmount: number | null;
  readonly totalQuantityBase: number | null;
  readonly parseError: string | null;
}

const UNAVAILABLE_SUMMARY: ParsedExtractedSummary = {
  isAvailable: false,
  isPayloadCorrupt: false,
  documentNo: null,
  lineCount: null,
  totalAmount: null,
  totalQuantityBase: null,
  parseError: null,
};

function readFiniteNumber(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

function readOptionalString(value: unknown): string | null {
  return typeof value === 'string' && value.trim() ? value.trim() : null;
}

export function parseExtractedSummaryJson(
  raw: string | null | undefined
): ParsedExtractedSummary {
  const trimmed = raw?.trim();
  if (!trimmed) return UNAVAILABLE_SUMMARY;
  try {
    const parsed: unknown = JSON.parse(trimmed);
    if (!isPlainRecord(parsed)) return UNAVAILABLE_SUMMARY;
    return {
      isAvailable: true,
      isPayloadCorrupt: parsed.is_payload_corrupt === true,
      documentNo: readOptionalString(parsed.document_no),
      lineCount: readFiniteNumber(parsed.line_count),
      totalAmount: readFiniteNumber(parsed.total_amount),
      totalQuantityBase: readFiniteNumber(parsed.total_quantity_base),
      parseError: readOptionalString(parsed.parse_error),
    };
  } catch {
    return UNAVAILABLE_SUMMARY;
  }
}

export type SyncAdminMutationAction = 'retry' | 'park' | 'discard' | 'resolve';

export interface SyncAdminMutationErrorOptions {
  readonly action: SyncAdminMutationAction;
  readonly defaultTitle: string;
  readonly fallbackMessage: string;
  readonly unmappedIssues?: readonly string[];
}

export function formatSyncAdminMutationError(
  error: unknown,
  options: SyncAdminMutationErrorOptions
): ErrorFeedback & { title: string } {
  const supportRef = getServerSupportTraceId(error);

  const runtimeMismatch = getRuntimeModeMismatchKind(error);
  if (runtimeMismatch) {
    return {
      title: 'Central Office required',
      message: formatRuntimeModeMismatchMessage(runtimeMismatch),
      supportRef,
    };
  }

  if (error instanceof ApiClientError) {
    if (error.status === 404 || error.code === 'NOT_FOUND') {
      return {
        title:
          options.action === 'resolve'
            ? 'Reconciliation not found'
            : 'Sync operation not found',
        message:
          options.action === 'resolve'
            ? 'This reconciliation record could not be found. Refresh the list and try again.'
            : 'This sync operation could not be found. Refresh the list and try again.',
        supportRef,
      };
    }

    if (error.code === 'FORBIDDEN_BRANCH') {
      return {
        title: 'Branch access restricted',
        message:
          'You do not have access to manage sync operations for this branch.',
        supportRef,
      };
    }

    if (error.code === 'FORBIDDEN' || error.status === 403) {
      return {
        title: 'Permission required',
        message:
          'You do not have permission to perform this sync administration action.',
        supportRef,
      };
    }

    if (error.code === 'INVALID_STATE_TRANSITION') {
      const raw = error.message.toLowerCase();
      if (
        raw.includes('earlier overlapping parked') ||
        raw.includes('cannot be retried before earlier')
      ) {
        return {
          title: 'Earlier parked update must be resolved first',
          message:
            sanitizeRawUuids(error.message) ||
            'Cannot retry this parked update yet. Resolve the earlier overlapping parked update for this branch first.',
          supportRef,
        };
      }
      if (raw.includes('not at the branch queue head')) {
        return {
          title: 'Earlier blocked update must be resolved first',
          message:
            'This update is not the earliest blocked item for this branch. Resolve the earlier blocked update first, then try again.',
          supportRef,
        };
      }
      if (
        raw.includes('because its processing status is') ||
        raw.includes('because its status is')
      ) {
        return {
          title:
            options.action === 'resolve'
              ? 'Reconciliation already updated'
              : 'Operation status changed',
          message:
            options.action === 'resolve'
              ? 'This reconciliation record has already been resolved. Refresh the list to view its latest status.'
              : 'This sync operation changed status (it may have already been retried, parked, or discarded). Refresh the list to see its current status.',
          supportRef,
        };
      }
      return {
        title: 'Action no longer allowed',
        message: formatFriendlyApiErrorMessage(
          error,
          options.fallbackMessage,
          options.unmappedIssues
        ),
        supportRef,
      };
    }

    if (error.status === 409 || error.code === 'CONFLICT') {
      return {
        title: 'Concurrent update in progress',
        message:
          'Another sync update is being processed for this branch. Wait a moment and try again.',
        supportRef,
      };
    }
  }

  return {
    title: options.defaultTitle,
    message: formatFriendlyApiErrorMessage(
      error,
      options.fallbackMessage,
      options.unmappedIssues
    ),
    supportRef,
  };
}

/**
 * Pharmacy ERP — Plain-Language Brain Labels & Relative Expiry Formatters
 *
 * Pure formatting helpers mapping live Brain API enums, quality flags,
 * proposal statuses, rejection reasons, and background job keys to concise
 * non-technical pharmacy copy (zero ML jargon, zero `Date.now()` impurity).
 */

import type { BadgeVariant } from '../../components/ui/Badge';
import { formatNumericDisplay } from '../formatCurrencyAmount';
import type {
  BrainForecast,
  BrainHealth,
  BrainInsight,
  BrainInsightSeverity,
  BrainInsightType,
  BrainJobStatusValue,
  BrainProposalStatus,
  BrainRejectionReasonCode,
} from '../api/brainSchemas';

export interface BrainLabelBadgeMeta {
  readonly label: string;
  readonly variant: BadgeVariant;
}

const LOCAL_TIMESTAMP_FORMATTER = new Intl.DateTimeFormat('en-GB', {
  year: 'numeric',
  month: 'short',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
});

const INSIGHT_TYPE_LABELS: Readonly<Record<BrainInsightType, string>> = {
  stockout_risk: 'Low Stock Forecast',
  unusual_demand: 'Unusual Sales Spike',
};

const SEVERITY_META: Readonly<
  Record<BrainInsightSeverity, BrainLabelBadgeMeta>
> = {
  high: { label: 'Urgent', variant: 'danger' },
  medium: { label: 'Watch', variant: 'warning' },
  low: { label: 'Info', variant: 'info' },
};

const FORECAST_CONFIDENCE_LABELS: Readonly<
  Record<BrainForecast['forecast_confidence'], string>
> = {
  high: 'High confidence',
  medium: 'Medium confidence',
  low: 'Low confidence',
};

const QUALITY_FLAG_MESSAGES: Readonly<Record<string, string>> = {
  cold_start:
    'Limited sales history — this estimate will improve as more sales are recorded.',
  fallback_model:
    'Basic estimate — more sales days are needed for a full trend forecast.',
  stale_inputs:
    'Based on older sales data — updates automatically after the next sync.',
  censored_by_stockout:
    'Recent out-of-stock days may have lowered measured demand.',
  incomplete_history: 'Some recent sales days are missing from history.',
};

const DEFAULT_QUALITY_FLAG_MESSAGE =
  'Estimate notice: additional data quality check active.';

const REJECTION_REASON_LABELS: Readonly<
  Record<BrainRejectionReasonCode, string>
> = {
  too_much: 'Suggested amount is too high',
  wrong_supplier: 'Different supplier needed',
  not_needed: 'Not needed right now',
  stock_arriving: 'Stock is already on the way',
  other: 'Other reason',
};

export const BRAIN_REJECTION_REASON_OPTIONS: readonly {
  readonly value: '' | BrainRejectionReasonCode;
  readonly label: string;
}[] = [
  { value: '', label: 'Select a reason (optional)' },
  { value: 'too_much', label: REJECTION_REASON_LABELS.too_much },
  { value: 'not_needed', label: REJECTION_REASON_LABELS.not_needed },
  { value: 'stock_arriving', label: REJECTION_REASON_LABELS.stock_arriving },
  { value: 'wrong_supplier', label: REJECTION_REASON_LABELS.wrong_supplier },
  { value: 'other', label: REJECTION_REASON_LABELS.other },
];

const PROPOSAL_STATUS_META: Readonly<
  Record<BrainProposalStatus, BrainLabelBadgeMeta>
> = {
  pending: { label: 'Pending', variant: 'warning' },
  executing: { label: 'In Progress', variant: 'info' },
  approved: { label: 'Approved', variant: 'info' },
  succeeded: { label: 'Applied', variant: 'success' },
  failed: { label: 'Failed', variant: 'danger' },
  rejected: { label: 'Rejected', variant: 'neutral' },
  expired: { label: 'Expired', variant: 'neutral' },
  cancelled: { label: 'Cancelled', variant: 'neutral' },
};

export const BRAIN_PROPOSAL_STATUS_OPTIONS: readonly {
  readonly value: BrainProposalStatus;
  readonly label: string;
}[] = [
  { value: 'pending', label: PROPOSAL_STATUS_META.pending.label },
  { value: 'executing', label: PROPOSAL_STATUS_META.executing.label },
  { value: 'approved', label: PROPOSAL_STATUS_META.approved.label },
  { value: 'succeeded', label: PROPOSAL_STATUS_META.succeeded.label },
  { value: 'failed', label: PROPOSAL_STATUS_META.failed.label },
  { value: 'rejected', label: PROPOSAL_STATUS_META.rejected.label },
  { value: 'expired', label: PROPOSAL_STATUS_META.expired.label },
  { value: 'cancelled', label: PROPOSAL_STATUS_META.cancelled.label },
];

export const BRAIN_SEVERITY_FILTER_OPTIONS: readonly {
  readonly value: '' | BrainInsightSeverity;
  readonly label: string;
}[] = [
  { value: '', label: 'All priorities' },
  { value: 'high', label: SEVERITY_META.high.label },
  { value: 'medium', label: SEVERITY_META.medium.label },
  { value: 'low', label: SEVERITY_META.low.label },
];

const HEALTH_STATUS_META: Readonly<
  Record<BrainHealth['status'], BrainLabelBadgeMeta>
> = {
  ok: { label: 'Online', variant: 'success' },
  degraded: { label: 'Degraded', variant: 'warning' },
  down: { label: 'Offline', variant: 'danger' },
};

const JOB_DISPLAY_LABELS: Readonly<Record<string, string>> = {
  sales_poll: 'Sales Sync',
  intel_window: 'Stock Alerts & Suggestions',
  end_of_day: 'End-of-Day Summary',
  sales_reconcile: 'Sales Reconciliation',
  feature_nightly_full: 'Nightly Data Prep',
  training: 'Forecast Model Update',
  forecast_inference: 'Demand Forecasts',
  evaluation: 'Forecast Accuracy Check',
  proposal_expiry: 'Expired Suggestion Cleanup',
};

const JOB_STATUS_META: Readonly<
  Record<BrainJobStatusValue, BrainLabelBadgeMeta>
> = {
  idle: { label: 'Idle', variant: 'neutral' },
  running: { label: 'Running', variant: 'info' },
  succeeded: { label: 'Healthy', variant: 'success' },
  failed: { label: 'Needs Attention', variant: 'danger' },
};

export function getBrainInsightTypeLabel(type: BrainInsightType): string {
  return INSIGHT_TYPE_LABELS[type];
}

export function getBrainSeverityMeta(
  severity: BrainInsightSeverity
): BrainLabelBadgeMeta {
  return SEVERITY_META[severity];
}

export function getBrainForecastConfidenceLabel(
  confidence: BrainForecast['forecast_confidence']
): string {
  return FORECAST_CONFIDENCE_LABELS[confidence];
}

export function getBrainQualityFlagMessage(flag: string): string {
  const normalized = flag.trim();
  return QUALITY_FLAG_MESSAGES[normalized] ?? DEFAULT_QUALITY_FLAG_MESSAGE;
}

export function getBrainRejectionReasonLabel(
  code: BrainRejectionReasonCode
): string {
  return REJECTION_REASON_LABELS[code];
}

export function getBrainProposalStatusMeta(
  status: BrainProposalStatus
): BrainLabelBadgeMeta {
  return PROPOSAL_STATUS_META[status];
}

export function getBrainJobDisplayLabel(job: string): string {
  const normalized = job.trim();
  const known = JOB_DISPLAY_LABELS[normalized];
  if (known) {
    return known;
  }
  if (!normalized) {
    return 'Background Job';
  }
  return normalized
    .split(/[_-]+/)
    .filter((part) => part.length > 0)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1).toLowerCase())
    .join(' ');
}

export function getBrainJobStatusMeta(
  status: BrainJobStatusValue
): BrainLabelBadgeMeta {
  return JOB_STATUS_META[status];
}

export function getBrainHealthStatusMeta(
  status: BrainHealth['status']
): BrainLabelBadgeMeta {
  return HEALTH_STATUS_META[status];
}

export function formatLocalTimestamp(
  value: string | null | undefined,
  fallback = 'Unavailable'
): string {
  if (!value || !value.trim()) {
    return fallback;
  }
  const ms = Date.parse(value);
  if (Number.isNaN(ms)) {
    return fallback;
  }
  return LOCAL_TIMESTAMP_FORMATTER.format(new Date(ms));
}

export interface RelativeExpiryDisplay {
  readonly label: string;
  readonly localTimestamp: string;
  readonly isExpired: boolean;
}

/**
 * Formats proposal/recommendation expiry relative to an explicit `referenceMs`
 * timestamp (caller captures `Date.now()` inside an effect/handler so render
 * stays React-Compiler pure).
 */
export function formatRelativeExpiry(
  expiresAt: string | null | undefined,
  referenceMs: number
): RelativeExpiryDisplay {
  if (!expiresAt || !expiresAt.trim()) {
    return {
      label: 'Expiry unavailable',
      localTimestamp: 'Unavailable',
      isExpired: false,
    };
  }

  const expiryMs = Date.parse(expiresAt);
  if (Number.isNaN(expiryMs) || !Number.isFinite(referenceMs)) {
    return {
      label: 'Expiry unavailable',
      localTimestamp: 'Unavailable',
      isExpired: false,
    };
  }

  const localTimestamp = LOCAL_TIMESTAMP_FORMATTER.format(new Date(expiryMs));
  const diffMs = expiryMs - referenceMs;

  if (diffMs <= 0) {
    return {
      label: 'Expired',
      localTimestamp,
      isExpired: true,
    };
  }

  const totalMinutes = Math.ceil(diffMs / 60_000);
  if (totalMinutes < 1) {
    return {
      label: 'Expires in less than 1 minute',
      localTimestamp,
      isExpired: false,
    };
  }

  if (totalMinutes < 60) {
    return {
      label: `Expires in ${totalMinutes} ${totalMinutes === 1 ? 'minute' : 'minutes'}`,
      localTimestamp,
      isExpired: false,
    };
  }

  const totalHours = Math.round(diffMs / 3_600_000);
  if (totalHours < 48) {
    return {
      label: `Expires in ${totalHours} ${totalHours === 1 ? 'hour' : 'hours'}`,
      localTimestamp,
      isExpired: false,
    };
  }

  const totalDays = Math.round(diffMs / 86_400_000);
  return {
    label: `Expires in ${totalDays} ${totalDays === 1 ? 'day' : 'days'}`,
    localTimestamp,
    isExpired: false,
  };
}

/**
 * Compact AI risk badge text for Stock Balances rows ("~3 days left" or "Sales spike").
 */
export function formatBrainStockBadgeLabel(insight: BrainInsight): string {
  if (insight.insight_type === 'unusual_demand') {
    return 'Sales spike';
  }
  const days = insight.metrics.days_of_cover;
  if (days === null || !Number.isFinite(days)) {
    return 'Stockout risk';
  }
  if (days < 1) {
    return '< 1 day left';
  }
  const rounded = Math.round(days);
  return `~${rounded} ${rounded === 1 ? 'day' : 'days'} left`;
}

/**
 * Plain-language one-line summary for an AI insight row, gracefully handling
 * nullable metrics and terse `unusual_demand` template strings.
 */
export function formatBrainInsightSummary(
  insight: BrainInsight,
  baseUomCode?: string | null
): string {
  if (insight.insight_type === 'unusual_demand') {
    const raw = insight.explanation.text.trim();
    if (raw.length > 36) {
      return raw;
    }
    return 'Unusual sales spike detected for this medicine.';
  }

  const { days_of_cover, demand_per_day, lead_time_days } = insight.metrics;
  if (days_of_cover !== null && Number.isFinite(days_of_cover)) {
    const daysText = formatNumericDisplay(days_of_cover, { maxDecimals: 1 });
    const baseText =
      days_of_cover < 1
        ? 'Less than 1 day of stock left'
        : `About ${daysText} ${daysText === '1' ? 'day' : 'days'} of stock left`;

    const extras: string[] = [];
    if (demand_per_day !== null && Number.isFinite(demand_per_day)) {
      const unitSuffix = baseUomCode?.trim() ? ` ${baseUomCode.trim()}` : '';
      extras.push(
        `avg ${formatNumericDisplay(demand_per_day, { maxDecimals: 1 })}${unitSuffix}/day`
      );
    }
    if (lead_time_days !== null && Number.isFinite(lead_time_days)) {
      extras.push(`${lead_time_days}-day lead`);
    }
    return extras.length > 0 ? `${baseText} (${extras.join(' · ')})` : baseText;
  }

  return (
    insight.explanation.text.trim() ||
    'This medicine is at risk of running out soon.'
  );
}

/**
 * Safe URL builder for Medicine Demand Forecast deep-links.
 */
export function buildForecastDeepLink(
  productsPath: string,
  productId: string,
  branchId: string
): string {
  const params = new URLSearchParams({
    productId,
    tab: 'forecast',
    branchId,
  });
  return `${productsPath}?${params.toString()}`;
}

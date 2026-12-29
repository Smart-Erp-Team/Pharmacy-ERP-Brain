/**
 * Pharmacy ERP — Live Brain API Zod v4 Schemas & Inferred Types
 *
 * Strict runtime validation schemas matching all 9 live `apps/brain/` endpoints
 * and the corresponding contract fixtures under `contracts/ai-output/fixtures/`.
 * Obeys `tsconfig.app.json` (`verbatimModuleSyntax`, `erasableSyntaxOnly`).
 */

import { z } from 'zod';

const uuidSchema = z.guid();
const isoUtcDatetimeSchema = z.iso.datetime();
const isoDateSchema = z.iso.date();

export const BRAIN_SHA256_REGEX = /^[0-9a-f]{64}$/;

export const BRAIN_ERROR_CODES = [
  'VALIDATION_ERROR',
  'NOT_FOUND',
  'CONFLICT',
  'UNAUTHORIZED',
  'FORBIDDEN',
  'DEPENDENCY_UNAVAILABLE',
  'IDEMPOTENCY_CONFLICT',
  'INTERNAL_ERROR',
] as const;

export type BrainErrorCode = (typeof BRAIN_ERROR_CODES)[number];

export const brainErrorDetailSchema = z.object({
  field: z.string().optional(),
  issue: z.string(),
});

export type BrainErrorDetail = z.infer<typeof brainErrorDetailSchema>;

export const brainErrorEnvelopeSchema = z.object({
  error: z.object({
    code: z.enum(BRAIN_ERROR_CODES),
    message: z.string().min(1),
    details: z.array(brainErrorDetailSchema),
    trace_id: z.string().min(1),
  }),
});

export type BrainErrorEnvelope = z.infer<typeof brainErrorEnvelopeSchema>;

export const BRAIN_HEALTH_STATUSES = ['ok', 'degraded', 'down'] as const;

export const brainHealthSchema = z.strictObject({
  status: z.enum(BRAIN_HEALTH_STATUSES),
  version: z.string().min(1),
  contract_version: z.string().min(1),
  checks: z.strictObject({
    database: z.string().min(1),
    canonical: z.string().min(1),
    llm: z.string().min(1),
  }),
});

export type BrainHealth = z.infer<typeof brainHealthSchema>;

export const BRAIN_FORECAST_CONFIDENCES = ['low', 'medium', 'high'] as const;

export const brainForecastPointSchema = z.object({
  target_date: isoDateSchema,
  predicted_demand: z.number().finite().min(0),
  confidence_low: z.number().finite().min(0),
  confidence_high: z.number().finite().min(0),
});

export type BrainForecastPoint = z.infer<typeof brainForecastPointSchema>;

export const brainForecastSchema = z.object({
  forecast_id: uuidSchema,
  product_id: uuidSchema,
  branch_id: uuidSchema,
  model_version: z.string().min(1),
  feature_set_version: z.number().int().nullable(),
  origin_date: isoDateSchema,
  generated_at: isoUtcDatetimeSchema,
  horizon_days: z.number().int().min(1).max(90),
  forecast_confidence: z.enum(BRAIN_FORECAST_CONFIDENCES),
  cold_start: z.boolean(),
  quality_flags: z.array(z.string()),
  points: z.array(brainForecastPointSchema),
});

export type BrainForecast = z.infer<typeof brainForecastSchema>;

export const brainReorderRuleArgsSchema = z.object({
  branch_id: uuidSchema,
  product_id: uuidSchema,
  reorder_point_base: z.number().finite().min(0),
  reorder_quantity_base: z.number().finite().min(0),
  max_quantity_base: z.number().finite().min(0).nullable(),
});

export type BrainReorderRuleArgs = z.infer<typeof brainReorderRuleArgsSchema>;

export const brainCalculationRuleTraceSchema = z.object({
  rule: z.string(),
  matched: z.boolean(),
  inputs: z.record(z.string(), z.unknown()).optional(),
  output: z.string().nullable().optional(),
});

export type BrainCalculationRuleTrace = z.infer<
  typeof brainCalculationRuleTraceSchema
>;

export const brainReorderRuleCalculationSchema = z.object({
  rule_version: z.string(),
  demand_per_day: z.number().finite(),
  sigma_daily: z.number().finite().nullable(),
  lead_time_days: z.number().int().min(0),
  lead_time_source: z.enum(['configured', 'supplier']),
  service_level_z: z.number().finite(),
  safety_stock: z.number().finite(),
  safety_stock_method: z.enum(['sigma', 'days_of_mean_demand']),
  order_cycle_days: z.number().int().min(0),
  pack_multiple: z.number().finite().min(0),
  available: z.number().finite(),
  current_reorder_point: z.number().finite().nullable(),
  reorder_point: z.number().finite(),
  reorder_quantity: z.number().finite(),
  change_ratio: z.number().finite().nullable(),
  min_change_ratio: z.number().finite(),
  rules: z.array(brainCalculationRuleTraceSchema).optional(),
});

export type BrainReorderRuleCalculation = z.infer<
  typeof brainReorderRuleCalculationSchema
>;

export const brainPurchaseOrderCalculationSchema = z.object({
  rule_version: z.string(),
  forecast_demand: z.number().finite(),
  lead_time_days: z.number().int().min(0),
  review_period_days: z.number().int().min(0),
  safety_stock: z.number().finite(),
  target: z.number().finite(),
  available: z.number().finite(),
  open_po_qty: z.number().finite(),
  raw_quantity: z.number().finite(),
  pack_multiple: z.number().finite().min(0),
  cap_applied: z.boolean(),
});

export type BrainPurchaseOrderCalculation = z.infer<
  typeof brainPurchaseOrderCalculationSchema
>;

export const BRAIN_RECOMMENDATION_STATUSES = [
  'active',
  'dismissed',
  'superseded',
  'expired',
] as const;

export type BrainRecommendationStatus =
  (typeof BRAIN_RECOMMENDATION_STATUSES)[number];

const recommendationBaseFields = {
  id: uuidSchema,
  status: z.enum(BRAIN_RECOMMENDATION_STATUSES),
  product_id: uuidSchema,
  branch_id: uuidSchema,
  generated_at: isoUtcDatetimeSchema,
  expires_at: isoUtcDatetimeSchema,
};

export const brainUpsertReorderRuleRecommendationSchema = z.object({
  ...recommendationBaseFields,
  recommendation_type: z.literal('upsert_reorder_rule'),
  supplier_id: z.null(),
  suggested_quantity: z.null(),
  reorder_rule: brainReorderRuleArgsSchema,
  calculation: brainReorderRuleCalculationSchema.nullable(),
});

export type BrainUpsertReorderRuleRecommendation = z.infer<
  typeof brainUpsertReorderRuleRecommendationSchema
>;

export const brainCreatePurchaseOrderRecommendationSchema = z.object({
  ...recommendationBaseFields,
  recommendation_type: z.literal('create_purchase_order'),
  supplier_id: uuidSchema,
  suggested_quantity: z.number().finite().positive(),
  reorder_rule: z.null(),
  calculation: brainPurchaseOrderCalculationSchema.nullable(),
});

export type BrainCreatePurchaseOrderRecommendation = z.infer<
  typeof brainCreatePurchaseOrderRecommendationSchema
>;

export const brainReviewAnomalyRecommendationSchema = z.object({
  ...recommendationBaseFields,
  recommendation_type: z.literal('review_anomaly'),
  supplier_id: uuidSchema.nullable(),
  suggested_quantity: z.number().finite().positive().nullable(),
  reorder_rule: z.null(),
  calculation: z.record(z.string(), z.unknown()).nullable(),
});

export type BrainReviewAnomalyRecommendation = z.infer<
  typeof brainReviewAnomalyRecommendationSchema
>;

export const brainRecommendationSchema = z.discriminatedUnion(
  'recommendation_type',
  [
    brainUpsertReorderRuleRecommendationSchema,
    brainCreatePurchaseOrderRecommendationSchema,
    brainReviewAnomalyRecommendationSchema,
  ]
);

export type BrainRecommendation = z.infer<typeof brainRecommendationSchema>;

export const brainRecommendationListSchema = z.object({
  items: z.array(brainRecommendationSchema),
});

export type BrainRecommendationList = z.infer<
  typeof brainRecommendationListSchema
>;

export const BRAIN_INSIGHT_TYPES = ['stockout_risk', 'unusual_demand'] as const;
export type BrainInsightType = (typeof BRAIN_INSIGHT_TYPES)[number];

export const BRAIN_INSIGHT_SEVERITIES = ['low', 'medium', 'high'] as const;
export type BrainInsightSeverity = (typeof BRAIN_INSIGHT_SEVERITIES)[number];

export const brainInsightSchema = z.object({
  id: uuidSchema,
  insight_type: z.enum(BRAIN_INSIGHT_TYPES),
  entity_type: z.literal('product'),
  entity_id: uuidSchema,
  branch_id: uuidSchema,
  severity: z.enum(BRAIN_INSIGHT_SEVERITIES),
  confidence: z.number().finite().min(0).max(1),
  generated_at: isoUtcDatetimeSchema,
  data_as_of: isoUtcDatetimeSchema,
  freshness: z.enum(['fresh', 'stale']),
  metrics: z.object({
    available: z.number().finite().nullable(),
    demand_per_day: z.number().finite().nullable(),
    days_of_cover: z.number().finite().nullable(),
    lead_time_days: z.number().int().nullable(),
  }),
  factors: z
    .array(
      z.object({
        code: z.string().min(1),
        text: z.string(),
      })
    )
    .max(50),
  explanation: z.object({
    text: z.string().max(2000),
    source: z.enum(['template', 'llm']),
  }),
  recommendation: brainRecommendationSchema.nullable(),
  unavailable_reasons: z.array(z.string()),
  sources: z.object({
    rule_version: z.string(),
    forecast_id: uuidSchema.nullable(),
    model_version: z.string().nullable(),
    anomaly_event_id: uuidSchema.nullable(),
  }),
});

export type BrainInsight = z.infer<typeof brainInsightSchema>;

export const brainInsightListSchema = z.object({
  items: z.array(brainInsightSchema),
});

export type BrainInsightList = z.infer<typeof brainInsightListSchema>;

export const BRAIN_PROPOSAL_STATUSES = [
  'pending',
  'approved',
  'rejected',
  'expired',
  'cancelled',
  'executing',
  'succeeded',
  'failed',
] as const;

export type BrainProposalStatus = (typeof BRAIN_PROPOSAL_STATUSES)[number];

const proposalBaseFields = {
  id: uuidSchema,
  tool_version: z.literal('1.0'),
  arguments_sha256: z.string().regex(BRAIN_SHA256_REGEX),
  proposed_by: z.enum(['rules', 'agent']),
  reason: z.string().min(1).max(1000),
  recommendation_id: uuidSchema.nullable(),
  risk_assessment_id: uuidSchema.nullable(),
  idempotency_key: uuidSchema,
  status: z.enum(BRAIN_PROPOSAL_STATUSES),
  created_at: isoUtcDatetimeSchema,
  expires_at: isoUtcDatetimeSchema,
};

export const brainUpsertReorderRuleProposalSchema = z.object({
  ...proposalBaseFields,
  tool_name: z.literal('upsert_reorder_rule'),
  arguments: brainReorderRuleArgsSchema,
});

export type BrainUpsertReorderRuleProposal = z.infer<
  typeof brainUpsertReorderRuleProposalSchema
>;

export const brainCreatePurchaseOrderProposalSchema = z.object({
  ...proposalBaseFields,
  tool_name: z.literal('create_purchase_order'),
  arguments: z.object({
    supplier_id: uuidSchema,
    lines: z.array(z.record(z.string(), z.unknown())).min(1),
  }),
});

export type BrainCreatePurchaseOrderProposal = z.infer<
  typeof brainCreatePurchaseOrderProposalSchema
>;

export const brainActionProposalSchema = z.discriminatedUnion('tool_name', [
  brainUpsertReorderRuleProposalSchema,
  brainCreatePurchaseOrderProposalSchema,
]);

export type BrainActionProposal = z.infer<typeof brainActionProposalSchema>;

export const brainProposalListSchema = z.object({
  items: z.array(brainActionProposalSchema),
});

export type BrainProposalList = z.infer<typeof brainProposalListSchema>;

export const BRAIN_REJECTION_REASON_CODES = [
  'too_much',
  'wrong_supplier',
  'not_needed',
  'stock_arriving',
  'other',
] as const;

export type BrainRejectionReasonCode =
  (typeof BRAIN_REJECTION_REASON_CODES)[number];

export const brainApprovalRequestSchema = z.strictObject({
  decision: z.enum(['approved', 'rejected']),
  seen_arguments_sha256: z.string().regex(BRAIN_SHA256_REGEX),
  reason_code: z.enum(BRAIN_REJECTION_REASON_CODES).optional(),
});

export type BrainApprovalRequest = z.infer<typeof brainApprovalRequestSchema>;

export const BRAIN_ACTION_OUTCOMES = [
  'succeeded',
  'failed',
  'uncertain',
] as const;

export type BrainActionOutcome = (typeof BRAIN_ACTION_OUTCOMES)[number];

export const brainActionResultSchema = z.object({
  proposal_id: uuidSchema,
  attempt_no: z.number().int().min(1),
  outcome: z.enum(BRAIN_ACTION_OUTCOMES),
  purchase_order_id: z.string().nullable(),
  error_code: z.string().nullable(),
  completed_at: isoUtcDatetimeSchema,
});

export type BrainActionResult = z.infer<typeof brainActionResultSchema>;

export const BRAIN_JOB_STATUSES = [
  'idle',
  'running',
  'succeeded',
  'failed',
] as const;

export type BrainJobStatusValue = (typeof BRAIN_JOB_STATUSES)[number];

export const brainJobStatusSchema = z.object({
  job: z.string().min(1),
  last_status: z.enum(BRAIN_JOB_STATUSES),
  last_started_at: isoUtcDatetimeSchema.nullable(),
  last_finished_at: isoUtcDatetimeSchema.nullable(),
  last_error_code: z.string().nullable(),
  consecutive_failures: z.number().int().min(0),
});

export type BrainJobStatus = z.infer<typeof brainJobStatusSchema>;

export const brainJobStatusListSchema = z.object({
  items: z.array(brainJobStatusSchema),
});

export type BrainJobStatusList = z.infer<typeof brainJobStatusListSchema>;

export interface BrainInsightsQueryParams {
  readonly entity_type?: 'product';
  readonly entity_id?: string;
  readonly severity?: BrainInsightSeverity;
  readonly branch_id?: string;
}

export interface BrainRecommendationsQueryParams {
  readonly status?: BrainRecommendationStatus;
  readonly product_id?: string;
  readonly branch_id?: string;
  readonly limit?: number;
}

export interface BrainProposalsQueryParams {
  readonly status?: BrainProposalStatus;
  readonly limit?: number;
}

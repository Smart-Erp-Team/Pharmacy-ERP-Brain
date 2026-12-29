/**
 * Pharmacy ERP — Live Brain Service MSW Handlers
 *
 * Verbatim mock handlers for all 9 live `apps/brain/` endpoints mounted under
 * `*\/brain/api/v1/brain/*`. Uses real `MOCK_BRANCH_IDS` and `MOCK_PRODUCT_IDS`
 * so catalog and branch lookups always resolve in dev and tests.
 *
 * Matches `productHandlers` / `inventoryHandlers` by NOT rejecting missing
 * Authorization headers by default (401 scenarios override via `server.use`).
 */

import { http, HttpResponse } from 'msw';
import {
  brainApprovalRequestSchema,
  type BrainActionProposal,
  type BrainActionResult,
  type BrainErrorCode,
  type BrainErrorDetail,
  type BrainErrorEnvelope,
  type BrainForecast,
  type BrainHealth,
  type BrainInsight,
  type BrainJobStatus,
  type BrainRecommendation,
  type BrainUpsertReorderRuleProposal,
  type BrainUpsertReorderRuleRecommendation,
} from '../lib/api/brainSchemas';
import { MOCK_BRANCH_IDS } from './branchHandlers';
import { MOCK_PRODUCT_IDS } from './productHandlers';

export const MOCK_BRAIN_IDS = {
  FORECAST_AUGMENTIN_DT: 'b1000000-0000-4000-8000-000000000001',
  FORECAST_PANADOL_DT: 'b1000000-0000-4000-8000-000000000002',
  FORECAST_AUGMENTIN_ALX: 'b1000000-0000-4000-8000-000000000003',
  INSIGHT_PANADOL_DT: 'b2000000-0000-4000-8000-000000000001',
  INSIGHT_AUGMENTIN_DT: 'b2000000-0000-4000-8000-000000000002',
  INSIGHT_VITAMIN_ALX: 'b2000000-0000-4000-8000-000000000003',
  REC_PANADOL_DT: 'b3000000-0000-4000-8000-000000000001',
  REC_AUGMENTIN_DT: 'b3000000-0000-4000-8000-000000000002',
  PROPOSAL_PANADOL_DT: 'b4000000-0000-4000-8000-000000000001',
  PROPOSAL_AUGMENTIN_DT_FAILED: 'b4000000-0000-4000-8000-000000000002',
} as const;

export const MOCK_BRAIN_PROPOSAL_HASHES = {
  PANADOL_DT:
    'a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90',
  AUGMENTIN_DT:
    'f0e1d2c3b4a5968778695a4b3c2d1e0ff0e1d2c3b4a5968778695a4b3c2d1e0f',
} as const;

const SEVERITY_RANK: Readonly<Record<BrainInsight['severity'], number>> = {
  high: 0,
  medium: 1,
  low: 2,
};

function createBrainErrorEnvelope(
  code: BrainErrorCode,
  message: string,
  details: readonly BrainErrorDetail[] = [],
  traceId = '4bf92f3577b34da6a3ce929d0e0e4736'
): BrainErrorEnvelope {
  return {
    error: {
      code,
      message,
      details: details.map((d) => ({ ...d })),
      trace_id: traceId,
    },
  };
}

function isoHoursFromNow(hours: number): string {
  return new Date(Date.now() + hours * 60 * 60 * 1000).toISOString();
}

function isoDateOffset(daysOffset: number): string {
  const date = new Date(Date.now() + daysOffset * 24 * 60 * 60 * 1000);
  return date.toISOString().slice(0, 10);
}

function buildInitialForecasts(): BrainForecast[] {
  const originDate = isoDateOffset(0);
  const generatedAt = isoHoursFromNow(-2);

  return [
    {
      forecast_id: MOCK_BRAIN_IDS.FORECAST_AUGMENTIN_DT,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      model_version: 'lgbm-global-2026-12-01',
      feature_set_version: 2,
      origin_date: originDate,
      generated_at: generatedAt,
      horizon_days: 7,
      forecast_confidence: 'high',
      cold_start: false,
      quality_flags: [],
      points: [1, 2, 3, 4, 5, 6, 7].map((offset) => ({
        target_date: isoDateOffset(offset),
        predicted_demand: 24 + (offset % 3) * 2,
        confidence_low: 18 + (offset % 3),
        confidence_high: 31 + (offset % 3) * 2,
      })),
    },
    {
      forecast_id: MOCK_BRAIN_IDS.FORECAST_PANADOL_DT,
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      model_version: 'seasonal-naive-2026-12-01',
      feature_set_version: null,
      origin_date: originDate,
      generated_at: generatedAt,
      horizon_days: 7,
      forecast_confidence: 'medium',
      cold_start: true,
      quality_flags: ['cold_start'],
      points: [1, 2, 3, 4, 5, 6, 7].map((offset) => ({
        target_date: isoDateOffset(offset),
        predicted_demand: 14 + (offset % 2) * 3,
        confidence_low: 10 + (offset % 2) * 2,
        confidence_high: 20 + (offset % 2) * 3,
      })),
    },
    {
      forecast_id: MOCK_BRAIN_IDS.FORECAST_AUGMENTIN_ALX,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      model_version: 'lgbm-global-2026-12-01',
      feature_set_version: 2,
      origin_date: originDate,
      generated_at: generatedAt,
      horizon_days: 7,
      forecast_confidence: 'medium',
      cold_start: false,
      quality_flags: ['censored_by_stockout'],
      points: [1, 2, 3, 4, 5, 6, 7].map((offset) => ({
        target_date: isoDateOffset(offset),
        predicted_demand: 16 + (offset % 3),
        confidence_low: 11 + (offset % 2),
        confidence_high: 22 + (offset % 3),
      })),
    },
  ];
}

function buildInitialRecommendations(): BrainUpsertReorderRuleRecommendation[] {
  const generatedAt = isoHoursFromNow(-1);
  const expiresAt = isoHoursFromNow(23);

  return [
    {
      id: MOCK_BRAIN_IDS.REC_PANADOL_DT,
      recommendation_type: 'upsert_reorder_rule',
      status: 'active',
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      supplier_id: null,
      suggested_quantity: null,
      reorder_rule: {
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
        reorder_point_base: 72,
        reorder_quantity_base: 168,
        max_quantity_base: null,
      },
      calculation: {
        rule_version: 'recommendation-rules@1.1.0',
        demand_per_day: 14,
        sigma_daily: 3.2,
        lead_time_days: 3,
        lead_time_source: 'configured',
        service_level_z: 1.65,
        safety_stock: 30,
        safety_stock_method: 'sigma',
        order_cycle_days: 12,
        pack_multiple: 24,
        available: 35,
        current_reorder_point: 40,
        reorder_point: 72,
        reorder_quantity: 168,
        change_ratio: 0.8,
        min_change_ratio: 0.1,
      },
      generated_at: generatedAt,
      expires_at: expiresAt,
    },
    {
      id: MOCK_BRAIN_IDS.REC_AUGMENTIN_DT,
      recommendation_type: 'upsert_reorder_rule',
      status: 'active',
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      supplier_id: null,
      suggested_quantity: null,
      reorder_rule: {
        branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
        product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
        reorder_point_base: 144,
        reorder_quantity_base: 170,
        max_quantity_base: 420,
      },
      calculation: {
        rule_version: 'recommendation-rules@1.1.0',
        demand_per_day: 24,
        sigma_daily: null,
        lead_time_days: 5,
        lead_time_source: 'configured',
        service_level_z: 1.65,
        safety_stock: 24,
        safety_stock_method: 'days_of_mean_demand',
        order_cycle_days: 7,
        pack_multiple: 14,
        available: 56,
        current_reorder_point: 84,
        reorder_point: 144,
        reorder_quantity: 170,
        change_ratio: 0.71,
        min_change_ratio: 0.1,
      },
      generated_at: generatedAt,
      expires_at: expiresAt,
    },
  ];
}

function buildInitialInsights(
  recommendations: readonly BrainUpsertReorderRuleRecommendation[]
): BrainInsight[] {
  const generatedAt = isoHoursFromNow(-1);
  const dataAsOf = isoHoursFromNow(-1.25);
  const panadolRec =
    recommendations.find((rec) => rec.id === MOCK_BRAIN_IDS.REC_PANADOL_DT) ??
    null;
  const augmentinRec =
    recommendations.find((rec) => rec.id === MOCK_BRAIN_IDS.REC_AUGMENTIN_DT) ??
    null;

  return [
    {
      id: MOCK_BRAIN_IDS.INSIGHT_PANADOL_DT,
      insight_type: 'stockout_risk',
      entity_type: 'product',
      entity_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      severity: 'high',
      confidence: 0.84,
      generated_at: generatedAt,
      data_as_of: dataAsOf,
      freshness: 'fresh',
      metrics: {
        available: 35,
        demand_per_day: 14,
        days_of_cover: 2.5,
        lead_time_days: 3,
      },
      factors: [
        {
          code: 'cover_below_lead_time',
          text: '2.5 days of stock left; the supplier needs 3 days.',
        },
      ],
      explanation: {
        text: 'Panadol Extra will likely run out in about 2.5 days, before a new order could arrive.',
        source: 'template',
      },
      recommendation: panadolRec,
      unavailable_reasons: [],
      sources: {
        rule_version: 'risk-rules-v1',
        forecast_id: MOCK_BRAIN_IDS.FORECAST_PANADOL_DT,
        model_version: 'seasonal-naive-2026-12-01',
        anomaly_event_id: null,
      },
    },
    {
      id: MOCK_BRAIN_IDS.INSIGHT_AUGMENTIN_DT,
      insight_type: 'stockout_risk',
      entity_type: 'product',
      entity_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      severity: 'high',
      confidence: 0.88,
      generated_at: generatedAt,
      data_as_of: dataAsOf,
      freshness: 'fresh',
      metrics: {
        available: 56,
        demand_per_day: 24,
        days_of_cover: 2.33,
        lead_time_days: 5,
      },
      factors: [
        {
          code: 'cover_below_lead_time',
          text: '2.3 days of stock left; the supplier needs 5 days.',
        },
      ],
      explanation: {
        text: 'Augmentin 1g will likely run out in about 2 days, before a new order could arrive.',
        source: 'template',
      },
      recommendation: augmentinRec,
      unavailable_reasons: [],
      sources: {
        rule_version: 'risk-rules-v1',
        forecast_id: MOCK_BRAIN_IDS.FORECAST_AUGMENTIN_DT,
        model_version: 'lgbm-global-2026-12-01',
        anomaly_event_id: null,
      },
    },
    {
      id: MOCK_BRAIN_IDS.INSIGHT_VITAMIN_ALX,
      insight_type: 'unusual_demand',
      entity_type: 'product',
      entity_id: MOCK_PRODUCT_IDS.VITAMIN_D3,
      branch_id: MOCK_BRANCH_IDS.ALEXANDRIA,
      severity: 'medium',
      confidence: 0.72,
      generated_at: generatedAt,
      data_as_of: dataAsOf,
      freshness: 'fresh',
      metrics: {
        available: null,
        demand_per_day: null,
        days_of_cover: null,
        lead_time_days: null,
      },
      factors: [],
      explanation: {
        text: 'High unusual demand.',
        source: 'template',
      },
      recommendation: null,
      unavailable_reasons: [],
      sources: {
        rule_version: 'risk-rules-v1',
        forecast_id: null,
        model_version: null,
        anomaly_event_id: 'b5000000-0000-4000-8000-000000000001',
      },
    },
  ];
}

function buildInitialProposals(): BrainActionProposal[] {
  const createdAt = isoHoursFromNow(-2);
  const expiresAt = isoHoursFromNow(22);

  const panadolPending: BrainUpsertReorderRuleProposal = {
    id: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
    tool_name: 'upsert_reorder_rule',
    tool_version: '1.0',
    arguments: {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.PANADOL_EXTRA,
      reorder_point_base: 72,
      reorder_quantity_base: 168,
      max_quantity_base: null,
    },
    arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.PANADOL_DT,
    proposed_by: 'rules',
    reason:
      'Raise the reorder point for Panadol Extra from 40 to 72 based on 14 units/day average demand and a 3-day lead time.',
    recommendation_id: MOCK_BRAIN_IDS.REC_PANADOL_DT,
    risk_assessment_id: MOCK_BRAIN_IDS.INSIGHT_PANADOL_DT,
    idempotency_key: MOCK_BRAIN_IDS.PROPOSAL_PANADOL_DT,
    status: 'pending',
    created_at: createdAt,
    expires_at: expiresAt,
  };

  const augmentinFailed: BrainUpsertReorderRuleProposal = {
    id: MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED,
    tool_name: 'upsert_reorder_rule',
    tool_version: '1.0',
    arguments: {
      branch_id: MOCK_BRANCH_IDS.DOWNTOWN,
      product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
      reorder_point_base: 144,
      reorder_quantity_base: 170,
      max_quantity_base: 420,
    },
    arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.AUGMENTIN_DT,
    proposed_by: 'rules',
    reason:
      'Raise the reorder point for Augmentin 1g from 84 to 144 based on 24 units/day demand over a 5-day lead time.',
    recommendation_id: MOCK_BRAIN_IDS.REC_AUGMENTIN_DT,
    risk_assessment_id: MOCK_BRAIN_IDS.INSIGHT_AUGMENTIN_DT,
    idempotency_key: MOCK_BRAIN_IDS.PROPOSAL_AUGMENTIN_DT_FAILED,
    status: 'failed',
    created_at: isoHoursFromNow(-28),
    expires_at: isoHoursFromNow(-4),
  };

  return [panadolPending, augmentinFailed];
}

function buildInitialJobs(): BrainJobStatus[] {
  return [
    {
      job: 'sales_poll',
      last_status: 'succeeded',
      last_started_at: isoHoursFromNow(-0.5),
      last_finished_at: isoHoursFromNow(-0.49),
      last_error_code: null,
      consecutive_failures: 0,
    },
    {
      job: 'intel_window',
      last_status: 'succeeded',
      last_started_at: isoHoursFromNow(-1),
      last_finished_at: isoHoursFromNow(-0.98),
      last_error_code: null,
      consecutive_failures: 0,
    },
    {
      job: 'forecast_inference',
      last_status: 'succeeded',
      last_started_at: isoHoursFromNow(-2),
      last_finished_at: isoHoursFromNow(-1.95),
      last_error_code: null,
      consecutive_failures: 0,
    },
    {
      job: 'end_of_day',
      last_status: 'succeeded',
      last_started_at: isoHoursFromNow(-8),
      last_finished_at: isoHoursFromNow(-7.96),
      last_error_code: null,
      consecutive_failures: 0,
    },
  ];
}

function buildInitialHealth(): BrainHealth {
  return {
    status: 'ok',
    version: '0.1.0',
    contract_version: '1.4',
    checks: {
      database: 'ok',
      canonical: 'unknown',
      llm: 'disabled',
    },
  };
}

let mockHealth: BrainHealth = buildInitialHealth();
let mockForecasts: BrainForecast[] = buildInitialForecasts();
let mockRecommendations: BrainRecommendation[] = buildInitialRecommendations();
let mockInsights: BrainInsight[] = buildInitialInsights(
  buildInitialRecommendations()
);
let mockProposals: BrainActionProposal[] = buildInitialProposals();
let mockJobs: BrainJobStatus[] = buildInitialJobs();
let proposalSequence = 10;

export function resetMockBrainState(): void {
  const recs = buildInitialRecommendations();
  mockHealth = buildInitialHealth();
  mockForecasts = buildInitialForecasts();
  mockRecommendations = [...recs];
  mockInsights = buildInitialInsights(recs);
  mockProposals = buildInitialProposals();
  mockJobs = buildInitialJobs();
  proposalSequence = 10;
}

function parsePositiveLimit(
  raw: string | null,
  defaultLimit: number,
  maxLimit = 200
): number | null {
  if (raw === null || raw.trim().length === 0) {
    return defaultLimit;
  }
  if (!/^\d+$/.test(raw.trim())) {
    return null;
  }
  const parsed = Number.parseInt(raw.trim(), 10);
  if (parsed < 1 || parsed > maxLimit) {
    return null;
  }
  return parsed;
}

function generateDeterministicProposalId(): string {
  proposalSequence += 1;
  return `b4000000-0000-4000-8000-${String(proposalSequence).padStart(12, '0')}`;
}

export const brainHandlers = [
  // 1. GET /brain/api/v1/brain/health
  http.get('*/brain/api/v1/brain/health', () => {
    return HttpResponse.json(mockHealth, {
      status: mockHealth.status === 'down' ? 503 : 200,
    });
  }),

  // 2. GET /brain/api/v1/brain/forecasts/:productId
  http.get(
    '*/brain/api/v1/brain/forecasts/:productId',
    ({ params, request }) => {
      const productId = String(params.productId ?? '').trim();
      const url = new URL(request.url);
      const branchId = url.searchParams.get('branch_id')?.trim() ?? '';

      if (!branchId) {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'VALIDATION_ERROR',
            'branch_id query parameter is required.',
            [{ field: 'branch_id', issue: 'missing_required_query_param' }]
          ),
          { status: 400 }
        );
      }

      const match = mockForecasts.find(
        (forecast) =>
          forecast.product_id === productId && forecast.branch_id === branchId
      );

      if (!match) {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'NOT_FOUND',
            'No validated forecast is available for this product and branch.',
            [{ issue: 'forecast_not_found' }]
          ),
          { status: 404 }
        );
      }

      return HttpResponse.json(match, { status: 200 });
    }
  ),

  // 3. GET /brain/api/v1/brain/insights
  http.get('*/brain/api/v1/brain/insights', ({ request }) => {
    const url = new URL(request.url);
    const entityType = url.searchParams.get('entity_type');
    const entityId = url.searchParams.get('entity_id');
    const severity = url.searchParams.get('severity');
    const branchId = url.searchParams.get('branch_id');

    const filtered = mockInsights
      .filter((item) => {
        if (entityType && item.entity_type !== entityType) return false;
        if (entityId && item.entity_id !== entityId) return false;
        if (severity && item.severity !== severity) return false;
        if (branchId && item.branch_id !== branchId) return false;
        return true;
      })
      .sort((a, b) => {
        const rankDiff = SEVERITY_RANK[a.severity] - SEVERITY_RANK[b.severity];
        if (rankDiff !== 0) return rankDiff;
        const coverA = a.metrics.days_of_cover ?? Number.POSITIVE_INFINITY;
        const coverB = b.metrics.days_of_cover ?? Number.POSITIVE_INFINITY;
        return coverA - coverB;
      })
      .slice(0, 500);

    return HttpResponse.json({ items: filtered }, { status: 200 });
  }),

  // 4. GET /brain/api/v1/brain/recommendations
  http.get('*/brain/api/v1/brain/recommendations', ({ request }) => {
    const url = new URL(request.url);
    const status = url.searchParams.get('status') ?? 'active';
    const productId = url.searchParams.get('product_id');
    const branchId = url.searchParams.get('branch_id');
    const limit = parsePositiveLimit(url.searchParams.get('limit'), 50);

    if (limit === null) {
      return HttpResponse.json(
        createBrainErrorEnvelope(
          'VALIDATION_ERROR',
          'limit must be an integer between 1 and 200.',
          [{ field: 'limit', issue: 'out_of_range' }]
        ),
        { status: 400 }
      );
    }

    const filtered = mockRecommendations
      .filter((item) => {
        if (status && item.status !== status) return false;
        if (productId && item.product_id !== productId) return false;
        if (branchId && item.branch_id !== branchId) return false;
        return true;
      })
      .slice(0, limit);

    return HttpResponse.json({ items: filtered }, { status: 200 });
  }),

  // 5. POST /brain/api/v1/brain/recommendations/:recommendationId/proposal
  http.post(
    '*/brain/api/v1/brain/recommendations/:recommendationId/proposal',
    ({ params }) => {
      const recommendationId = String(params.recommendationId ?? '').trim();
      const recommendation = mockRecommendations.find(
        (item) => item.id === recommendationId
      );

      if (!recommendation) {
        return HttpResponse.json(
          createBrainErrorEnvelope('NOT_FOUND', 'Recommendation not found.', [
            { issue: 'recommendation_not_found' },
          ]),
          { status: 404 }
        );
      }

      if (recommendation.status !== 'active') {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'CONFLICT',
            'Recommendation is no longer active.',
            [{ issue: 'RECOMMENDATION_NOT_ACTIVE' }]
          ),
          { status: 409 }
        );
      }

      if (recommendation.recommendation_type !== 'upsert_reorder_rule') {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'VALIDATION_ERROR',
            'Requested tool is not available in live Brain.',
            [{ issue: 'TOOL_NOT_AVAILABLE' }]
          ),
          { status: 422 }
        );
      }

      // Live `_live_proposal()` matches ONLY pending, approved, or executing.
      const existingLive = mockProposals.find(
        (proposal) =>
          proposal.recommendation_id === recommendation.id &&
          (proposal.status === 'pending' ||
            proposal.status === 'approved' ||
            proposal.status === 'executing')
      );

      if (existingLive) {
        return HttpResponse.json(existingLive, { status: 200 });
      }

      const newId = generateDeterministicProposalId();
      const created: BrainUpsertReorderRuleProposal = {
        id: newId,
        tool_name: 'upsert_reorder_rule',
        tool_version: '1.0',
        arguments: { ...recommendation.reorder_rule },
        arguments_sha256: MOCK_BRAIN_PROPOSAL_HASHES.AUGMENTIN_DT,
        proposed_by: 'rules',
        reason: `Suggested reorder rule update: reorder point ${recommendation.reorder_rule.reorder_point_base}, reorder quantity ${recommendation.reorder_rule.reorder_quantity_base}.`,
        recommendation_id: recommendation.id,
        risk_assessment_id: null,
        idempotency_key: newId,
        status: 'pending',
        created_at: new Date().toISOString(),
        expires_at: isoHoursFromNow(24),
      };

      mockProposals = [created, ...mockProposals];
      return HttpResponse.json(created, { status: 201 });
    }
  ),

  // 6. GET /brain/api/v1/brain/proposals (no server-side branch_id param)
  http.get('*/brain/api/v1/brain/proposals', ({ request }) => {
    const url = new URL(request.url);
    const status = url.searchParams.get('status') ?? 'pending';
    const limit = parsePositiveLimit(url.searchParams.get('limit'), 50);

    if (limit === null) {
      return HttpResponse.json(
        createBrainErrorEnvelope(
          'VALIDATION_ERROR',
          'limit must be an integer between 1 and 200.',
          [{ field: 'limit', issue: 'out_of_range' }]
        ),
        { status: 400 }
      );
    }

    const filtered = mockProposals
      .filter((proposal) => proposal.status === status)
      .slice(0, limit);

    return HttpResponse.json({ items: filtered }, { status: 200 });
  }),

  // 7. GET /brain/api/v1/brain/proposals/:proposalId
  http.get('*/brain/api/v1/brain/proposals/:proposalId', ({ params }) => {
    const proposalId = String(params.proposalId ?? '').trim();
    const proposal = mockProposals.find((item) => item.id === proposalId);

    if (!proposal) {
      return HttpResponse.json(
        createBrainErrorEnvelope('NOT_FOUND', 'Proposal not found.', [
          { issue: 'proposal_not_found' },
        ]),
        { status: 404 }
      );
    }

    return HttpResponse.json(proposal, { status: 200 });
  }),

  // 8. POST /brain/api/v1/brain/proposals/:proposalId/decision
  http.post(
    '*/brain/api/v1/brain/proposals/:proposalId/decision',
    async ({ params, request }) => {
      const proposalId = String(params.proposalId ?? '').trim();
      const rawBody: unknown = await request.json().catch(() => null);
      const parsedBody = brainApprovalRequestSchema.safeParse(rawBody);

      if (!parsedBody.success) {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'VALIDATION_ERROR',
            'Approval decision payload failed validation.',
            [{ issue: 'invalid_decision_payload' }]
          ),
          { status: 400 }
        );
      }

      const proposalIndex = mockProposals.findIndex(
        (item) => item.id === proposalId
      );
      const proposal = proposalIndex >= 0 ? mockProposals[proposalIndex] : null;

      if (!proposal) {
        return HttpResponse.json(
          createBrainErrorEnvelope('NOT_FOUND', 'Proposal not found.', [
            { issue: 'proposal_not_found' },
          ]),
          { status: 404 }
        );
      }

      if (parsedBody.data.seen_arguments_sha256 !== proposal.arguments_sha256) {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'CONFLICT',
            'Proposal arguments hash mismatch.',
            [{ issue: 'HASH_MISMATCH' }]
          ),
          { status: 409 }
        );
      }

      const isExpired = Date.parse(proposal.expires_at) <= Date.now();

      if (parsedBody.data.decision === 'rejected') {
        if (proposal.status !== 'pending') {
          return HttpResponse.json(
            createBrainErrorEnvelope(
              'CONFLICT',
              'Proposal has already been decided.',
              [{ issue: 'ALREADY_DECIDED' }]
            ),
            { status: 409 }
          );
        }
        if (isExpired) {
          return HttpResponse.json(
            createBrainErrorEnvelope('CONFLICT', 'Proposal has expired.', [
              { issue: 'PROPOSAL_EXPIRED' },
            ]),
            { status: 409 }
          );
        }

        mockProposals = mockProposals.map((item) =>
          item.id === proposal.id ? { ...item, status: 'rejected' } : item
        );
        return new HttpResponse(null, { status: 204 });
      }

      if (proposal.status === 'executing') {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'CONFLICT',
            'Proposal execution is already in progress.',
            [{ issue: 'EXECUTION_IN_PROGRESS' }]
          ),
          { status: 409 }
        );
      }

      if (proposal.status === 'pending' && isExpired) {
        return HttpResponse.json(
          createBrainErrorEnvelope('CONFLICT', 'Proposal has expired.', [
            { issue: 'PROPOSAL_EXPIRED' },
          ]),
          { status: 409 }
        );
      }

      if (proposal.status !== 'pending' && proposal.status !== 'failed') {
        return HttpResponse.json(
          createBrainErrorEnvelope(
            'CONFLICT',
            'Proposal has already been decided.',
            [{ issue: 'ALREADY_DECIDED' }]
          ),
          { status: 409 }
        );
      }

      const attemptNo = proposal.status === 'failed' ? 2 : 1;
      mockProposals = mockProposals.map((item) =>
        item.id === proposal.id ? { ...item, status: 'succeeded' } : item
      );

      const result: BrainActionResult = {
        proposal_id: proposal.id,
        attempt_no: attemptNo,
        outcome: 'succeeded',
        purchase_order_id: null,
        error_code: null,
        completed_at: new Date().toISOString(),
      };

      return HttpResponse.json(result, { status: 200 });
    }
  ),

  // 9. GET /brain/api/v1/brain/admin/jobs
  http.get('*/brain/api/v1/brain/admin/jobs', () => {
    return HttpResponse.json({ items: mockJobs }, { status: 200 });
  }),
];

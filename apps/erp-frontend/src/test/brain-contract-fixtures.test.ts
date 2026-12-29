import { describe, expect, it } from 'vitest';

import {
  brainActionProposalSchema,
  brainActionResultSchema,
  brainApprovalRequestSchema,
  brainErrorEnvelopeSchema,
  brainForecastSchema,
  brainHealthSchema,
  brainInsightListSchema,
  brainJobStatusListSchema,
  brainProposalListSchema,
  brainRecommendationListSchema,
  brainRecommendationSchema,
} from '../lib/api/brainSchemas';

import validHealthDegraded from '@contracts/ai-output/fixtures/valid/brain/health/degraded_llm_down.json';
import validForecastAmoxicillin from '@contracts/ai-output/fixtures/valid/brain/forecast/amoxicillin_3d.json';
import validForecastSeasonalNaive from '@contracts/ai-output/fixtures/valid/brain/forecast/seasonal_naive_no_features.json';
import validInsightsTwo from '@contracts/ai-output/fixtures/valid/brain/insight_list/two_insights.json';
import validInsightsNegativeStock from '@contracts/ai-output/fixtures/valid/brain/insight_list/negative_stock_insight.json';
import validRecOrder from '@contracts/ai-output/fixtures/valid/brain/recommendation/order_amoxicillin.json';
import validRecReorderRule from '@contracts/ai-output/fixtures/valid/brain/recommendation/reorder_rule_amoxicillin.json';
import validRecReorderRuleNegativeStock from '@contracts/ai-output/fixtures/valid/brain/recommendation/reorder_rule_negative_stock.json';
import validRecListOneActive from '@contracts/ai-output/fixtures/valid/brain/recommendation_list/one_active.json';
import validProposalPending from '@contracts/ai-output/fixtures/valid/brain/action_proposal/pending.json';
import validProposalReorderRule from '@contracts/ai-output/fixtures/valid/brain/action_proposal/pending_reorder_rule.json';
import validProposalListOnePending from '@contracts/ai-output/fixtures/valid/brain/proposal_list/one_pending.json';
import validApprovalApprove from '@contracts/ai-output/fixtures/valid/brain/approval_request/approve.json';
import validApprovalReject from '@contracts/ai-output/fixtures/valid/brain/approval_request/reject.json';
import validActionResultSucceeded from '@contracts/ai-output/fixtures/valid/brain/action_result/succeeded.json';
import validActionResultUncertain from '@contracts/ai-output/fixtures/valid/brain/action_result/uncertain.json';
import validJobStatusListTwo from '@contracts/ai-output/fixtures/valid/brain/job_status_list/two_jobs.json';
import validCommonErrorIdempotency from '@contracts/ai-output/fixtures/valid/common/error/idempotency_conflict.json';

import invalidApprovalApproverInBody from '@contracts/ai-output/fixtures/invalid/brain/approval_request/approver_in_body.json';
import invalidHealthLeaksConnectionString from '@contracts/ai-output/fixtures/invalid/brain/health/leaks_connection_string.json';
import invalidRecReorderRuleMissingRule from '@contracts/ai-output/fixtures/invalid/brain/recommendation/reorder_rule_missing_rule.json';
import invalidRecReorderRuleWithSupplier from '@contracts/ai-output/fixtures/invalid/brain/recommendation/reorder_rule_with_supplier.json';
import invalidRecOrderWithoutQuantity from '@contracts/ai-output/fixtures/invalid/brain/recommendation/order_without_quantity.json';
import invalidProposalOtherWriteTool from '@contracts/ai-output/fixtures/invalid/brain/action_proposal/other_write_tool.json';
import invalidForecastMissingBranchId from '@contracts/ai-output/fixtures/invalid/brain/forecast/missing_branch_id.json';

describe('Live Brain contract fixtures — valid documents', () => {
  it('validates health fixture (including degraded status & contract_version)', () => {
    const parsed = brainHealthSchema.safeParse(validHealthDegraded.document);
    expect(parsed.success).toBe(true);
    if (parsed.success) {
      expect(parsed.data.status).toBe('degraded');
      expect(parsed.data.checks.llm).toBe('down');
    }
  });

  it('validates forecast fixtures (with and without feature_set_version)', () => {
    const ml = brainForecastSchema.safeParse(validForecastAmoxicillin.document);
    expect(ml.success).toBe(true);
    if (ml.success) {
      expect(ml.data.feature_set_version).toBe(1);
      expect(ml.data.points).toHaveLength(3);
    }

    const naive = brainForecastSchema.safeParse(
      validForecastSeasonalNaive.document
    );
    expect(naive.success).toBe(true);
    if (naive.success) {
      expect(naive.data.feature_set_version).toBeNull();
    }
  });

  it('validates insight list fixtures (including negative available stock)', () => {
    const two = brainInsightListSchema.safeParse(validInsightsTwo.document);
    expect(two.success).toBe(true);
    if (two.success) {
      expect(two.data.items).toHaveLength(2);
    }

    const negative = brainInsightListSchema.safeParse(
      validInsightsNegativeStock.document
    );
    expect(negative.success).toBe(true);
    if (negative.success) {
      expect(negative.data.items[0]?.metrics.available).toBe(-3);
    }
  });

  it('validates recommendation and recommendation list fixtures', () => {
    const order = brainRecommendationSchema.safeParse(validRecOrder.document);
    expect(order.success).toBe(true);
    if (order.success) {
      expect(order.data.recommendation_type).toBe('create_purchase_order');
    }

    const reorder = brainRecommendationSchema.safeParse(
      validRecReorderRule.document
    );
    expect(reorder.success).toBe(true);
    if (reorder.success) {
      expect(reorder.data.recommendation_type).toBe('upsert_reorder_rule');
      if (reorder.data.recommendation_type === 'upsert_reorder_rule') {
        expect(reorder.data.reorder_rule.reorder_point_base).toBe(144);
      }
    }

    const negativeReorder = brainRecommendationSchema.safeParse(
      validRecReorderRuleNegativeStock.document
    );
    expect(negativeReorder.success).toBe(true);
    if (
      negativeReorder.success &&
      negativeReorder.data.recommendation_type === 'upsert_reorder_rule'
    ) {
      expect(negativeReorder.data.calculation?.available).toBe(-3);
      expect(negativeReorder.data.calculation?.rules).toHaveLength(1);
    }

    const list = brainRecommendationListSchema.safeParse(
      validRecListOneActive.document
    );
    expect(list.success).toBe(true);
    if (list.success) {
      expect(list.data.items).toHaveLength(1);
    }
  });

  it('validates action proposal and proposal list fixtures with discriminated narrowing', () => {
    const poProposal = brainActionProposalSchema.safeParse(
      validProposalPending.document
    );
    expect(poProposal.success).toBe(true);
    if (poProposal.success) {
      expect(poProposal.data.tool_name).toBe('create_purchase_order');
    }

    const reorderProposal = brainActionProposalSchema.safeParse(
      validProposalReorderRule.document
    );
    expect(reorderProposal.success).toBe(true);
    if (
      reorderProposal.success &&
      reorderProposal.data.tool_name === 'upsert_reorder_rule'
    ) {
      expect(reorderProposal.data.arguments.branch_id).toBe(
        'd0000000-0000-4000-8000-0000000000b1'
      );
      expect(reorderProposal.data.arguments.reorder_point_base).toBe(144);
    }

    const proposalList = brainProposalListSchema.safeParse(
      validProposalListOnePending.document
    );
    expect(proposalList.success).toBe(true);
    if (proposalList.success) {
      expect(proposalList.data.items).toHaveLength(1);
    }
  });

  it('validates approval request, action result, job status list, and common error fixtures', () => {
    expect(
      brainApprovalRequestSchema.safeParse(validApprovalApprove.document)
        .success
    ).toBe(true);
    expect(
      brainApprovalRequestSchema.safeParse(validApprovalReject.document).success
    ).toBe(true);

    const succeeded = brainActionResultSchema.safeParse(
      validActionResultSucceeded.document
    );
    expect(succeeded.success).toBe(true);
    if (succeeded.success) {
      expect(succeeded.data.purchase_order_id).toBe(
        'd0000000-0000-4000-8000-000000000002'
      );
    }

    const uncertain = brainActionResultSchema.safeParse(
      validActionResultUncertain.document
    );
    expect(uncertain.success).toBe(true);
    if (uncertain.success) {
      expect(uncertain.data.outcome).toBe('uncertain');
      expect(uncertain.data.error_code).toBe('TIMEOUT');
    }

    const jobs = brainJobStatusListSchema.safeParse(
      validJobStatusListTwo.document
    );
    expect(jobs.success).toBe(true);
    if (jobs.success) {
      expect(jobs.data.items).toHaveLength(2);
    }

    const errEnvelope = brainErrorEnvelopeSchema.safeParse(
      validCommonErrorIdempotency.document
    );
    expect(errEnvelope.success).toBe(true);
    if (errEnvelope.success) {
      expect(errEnvelope.data.error.code).toBe('IDEMPOTENCY_CONFLICT');
    }
  });

  it('accepts live Postgres microsecond UTC instants, empty forecast points, and forward-compatible flags/jobs', () => {
    const forecastWithMicros = {
      ...validForecastAmoxicillin.document,
      generated_at: '2026-12-28T17:32:47.123456Z',
      quality_flags: ['cold_start', 'future_v15_flag'],
      points: [],
    };
    expect(brainForecastSchema.safeParse(forecastWithMicros).success).toBe(
      true
    );

    const jobsWithFutureName = {
      items: [
        {
          job: 'future_v15_job',
          last_status: 'idle',
          last_started_at: '2026-12-28T17:32:47.123456Z',
          last_finished_at: null,
          last_error_code: null,
          consecutive_failures: 0,
        },
      ],
    };
    expect(brainJobStatusListSchema.safeParse(jobsWithFutureName).success).toBe(
      true
    );

    const errorWithoutField = {
      error: {
        code: 'UNAUTHORIZED',
        message: 'Token expired',
        details: [{ issue: 'token_expired' }],
        trace_id: 'trace-123',
      },
    };
    expect(brainErrorEnvelopeSchema.safeParse(errorWithoutField).success).toBe(
      true
    );
  });
});

describe('Live Brain contract fixtures — invalid documents must be rejected', () => {
  it('rejects approver_in_body (extra key on strict approval_request)', () => {
    expect(
      brainApprovalRequestSchema.safeParse(
        invalidApprovalApproverInBody.document
      ).success
    ).toBe(false);
  });

  it('rejects leaks_connection_string (extra key on strict health)', () => {
    expect(
      brainHealthSchema.safeParse(invalidHealthLeaksConnectionString.document)
        .success
    ).toBe(false);
  });

  it('rejects reorder_rule_missing_rule, reorder_rule_with_supplier, and order_without_quantity', () => {
    expect(
      brainRecommendationSchema.safeParse(
        invalidRecReorderRuleMissingRule.document
      ).success
    ).toBe(false);
    expect(
      brainRecommendationSchema.safeParse(
        invalidRecReorderRuleWithSupplier.document
      ).success
    ).toBe(false);
    expect(
      brainRecommendationSchema.safeParse(
        invalidRecOrderWithoutQuantity.document
      ).success
    ).toBe(false);
  });

  it('rejects unknown write tool on action_proposal and missing branch_id on forecast', () => {
    expect(
      brainActionProposalSchema.safeParse(
        invalidProposalOtherWriteTool.document
      ).success
    ).toBe(false);
    expect(
      brainForecastSchema.safeParse(invalidForecastMissingBranchId.document)
        .success
    ).toBe(false);
  });
});

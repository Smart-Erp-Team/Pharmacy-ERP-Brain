/**
 * Pharmacy ERP — Pure Typed Brain API Transport Functions
 *
 * Covers all 9 live `apps/brain/` endpoints. Accepts optional `AbortSignal`,
 * validates every response through strict Zod v4 schemas, never sends
 * `Idempotency-Key` headers, and never sends `branch_id` to `GET /proposals`.
 */

import {
  BrainClientError,
  brainClient,
  parseBrainResponse,
} from './brainClient';
import {
  brainActionProposalSchema,
  brainActionResultSchema,
  brainApprovalRequestSchema,
  brainForecastSchema,
  brainHealthSchema,
  brainInsightListSchema,
  brainJobStatusListSchema,
  brainProposalListSchema,
  brainRecommendationListSchema,
  type BrainActionProposal,
  type BrainActionResult,
  type BrainApprovalRequest,
  type BrainForecast,
  type BrainHealth,
  type BrainInsightList,
  type BrainInsightsQueryParams,
  type BrainJobStatusList,
  type BrainProposalList,
  type BrainProposalsQueryParams,
  type BrainRecommendationList,
  type BrainRecommendationsQueryParams,
} from './brainSchemas';

const DECISION_TIMEOUT_MS = 20_000;

function trimOptional(value?: string): string | undefined {
  if (typeof value !== 'string') {
    return undefined;
  }
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : undefined;
}

export async function getBrainHealth(
  signal?: AbortSignal
): Promise<BrainHealth> {
  const response = await brainClient.get<unknown>('/health', {
    signal,
    _skipAuth: true,
    validateStatus: (status) => status === 200 || status === 503,
  });

  return parseBrainResponse(
    brainHealthSchema,
    response.data,
    'GET /health',
    response.status
  );
}

export async function getLatestForecast(
  productId: string,
  branchId: string,
  signal?: AbortSignal
): Promise<BrainForecast> {
  const encodedProductId = encodeURIComponent(productId.trim());
  const response = await brainClient.get<unknown>(
    `/forecasts/${encodedProductId}`,
    {
      params: { branch_id: branchId.trim() },
      signal,
    }
  );

  return parseBrainResponse(
    brainForecastSchema,
    response.data,
    'GET /forecasts/{product_id}',
    response.status
  );
}

export async function listBrainInsights(
  params?: BrainInsightsQueryParams,
  signal?: AbortSignal
): Promise<BrainInsightList> {
  const cleanParams: Record<string, string> = {};
  if (params?.entity_type) {
    cleanParams.entity_type = params.entity_type;
  }
  const entityId = trimOptional(params?.entity_id);
  if (entityId) {
    cleanParams.entity_id = entityId;
  }
  if (params?.severity) {
    cleanParams.severity = params.severity;
  }
  const branchId = trimOptional(params?.branch_id);
  if (branchId) {
    cleanParams.branch_id = branchId;
  }

  const response = await brainClient.get<unknown>('/insights', {
    params: Object.keys(cleanParams).length > 0 ? cleanParams : undefined,
    signal,
  });

  return parseBrainResponse(
    brainInsightListSchema,
    response.data,
    'GET /insights',
    response.status
  );
}

export async function listBrainRecommendations(
  params?: BrainRecommendationsQueryParams,
  signal?: AbortSignal
): Promise<BrainRecommendationList> {
  const cleanParams: Record<string, string | number> = {};
  if (params?.status) {
    cleanParams.status = params.status;
  }
  const productId = trimOptional(params?.product_id);
  if (productId) {
    cleanParams.product_id = productId;
  }
  const branchId = trimOptional(params?.branch_id);
  if (branchId) {
    cleanParams.branch_id = branchId;
  }
  if (
    typeof params?.limit === 'number' &&
    Number.isInteger(params.limit) &&
    params.limit > 0
  ) {
    cleanParams.limit = params.limit;
  }

  const response = await brainClient.get<unknown>('/recommendations', {
    params: Object.keys(cleanParams).length > 0 ? cleanParams : undefined,
    signal,
  });

  return parseBrainResponse(
    brainRecommendationListSchema,
    response.data,
    'GET /recommendations',
    response.status
  );
}

export async function createProposalFromRecommendation(
  recommendationId: string,
  signal?: AbortSignal
): Promise<BrainActionProposal> {
  const encodedId = encodeURIComponent(recommendationId.trim());
  const response = await brainClient.post<unknown>(
    `/recommendations/${encodedId}/proposal`,
    undefined,
    { signal }
  );

  return parseBrainResponse(
    brainActionProposalSchema,
    response.data,
    'POST /recommendations/{id}/proposal',
    response.status
  );
}

export async function listBrainProposals(
  params?: BrainProposalsQueryParams,
  signal?: AbortSignal
): Promise<BrainProposalList> {
  const cleanParams: Record<string, string | number> = {};
  if (params?.status) {
    cleanParams.status = params.status;
  }
  if (
    typeof params?.limit === 'number' &&
    Number.isInteger(params.limit) &&
    params.limit > 0
  ) {
    cleanParams.limit = params.limit;
  }

  const response = await brainClient.get<unknown>('/proposals', {
    params: Object.keys(cleanParams).length > 0 ? cleanParams : undefined,
    signal,
  });

  return parseBrainResponse(
    brainProposalListSchema,
    response.data,
    'GET /proposals',
    response.status
  );
}

export async function getBrainProposal(
  proposalId: string,
  signal?: AbortSignal
): Promise<BrainActionProposal> {
  const encodedId = encodeURIComponent(proposalId.trim());
  const response = await brainClient.get<unknown>(`/proposals/${encodedId}`, {
    signal,
  });

  return parseBrainResponse(
    brainActionProposalSchema,
    response.data,
    'GET /proposals/{id}',
    response.status
  );
}

export async function decideBrainProposal(
  proposalId: string,
  payload: BrainApprovalRequest,
  signal?: AbortSignal
): Promise<BrainActionResult | null> {
  const parsedPayload = brainApprovalRequestSchema.safeParse(payload);
  if (!parsedPayload.success) {
    throw new BrainClientError(
      {
        code: 'VALIDATION_ERROR',
        message: 'Invalid proposal decision request payload.',
      },
      400
    );
  }

  const body: BrainApprovalRequest =
    parsedPayload.data.reason_code !== undefined
      ? {
          decision: parsedPayload.data.decision,
          seen_arguments_sha256: parsedPayload.data.seen_arguments_sha256,
          reason_code: parsedPayload.data.reason_code,
        }
      : {
          decision: parsedPayload.data.decision,
          seen_arguments_sha256: parsedPayload.data.seen_arguments_sha256,
        };

  const encodedId = encodeURIComponent(proposalId.trim());
  const response = await brainClient.post<unknown>(
    `/proposals/${encodedId}/decision`,
    body,
    {
      timeout: DECISION_TIMEOUT_MS,
      signal,
    }
  );

  if (body.decision === 'rejected') {
    if (response.status !== 204) {
      throw new BrainClientError(
        {
          code: 'INVALID_RESPONSE',
          message:
            'Expected HTTP 204 No Content after rejecting a Brain proposal.',
        },
        response.status
      );
    }
    return null;
  }

  if (response.status !== 200) {
    throw new BrainClientError(
      {
        code: 'INVALID_RESPONSE',
        message: 'Expected HTTP 200 OK after approving a Brain proposal.',
      },
      response.status
    );
  }

  return parseBrainResponse(
    brainActionResultSchema,
    response.data,
    'POST /proposals/{id}/decision',
    response.status
  );
}

export async function listBrainJobs(
  signal?: AbortSignal
): Promise<BrainJobStatusList> {
  const response = await brainClient.get<unknown>('/admin/jobs', { signal });

  return parseBrainResponse(
    brainJobStatusListSchema,
    response.data,
    'GET /admin/jobs',
    response.status
  );
}

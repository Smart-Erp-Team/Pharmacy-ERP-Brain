/**
 * Pharmacy ERP — Central API Client (Stage 1)
 *
 * The single Axios instance for the whole app (skill `api-server-state`).
 * - Base URL: /api/v1 (resolved with origin fallback for Node/test environments)
 * - Automatic Bearer token injection from `tokenStorage`
 * - Automatic `Idempotency-Key` on non-exempt mutations (`contracts/FRONTEND.md §5.3`)
 * - Single-flight 401 refresh with token rotation & `LoginResponse` validation
 * - Stage 1 `ApiErrorEnvelopeDto` runtime normalization into `ApiClientError`
 */

import axios, {
  type AxiosInstance,
  type AxiosResponse,
  type InternalAxiosRequestConfig,
} from 'axios';
import { tokenStorage } from '../auth/tokenStorage';
import {
  notifySessionEnd,
  notifySessionUserUpdated,
} from '../auth/sessionEvents';
import {
  IDEMPOTENCY_KEY_HEADER,
  createIdempotencyKey,
  isMutationMethod,
} from './idempotency';
import {
  ContractValidationError,
  normalizeApiErrorEnvelope,
  normalizeLoginResponse,
} from './normalizers';
import type {
  ErrorCode,
  NormalizedApiErrorDetail,
  NormalizedLoginResponse,
  RefreshTokenRequest,
} from '../../types/api';
import type { ApiNodeTarget } from '../../types/ui';

declare module 'axios' {
  export interface AxiosRequestConfig {
    _sessionNode?: ApiNodeTarget;
  }
  export interface InternalAxiosRequestConfig {
    _retry?: boolean;
    _sessionNode?: ApiNodeTarget;
    _sessionGeneration?: number;
  }
}

export type ApiClientErrorCode =
  ErrorCode | 'INVALID_RESPONSE' | 'UNKNOWN_ERROR';

export interface ApiClientErrorPayload {
  code: ApiClientErrorCode;
  message: string;
  details?: NormalizedApiErrorDetail[];
  trace_id?: string;
  retryAfterSeconds?: number;
}

/**
 * Standard client error normalizing the Stage 1 `ApiErrorEnvelopeDto` and
 * client-side invalid transport/schema responses.
 */
export class ApiClientError extends Error {
  public readonly code: ApiClientErrorCode;
  public readonly status?: number;
  public readonly details: NormalizedApiErrorDetail[];
  public readonly trace_id?: string;
  public readonly retryAfterSeconds?: number;

  constructor(
    payload: ApiClientErrorPayload,
    status?: number,
    retryAfterSeconds?: number
  ) {
    super(payload.message || 'An unexpected API error occurred');
    this.name = 'ApiClientError';
    this.code = payload.code || 'UNKNOWN_ERROR';
    this.status = status;
    this.details = payload.details ? [...payload.details] : [];
    this.trace_id =
      payload.trace_id && payload.trace_id.length > 0
        ? payload.trace_id
        : undefined;
    const resolvedRetryAfter = retryAfterSeconds ?? payload.retryAfterSeconds;
    this.retryAfterSeconds =
      typeof resolvedRetryAfter === 'number' &&
      Number.isFinite(resolvedRetryAfter) &&
      resolvedRetryAfter > 0
        ? Math.ceil(resolvedRetryAfter)
        : undefined;
  }
}

/**
 * Converts a `ContractValidationError` into a standardized `ApiClientError`
 * (`INVALID_RESPONSE`) so transport and service layers wrap schema mismatches
 * consistently.
 */
export function toInvalidResponseError(
  error: ContractValidationError,
  status?: number
): ApiClientError {
  return new ApiClientError(
    {
      code: error.code,
      message: error.message,
    },
    status
  );
}

/**
 * Shared contract-normalization wrapper for API transport functions.
 * Converts any `ContractValidationError` into `ApiClientError('INVALID_RESPONSE')`
 * while preserving the HTTP status code. Lives alongside `toInvalidResponseError`
 * so `normalizers.ts` never imports `client.ts` (zero circular imports).
 */
export function normalizeContractResponse<T>(
  normalizer: (raw: unknown, endpoint?: string) => T,
  data: unknown,
  endpoint: string,
  status?: number
): T {
  try {
    return normalizer(data, endpoint);
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, status);
    }
    throw error;
  }
}

const DEFAULT_CLOUD_REAL_API_BASE_URL = 'http://localhost:5001/api/v1';
const DEFAULT_LOCAL_API_BASE_URL = 'http://localhost:5002/api/v1';
const DEFAULT_NODE_TEST_API_BASE_URL = 'http://localhost/api/v1';
const DEFAULT_RELATIVE_API_BASE_URL = '/api/v1';

type ApiEnvKey =
  | 'VITE_CLOUD_API_URL'
  | 'VITE_LOCAL_API_URL'
  | 'VITE_API_BASE_URL'
  | 'VITE_ENABLE_MSW';

const readEnvValue = (key: ApiEnvKey): string | undefined => {
  const raw: unknown = import.meta.env[key];
  if (typeof raw !== 'string') {
    return undefined;
  }
  const trimmed = raw.trim();
  return trimmed.length > 0 ? trimmed : undefined;
};

/**
 * Normalizes a configured API root or base URL so it always ends cleanly with
 * `/api/v1` and has no trailing slash.
 */
export function normalizeApiBaseUrl(rawUrl: string): string {
  const trimmed = rawUrl.trim().replace(/\/+$/, '');
  if (trimmed.length === 0) {
    return DEFAULT_RELATIVE_API_BASE_URL;
  }
  if (/\/api\/v1$/i.test(trimmed)) {
    return trimmed.replace(/\/api\/v1$/i, '/api/v1');
  }
  return `${trimmed}/api/v1`;
}

/**
 * Resolves the authoritative API base URL for the requested node target
 * (`'cloud'` or `'branchLocal'`), defaulting to the currently active node.
 */
export function resolveApiBaseUrl(node?: ApiNodeTarget): string {
  const targetNode: ApiNodeTarget = node ?? tokenStorage.getActiveNode();

  if (targetNode === 'branchLocal') {
    const localUrl = readEnvValue('VITE_LOCAL_API_URL');
    return localUrl
      ? normalizeApiBaseUrl(localUrl)
      : DEFAULT_LOCAL_API_BASE_URL;
  }

  const cloudUrl = readEnvValue('VITE_CLOUD_API_URL');
  if (cloudUrl) {
    return normalizeApiBaseUrl(cloudUrl);
  }

  const legacyBaseUrl = readEnvValue('VITE_API_BASE_URL');
  if (legacyBaseUrl) {
    return normalizeApiBaseUrl(legacyBaseUrl);
  }

  if (readEnvValue('VITE_ENABLE_MSW') === 'false') {
    return DEFAULT_CLOUD_REAL_API_BASE_URL;
  }

  // In Node.js testing environments, relative baseURLs cause Invalid URL errors.
  if (typeof window === 'undefined' || !window.location?.origin) {
    return DEFAULT_NODE_TEST_API_BASE_URL;
  }

  return DEFAULT_RELATIVE_API_BASE_URL;
}

export const apiClient: AxiosInstance = axios.create({
  baseURL: resolveApiBaseUrl(tokenStorage.getActiveNode()),
  headers: {
    'Content-Type': 'application/json',
  },
  timeout: 15000,
});

/**
 * Synchronizes `apiClient.defaults.baseURL` to the resolved URL for `node`
 * (or the currently active node when omitted) and returns that base URL.
 */
export function syncApiClientBaseUrl(node?: ApiNodeTarget): string {
  const resolvedBaseUrl = resolveApiBaseUrl(node);
  apiClient.defaults.baseURL = resolvedBaseUrl;
  return resolvedBaseUrl;
}

/**
 * Strips the origin, the query string, and trailing slashes from a request URL
 * so endpoints are matched reliably in both relative and absolute forms.
 */
const normalizeApiPath = (url: string | undefined): string => {
  if (!url) {
    return '';
  }

  const withoutQuery = url.split('?')[0] ?? '';
  const withoutOrigin = withoutQuery.replace(
    /^[a-z][a-z0-9+.-]*:\/\/[^/]*/i,
    ''
  );

  return withoutOrigin.replace(/\/+$/, '');
};

/**
 * Token issuance/rotation endpoints. They must never trigger the 401 refresh
 * flow (which would loop infinitely).
 */
const isAuthTokenPath = (url: string | undefined): boolean => {
  const path = normalizeApiPath(url);
  return (
    path.endsWith('/auth/login') ||
    path.endsWith('/auth/refresh') ||
    path.endsWith('/auth/logout')
  );
};

/**
 * Unauthenticated device-enrollment and local-node activation return 401 when
 * the single-use token is invalid or unrecognized. That 401 must surface as an
 * inline form error instead of triggering session-refresh / session-expired redirect.
 */
const isUnauthenticatedEnrollmentPath = (url: string | undefined): boolean => {
  const path = normalizeApiPath(url);
  return (
    path.endsWith('/branch-enrollment') || path.endsWith('/local-node/activate')
  );
};

/**
 * BranchLocal re-authorization is AdminOnly (Bearer JWT) AND also proxies a
 * single-use Cloud enrollment token. When the enrollment token is invalid,
 * expired, or already used, the backend returns `401 UNAUTHORIZED` WITHOUT a
 * `WWW-Authenticate: Bearer` challenge header. Only Bearer challenges mean the
 * local JWT expired; enrollment-token 401s must surface inline without calling
 * `/auth/refresh` or logging the Admin out.
 */
const isLocalNodeReauthorizePath = (url: string | undefined): boolean =>
  normalizeApiPath(url).endsWith('/local-node/reauthorize');

const hasBearerAuthChallenge = (
  response: AxiosResponse | undefined
): boolean => {
  const challenge = getResponseHeader(response, 'www-authenticate');
  return challenge !== null && /\bbearer\b/i.test(challenge);
};

const IDEMPOTENCY_EXEMPT_SUFFIXES = [
  '/auth/login',
  '/auth/refresh',
  '/auth/logout',
  '/branch-enrollment',
  '/local-node/activate',
  '/local-node/reauthorize',
  '/local-node/sync-now',
  '/local-node/reset',
] as const;

/**
 * Stage 1 contract-exempt endpoints (`contracts/FRONTEND.md §5.3`) that must
 * NOT receive an automatically injected `Idempotency-Key` header.
 */
const isIdempotencyExemptPath = (url: string | undefined): boolean => {
  const path = normalizeApiPath(url);
  return IDEMPOTENCY_EXEMPT_SUFFIXES.some((suffix) => path.endsWith(suffix));
};

const TRACEPARENT_HEADER = 'traceparent';

const DEFINITIVE_REFRESH_FAILURE_STATUSES: ReadonlySet<number> = new Set([
  400, 401, 403, 409, 422,
]);

function generateRandomBytes(byteLength: number): Uint8Array {
  const bytes = new Uint8Array(byteLength);
  const cryptoApi = globalThis.crypto;

  if (cryptoApi && typeof cryptoApi.getRandomValues === 'function') {
    cryptoApi.getRandomValues(bytes);
    return bytes;
  }

  for (let i = 0; i < byteLength; i += 1) {
    bytes[i] = Math.floor(Math.random() * 256);
  }
  return bytes;
}

function randomNonZeroHex(byteLength: number): string {
  const bytes = generateRandomBytes(byteLength);
  if (bytes.every((byte) => byte === 0)) {
    bytes[byteLength - 1] = 1;
  }
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join(
    ''
  );
}

/**
 * Generates a valid W3C Trace Context `traceparent` header value:
 * `00-<32-lowercase-hex-traceId>-<16-lowercase-hex-spanId>-01`
 * where neither `traceId` nor `spanId` is all zeros.
 */
export function createTraceparent(): string {
  const traceId = randomNonZeroHex(16);
  const spanId = randomNonZeroHex(8);
  return `00-${traceId}-${spanId}-01`;
}

export const isDefinitiveRefreshFailure = (refreshError: unknown): boolean => {
  if (refreshError instanceof ApiClientError) {
    return true;
  }
  if (axios.isAxiosError(refreshError)) {
    const status = refreshError.response?.status;
    return (
      status !== undefined && DEFINITIVE_REFRESH_FAILURE_STATUSES.has(status)
    );
  }
  return true;
};

/**
 * One refresh at a time. Refresh tokens rotate on every use, so two parallel
 * refreshes would consume the same token twice and revoke the whole token family.
 */
const refreshRequests = new Map<
  ApiNodeTarget,
  { generation: number; promise: Promise<string> }
>();
function sameSession(config: InternalAxiosRequestConfig) {
  const node = tokenStorage.getActiveNode();
  return (
    config._sessionNode === node &&
    config._sessionGeneration === tokenStorage.getSessionGeneration(node)
  );
}

/**
 * Performs the token rotation call. Uses a plain Axios call on purpose so the
 * refresh request never re-enters `apiClient`'s 401 interceptor.
 */
const requestRefreshedAccessToken = async (
  activeNode: ApiNodeTarget,
  generation: number
): Promise<string> => {
  const refreshToken = tokenStorage.getRefreshToken(activeNode);

  if (!refreshToken) {
    throw new Error('No refresh token is available for this session.');
  }

  const payload: RefreshTokenRequest = { refresh_token: refreshToken };

  const response = await axios.post<unknown>(
    `${resolveApiBaseUrl(activeNode)}/auth/refresh`,
    payload,
    {
      timeout: apiClient.defaults.timeout,
      headers: {
        'Content-Type': 'application/json',
        [TRACEPARENT_HEADER]: createTraceparent(),
      },
    }
  );

  let normalized: NormalizedLoginResponse;
  try {
    normalized = normalizeLoginResponse(response.data, '/auth/refresh');
  } catch (error: unknown) {
    if (error instanceof ContractValidationError) {
      throw toInvalidResponseError(error, response.status);
    }
    throw error;
  }

  if (
    tokenStorage.getSessionGeneration(activeNode) !== generation ||
    tokenStorage.getRefreshToken(activeNode) !== refreshToken
  )
    throw new axios.CanceledError('Session changed during refresh');
  tokenStorage.setTokens(
    normalized.access_token,
    normalized.refresh_token,
    activeNode
  );
  if (tokenStorage.getActiveNode() === activeNode) {
    notifySessionUserUpdated(normalized.user);
  }

  return normalized.access_token;
};

/**
 * Shares one in-flight refresh between every request that hit a 401.
 */
const getRefreshedAccessToken = (
  targetNode?: ApiNodeTarget
): Promise<string> => {
  const node = targetNode ?? tokenStorage.getActiveNode();
  const generation = tokenStorage.getSessionGeneration(node);
  const existing = refreshRequests.get(node);
  if (existing?.generation === generation) return existing.promise;
  const promise = requestRefreshedAccessToken(node, generation).finally(() => {
    if (refreshRequests.get(node)?.promise === promise)
      refreshRequests.delete(node);
  });
  refreshRequests.set(node, { generation, promise });
  return promise;
};

function hasLocalSession(targetNode?: ApiNodeTarget): boolean {
  const node = targetNode ?? tokenStorage.getActiveNode();
  return Boolean(
    tokenStorage.getAccessToken(node) || tokenStorage.getRefreshToken(node)
  );
}

// Concurrent 401s must only end a real local session once for the request's node.
const endExpiredSession = (targetNode?: ApiNodeTarget): void => {
  const node = targetNode ?? tokenStorage.getActiveNode();
  if (!hasLocalSession(node)) return;
  tokenStorage.clearTokens(node);
  if (tokenStorage.getActiveNode() === node) {
    notifySessionEnd('expired', node);
  }
};

/**
 * Shared single-flight Cloud access-token refresh helper exported for one-way
 * consumption by `brainClient.ts` (zero circular imports).
 */
export function refreshCloudAccessToken(): Promise<string> {
  return getRefreshedAccessToken('cloud');
}

/**
 * Ends the active Cloud session once when ERP `/auth/refresh` definitively
 * rejects the refresh token.
 */
export function endExpiredCloudSession(): void {
  endExpiredSession('cloud');
}

const getResponseHeader = (
  response: AxiosResponse | undefined,
  headerName: string
): string | null => {
  const headers: unknown = response?.headers;
  if (!headers || typeof headers !== 'object') {
    return null;
  }

  const lowerTarget = headerName.toLowerCase();

  if ('get' in headers && typeof headers.get === 'function') {
    const value: unknown = headers.get(lowerTarget);
    if (typeof value === 'string') {
      return value;
    }
    if (typeof value === 'number' && Number.isFinite(value)) {
      return String(value);
    }
    return null;
  }

  for (const [key, value] of Object.entries(headers)) {
    if (key.toLowerCase() === lowerTarget) {
      if (typeof value === 'string') {
        return value;
      }
      if (typeof value === 'number' && Number.isFinite(value)) {
        return String(value);
      }
    }
  }

  return null;
};

const parsePositiveIntegerSeconds = (raw: string): number | undefined => {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) {
    return undefined;
  }
  const parsed = Number.parseInt(trimmed, 10);
  return Number.isFinite(parsed) && parsed > 0 ? parsed : undefined;
};

const parseTimestampDeltaSeconds = (raw: string): number | undefined => {
  const trimmed = raw.trim();
  if (trimmed.length === 0) {
    return undefined;
  }
  const targetMs = Date.parse(trimmed);
  if (Number.isNaN(targetMs)) {
    return undefined;
  }
  const deltaSeconds = Math.ceil((targetMs - Date.now()) / 1000);
  return deltaSeconds > 0 ? deltaSeconds : undefined;
};

const extractRetryAfterSeconds = (
  response: AxiosResponse | undefined,
  details?: readonly NormalizedApiErrorDetail[]
): number | undefined => {
  const retryAfterHeader = getResponseHeader(response, 'retry-after');
  if (retryAfterHeader !== null) {
    const headerSeconds =
      parsePositiveIntegerSeconds(retryAfterHeader) ??
      parseTimestampDeltaSeconds(retryAfterHeader);
    if (headerSeconds !== undefined) {
      return headerSeconds;
    }
  }

  if (!details || details.length === 0) {
    return undefined;
  }

  for (const detail of details) {
    if (detail.field === 'retry_after_seconds') {
      const parsed = parsePositiveIntegerSeconds(detail.issue);
      if (parsed !== undefined) {
        return parsed;
      }
    }
  }

  for (const detail of details) {
    if (detail.field === 'lockout_end') {
      const delta = parseTimestampDeltaSeconds(detail.issue);
      if (delta !== undefined) {
        return delta;
      }
    }
  }

  return undefined;
};

const getResponseContentType = (response: AxiosResponse): string => {
  const contentType = getResponseHeader(response, 'content-type');
  return contentType ? contentType.toLowerCase() : '';
};

/**
 * Rejects HTML/text SPA-fallback payloads (e.g., Vite serving `index.html` with
 * HTTP 200 when MSW or a proxy misses `/api/v1/*`) so API callers never coerce
 * non-JSON strings into empty lists.
 */
const validateJsonApiResponse = (response: AxiosResponse): AxiosResponse => {
  if (response.status === 204 || response.status === 205) {
    return response;
  }

  const responseType = response.config.responseType;
  if (responseType && responseType !== 'json') {
    return response;
  }

  const contentType = getResponseContentType(response);
  const isHtmlResponse =
    contentType.includes('text/html') ||
    contentType.includes('application/xhtml+xml');
  const isUnexpectedTextPayload =
    typeof response.data === 'string' && response.data.trim().length > 0;

  if (isHtmlResponse || isUnexpectedTextPayload) {
    throw new ApiClientError(
      {
        code: 'INVALID_RESPONSE',
        message:
          'Expected a JSON API response, but received an unexpected HTML or text payload.',
      },
      response.status
    );
  }

  return response;
};

// Request Interceptor: Resolve active node baseURL, inject Bearer JWT, W3C traceparent, and Idempotency-Key
apiClient.interceptors.request.use(
  (config: InternalAxiosRequestConfig) => {
    const activeNode = config._sessionNode ?? tokenStorage.getActiveNode();
    if (config._retry && !sameSession(config))
      throw new axios.CanceledError('Session changed before retry');
    config._sessionNode = activeNode;
    config._sessionGeneration = tokenStorage.getSessionGeneration(activeNode);
    const hasExplicitBaseUrl =
      typeof config.baseURL === 'string' &&
      config.baseURL.length > 0 &&
      config.baseURL !== apiClient.defaults.baseURL;

    if (!hasExplicitBaseUrl) {
      const resolvedBaseUrl = resolveApiBaseUrl(activeNode);
      if (activeNode === tokenStorage.getActiveNode()) {
        apiClient.defaults.baseURL = resolvedBaseUrl;
      }
      config.baseURL = resolvedBaseUrl;
    }

    const token = tokenStorage.getAccessToken(activeNode);
    if (token && config.headers) {
      config.headers.Authorization = `Bearer ${token}`;
    }

    if (!config.headers.has(TRACEPARENT_HEADER)) {
      config.headers.set(TRACEPARENT_HEADER, createTraceparent());
    }

    // Attach Idempotency-Key on every mutating endpoint except contract-exempt
    // paths. Keeping the header on `config` preserves the same key across
    // retries of the same request.
    if (
      isMutationMethod(config.method) &&
      !isIdempotencyExemptPath(config.url) &&
      !config.headers.has(IDEMPOTENCY_KEY_HEADER)
    ) {
      config.headers.set(IDEMPOTENCY_KEY_HEADER, createIdempotencyKey());
    }

    return config;
  },
  (error: unknown) => Promise.reject(error)
);

// Response Interceptor: Validate JSON payload, handle 401 refresh flow & Stage 1 ApiError normalization
apiClient.interceptors.response.use(
  validateJsonApiResponse,
  async (error: unknown) => {
    if (!axios.isAxiosError(error)) {
      return Promise.reject(error);
    }

    const originalRequest = error.config;
    const isUnauthorized = error.response?.status === 401;
    const isReauthorizeEnrollmentToken401 =
      isUnauthorized &&
      isLocalNodeReauthorizePath(originalRequest?.url) &&
      !hasBearerAuthChallenge(error.response);

    if (
      isUnauthorized &&
      originalRequest &&
      !isReauthorizeEnrollmentToken401 &&
      hasLocalSession(originalRequest._sessionNode) &&
      sameSession(originalRequest) &&
      !isAuthTokenPath(originalRequest.url) &&
      !isUnauthenticatedEnrollmentPath(originalRequest.url)
    ) {
      if (!originalRequest._retry) {
        originalRequest._retry = true;

        try {
          const accessToken = await getRefreshedAccessToken(
            originalRequest._sessionNode
          );
          originalRequest.headers.Authorization = `Bearer ${accessToken}`;
          return apiClient(originalRequest);
        } catch (refreshError: unknown) {
          if (!sameSession(originalRequest)) return Promise.reject(error);
          if (isDefinitiveRefreshFailure(refreshError)) {
            endExpiredSession(originalRequest._sessionNode);
          } else {
            if (axios.isAxiosError(refreshError)) {
              const refreshEnvelope = normalizeApiErrorEnvelope(
                refreshError.response?.data
              );
              if (refreshEnvelope) {
                return Promise.reject(
                  new ApiClientError(
                    refreshEnvelope.error,
                    refreshError.response?.status,
                    extractRetryAfterSeconds(
                      refreshError.response,
                      refreshEnvelope.error.details
                    )
                  )
                );
              }
            }
            return Promise.reject(refreshError);
          }
        }
      } else {
        // The request was already retried with a fresh token and was rejected
        // again: the session is really over.
        endExpiredSession(originalRequest._sessionNode);
      }
    }

    const normalizedEnvelope = normalizeApiErrorEnvelope(error.response?.data);
    if (normalizedEnvelope) {
      return Promise.reject(
        new ApiClientError(
          normalizedEnvelope.error,
          error.response?.status,
          extractRetryAfterSeconds(
            error.response,
            normalizedEnvelope.error.details
          )
        )
      );
    }

    return Promise.reject(error);
  }
);

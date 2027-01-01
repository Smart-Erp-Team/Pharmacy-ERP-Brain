/**
 * Pharmacy ERP — Dedicated Cloud-Only Brain HTTP Client
 *
 * Strictly isolated Axios instance targeting `/brain/api/v1/brain`:
 * - One-way dependency on `./client` (`refreshCloudAccessToken`,
 *   `isDefinitiveRefreshFailure`, `endExpiredCloudSession`, `createTraceparent`)
 *   with zero circular imports.
 * - Synchronously blocks all requests on `BranchLocal` or when the Cloud
 *   access token is missing on authenticated routes.
 * - Rejects HTML/text payloads on all non-204 responses (including `503`).
 * - Shares ERP's single-flight Cloud refresh ONLY on `401` with
 *   `details[].issue === 'token_expired'`.
 * - Sanitized `BrainClientError` never retains `AxiosError.config` or headers.
 */

import axios, {
  type AxiosInstance,
  type AxiosResponse,
  type InternalAxiosRequestConfig,
} from 'axios';
import type { z } from 'zod';
import { tokenStorage } from '../auth/tokenStorage';
import {
  createTraceparent,
  endExpiredCloudSession,
  isDefinitiveRefreshFailure,
  refreshCloudAccessToken,
} from './client';
import {
  brainErrorEnvelopeSchema,
  type BrainErrorCode,
  type BrainErrorDetail,
  type BrainErrorEnvelope,
} from './brainSchemas';

declare module 'axios' {
  export interface AxiosRequestConfig {
    _skipAuth?: boolean;
  }
  export interface InternalAxiosRequestConfig {
    _skipAuth?: boolean;
    _brainRetry?: boolean;
    _brainSessionGeneration?: number;
  }
}

export type BrainClientErrorCode =
  | BrainErrorCode
  | 'BRANCH_LOCAL_BLOCKED'
  | 'INVALID_RESPONSE'
  | 'NETWORK_ERROR'
  | 'TIMEOUT'
  | 'UNKNOWN_ERROR';

export interface BrainClientErrorPayload {
  readonly code: BrainClientErrorCode;
  readonly message: string;
  readonly details?: readonly BrainErrorDetail[];
  readonly trace_id?: string;
}

/**
 * Sanitized error class for all Brain transport, contract, and API failures.
 * Never stores `AxiosError`, request configs, or Authorization headers.
 */
export class BrainClientError extends Error {
  public readonly code: BrainClientErrorCode;
  public readonly status?: number;
  public readonly details: readonly BrainErrorDetail[];
  public readonly trace_id?: string;

  constructor(payload: BrainClientErrorPayload, status?: number) {
    super(payload.message || 'An unexpected AI service error occurred.');
    this.name = 'BrainClientError';
    this.code = payload.code;
    this.status = status;
    this.details = payload.details
      ? payload.details.map((d) => ({ ...d }))
      : [];
    this.trace_id =
      payload.trace_id && payload.trace_id.trim().length > 0
        ? payload.trace_id.trim()
        : undefined;
  }
}

export function isBrainClientError(error: unknown): error is BrainClientError {
  return error instanceof BrainClientError;
}

const DEFAULT_BRAIN_RELATIVE_BASE_URL = '/brain/api/v1/brain';
const DEFAULT_BRAIN_NODE_BASE_URL = 'http://localhost/brain/api/v1/brain';
const DEFAULT_BRAIN_TIMEOUT_MS = 8_000;
const TRACEPARENT_HEADER = 'traceparent';

function isNodeOrJsdomEnvironment(): boolean {
  if (typeof window === 'undefined') {
    return true;
  }
  const origin = window.location?.origin;
  if (!origin || origin === 'null') {
    return true;
  }
  return typeof navigator !== 'undefined' && /jsdom/i.test(navigator.userAgent);
}

function readBrainBaseUrlEnv(): string | undefined {
  const raw: unknown = import.meta.env.VITE_BRAIN_API_URL;
  if (typeof raw !== 'string') {
    return undefined;
  }
  const trimmed = raw.trim().replace(/\/+$/, '');
  return trimmed.length > 0 ? trimmed : undefined;
}

export function resolveBrainBaseUrl(): string {
  const configured = readBrainBaseUrlEnv();
  if (configured) {
    if (configured.startsWith('/') && isNodeOrJsdomEnvironment()) {
      return `http://localhost${configured}`;
    }
    return configured;
  }

  return isNodeOrJsdomEnvironment()
    ? DEFAULT_BRAIN_NODE_BASE_URL
    : DEFAULT_BRAIN_RELATIVE_BASE_URL;
}

function getResponseHeader(
  response: AxiosResponse | undefined,
  headerName: string
): string | null {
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
}

function hasHtmlContentType(response: AxiosResponse | undefined): boolean {
  const contentType =
    getResponseHeader(response, 'content-type')?.toLowerCase() ?? '';
  return (
    contentType.includes('text/html') ||
    contentType.includes('application/xhtml+xml')
  );
}

function looksLikeHtmlDocument(data: unknown): boolean {
  return (
    typeof data === 'string' && /^\s*(?:<!doctype\s+html|<html\b)/i.test(data)
  );
}

function validateBrainSuccessResponse(response: AxiosResponse): AxiosResponse {
  if (response.status === 204 || response.status === 205) {
    return response;
  }

  const isUnexpectedText =
    typeof response.data === 'string' && response.data.trim().length > 0;

  if (hasHtmlContentType(response) || isUnexpectedText) {
    throw new BrainClientError(
      {
        code: 'INVALID_RESPONSE',
        message:
          'Expected a JSON response from the AI service, but received HTML or unexpected text.',
      },
      response.status
    );
  }

  return response;
}

function toBrainClientErrorFromEnvelope(
  envelope: BrainErrorEnvelope,
  status?: number
): BrainClientError {
  return new BrainClientError(
    {
      code: envelope.error.code,
      message: envelope.error.message,
      details: envelope.error.details,
      trace_id: envelope.error.trace_id,
    },
    status
  );
}

export function parseBrainResponse<T>(
  schema: z.ZodType<T>,
  data: unknown,
  endpoint: string,
  status?: number
): T {
  const parsed = schema.safeParse(data);
  if (!parsed.success) {
    throw new BrainClientError(
      {
        code: 'INVALID_RESPONSE',
        message: `Unexpected response payload from Brain endpoint (${endpoint}).`,
      },
      status
    );
  }
  return parsed.data;
}

export const brainClient: AxiosInstance = axios.create({
  baseURL: resolveBrainBaseUrl(),
  headers: {
    'Content-Type': 'application/json',
  },
  timeout: DEFAULT_BRAIN_TIMEOUT_MS,
});

brainClient.interceptors.request.use(
  (config: InternalAxiosRequestConfig) => {
    if (tokenStorage.getActiveNode() !== 'cloud') {
      throw new BrainClientError({
        code: 'BRANCH_LOCAL_BLOCKED',
        message:
          'AI features are only available while connected to Central Office (Cloud).',
      });
    }

    const currentGeneration = tokenStorage.getSessionGeneration('cloud');
    if (
      config._brainRetry &&
      config._brainSessionGeneration !== currentGeneration
    ) {
      throw new axios.CanceledError('Cloud session changed before Brain retry');
    }
    config._brainSessionGeneration = currentGeneration;

    const hasExplicitBaseUrl =
      typeof config.baseURL === 'string' &&
      config.baseURL.length > 0 &&
      config.baseURL !== brainClient.defaults.baseURL;

    if (!hasExplicitBaseUrl) {
      const resolvedBaseUrl = resolveBrainBaseUrl();
      brainClient.defaults.baseURL = resolvedBaseUrl;
      config.baseURL = resolvedBaseUrl;
    }

    if (!config._skipAuth) {
      const token = tokenStorage.getAccessToken('cloud');
      if (!token) {
        throw new BrainClientError(
          {
            code: 'UNAUTHORIZED',
            message: 'Cloud access token is missing.',
            details: [{ issue: 'missing_token' }],
          },
          401
        );
      }
      config.headers.Authorization = `Bearer ${token}`;
    }

    if (!config.headers.has(TRACEPARENT_HEADER)) {
      config.headers.set(TRACEPARENT_HEADER, createTraceparent());
    }

    return config;
  },
  (error: unknown) => Promise.reject(error)
);

brainClient.interceptors.response.use(
  validateBrainSuccessResponse,
  async (error: unknown) => {
    if (axios.isCancel(error)) {
      return Promise.reject(error);
    }

    if (error instanceof BrainClientError) {
      return Promise.reject(error);
    }

    if (!axios.isAxiosError(error)) {
      return Promise.reject(
        new BrainClientError({
          code: 'UNKNOWN_ERROR',
          message:
            'An unexpected error occurred while contacting the AI service.',
        })
      );
    }

    const status = error.response?.status;
    const responseData: unknown = error.response?.data;
    const originalRequest = error.config;

    if (
      error.response &&
      status !== 204 &&
      status !== 205 &&
      (hasHtmlContentType(error.response) ||
        looksLikeHtmlDocument(responseData))
    ) {
      return Promise.reject(
        new BrainClientError(
          {
            code: 'INVALID_RESPONSE',
            message:
              'Expected a JSON response from the AI service, but received HTML.',
          },
          status
        )
      );
    }

    const parsedEnvelope = brainErrorEnvelopeSchema.safeParse(responseData);

    const isTokenExpired401 =
      status === 401 &&
      parsedEnvelope.success &&
      parsedEnvelope.data.error.details.some(
        (detail) => detail.issue === 'token_expired'
      );

    if (
      isTokenExpired401 &&
      originalRequest &&
      !originalRequest._skipAuth &&
      !originalRequest._brainRetry &&
      tokenStorage.getActiveNode() === 'cloud' &&
      originalRequest._brainSessionGeneration !== undefined &&
      tokenStorage.getSessionGeneration('cloud') ===
        originalRequest._brainSessionGeneration &&
      Boolean(tokenStorage.getRefreshToken('cloud'))
    ) {
      originalRequest._brainRetry = true;
      const expectedGeneration = originalRequest._brainSessionGeneration;

      let refreshedToken: string;
      try {
        refreshedToken = await refreshCloudAccessToken();
      } catch (refreshError: unknown) {
        if (axios.isCancel(refreshError)) {
          return Promise.reject(refreshError);
        }

        const stillSameCloudSession =
          tokenStorage.getActiveNode() === 'cloud' &&
          tokenStorage.getSessionGeneration('cloud') === expectedGeneration;

        if (stillSameCloudSession && isDefinitiveRefreshFailure(refreshError)) {
          endExpiredCloudSession();
        }

        return Promise.reject(
          toBrainClientErrorFromEnvelope(parsedEnvelope.data, status)
        );
      }

      if (
        tokenStorage.getActiveNode() !== 'cloud' ||
        tokenStorage.getSessionGeneration('cloud') !== expectedGeneration
      ) {
        return Promise.reject(
          new axios.CanceledError('Cloud session changed during token refresh')
        );
      }

      originalRequest.headers.Authorization = `Bearer ${refreshedToken}`;
      return brainClient(originalRequest);
    }

    if (parsedEnvelope.success) {
      return Promise.reject(
        toBrainClientErrorFromEnvelope(parsedEnvelope.data, status)
      );
    }

    if (error.code === 'ECONNABORTED' || error.code === 'ETIMEDOUT') {
      return Promise.reject(
        new BrainClientError(
          {
            code: 'TIMEOUT',
            message: 'The AI service took too long to respond.',
          },
          status
        )
      );
    }

    if (!error.response) {
      return Promise.reject(
        new BrainClientError({
          code: 'NETWORK_ERROR',
          message: 'Could not reach the AI service.',
        })
      );
    }

    if (status === 503) {
      return Promise.reject(
        new BrainClientError(
          {
            code: 'DEPENDENCY_UNAVAILABLE',
            message: 'The AI service is temporarily unavailable.',
          },
          503
        )
      );
    }

    if (status !== undefined && status >= 500) {
      return Promise.reject(
        new BrainClientError(
          {
            code: 'INTERNAL_ERROR',
            message: 'The AI service encountered an unexpected server error.',
          },
          status
        )
      );
    }

    if (status === 404) {
      return Promise.reject(
        new BrainClientError(
          {
            code: 'NOT_FOUND',
            message: 'The requested AI resource was not found.',
          },
          404
        )
      );
    }

    return Promise.reject(
      new BrainClientError(
        {
          code: 'UNKNOWN_ERROR',
          message: 'The AI service returned an unexpected error.',
        },
        status
      )
    );
  }
);

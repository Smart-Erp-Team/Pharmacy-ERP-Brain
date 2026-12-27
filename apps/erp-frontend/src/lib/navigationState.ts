/**
 * Safe same-origin router location state for context-aware Back navigation
 * across detail screens (e.g., Invoice -> Order -> Back to Invoice).
 */

export interface DetailReturnContext {
  readonly returnTo: string;
  readonly returnLabel: string;
}

export interface DetailReturnLocationState {
  readonly detailReturn: DetailReturnContext;
}

export function createDetailReturnState(
  returnTo: string,
  returnLabel: string
): DetailReturnLocationState {
  return {
    detailReturn: {
      returnTo,
      returnLabel,
    },
  };
}

function isSafeRelativePath(path: string): boolean {
  return path.startsWith('/') && !path.startsWith('//') && !path.includes('\\');
}

export function readDetailReturnContext(
  state: unknown
): DetailReturnContext | null {
  if (
    typeof state !== 'object' ||
    state === null ||
    !('detailReturn' in state)
  ) {
    return null;
  }
  const candidate = (state as { detailReturn?: unknown }).detailReturn;
  if (typeof candidate !== 'object' || candidate === null) {
    return null;
  }
  const returnTo =
    'returnTo' in candidate && typeof candidate.returnTo === 'string'
      ? candidate.returnTo.trim()
      : '';
  const returnLabel =
    'returnLabel' in candidate && typeof candidate.returnLabel === 'string'
      ? candidate.returnLabel.trim()
      : '';

  if (!returnTo || !returnLabel || !isSafeRelativePath(returnTo)) {
    return null;
  }
  return { returnTo, returnLabel };
}

export const FORECAST_AXIS_TICK = {
  fontSize: 11,
  fill: 'var(--color-text-muted)',
} as const;

export const FORECAST_CHART_MARGIN = {
  top: 12,
  right: 16,
  bottom: 8,
  left: 4,
} as const;

export const FORECAST_TOOLTIP_CURSOR = {
  stroke: 'var(--color-border-strong)',
  strokeDasharray: '3 3',
} as const;

export const FORECAST_ACTUAL_DOT = {
  r: 3,
  fill: 'var(--color-primary)',
  strokeWidth: 0,
} as const;

export const FORECAST_PREDICTED_DOT = {
  r: 3,
  fill: 'var(--color-ai)',
  strokeWidth: 0,
} as const;

export const FORECAST_ACTUAL_ACTIVE_DOT = {
  r: 5,
  fill: 'var(--color-primary)',
  stroke: 'var(--color-surface)',
  strokeWidth: 2,
} as const;

export const FORECAST_PREDICTED_ACTIVE_DOT = {
  r: 5,
  fill: 'var(--color-ai)',
  stroke: 'var(--color-surface)',
  strokeWidth: 2,
} as const;

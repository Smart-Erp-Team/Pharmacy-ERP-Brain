# AI Components Guide

This guide documents the two implemented AI presentation components in
`src/components/ai/`. Their props are **provisional** and may change when the
official AI Output Contract is defined. The components display supplied data;
they do not fetch AI results or perform business actions.

## `InsightCard`

### Purpose and current behavior

`InsightCard` presents one AI-generated insight with a title, description,
severity badge, and optional confidence and generation time. It does not include
an approval or action control.

- **File:** `src/components/ai/InsightCard.tsx`
- **Import:** `../../../components/ai/InsightCard` from a feature page under
  `src/features/<feature>/pages/`
- **Tests:** `src/components/ai/InsightCard.test.tsx`

### Props

| Prop | Type | Required | Current behavior |
| --- | --- | --- | --- |
| `title` | `string` | Yes | Passed to the card heading. |
| `description` | `string` | Yes | Displayed as the insight text. |
| `severity` | `InsightSeverity` | Yes | Shows a badge: `high` → danger, `medium` → warning, `low` → success, `unassessed` → neutral. |
| `confidence` | `number` | No | Finite non-negative values at or below `1` are treated as fractions; values above `1` as percentages. The rounded result is capped at 100%; negative and non-finite values are omitted. Thus `1` displays as `100%`. |
| `generatedAt` | `string` | No | Blank values are omitted. Parseable dates display in an `en-US` medium-date/short-time format inside `<time>`; invalid non-empty values display as trimmed plain text. |
| `className` | `string` | No | Passed to the shared `Card`; defaults to an empty string. |

`InsightSeverity` is the union `'low' | 'medium' | 'high' | 'unassessed'`.
`InsightCardProps` is exported from the same module.

### Usage

```tsx
import { InsightCard } from '../../../components/ai/InsightCard';

<InsightCard
  title="Demand increase detected"
  description="Recent demand is above the expected range."
  severity="medium"
  confidence={0.84}
  generatedAt="2026-12-02T10:30:00Z"
/>
```

### Suggested ERP placement

Consider using it in a dashboard insight feed, a product or inventory detail
panel, or a replenishment review section. These are suggested placements, not
existing integrations.

## `ForecastChart`

### Purpose and current behavior

`ForecastChart` visualizes supplied historical actual demand, predicted demand,
optional confidence bounds, and seasonal indicators using Recharts. It is a
static chart exposed as an image with an accessible summary; its legend is a
named semantic list. It has loading, unavailable, empty, and chart states.

- **File:** `src/components/ai/ForecastChart.tsx`
- **Import:** `../../../components/ai/ForecastChart` from a feature page under
  `src/features/<feature>/pages/`
- **Tests:** `src/components/ai/ForecastChart.test.tsx`
- **Helper:** `src/components/ai/forecastChartUtils.ts` exports
  `toFiniteOrNull` and `normalizeConfidenceRange` for numeric cleanup and bound
  normalization.

### Data types

```ts
interface ForecastDataPoint {
  date: string;
  actual?: number | null;
  predicted?: number | null;
  lowerBound?: number | null;
  upperBound?: number | null;
}

interface ForecastSeasonalIndicator {
  label: string;
  date?: string;
}
```

Both types are exported from `ForecastChart.tsx`. A confidence band is included
only when both bounds are finite; reversed finite bounds are sorted into
ascending order. Non-finite actuals, predictions, or bounds are treated as
missing. Dates are required strings in the TypeScript type, but the component
does not validate date format at runtime.

### Props

| Prop | Type | Required | Current behavior |
| --- | --- | --- | --- |
| `data` | `readonly ForecastDataPoint[] \| null` | No | `undefined`/`null` is unavailable unless loading. An empty array or data with no finite plotted values shows the empty state when not loading or explicitly unavailable. |
| `title` | `string` | No | Card heading and part of the chart’s accessible summary; defaults to `Sales & Demand Forecast`. |
| `description` | `string` | No | Optional card-header description. |
| `modelLabel` | `string` | No | Optional `Model:` badge. |
| `periodLabel` | `string` | No | Optional `Period:` badge. |
| `seasonalIndicators` | `readonly (string \| ForecastSeasonalIndicator)[]` | No | Each label appears as a badge. An indicator with a date gets a chart reference line only when its date exactly matches a data point. Blank labels are filtered out. |
| `isLoading` | `boolean` | No | Shows a labeled loading status; takes precedence over unavailable/data states. Defaults to `false`. |
| `unavailable` | `boolean` | No | Forces the unavailable alert when not loading. Defaults to `false`. |
| `unavailableReason` | `string` | No | Alert text; defaults to `Forecast telemetry is currently unavailable.` |
| `emptyTitle` | `string` | No | Empty-state title; defaults to `No forecast data`. |
| `emptyDescription` | `string` | No | Empty-state description; defaults to `Historical demand and forecast points are not available for this selection.` |
| `unitLabel` | `string` | No | Optional Y-axis label and accessible-summary context. |
| `height` | `number` | No | Chart height in pixels; defaults to `260`. |
| `className` | `string` | No | Passed to the shared `Card`; defaults to an empty string. |

`ForecastChartProps` is exported from the same module. The rendered-state order
is loading, unavailable, empty, then chart.

### Usage

```tsx
import { ForecastChart } from '../../../components/ai/ForecastChart';

<ForecastChart
  title="Amoxicillin demand forecast"
  description="Historical demand and model projection"
  data={[
    { date: '2026-12-01', actual: 18 },
    { date: '2026-12-02', predicted: 22, lowerBound: 17, upperBound: 28 },
  ]}
  unitLabel="Units"
  modelLabel="Model v1"
  periodLabel="Next 14 days"
/>
```

### Suggested ERP placement

Consider a demand-planning dashboard, inventory/replenishment planning view, or
product analytics section. These are suggested placements; no ERP screen is
currently wired to this component.

## Integration notes and limitations

- The official AI Output Contract is not yet available. Treat these presentational
  props and locally defined types as provisional; adapt future contract data at
  the integration boundary rather than assuming these shapes are final.
- These components accept data as props. They do not call the ERP API or Brain
  service, manage query/loading lifecycle beyond the supplied display states, or
  persist results.
- AI output is explanatory and advisory. `InsightCard` and `ForecastChart` only
  present information; they must not trigger purchasing, inventory, approval,
  or other business actions. Any action workflow needs its own explicit user
  review and authorization.
- `confidence` is formatted for display, not calibrated or interpreted as a
  business decision threshold. Values above 100 are capped for display.
- `ForecastChart` filters invalid numeric values but does not validate date
  strings, model metadata, units, or the business meaning of the supplied series.

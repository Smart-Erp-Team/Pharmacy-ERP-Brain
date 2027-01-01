/** @vitest-environment jsdom */
import { describe, it, expect, afterEach } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import { formatLocalTimestamp } from '../../lib/dateUtils';
import { InsightCard, type InsightSeverity } from './InsightCard';

afterEach(() => {
  cleanup();
});

describe('InsightCard', () => {
  it('renders the insight title and description', () => {
    render(
      <InsightCard
        title="Elevated demand detected"
        description="Amoxicillin 500mg sales velocity increased by 35% over the last 7 days."
        severity="high"
      />
    );

    expect(
      screen.getByRole('heading', { name: 'Elevated demand detected' })
    ).toBeDefined();
    expect(
      screen.getByText(
        'Amoxicillin 500mg sales velocity increased by 35% over the last 7 days.'
      )
    ).toBeDefined();
  });

  it.each<{ severity: InsightSeverity; label: string }>([
    { severity: 'high', label: 'High' },
    { severity: 'medium', label: 'Medium' },
    { severity: 'low', label: 'Low' },
    { severity: 'unassessed', label: 'Unassessed' },
  ])(
    'renders the $label severity badge for "$severity"',
    ({ severity, label }) => {
      render(
        <InsightCard
          title="Stock risk insight"
          description="Projected stock coverage is below supplier lead time."
          severity={severity}
        />
      );

      expect(screen.getByText(label)).toBeDefined();
    }
  );

  it('renders confidence as a percentage using explicit confidenceUnit contract', () => {
    const { rerender } = render(
      <InsightCard
        title="Demand spike"
        description="Unusual weekday volume."
        severity="medium"
        confidence={0.856}
      />
    );

    expect(screen.getByText(/Confidence:/i)).toBeDefined();
    expect(screen.getByText('86%')).toBeDefined();

    rerender(
      <InsightCard
        title="Demand spike"
        description="Unusual weekday volume."
        severity="medium"
        confidence={1}
        confidenceUnit="percent"
      />
    );

    expect(screen.getByText('1%')).toBeDefined();

    rerender(
      <InsightCard
        title="Demand spike"
        description="Unusual weekday volume."
        severity="medium"
        confidence={92}
        confidenceUnit="percent"
      />
    );

    expect(screen.getByText('92%')).toBeDefined();
  });

  it.each([
    { confidence: 0, confidenceUnit: 'fraction' as const, expected: '0%' },
    { confidence: 0.5, confidenceUnit: 'fraction' as const, expected: '50%' },
    { confidence: 1, confidenceUnit: 'fraction' as const, expected: '100%' },
    { confidence: 1, confidenceUnit: 'percent' as const, expected: '1%' },
    { confidence: 50, confidenceUnit: 'percent' as const, expected: '50%' },
    { confidence: 100, confidenceUnit: 'percent' as const, expected: '100%' },
  ])(
    'formats confidence $confidence ($confidenceUnit) as $expected',
    ({ confidence, confidenceUnit, expected }) => {
      render(
        <InsightCard
          title="Confidence boundary"
          description="Boundary value review."
          severity="low"
          confidence={confidence}
          confidenceUnit={confidenceUnit}
        />
      );

      expect(screen.getByText(expected)).toBeDefined();
    }
  );

  it.each([
    {
      confidence: -0.1,
      confidenceUnit: 'fraction' as const,
      label: 'negative fraction',
    },
    {
      confidence: 1.5,
      confidenceUnit: 'fraction' as const,
      label: 'out-of-range fraction',
    },
    {
      confidence: 92,
      confidenceUnit: 'fraction' as const,
      label: 'unmarked percent as fraction',
    },
    {
      confidence: 150,
      confidenceUnit: 'percent' as const,
      label: 'out-of-range percent',
    },
    {
      confidence: Number.NaN,
      confidenceUnit: 'fraction' as const,
      label: 'NaN',
    },
    {
      confidence: Number.POSITIVE_INFINITY,
      confidenceUnit: 'fraction' as const,
      label: 'positive infinity',
    },
    {
      confidence: Number.NEGATIVE_INFINITY,
      confidenceUnit: 'fraction' as const,
      label: 'negative infinity',
    },
  ])('omits $label confidence values', ({ confidence, confidenceUnit }) => {
    render(
      <InsightCard
        title="Invalid confidence"
        description="Confidence should be omitted."
        severity="low"
        confidence={confidence}
        confidenceUnit={confidenceUnit}
      />
    );

    expect(screen.queryByText(/Confidence:/i)).toBeNull();
  });

  it('renders the generation timestamp when provided', () => {
    render(
      <InsightCard
        title="Reorder alert"
        description="Coverage dropped under 3 days."
        severity="high"
        generatedAt="2026-12-02T10:30:00Z"
      />
    );

    expect(screen.getByText(/Generated:/i)).toBeDefined();
    const timeElement = screen.getByText((_, element) => {
      return element?.tagName.toLowerCase() === 'time';
    });
    expect(timeElement.getAttribute('dateTime')).toBe(
      '2026-12-02T10:30:00.000Z'
    );
    expect(timeElement.textContent).toBe(
      formatLocalTimestamp('2026-12-02T10:30:00Z')
    );
  });

  it.each([
    { generatedAt: '', label: 'empty' },
    { generatedAt: '   ', label: 'whitespace-only' },
  ])('omits $label generation timestamps', ({ generatedAt }) => {
    render(
      <InsightCard
        title="Missing timestamp"
        description="No timestamp should be shown."
        severity="low"
        generatedAt={generatedAt}
      />
    );

    expect(screen.queryByText(/Generated:/i)).toBeNull();
  });

  it('renders invalid non-empty timestamps as plain text', () => {
    render(
      <InsightCard
        title="Invalid timestamp"
        description="An unparseable timestamp is still shown."
        severity="low"
        generatedAt="  not-a-timestamp  "
      />
    );

    expect(screen.getByText('Generated: not-a-timestamp')).toBeDefined();
    expect(
      screen.queryByText(
        (_, element) => element?.tagName.toLowerCase() === 'time'
      )
    ).toBeNull();
  });

  it('omits optional confidence and generation timestamp when not provided', () => {
    render(
      <InsightCard
        title="Baseline telemetry"
        description="Demand remains within expected seasonal bounds."
        severity="low"
      />
    );

    expect(screen.queryByText(/Confidence:/i)).toBeNull();
    expect(screen.queryByText(/Generated:/i)).toBeNull();
  });
});

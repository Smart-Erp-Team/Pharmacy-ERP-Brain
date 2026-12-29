/** @vitest-environment jsdom */
import { describe, it, expect, afterEach, vi } from 'vitest';
import { cleanup, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Button } from '../ui/Button';
import { ForecastChart, type ForecastDataPoint } from './ForecastChart';
import { ForecastChartTooltip } from './ForecastChartTooltip';
import {
  groupSeasonalIndicatorsByDate,
  normalizeConfidenceRange,
} from './forecastChartUtils';

afterEach(() => {
  cleanup();
});

const SAMPLE_DATA: ForecastDataPoint[] = [
  { date: '2026-12-01', actual: 18 },
  { date: '2026-12-02', actual: 22 },
  {
    date: '2026-12-03',
    predicted: 25,
    lowerBound: 20,
    upperBound: 30,
  },
  {
    date: '2026-12-04',
    predicted: 28,
    lowerBound: 22,
    upperBound: 80,
  },
];

describe('ForecastChart', () => {
  it('renders actual, predicted, and confidence band chart elements via ResponsiveContainer', () => {
    render(<ForecastChart data={SAMPLE_DATA} unitLabel="Units" />);

    expect(
      screen.getByRole('heading', { name: 'Sales & Demand Forecast' })
    ).toBeDefined();

    const legend = screen.getByRole('list', { name: 'Forecast chart legend' });
    expect(within(legend).getByText('Actual demand')).toBeDefined();
    expect(within(legend).getByText('Predicted demand')).toBeDefined();
    expect(within(legend).getByText('Confidence band')).toBeDefined();

    const chart = screen.getByRole('img', {
      name: 'Sales & Demand Forecast. Actual demand ranges from 18 to 22, Predicted demand ranges from 25 to 28, Confidence band ranges from 20 to 80. Dates from 2026-12-01 through 2026-12-04. Unit: Units.',
    });
    expect(within(chart).getByText('2026-12-01')).toBeDefined();
    expect(within(chart).getByText('2026-12-02')).toBeDefined();
    expect(within(chart).getByText('2026-12-03')).toBeDefined();
    expect(within(chart).getByText('2026-12-04')).toBeDefined();
    expect(within(chart).getByText('Units')).toBeDefined();
    // upperBound (80) expands the Y-axis domain above predicted (28)
    expect(within(chart).getByText('80')).toBeDefined();
  });

  it('shows only legend items whose series contain valid finite values', () => {
    const { rerender } = render(
      <ForecastChart
        data={[
          { date: '2026-12-01', actual: 12 },
          { date: '2026-12-02', actual: 15 },
        ]}
      />
    );

    let legend = screen.getByRole('list', { name: 'Forecast chart legend' });
    expect(within(legend).getByText('Actual demand')).toBeDefined();
    expect(within(legend).queryByText('Predicted demand')).toBeNull();
    expect(within(legend).queryByText('Confidence band')).toBeNull();

    rerender(
      <ForecastChart
        data={[
          { date: '2026-12-01', predicted: 14 },
          { date: '2026-12-02', predicted: 19 },
        ]}
      />
    );

    legend = screen.getByRole('list', { name: 'Forecast chart legend' });
    expect(within(legend).queryByText('Actual demand')).toBeNull();
    expect(within(legend).getByText('Predicted demand')).toBeDefined();
    expect(within(legend).queryByText('Confidence band')).toBeNull();
  });

  it('requires both finite lowerBound and upperBound to show the confidence band', () => {
    render(
      <ForecastChart
        data={[
          { date: '2026-12-01', predicted: 14, lowerBound: 10 },
          {
            date: '2026-12-02',
            predicted: 18,
            lowerBound: 12,
            upperBound: Number.NaN,
          },
        ]}
      />
    );

    const legend = screen.getByRole('list', { name: 'Forecast chart legend' });
    expect(within(legend).getByText('Predicted demand')).toBeDefined();
    expect(within(legend).queryByText('Confidence band')).toBeNull();
  });

  it('normalizes reversed finite confidence bounds', () => {
    expect(normalizeConfidenceRange(80, 20)).toEqual([20, 80]);
    expect(normalizeConfidenceRange(90, 30)).toEqual([30, 90]);

    render(
      <ForecastChart
        data={[
          {
            date: '2026-12-01',
            predicted: 50,
            lowerBound: 80,
            upperBound: 20,
          },
          {
            date: '2026-12-02',
            predicted: 55,
            lowerBound: 90,
            upperBound: 30,
          },
        ]}
      />
    );

    expect(
      screen.getByRole('img', { name: /Sales & Demand Forecast/ })
    ).toBeDefined();
    expect(
      within(
        screen.getByRole('list', { name: 'Forecast chart legend' })
      ).getByText('Confidence band')
    ).toBeDefined();
    expect(screen.queryByRole('application')).toBeNull();
  });

  it('ignores non-finite and null values without converting them to zero', () => {
    const { rerender } = render(
      <ForecastChart
        data={[
          {
            date: '2026-12-01',
            actual: Number.NaN,
            predicted: Number.POSITIVE_INFINITY,
            lowerBound: Number.NEGATIVE_INFINITY,
            upperBound: 10,
          },
          { date: '2026-12-02', actual: null, predicted: undefined },
        ]}
      />
    );

    expect(screen.getByText('No forecast data')).toBeDefined();
    expect(
      screen.queryByRole('list', { name: 'Forecast chart legend' })
    ).toBeNull();

    rerender(
      <ForecastChart
        data={[
          { date: '2026-12-01', actual: 18 },
          { date: '2026-12-02', actual: null, predicted: Number.NaN },
          { date: '2026-12-03', actual: 24 },
        ]}
      />
    );

    const legend = screen.getByRole('list', { name: 'Forecast chart legend' });
    expect(within(legend).getByText('Actual demand')).toBeDefined();
    expect(within(legend).queryByText('Predicted demand')).toBeNull();

    const chart = screen.getByRole('img', {
      name: 'Sales & Demand Forecast. Actual demand ranges from 18 to 24. Dates from 2026-12-01 through 2026-12-03.',
    });
    expect(within(chart).getByText('2026-12-01')).toBeDefined();
    expect(within(chart).getByText('2026-12-02')).toBeDefined();
    expect(within(chart).getByText('2026-12-03')).toBeDefined();
  });

  it('renders loading state without inventing chart series', () => {
    render(<ForecastChart isLoading data={SAMPLE_DATA} />);

    expect(
      screen.getByRole('status', { name: 'Loading demand forecast' })
    ).toBeDefined();
    expect(
      screen.queryByRole('list', { name: 'Forecast chart legend' })
    ).toBeNull();
  });

  it('renders unavailable state when unavailable or data is null/undefined', () => {
    const { rerender } = render(
      <ForecastChart
        unavailable
        unavailableReason="Brain forecasting service offline."
      />
    );

    expect(screen.getByText('Forecast unavailable')).toBeDefined();
    expect(
      screen.getByText('Brain forecasting service offline.')
    ).toBeDefined();
    expect(
      screen.queryByRole('list', { name: 'Forecast chart legend' })
    ).toBeNull();

    rerender(<ForecastChart data={null} />);
    expect(screen.getByText('Forecast unavailable')).toBeDefined();

    rerender(<ForecastChart />);
    expect(screen.getByText('Forecast unavailable')).toBeDefined();
  });

  it('renders empty state when data array is empty', () => {
    render(<ForecastChart data={[]} />);

    expect(screen.getByText('No forecast data')).toBeDefined();
    expect(
      screen.queryByRole('list', { name: 'Forecast chart legend' })
    ).toBeNull();
  });

  it('renders optional metadata and plots seasonal reference lines only for matching dates', () => {
    render(
      <ForecastChart
        data={SAMPLE_DATA}
        title="Amoxicillin Forecast"
        description="14-day demand projection"
        modelLabel="LightGBM v1.2"
        periodLabel="Dec 1 – Dec 14"
        unitLabel="Units"
        seasonalIndicators={[
          'Flu season',
          { label: 'Ramadan peak', date: '2026-12-04' },
          { label: 'Out-of-range holiday', date: '2026-12-25' },
        ]}
      />
    );

    expect(
      screen.getByRole('heading', { name: 'Amoxicillin Forecast' })
    ).toBeDefined();
    expect(screen.getByText('14-day demand projection')).toBeDefined();
    expect(screen.getByText('Model: LightGBM v1.2')).toBeDefined();
    expect(screen.getByText('Period: Dec 1 – Dec 14')).toBeDefined();
    expect(screen.getByText('Flu season')).toBeDefined();
    expect(screen.getByText('Out-of-range holiday')).toBeDefined();

    const chart = screen.getByRole('img', {
      name: 'Amoxicillin Forecast. Actual demand ranges from 18 to 22, Predicted demand ranges from 25 to 28, Confidence band ranges from 20 to 80. Dates from 2026-12-01 through 2026-12-04. Unit: Units.',
    });
    expect(within(chart).getByText('Ramadan peak')).toBeDefined();
    expect(within(chart).queryByText('Out-of-range holiday')).toBeNull();
    expect(within(chart).queryByRole('application')).toBeNull();
  });

  it('omits optional metadata badges when not provided', () => {
    render(<ForecastChart data={SAMPLE_DATA} />);

    expect(screen.queryByText(/Model:/i)).toBeNull();
    expect(screen.queryByText(/Period:/i)).toBeNull();
  });

  it('groups seasonal indicators sharing the same date to prevent overlapping labels', () => {
    const grouped = groupSeasonalIndicatorsByDate(
      [
        { label: 'Ramadan peak', date: '2026-12-04' },
        { label: 'Flu surge', date: '2026-12-04' },
        { label: 'Holiday', date: '2026-12-25' },
      ],
      new Set(['2026-12-04'])
    );
    expect(grouped).toEqual([
      { date: '2026-12-04', label: 'Ramadan peak · Flu surge' },
    ]);
  });

  it('formats confidence band tuples cleanly in ForecastChartTooltip with unitLabel', () => {
    render(
      <ForecastChartTooltip
        active
        label="2026-12-04"
        unitLabel="Boxes"
        payload={[
          {
            dataKey: 'predicted',
            name: 'Predicted demand',
            value: 28,
            color: 'var(--color-ai)',
          },
          {
            dataKey: 'confidenceRange',
            name: 'Confidence band',
            value: [22, 80],
          },
        ]}
      />
    );
    expect(screen.getByText('2026-12-04')).toBeDefined();
    expect(screen.getByText('28 Boxes')).toBeDefined();
    expect(screen.getByText('22 – 80 Boxes')).toBeDefined();
  });

  it('renders confidenceLabel badge without a Model prefix', () => {
    render(
      <ForecastChart
        data={SAMPLE_DATA}
        confidenceLabel="High confidence"
        periodLabel="Next 7 days"
      />
    );

    expect(screen.getByText('High confidence')).toBeDefined();
    expect(screen.queryByText(/Model:/i)).toBeNull();
  });

  it('renders unavailableAction inside the degraded alert and triggers Retry', async () => {
    const user = userEvent.setup();
    const onRetry = vi.fn();

    render(
      <ForecastChart
        unavailable
        unavailableReason="The AI service is temporarily unavailable."
        unavailableAction={
          <Button variant="secondary" size="sm" onClick={onRetry}>
            Try again
          </Button>
        }
      />
    );

    expect(screen.getByText('Forecast unavailable')).toBeDefined();
    expect(
      screen.getByText('The AI service is temporarily unavailable.')
    ).toBeDefined();
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(onRetry).toHaveBeenCalledTimes(1);
  });
});

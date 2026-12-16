/** @vitest-environment jsdom */
import { cleanup, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { delay, http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import { Route, Routes } from 'react-router-dom';
import {
  afterAll,
  afterEach,
  beforeAll,
  describe,
  expect,
  it,
  vi,
} from 'vitest';
import { StageGate } from '../routes/StageGate';
import { PATHS } from '../routes/paths';
import { handlers } from '../mocks/handlers';
import { renderWithProviders } from './renderWithProviders';

const server = setupServer(...handlers);

beforeAll(() => server.listen());
afterEach(() => {
  vi.unstubAllEnvs();
  cleanup();
  server.resetHandlers();
});
afterAll(() => server.close());

describe('StageGate', () => {
  it('shows an accessible loading state while capabilities are pending', async () => {
    server.use(
      http.get('*/api/v1/canonical/capabilities', async () => {
        await delay(150);
        return HttpResponse.json({
          stage: 2,
          runtime_mode: 'BranchLocal',
          supported_reads: [],
          supported_writes: [],
        });
      })
    );

    renderWithProviders(
      <StageGate>
        <div>POS Sales Workspace</div>
      </StageGate>
    );

    expect(screen.getByRole('status')).toBeDefined();
    expect(screen.getByText(/checking server capabilities/i)).toBeDefined();
    expect(screen.queryByText('POS Sales Workspace')).toBeNull();

    expect(await screen.findByText('POS Sales Workspace')).toBeDefined();
  });

  it.each([2, 3])(
    'renders children for local stage %i even without canonical endpoints',
    async (stage) => {
      server.use(
        http.get('*/api/v1/canonical/capabilities', () =>
          HttpResponse.json({
            stage,
            runtime_mode: 'BranchLocal',
            supported_reads: [],
            supported_writes: [],
          })
        )
      );

      renderWithProviders(
        <StageGate minStage={2}>
          <div>POS Sales Workspace</div>
        </StageGate>
      );

      expect(await screen.findByText('POS Sales Workspace')).toBeDefined();
      expect(screen.queryByTestId('stage-gate-unavailable')).toBeNull();
      expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
    }
  );

  it('renders dedicated Stage 2 unavailable screen (not 403 Forbidden) when server reports stage 1', async () => {
    server.use(
      http.get('*/api/v1/canonical/capabilities', () =>
        HttpResponse.json({
          stage: 1,
          runtime_mode: 'Cloud',
          supported_reads: ['canonical.products', 'canonical.inventory'],
          supported_writes: [
            'canonical.configuration.products',
            'canonical.configuration.reorder_rules',
          ],
        })
      )
    );

    renderWithProviders(
      <Routes>
        <Route path={PATHS.HOME} element={<div>Overview Home</div>} />
        <Route
          path={PATHS.SALES_ORDERS}
          element={
            <StageGate minStage={2} homePath={PATHS.HOME}>
              <div>POS Sales Workspace</div>
            </StageGate>
          }
        />
      </Routes>,
      { initialEntries: [PATHS.SALES_ORDERS] }
    );

    expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
    expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
    expect(screen.queryByText('POS Sales Workspace')).toBeNull();
    expect(screen.getByText(/Stage 2 unavailable/i)).toBeDefined();
    expect(
      screen.getByText(/reports Stage 1 \(Cloud runtime\)/i)
    ).toBeDefined();

    const user = userEvent.setup();
    const backLink = screen.getByRole('link', { name: /back to overview/i });
    await user.click(backLink);

    expect(await screen.findByText('Overview Home')).toBeDefined();
  });

  it('renders dedicated unavailable screen on capabilities error and recovers when Retry succeeds', async () => {
    let attempt = 0;
    server.use(
      http.get('*/api/v1/canonical/capabilities', () => {
        attempt += 1;
        if (attempt === 1) {
          return HttpResponse.json(
            {
              error: {
                code: 'INTERNAL_SERVER_ERROR',
                message: 'Capabilities gateway down',
                details: [],
                trace_id: 'trace-stage-503',
              },
            },
            { status: 503 }
          );
        }
        return HttpResponse.json({
          stage: 2,
          runtime_mode: 'Cloud',
          supported_reads: ['canonical.sales'],
          supported_writes: [],
        });
      })
    );

    renderWithProviders(
      <StageGate>
        <div>Stage 2 Sales History</div>
      </StageGate>
    );

    expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
    expect(screen.queryByTestId('role-gate-forbidden')).toBeNull();
    expect(screen.getByText(/Capabilities gateway down/i)).toBeDefined();

    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: /retry/i }));

    await waitFor(() => {
      expect(screen.getByText('Stage 2 Sales History')).toBeDefined();
    });
    expect(attempt).toBe(2);
  });
});

it('keeps the direct URL recovery notice without stage numbers in production', async () => {
  vi.stubEnv('DEV', false);
  server.use(
    http.get('*/api/v1/canonical/capabilities', () =>
      HttpResponse.json({
        stage: 1,
        runtime_mode: 'Cloud',
        supported_reads: [],
        supported_writes: [],
      })
    )
  );
  renderWithProviders(
    <StageGate>
      <p>Restricted sales</p>
    </StageGate>
  );
  expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
  expect(screen.getByText('Feature unavailable')).toBeDefined();
  expect(screen.queryByText(/Stage [123]|Restricted sales/i)).toBeNull();
  expect(
    screen.getByRole('link', { name: 'Back to overview' }).getAttribute('href')
  ).toBe(PATHS.HOME);
});

it('keeps the retry action but hides stages echoed by a server error in production', async () => {
  vi.stubEnv('DEV', false);
  server.use(
    http.get('*/api/v1/canonical/capabilities', () =>
      HttpResponse.json(
        {
          error: {
            code: 'INTERNAL_SERVER_ERROR',
            message: 'Stage 2 unavailable at gateway',
            details: [],
            trace_id: 'prod-gate-503',
          },
        },
        { status: 503 }
      )
    )
  );
  renderWithProviders(
    <StageGate>
      <p>Restricted sales</p>
    </StageGate>
  );
  expect(await screen.findByTestId('stage-gate-unavailable')).toBeDefined();
  expect(screen.queryByText(/Stage [123]|Restricted sales/i)).toBeNull();
  expect(screen.getByRole('button', { name: /retry/i })).toBeDefined();
});

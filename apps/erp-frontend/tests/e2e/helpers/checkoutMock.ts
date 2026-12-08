import { test as base } from '@playwright/test';
import { getResponse } from 'msw';
import { createServer } from 'vite';
import { normalizeCompleteSalesOrderResult } from '../../../src/lib/api/salesNormalizers.ts';
import { SEEDED_ORDER_DT_DRAFT_ID } from './salesStage2.ts';

interface CheckoutMock {
  origin: string;
  receipts: ReturnType<typeof normalizeCompleteSalesOrderResult>[];
  read: (path: string) => Promise<unknown>;
}

// The MSW handlers live with the test so a browser reload only resets the client.
export const test = base.extend<{ checkoutMock: CheckoutMock }>({
  checkoutMock: async ({ page }, runTest, testInfo) => {
    const server = await createServer({
      cacheDir: 'node_modules/.vite-checkout-e2e-' + testInfo.parallelIndex,
      server: { host: '127.0.0.1', port: 0, hmr: false },
      logLevel: 'error',
      define: {
        'import.meta.env.VITE_ENABLE_MSW': JSON.stringify('false'),
        'import.meta.env.VITE_API_BASE_URL': JSON.stringify('/api/v1'),
        'import.meta.env.VITE_CLOUD_API_URL': JSON.stringify('/api/v1'),
        'import.meta.env.VITE_LOCAL_API_URL': JSON.stringify('/api/v1'),
      },
    });
    try {
      await server.listen();
      const address = server.httpServer?.address();
      if (!address || typeof address === 'string')
        throw new Error('Missing local mock port');
      const origin = 'http://127.0.0.1:' + address.port;
      const { handlers, setMockCapabilities } = await server.ssrLoadModule(
        '/src/mocks/handlers.ts'
      );
      if (
        !Array.isArray(handlers) ||
        typeof setMockCapabilities !== 'function'
      ) {
        throw new Error('Could not load sales MSW handlers');
      }
      setMockCapabilities({ stage: 2, runtime_mode: 'BranchLocal' });
      const receipts: CheckoutMock['receipts'] = [];
      const completePath =
        '/api/v1/sales-orders/' + SEEDED_ORDER_DT_DRAFT_ID + '/complete';
      let authorization = '';
      async function dispatch(request: Request) {
        const response = await getResponse(handlers, request);
        if (!response)
          throw new Error('Unhandled local mock request: ' + request.url);
        return response;
      }
      await page.route('**/api/v1/**', async (route) => {
        const incoming = route.request();
        const headers = await incoming.allHeaders();
        if (headers.authorization) authorization = headers.authorization;
        const response = await dispatch(
          new Request(incoming.url(), {
            method: incoming.method(),
            headers,
            body: incoming.postData(),
          })
        );
        if (
          incoming.method() === 'POST' &&
          new URL(incoming.url()).pathname === completePath &&
          response.ok
        ) {
          receipts.push(
            normalizeCompleteSalesOrderResult(await response.clone().json())
          );
          if (receipts.length === 1) return route.abort('failed');
        }
        await route.fulfill({
          status: response.status,
          headers: Object.fromEntries(response.headers),
          body: await response.text(),
        });
      });
      await runTest({
        origin,
        receipts,
        async read(path) {
          const response = await dispatch(
            new Request(origin + '/api/v1' + path, {
              headers: { authorization },
            })
          );
          if (!response.ok)
            throw new Error(
              'Mock read failed: ' + path + ' (' + response.status + ')'
            );
          return response.json();
        },
      });
    } finally {
      await server.close();
    }
  },
});

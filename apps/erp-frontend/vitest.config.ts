import os from 'node:os';
import path from 'node:path';
import react from '@vitejs/plugin-react';
import { configDefaults, defineConfig } from 'vitest/config';

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@contracts': path.resolve(import.meta.dirname, '../../contracts'),
    },
  },
  test: {
    css: false,
    pool: 'threads',
    maxWorkers: Math.min(4, os.availableParallelism()),
    testTimeout: 15_000,
    exclude: [...configDefaults.exclude, 'tests/e2e/**'],
  },
});

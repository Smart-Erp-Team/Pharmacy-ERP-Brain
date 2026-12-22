import path from 'node:path';
import { defineConfig } from 'vite';
import react, { reactCompilerPreset } from '@vitejs/plugin-react';
import babel from '@rolldown/plugin-babel';
import tailwindcss from '@tailwindcss/vite';

// https://vite.dev/config/
export default defineConfig({
  resolve: {
    alias: {
      '@contracts': path.resolve(import.meta.dirname, '../../contracts'),
    },
  },
  server: {
    fs: {
      allow: [path.resolve(import.meta.dirname, '../..')],
    },
  },
  plugins: [
    react(),
    babel({
      presets: [reactCompilerPreset()],
    }),
    tailwindcss(),
  ],
  build: {
    rollupOptions: {
      output: {
        manualChunks(id: string) {
          if (!id.includes('node_modules')) {
            return undefined;
          }
          if (id.includes('/recharts/') || id.includes('\\recharts\\')) {
            return 'vendor-recharts';
          }
          if (
            id.includes('/lucide-react/') ||
            id.includes('\\lucide-react\\')
          ) {
            return 'vendor-icons';
          }
          if (
            id.includes('/@tanstack/react-query/') ||
            id.includes('\\@tanstack\\react-query\\')
          ) {
            return 'vendor-query';
          }
          if (id.includes('/zod/') || id.includes('\\zod\\')) {
            return 'vendor-zod';
          }
          if (
            id.includes('/react-router-dom/') ||
            id.includes('\\react-router-dom\\') ||
            id.includes('/react-router/') ||
            id.includes('\\react-router\\')
          ) {
            return 'vendor-router';
          }
          return undefined;
        },
      },
    },
  },
});

import fs from 'node:fs';
import path from 'node:path';
import { defineConfig, loadEnv, type Plugin } from 'vite';
import react, { reactCompilerPreset } from '@vitejs/plugin-react';
import babel from '@rolldown/plugin-babel';
import tailwindcss from '@tailwindcss/vite';

function isNodeModulePkg(id: string, pkg: string): boolean {
  return (
    id.includes(`/node_modules/${pkg}/`) ||
    id.includes(`\\node_modules\\${pkg}\\`)
  );
}

function excludeMswInProd(): Plugin {
  return {
    name: 'exclude-msw-in-prod',
    apply: 'build',
    closeBundle() {
      if (process.env.VITE_ENABLE_MSW === 'true') {
        return;
      }
      const swPath = path.resolve(
        import.meta.dirname,
        'dist',
        'mockServiceWorker.js'
      );
      if (fs.existsSync(swPath)) {
        fs.unlinkSync(swPath);
      }
    },
  };
}

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, import.meta.dirname, '');
  const brainProxyTarget =
    env.VITE_BRAIN_PROXY_TARGET || 'http://127.0.0.1:8000';
  const brainProxyKeepPrefix = env.VITE_BRAIN_PROXY_KEEP_PREFIX === 'true';

  return {
    resolve: {
      alias: {
        '@contracts': path.resolve(import.meta.dirname, '../../contracts'),
      },
    },
    server: {
      fs: {
        allow: [path.resolve(import.meta.dirname, '../..')],
      },
      proxy: {
        '/brain/': {
          target: brainProxyTarget,
          changeOrigin: true,
          ...(brainProxyKeepPrefix
            ? {}
            : { rewrite: (p: string) => p.replace(/^\/brain/, '') }),
        },
      },
    },
    plugins: [
      react(),
      babel({
        presets: [reactCompilerPreset()],
      }),
      tailwindcss(),
      excludeMswInProd(),
    ],
    build: {
      rollupOptions: {
        output: {
          manualChunks(id: string) {
            if (!id.includes('node_modules')) {
              return undefined;
            }
            if (
              isNodeModulePkg(id, 'react') ||
              isNodeModulePkg(id, 'react-dom') ||
              isNodeModulePkg(id, 'scheduler')
            ) {
              return 'vendor-react';
            }
            if (isNodeModulePkg(id, 'recharts')) {
              return 'vendor-recharts';
            }
            if (isNodeModulePkg(id, 'lucide-react')) {
              return 'vendor-icons';
            }
            if (isNodeModulePkg(id, '@tanstack/react-query')) {
              return 'vendor-query';
            }
            if (isNodeModulePkg(id, 'zod')) {
              return 'vendor-zod';
            }
            if (
              isNodeModulePkg(id, 'react-router-dom') ||
              isNodeModulePkg(id, 'react-router')
            ) {
              return 'vendor-router';
            }
            return undefined;
          },
        },
      },
    },
  };
});

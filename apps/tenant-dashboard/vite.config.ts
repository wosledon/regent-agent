import { defineConfig } from 'vitest/config';
import { loadEnv } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', '');
  const backend = env.TENANT_BACKEND_URL || 'http://127.0.0.1:5080';
  const telemetry = env.TENANT_TELEMETRY_URL || 'http://127.0.0.1:5082';
  return {
  plugins: [react()],
  build: {
    rollupOptions: {
      output: {
        manualChunks: {
          react: ['react', 'react-dom', 'react-router-dom'],
          mui: ['@mui/material', '@mui/icons-material', '@emotion/react', '@emotion/styled'],
          query: ['@tanstack/react-query'],
          signalr: ['@microsoft/signalr']
        }
      }
    }
  },
  server: {
    port: 5173,
    proxy: {
      '/v1': backend,
      '/agent/v1': backend,
      '/auth': backend,
      '/telemetry': telemetry,
      '/hubs': { target: backend, ws: true },
      '/openapi': backend
    }
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    exclude: ['e2e/**', 'node_modules/**'],
    testTimeout: 15_000
  }
  };
});

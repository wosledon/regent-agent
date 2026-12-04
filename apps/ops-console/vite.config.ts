import { defineConfig } from 'vitest/config';
import { loadEnv } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, '.', '');
  const backend = env.OPS_BACKEND_URL || 'http://127.0.0.1:5082';
  return {
  plugins: [react()],
  build: {
    rollupOptions: {
      output: {
        manualChunks: {
          react: ['react', 'react-dom', 'react-router-dom'],
          mui: ['@mui/material', '@mui/icons-material', '@emotion/react', '@emotion/styled'],
          query: ['@tanstack/react-query']
        }
      }
    }
  },
  server: {
    port: 4173,
    proxy: {
      '/ops': backend, '/auth': backend, '/telemetry': backend,
      '/health': backend, '/public-status': backend
    }
  },
  test: { environment: 'jsdom', setupFiles: ['./src/test/setup.ts'], testTimeout: 15_000 }
  };
});

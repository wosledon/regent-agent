import js from '@eslint/js';
import tseslint from 'typescript-eslint';
import reactHooks from 'eslint-plugin-react-hooks';
import reactRefresh from 'eslint-plugin-react-refresh';

export default tseslint.config(
  { ignores: ['**/node_modules/**', '**/dist/**', '**/coverage/**', '**/playwright-report/**', '**/test-results/**', '**/obj/**', '**/bin/**', '**/.stepcode/**'] },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    files: ['apps/**/src/**/*.{ts,tsx}'],
    ignores: ['**/*.test.{ts,tsx}', '**/test/**'],
    rules: {
      'no-restricted-imports': ['error', {
        paths: [
          { name: '@mui/material', message: 'Use UI.Shared semantic components instead of framework primitives.' },
          { name: '@mui/icons-material', message: 'Use the UI.Shared Icon registry.' }
        ],
        patterns: [{ group: ['@mui/material/*', '@mui/icons-material/*'], message: 'Framework components belong in UI.Shared.' }]
      }],
      'no-restricted-syntax': ['error',
        { selector: 'JSXAttribute[name.name="sx"]', message: 'Adjust shared components through their semantic props, not page-level sx overrides.' },
        { selector: 'JSXOpeningElement[name.name=/^(button|input|select|textarea)$/]', message: 'Use UI.Shared controls instead of native form controls.' }
      ]
    }
  },
  {
    files: ['**/*.{ts,tsx}'],
    plugins: { 'react-hooks': reactHooks, 'react-refresh': reactRefresh },
    rules: {
      ...reactHooks.configs.recommended.rules,
      'react-refresh/only-export-components': ['warn', { allowConstantExport: true }]
    }
  }
);

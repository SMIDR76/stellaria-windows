import js from '@eslint/js';
import globals from 'globals';

const unsafeHtml = 'Build nodes with element() and textContent. See docs/security.md.';

const interfaceRules = {
  'no-unused-vars': ['error', { argsIgnorePattern: '^_' }],
  eqeqeq: ['error', 'always'],
  'prefer-const': 'error',
  'no-var': 'error',
  'no-eval': 'error',
  'no-implied-eval': 'error',
  'no-new-func': 'error',
  'no-shadow': 'error',
  'require-await': 'error',
  'no-promise-executor-return': 'error',
  'no-constant-binary-expression': 'error',
  'array-callback-return': 'error',
  'no-self-compare': 'error',
  'prefer-promise-reject-errors': 'error',
  'no-throw-literal': 'error',
  'no-return-assign': 'error',
  'no-sequences': 'error',
  'no-useless-concat': 'error',
  'object-shorthand': 'error',
  'prefer-template': 'error',
  'no-restricted-properties': [
    'error',
    { property: 'innerHTML', message: unsafeHtml },
    { property: 'outerHTML', message: unsafeHtml },
    { property: 'insertAdjacentHTML', message: unsafeHtml },
    { object: 'document', property: 'write', message: 'document.write is forbidden. See docs/security.md.' },
    { object: 'document', property: 'writeln', message: 'document.writeln is forbidden. See docs/security.md.' },
  ],
};

const browserModule = {
  ecmaVersion: 2024,
  sourceType: 'module',
  globals: globals.browser,
};

export default [
  {
    ignores: ['node_modules/**', 'artifacts/**', 'helper/**', 'pack/vendor/**', 'launcher/target/**'],
  },
  js.configs.recommended,
  {
    files: ['pack/**/*.js', 'launcher/ui/**/*.js'],
    languageOptions: browserModule,
    rules: interfaceRules,
  },
  {
    files: ['scripts/**/*.mjs', 'pack/tests/**/*.js', 'eslint.config.js'],
    languageOptions: {
      ecmaVersion: 2024,
      sourceType: 'module',
      globals: globals.node,
    },
  },
];

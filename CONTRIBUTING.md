# Contributing

Thank you for helping Stellaria. Bug reports, ideas, translations, presets and code are all welcome.

## Before you start

- Search the existing issues and discussions first.
- For a bug, give the Stellaria version, the Windows build, the steps to reproduce, and the report from
  Stellaria > Help > Troubleshooting > Copy a report.
- Security problems go through private vulnerability reporting, never a public issue: see [SECURITY.md](SECURITY.md).

## Changes

1. Fork the repository and create a branch from `main`.
2. Keep each pull request to one change, and describe what it does and how you checked it.
3. Run the checks used by CI before you push:
   - `dotnet test .` inside `helper/tests/Stellaria.Helper.Tests` (the helper builds with the recommended .NET
     analyzers and warnings as errors);
   - `npm ci`, then `npm run lint` (the theme in `pack/` and the app's interface in `launcher/ui/`),
     `npm run format:check` and `npm test`;
   - `cargo clippy --manifest-path launcher/Cargo.toml --locked` and `cargo test --manifest-path launcher/Cargo.toml
     --locked` (the app).
4. Code has no comments; explanations go in `docs/`. Follow the style of the surrounding code.
5. Tests of theme modules that read `localStorage` or `window` import `scripts/tests/browser-env.mjs` first, then load
   the module with `await import(...)`.
6. Presets and themes for the catalogue go in `registry/items/`; [registry/README.md](registry/README.md) gives the
   format and the rules.

### Analyzer exceptions

The helper turns three .NET rules down in `.editorconfig`, on purpose:

- **CA1001** (types with disposable fields): each module registers its timers with the helper's shutdown token, so the
  host disposes them; modules are not disposed one by one.
- **CA1822** (could be static) is kept as a suggestion: module methods stay instance members so modules share one shape.
- **CA1707** (underscores in names): test names are written as sentences with underscores.

`WebSocketHandshake.ComputeAcceptKey` keeps SHA-1 because RFC 6455 defines the accept key with it; it protects nothing.

## Review and releases

Every pull request is reviewed by a maintainer before it is merged, and `main` only changes through pull requests.
Releases are built by the Release workflow on GitHub-hosted runners and signed only after a maintainer approves the
signing request (see the code signing policy in the [README](README.md#code-signing-policy)).

By contributing, you agree that your work is published under the project's licence, GPL-3.0, and you follow the
[code of conduct](CODE_OF_CONDUCT.md).

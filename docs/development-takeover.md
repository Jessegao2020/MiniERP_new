# MiniERP development takeover

## Phase 0 baseline

- Maintainer-selected branch: `feature/company-snapshots`
- Pinned commit: `9852afe03f1a0f6299d43dcf549c8e043a5e216d`
- Scope: read-only reproduction and development documentation. No business code, schema, template, CI configuration, or deployment changes.
- Desktop: C#/.NET 8, Avalonia 11.3.20, SQLite. Preserve the current Application, Domain, Infrastructure and Documents boundaries. [Company snapshot 3A](company-snapshots-phase3a.md) describes behavior already present in the baseline, not an acceptance decision for it.

## Reproduction and evidence

Run these from a clean clone of the pinned commit on an isolated runner:

```sh
dotnet --version
dotnet build Desktop/MiniERP.Desktop.Avalonia -c Release
dotnet run --project tests/MiniERP.CompanyProfileIntegration -c Release
dotnet run --project tests/MiniERP.CompanySnapshotIntegration -c Release
```

Use [.github/workflows/quotation-regression.yml](../.github/workflows/quotation-regression.yml) for the full Ubuntu, Windows, and macOS matrix. The company integration tests create temporary SQLite files and synthetic fixtures. Do not launch the desktop or run a migration unless the app data and database paths are explicitly isolated.

- Read access: clean Git clone and pinned commit verified.
- Dot shell: SDK 8.0.428 started. The desktop build and both company test commands exited 1 in NuGet initialization (`NuGet-Migrations` mutex); no source compilation or test assertion ran.
- GitHub Actions: [baseline run #34](https://github.com/Jessegao2020/MiniERP_new/actions/runs/47131114128). Check the run for current job results; CI success is separate from a Codex Cloud or native UI result.
- Codex Cloud: a repository-bound MiniERP environment was not available at verification. A fresh run starting at the pinned commit is outstanding. Keep this distinct from the Dot shell attempt.
- Phase 0 exit criteria: docs-only diff, recorded baseline SHA, and verified build/test evidence or explicit blockers. The maintainer accepts the evidence and decides how to address any remaining environment gap before the next phase starts.

## Proposed work after acceptance

1. Extend existing business and document regressions before refactoring. Add version-matched [Avalonia Headless tests](https://docs.avaloniaui.net/docs/testing/headless-xunit) for filter input, column alignment, and themes. Retain native UI smoke checks for window maximize/DPI, dialogs, and file export. Evaluate DevTools MCP separately in a licensed Debug setup, with synthetic data only; do not require it in CI.
2. For documents, assert reopened XLSX cell values and formulas, display precision, print area and scaling. Assert PDF text and page count with synthetic inputs. Verify Excel Print Preview on the affected PL template and attach a sample PDF/XLSX pair.
3. Company snapshot and bank-account behavior follow the scoped proposal in the [3A design note](company-snapshots-phase3a.md). Manual account choice, replacement on drafts, derived-document inheritance, and payment destination changes need a separate approved scope. Preserve historical snapshots and distinguish synthetic migration tests from live-data checks.
4. Local deployment remains supported. Team and cloud deployment, web/mobile clients, and AI or MCP write workflows each need a separate design review. Keep SQLite and the current desktop stack until a change is approved; keep the existing MCP read-only. No implementation in this phase.

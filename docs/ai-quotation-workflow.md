# AI quotation workflow — demo phase

Baseline: feature/invoice-payment-drafts @ 22081f1d0eddfa25c4102f04b32f9d465f40c2e7.
Branch: feature/ai-quotation-workflow. This is a temporary prioritization of
the AI-assisted sales workflow before the remaining document-engine work.
Do not merge or move on until the maintainer accepts it.

## Scope and architecture

Local stdio MCP is the adapter between an external AI client and the existing
Application quotation workflow; it is not a second ERP engine or a model host.
The AI interprets untrusted inquiry text and uses customer/catalog lookups.
MiniERP resolves catalog prices in CNY, configured USD FX, company terms, date
and validity, customer/product snapshots and existing number allocation.
No model-set prices/discounts, new customers/products, edits or deletes.
The server produces a read-only preview with a short-lived review token;
the trusted operator/client approves it before using the shared write workflow.
A new DI scope revalidates the quote fingerprint against current settings and
catalog price, and the ERP SQLite transaction guards company revision and save.
On successful persistence, separate PDF/XLSX export uses the saved snapshots.
Export failures do not require issuing a second quotation.

Write mode is explicitly enabled and requires an explicit database directory.
Default MCP remains read-only. Catalog remains read-only in both modes.
Confirmation is a client convention, not independent user authentication.
Retry protection is process-local; durable idempotency, access control, audit,
cloud transport and autonomous emailing are outside this demo phase.

## Acceptance

- On all three CI OSes, a new synthetic fixture passes the real stdio handshake
  and tool discovery; read-only mode exposes no write tools.
- Missing customer/article/price or invalid quantity are rejected; no
  quotation is inserted before confirmation. A catalog change after preview
  invalidates the reviewed values. Replaying a successful token returns the
  same saved ID, without another insert.
- A two-line demo quote with CNY 700 and 1400 and rate 7 yields USD 1400 for
  10 and 2 pcs. The saved quote can be read back and exported as PDF/XLSX.
- Existing desktop and document regression suite is unchanged in scope.
- Maintainer tests locally using a new synthetic demo directory and actual
  external AI client, checks natural-language matching and visible approval,
  opens the generated files and confirms the quotation appears in Avalonia.
- No real fixture data is copied or used in CI or public demonstrations.

See [MCP demo instructions](../Infrastructure/MiniERP.McpServer/README.md).

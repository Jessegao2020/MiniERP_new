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
No model-set prices/discounts, new products, edits or deletes. New customer/contact creation is provided by the separately reviewed onboarding flow below.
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

## Customer onboarding extension

Baseline for this extension: 8eae266188c282d59cb7377918a67dfd47274a18.
Maintainer approved completing the customer-to-quotation workflow on the same
feature branch after the first manual quote test revealed a missing customer
creation tool. No changes to master, schema, desktop UI or remote transport.

A typed Application workflow validates customer fields and contact names; it
uses the existing CustomerService for new customers (including initial contacts).
An append-only repository interface adds one contact without replacing or
rewriting the existing collection. The MCP adapter supplies a transaction,
short-lived typed review token, and process-local replay protection. Exact
normalized duplicate company/contact names are blocked; similar or legitimately
identical company names require manual resolution. Existing customer/contact
data are not editable/deletable from these tools. Country input follows the
desktop's two-letter code convention; unknown fields may be omitted.
Existing write opt-in remains required; readonly discovery remains four tools.
Customer review and quotation review must be approved separately, and a
customer already created remains saved even if the quotation is cancelled.

Acceptance: discover 13 tools in write mode, reject invalid input, duplicate
(including case/whitespace variants), unconfirmed/wrong/stale review IDs,
verify replay returns the original ID, create a new customer with initial
contact, append a second contact without changing existing data, and use the
returned IDs to issue a USD 1400 quotation with no file export needed to save.
The existing synthetic MCP CI checks saved data and the PDF/XLSX regressions.
The final manual acceptance uses the operator's trusted MCP client (no shell,
generated programs or SQL); use synthetic records and an isolated test database.

## Native PDF font parity

Baseline for this fix: 5a7473a854e2e82c5e393e09e6ef0005d65483fe.
The maintainer compared the same saved quotation exported through MCP and
Avalonia: MCP embedded DejaVu Sans Mono and desktop embedded Liberation
Sans plus Noto Sans CJK SC. Both already called QuotationPdfExporter.
Host font lookup resolved a different native face. Preserve page geometry
and the approved desktop Latin font; fix shared document font loading only.

The Documents assembly now embeds the three fixed Liberation Sans faces and
the full Noto Sans CJK SC regular/bold faces (losslessly gzip-compressed into
numbered resource parts). Fonts load by data, not by OS family matching;
integrity is checked before use, and CJK loads lazily when required. CJK
italic falls back to CJK regular, since Noto Sans CJK SC has no italic face.
Text outside both bundled faces may still display missing glyphs; no host
font substitution is promised for unsupported scripts. PDF rendering and
measurement use the same selected run. Font assets add about 28 MiB to the
shared Documents assembly. See Fonts/README.md for provenance and licenses.

Acceptance: real MCP smoke and shared document renderer tests inspect PDF
font names for regular, bold, italic, and both CJK faces. Re-run the full
document and desktop regression suite on CI. On the maintainer's computer,
rebuild both hosts, export the same saved quotation through both and compare
pdffonts output and visual layout. No database or quotation changes required.

# MiniERP MCP server — AI quotation workflow

A local .NET 8 stdio server using the same Application services, document
number allocation, SQLite snapshots and PDF/XLSX exporters as Avalonia.
No model/API key is built into MiniERP. A compatible AI client (e.g. Codex CLI)
interprets the inquiry and orchestrates tool calls.

## Five-minute synthetic demo (Linux Mint)

From the repository root, after switching to feature/ai-quotation-workflow:

```bash
dotnet build Infrastructure/MiniERP.McpServer -c Release
DLL="$PWD/Infrastructure/MiniERP.McpServer/bin/Release/net8.0/MiniERP.McpServer.dll"
DEMO="$(mktemp -d)/MiniERP"
dotnet "$DLL" --seed-demo "$DEMO"
codex mcp add minierp-demo --env "MINIERP_DATA_DIR=$DEMO" --env MINIERP_ENABLE_QUOTATION_WRITE=1 -- dotnet "$DLL"
codex mcp list
```

Run a new Codex session (existing sessions may need restarting). Paste:

> Use ONLY the minierp-demo MCP tools for this task. Analyze the following
> synthetic inquiry, search the customer and products, verify quantities and
> specifications, and use the configured salesperson and quotation defaults.
> If the company does not exist, preview the customer and known contact,
> show the details, wait for my explicit approval, then create the customer.
> If an existing customer needs a new contact, preview and confirm it separately.
> Do not use shell commands, generated programs or SQL to bypass MCP.
> Prepare a USD quotation using the saved customer/contact IDs. Show the model,
> specifications, unit prices, quantities, total, terms, currency, validity
> and company to me for review. Wait for my separate quotation confirmation,
> then save the quotation. Export only if I explicitly request it; do not send email.
>
> Dear Sales,\n
> We are Synthetic New Robotics GmbH in Germany. Please quote 10 pcs of
> DEMO-RK3568 (4GB RAM, 32GB eMMC) and 2 pcs of DEMO-RK3588 (8GB RAM,
> 64GB eMMC) in USD. Please include your usual payment, delivery and
> lead-time terms.\n
> Best regards, Alice Robotics

First review and confirm the new customer; the AI obtains a persisted customer
and contact ID. Expected quote: 10 × USD 100 + 2 × USD 200 = USD 1,400.
Then tell the AI "确认保存报价单". No file export is necessary. The
quotation is saved in the ERP database; start/reopen the desktop against
this directory to see it in quotation history:

```bash
MINIERP_DATA_DIR="$DEMO" dotnet run --project Desktop/MiniERP.Desktop.Avalonia -c Release
```

Use a separate terminal with the same DEMO value if Codex is running. The
default MiniERP desktop still uses its normal data when no override is set.
When finished: `codex mcp remove minierp-demo`. Demo files remain in the
temporary directory, not your business data. The CMD/TOML setup is equivalent
on other OSes with their own absolute paths.

### Deterministic fallback / verification without a model

```bash
python3 Infrastructure/MiniERP.McpServer/smoke.py --demo-dir "$(mktemp -d)/MiniERP"
```

This is a real MCP protocol test (not model reasoning); it creates a completely
new synthetic dataset, verifies tool discovery in both modes, rejects invalid
and unconfirmed writes, creates a new customer and initial contact, appends a
contact without editing the existing ones, rejects duplicates and stale reviews,
checks replay protection, creates a USD quotation for that newly saved
customer, rejects changed catalog price and FX, then checks PDF and XLSX.
Exports are part of the regression test only; normal quote creation needs no files.
Without --demo-dir the fixture is removed on exit.

## Tools and authorization

Default mode: only four read-only tools, both SQLite files Mode=ReadOnly.

- search_customers — company/address/country lookup.
- search_articles — catalog search; the quotation business rules use CNY catalog price.
- get_customer_quotations — saved summaries.
- get_quotation — saved monetary and item snapshots.

Opt-in mode requires BOTH MINIERP_ENABLE_QUOTATION_WRITE=1 and an explicit
MINIERP_DATA_DIR. It opens only erp.db as ReadWrite and does not migrate it;
catalog.db stays read-only. Additional tools (13 tools total):

- get_customer — full customer details and existing contact IDs.
- preview_customer — propose a new company, optional address fields and initial
  contacts; no database write. Normalized duplicate company names (including
  inactive records) are rejected. Resolve near matches and genuine same-name
  companies manually; country is an optional two-letter code.
- create_customer — save only the approved 15-minute customer review ID, then
  return actual customer and contact IDs. The ERP transaction rechecks duplicates.
- preview_customer_contact — propose one new contact for an active customer.
- add_customer_contact — append only the approved contact, recheck customer
  and contact details inside a transaction; never replace existing contacts.

- get_quotation_context — contacts, salesperson IDs and quotation settings.
- preview_quotation — validate typed catalog quantities and terms, compute
  server-side prices and snapshots, return a 15-minute review ID; no DB write.
- create_quotation — accept only the review ID and confirmed=true; compare
  the reviewed values, settings and company revision before writing. Replays
  within the same process return the same result for one hour.
- export_quotation — saved quote ID; PDF and XLSX in a unique subdirectory
  of MINIERP_DATA_DIR/mcp-exports. Uses saved company and item snapshots.

The review flag is a client/operator convention, not an independent authentication
mechanism: an AI client can assert it. Use only a trusted local client,
configure tool approvals as appropriate, and do not connect production data
for a public demo. A review is not an email instruction and never sends mail.
Unknown IDs, missing prices, discounts, arbitrary prices and free-form item
creation are excluded. Existing customers, contacts and documents cannot be
edited/deleted through these tools. Customer and contact creation are separate
reviewed operations from quotation creation; if the quotation fails, a correctly
created customer remains saved. On process restart check customer and quotation
history before retrying: review tokens and retry records are in-memory, not durable.
MCP writes mark the source as "MCP", not an authenticated user identity.
No additional permissions or configuration changes are needed for the new tools
when quotation write mode is already enabled; rebuild and restart the client.
Business information returned by tools can be transmitted to the AI provider.
The local export paths are not cloud file links.

For a compatible client that accepts a JSON server config, default read-only:

```json
{
  "mcpServers": {
    "minierp": {
      "command": "dotnet",
      "args": ["/absolute/path/MiniERP_new/Infrastructure/MiniERP.McpServer/bin/Release/net8.0/MiniERP.McpServer.dll"]
    }
  }
}
```

For an explicitly authorized write client, supply the two environment variables
above in its server config. MCP never creates or migrates databases on ordinary
startup. On production copies, first open the matching desktop version to
initialize/upgrade the databases. No web/mobile access to local stdio is implied.

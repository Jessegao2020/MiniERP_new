# MiniERP development rules

- Confirm each phase with the maintainer before making changes. State the goal, files or layers in scope, implementation approach, and acceptance criteria. Do not change the product direction or architecture without explicit approval.
- Start from the agreed commit on a dedicated feature branch. Never commit directly to master. After delivery, stop for the maintainer's acceptance; do not start the next phase or merge without approval.
- Prefer Codex for implementation, builds, regression tests, and fixes. Preserve .NET 8 and compatibility with Linux Mint, Windows, and macOS. Report CI runner results separately from native desktop checks.
- Use newly generated, disposable SQLite databases and synthetic fixtures only. Never open, copy, or upload a production database, customer export, real payment details, or secrets. Isolate test configuration and output paths; do not let tests fall back to the live app profile.
- Each handoff includes branch and commit, changes and exclusions, commands and actual outcomes, CI links, known gaps, and relevant screenshots or synthetic PDF/XLSX samples. Mark blocked or unrun checks as such.
- Record architecture decisions, the current baseline, phase status, and acceptance criteria under docs. See [the takeover baseline](docs/development-takeover.md) and existing module design notes.

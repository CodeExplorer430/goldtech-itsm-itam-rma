# Stitch D-T5 (Component Traceability and Hardware Replacement) to WPF mapping — demo stage

Stitch project `14363084877241650126`. Light `8a1da60c65f04f4ba05edeee8408308b`, dark `7f46208e0e6a4ad3aec05e8fccede3bf`. Screenshot reviewed; generated HTML not used.
Treated as approved on the user's instruction (no approval record in Stitch). Sample values (serials, temperatures, warranty text) are invented and must never become defaults or test oracles.

| Design element | Intended WPF | Status / gap |
|---|---|---|
| Header: module, ticket chip, host asset (service tag, model), technician | header bound to ticket + read-only asset | Built (`AssetRepairView.xaml`, demo only). Bench name and "Hardware Interlock Disengaged" state: no domain concept, dropped |
| Scan Barcode (F4) | focus the serial field (keyboard-wedge scanners) | Built as access key Alt+I on the installed-serial field; no camera in WPF. F4 binding not added |
| Cancel (Esc) | discard unsaved edits with confirmation | Not built; selecting another asset discards the form without confirmation (open item) |
| Commit Swap and Log (Ctrl+Enter) | single guarded command (SPEC-003 FR-005) | Built (Ctrl+Enter); demo adapter only, HTTP blocked on issue #8 |
| SecOps chain-of-custody banner (Autopilot hash invalidation, anti-static check) | none | Not specified by any spec; would assert unverified security behavior. Needs a business decision before display |
| Source (removed) and Target (replacement) cards: category, description, serial, slot, condition, failure note | two-column read/write cards | Built for category, serial, condition/reason, slot, notes; pre-fill from installed components |
| Thermal dissipation, hardware revision, pre-burn QA batch, inventory origin | none | No data source; dropped unless the contract adds them |
| Spares-vault attestation, "verified against SAP", lifetime warranty agreement | none | Out of scope: no ERP integration, warranty/financial settlement is not WPF |
| Component match 100% / JEDEC compatible | none | Invented validation. Any compatibility rule must be server-defined |
| Secondary storage audit, bench sensors/ESD line, safety-rule card | none | Hardware telemetry and rulebook content are unspecified |
| Post-installation verification (4 checkpoints, pre-ticked) | technician-entered checklist: result plus free-text evidence, never pre-ticked | Built as free rows starting NotRecorded; mandatory item list is an open question |
| Historical ledger (timestamp, operation, subsystem, removed/installed serial, authorized by, cryptographic digest) | read-only data grid | Built without the digest column (no such field; "cryptographic immutability" is an unverified claim). Server audit attribution only |
| Export lifecycle XML, disposition routing to a defective bin | none | Out of scope |

Reused patterns: `Border` card style, `Brush.*` tokens, ETag and idempotency view-model behavior from SPEC-002. Dark variant deferred with the rest of theming.

All built rows are demo-only (`--demo`) against the PROPOSED issue #8 contract and have not been run on Windows (`NATIVE_WINDOWS_UI_UNVERIFIED`).

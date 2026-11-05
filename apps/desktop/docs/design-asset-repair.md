# Stitch D-T5 (Component Traceability and Hardware Replacement) to WPF mapping

Stitch project `14363084877241650126`. Light `8a1da60c65f04f4ba05edeee8408308b`, dark `7f46208e0e6a4ad3aec05e8fccede3bf`. Screenshot reviewed; generated HTML not used.
Treated as approved on the user's instruction (no approval record in Stitch). Sample values (serials, temperatures, warranty text) are invented and must never become defaults or test oracles.

The screens are built on the **published asset contract** of development candidate `383d2df` (unmerged, unapproved); per-feature decisions are in `contract-mapping.md`. The contract has no repair record, ticket link, verification field or tag search, so the design's ticket chip and "repair record" header are replaced by the asset itself.

| Design element | WPF | Status / gap |
|---|---|---|
| Header: module, ticket chip, host asset (service tag, model), technician | Header card; asset identity card (service tag, description, specifications, condition, location, custodian and assigned technician as short ids) | Built (`AssetRepairView.xaml`). Ticket chip: no ticket-to-asset link in the contract, dropped. Bench name and "Hardware Interlock Disengaged": no domain concept, dropped. Names of people: the contract carries ids only |
| Work list of tickets that name an asset | "My assets": the server-scoped asset list (assigned and custody), with "Assigned to you" or "Read-only" per row; load more by cursor | Built. Ticket-to-asset navigation is a contract gap |
| Scan Barcode (F4) | Focus the lookup or serial field (keyboard-wedge scanners): Alt+S on the lookup box, Alt+I on the installed serial inside the form | Built. A 64-hex scan is routed to the QR route and cleared from the box. No camera in WPF. F4 binding not added |
| Cancel (Esc) | discard unsaved edits with confirmation | Not built; selecting another asset discards the form without confirmation (open item) |
| Commit Swap and Log (Ctrl+Enter) | single guarded command (SPEC-003 FR-005), visible shortcut hint | Built. Runs against the real adapter; the previewed note is the stored note |
| SecOps chain-of-custody banner (Autopilot hash invalidation, anti-static check) | none | Not specified by any spec; would assert unverified security behavior. Needs a business decision before display |
| Source (removed) and Target (replacement) cards | Two-column card: pick the installed part to remove (from the server list) and give its condition or reason; enter the new part category, optional serial and slot; notes | Built. Removal is by installation id; the new part is a new component (no stock reuse). Slot pre-fills from the removed part unless the user typed one |
| Failure note, removed-part condition | Folded into the single `notes` field as a fixed labelled block | Built with a read-only preview of the exact text and a character counter (limit 2000); an over-long note blocks the commit |
| Thermal dissipation, hardware revision, pre-burn QA batch, inventory origin | none | No data source; dropped unless the contract adds them |
| Spares-vault attestation, "verified against SAP", lifetime warranty agreement | none | Out of scope: no ERP integration, warranty/financial settlement is not WPF |
| Component match 100% / JEDEC compatible | none | Invented validation. Only non-blocking hints (category differs; slot seems occupied); the server decides |
| Secondary storage audit, bench sensors/ESD line, safety-rule card | none | Hardware telemetry and rulebook content are unspecified |
| Post-installation verification (4 checkpoints, pre-ticked) | technician-entered checklist: check, result you observed and evidence, never pre-ticked; blank rows ignored | Built as free rows starting NotRecorded; recorded inside the note block (no separate field). Mandatory item list is an open question |
| Historical ledger (timestamp, operation, subsystem, removed/installed serial, authorized by, cryptographic digest) | Append-only "Component changes" rows: time, kind (derived from which installation ids exist), server actor, note; plus asset history and read-only inspections | Built as wrapped rows rather than a grid because notes are multi-line. No digest column (no such field; "cryptographic immutability" is an unverified claim). Removed or installed serials are readable only through the note block |
| Export lifecycle XML, disposition routing to a defective bin | none | Out of scope. The new `technical-report` route (bounded JSON snapshot) is a later work package |

Reused patterns: `Border` card style, `Brush.*` tokens (as `DynamicResource`), ETag and idempotency view-model behavior from SPEC-002. Layout uses star columns with minimum widths, the page scrolls vertically and horizontally when needed, long rows wrap. Dark variant deferred with the rest of theming.

Everything above was built and compiled on Linux only. The views have not been run on Windows (`NATIVE_WINDOWS_UI_UNVERIFIED`); layout at 1000 px, scaling and screen-reader behavior are unchecked.

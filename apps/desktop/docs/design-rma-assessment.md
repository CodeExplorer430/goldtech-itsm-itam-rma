# Stitch D-T4 (Product RMA Assessment) to WPF mapping — spec stage

Stitch project `14363084877241650126`. Light `e9644efd3faf4e769ebc9180d3ac4881`, dark `3ec7d73d83474f79a77a1eb22e163549`. Screenshot reviewed; generated HTML not used.
Treated as approved on the user's instruction. Sample serials, names and codes are invented; never copy them as defaults.

| Design element | Intended WPF | Status / gap |
|---|---|---|
| Banner: external customer/retailer unit, not company IT infrastructure, no internal ITAM tag | persistent read-only banner | Planned; matches ADR-0003 and the WPF boundary |
| Header: RMA id, product, serial, origin retailer, external claim id, stage | header bound to case data | Planned for fields the contract carries |
| Save Assessment Draft (Ctrl+S), Complete Technical Evaluation, Print Service and Defect Report (Ctrl+P) | guarded commands (SPEC-004 FR-006/FR-008) | Planned; blocked on endpoints |
| Transfer to Quarantined RMA Racks, quarantine bin route | none | Out of scope: physical logistics |
| "Direct release/dispatch restricted to Web RMA custodian" note | informational text | Planned (no release control in WPF) |
| 1. Intake and defect summary (read-only, depository, clerk, warranty check) | read-only card | Planned; "warranty status" shown only if the API provides it read-only; financial warranty is out of scope |
| Package contents checklist | read-only list from intake | Planned if present in the contract |
| 2. Bench inspection matrix (housing, RF/BLE harness, results) | technician-entered items: area, observation, result | Planned; firmware/module strings only if typed by the technician |
| Automated switch-tester telemetry log, oscilloscope channel | manual measurement entry | No hardware integration is specified; auto-captured telemetry is not implemented |
| Bench camera artifacts (macro photos) | none | Needs a safe-attachment API and a privacy decision; deferred |
| Physical service slip preview with technician/supervisor signature lines | printable report with **blank** signature fields | Planned. The design pre-types a technician name and "security hash"; the app must leave signatures blank and invent no hash |
| 3. Disposition recommendation (REP / SWAP / NTF / OOW), notes max 500 chars, parts kit availability | choice from the server vocabulary plus notes | Vocabulary and the 500-char limit are design assumptions to confirm; "parts in local stock" has no inventory source |
| "Record will be signed cryptographically upon freeze" | none | **Rejected**: contradicts paper approvals and no digital signatures |
| Authority level "L2 Technical Assessment" chip, station chips | none | No role or station concept in the contract |

Reused patterns: card style and tokens from SPEC-002, ETag/idempotency behavior. Dark variant deferred.

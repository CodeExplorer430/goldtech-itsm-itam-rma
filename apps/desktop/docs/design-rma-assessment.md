# Stitch D-T4 (Product RMA Assessment) to WPF mapping

Stitch project `14363084877241650126`. Light `e9644efd3faf4e769ebc9180d3ac4881`, dark `3ec7d73d83474f79a77a1eb22e163549`. Screenshot reviewed; generated HTML not used.
Treated as approved on the user's instruction. Sample serials, names and codes are invented; never copy them as defaults.

| Design element | Intended WPF | Status / gap |
|---|---|---|
| Banner: external customer/retailer unit, not company IT infrastructure, no internal ITAM tag | persistent read-only banner | Built (`RmaAssessmentView.xaml`); matches ADR-0003 and the WPF boundary |
| Header: RMA id, product, serial, origin retailer, external claim id, stage | header bound to case data | Built: reference, stage, product model; retailer ref and serial in the intake card. External claim id has no field in the proposed shape |
| Save Assessment Draft (Ctrl+S), Complete Technical Evaluation, Print Service and Defect Report (Ctrl+P) | guarded commands (SPEC-004 FR-006/FR-008) | Built against the PROPOSED port + demo; Ctrl+S bound in the view; print via the report viewer's Print command (Ctrl+P when the viewer has focus). HTTP blocked on issue #9 |
| Transfer to Quarantined RMA Racks, quarantine bin route | none | Out of scope: physical logistics |
| "Direct release/dispatch restricted to Web RMA custodian" note | informational text | Built (boundary banner + completion hint); no release control exists |
| 1. Intake and defect summary (read-only, depository, clerk, warranty check) | read-only card | Built; warranty status not shown (no field); financial warranty is out of scope |
| Package contents checklist | read-only list from intake | Built from the proposed `PackageContents` field |
| 2. Bench inspection matrix (housing, RF/BLE harness, results) | technician-entered items: area, observation, result | Built (row editor; result Pass/Fail/Not tested is a design assumption) |
| Automated switch-tester telemetry log, oscilloscope channel | manual measurement entry | No hardware integration is specified; auto-captured telemetry is not implemented |
| Bench camera artifacts (macro photos) | none | Needs a safe-attachment API and a privacy decision; deferred |
| Physical service slip preview with technician/supervisor signature lines | printable report with **blank** signature fields | Built: pure `ServiceReportBuilder` (unit-tested: blank signatures, draft watermark, no hash, stored values only) rendered to a FlowDocument. Windows print layout review pending |
| 3. Disposition recommendation (REP / SWAP / NTF / OOW), notes max 500 chars, parts kit availability | choice from the vocabulary plus notes | Built as a RECOMMENDATION only; vocabulary and the 500-char limit are design assumptions to confirm; "parts in local stock" has no inventory source |
| "Record will be signed cryptographically upon freeze" | none | **Rejected**: contradicts paper approvals and no digital signatures |
| Authority level "L2 Technical Assessment" chip, station chips | none | No role or station concept in the contract |

Reused patterns: card style and tokens from SPEC-002, ETag and idempotency behavior. Dark variant deferred.

Implementation note: Linux build only (`EnableWindowsTargeting`); no Windows runtime, UI automation or print verification has been performed (`NATIVE_WINDOWS_UI_UNVERIFIED`).

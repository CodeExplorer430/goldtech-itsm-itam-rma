# Stitch D-T4 (Product RMA Assessment) to WPF mapping

Stitch project `14363084877241650126`. Light `e9644efd3faf4e769ebc9180d3ac4881`, dark `3ec7d73d83474f79a77a1eb22e163549`. Screenshot reviewed; generated HTML not used.
Treated as approved on the user's instruction. Sample serials, names and codes are invented; never copy them as defaults.
Backend fields come from the published product-service contract (`docs/api/product-service.md`, candidate 383d2df, unmerged); see `contract-mapping.md`.

| Design element | WPF | Status / gap |
|---|---|---|
| Banner: external customer/retailer unit, not company IT infrastructure, no internal ITAM tag | persistent read-only banner | Built (`RmaAssessmentView.xaml`); matches ADR-0003 and the WPF boundary |
| Header: RMA id, product, serial, origin retailer, external claim id, stage | header with reference, stage text, model; customer reference and serial in the intake card | Built. Stage is the server's five states. The external claim id is a release-time reference in Web and is deliberately not shown |
| Save Assessment Draft (Ctrl+S), Complete Technical Evaluation, Print Service and Defect Report (Ctrl+P) | guarded commands | Built against the real adapter: one save writes findings, disposition and evidence; completion needs the saved record. Print via the report viewer's Print command |
| (not in the design) Start assessment | button on an `Assigned` case | Added: the server requires `Assigned` -> `Assessing` before any technical write |
| Transfer to Quarantined RMA Racks, quarantine bin route | none | Out of scope: physical logistics |
| "Direct release/dispatch restricted to Web RMA custodian" note | informational text | Built (boundary banner, completion hint, read-only reasons); no release or assign control and no port operation exists |
| 1. Intake and defect summary (read-only) | read-only card | Built: customer reference, serial, received date, reported issue and intake condition (verbatim). Warranty status is not shown (no field, financial warranty is out of scope) |
| Package contents checklist | none | **Dropped**: the contract has no package-contents field (Web intake) |
| 2. Bench inspection matrix (area, observation, result) | row editor plus diagnosis | Built as presentation of the server `findings` text (`AssessmentTextCodec`); text the codec does not recognise is shown raw and preserved |
| Automated switch-tester telemetry, oscilloscope channel | manual measurement in the observation | No hardware integration is specified; nothing is captured automatically |
| Bench camera artifacts (macro photos) | none | Needs a safe-attachment API and a privacy decision; deferred |
| Repair/diagnostic actions (append-only) | saved lines (read-only) plus queued new lines | Stored in the server `evidence` text; parts and minutes exist only inside the line text; no client timestamps (the server event carries actor and time) |
| Physical service slip preview with technician/supervisor signature lines | printable report with **blank** signature fields | Built from the server `/report` data: draft watermark while `isDraft`, blank fields, stored text printed as stored. Windows print layout review pending |
| 3. Disposition recommendation (REP / SWAP / NTF / OOW), notes, parts kit availability | choice plus notes | Built as a RECOMMENDATION stored as `<label>[ - notes]` in the 200-character `disposition` field (notes limit shown with a counter); vocabulary is a design assumption plus the backend's example wording ("Further evaluation recommended"); "parts in local stock" has no inventory source |
| "Record will be signed cryptographically upon freeze" | none | **Rejected**: contradicts paper approvals and no digital signatures |
| Authority level "L2 Technical Assessment" chip, station chips | none | No role or station concept in the contract |

Layout (rule: usable at the 1000 px minimum window width, about 790 px of content): the page is one scrollable area (vertical, horizontal on demand) whose root takes the viewport width with a minimum of 600 px; the case list is a star column of 200 to 300 px beside a single detail column of cards; finding rows wrap onto two lines; no fixed column over 300 px. Colour tokens are bound with `DynamicResource`. **Not verified on a Windows display.**

Reused patterns: card style and tokens from SPEC-002, quoted-version and idempotency behavior. Dark variant deferred.

Implementation note: Linux build only (`EnableWindowsTargeting`); no Windows runtime, UI automation or print verification has been performed (`NATIVE_WINDOWS_UI_UNVERIFIED`).

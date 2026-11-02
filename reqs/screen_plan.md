# High-Fidelity Screen Inventory

Device sizes below are starting points, not all required breakpoints. Every screen must show real information hierarchy, representative form labels, practical error/loading/empty states, and role-specific actions. Use synthetic identifiers.

| ID | Platform | Canvas target | Screen | Primary task / key content |
|---|---|---|---|---|
| W-E1 | Web/employee | Desktop 1440x900; responsive 390x844 | My Support | Open tickets list, New Request CTA, status tracking; avoid fictional metrics |
| W-E2 | Web/employee | Desktop 1440x900 | Create Support Ticket | subject, category, details, optional authorized asset, attachment; AI refinement comparison |
| W-E3 | Web/employee | Desktop 1440x900 | Ticket Status and History | chronological thread, updates, resolution, attachments, explicit reopen policy |
| W-A1 | Web/IT admin | Desktop 1440x900 | Asset Registry | filters, table, register asset, labels, own/dept/custodian scope |
| W-A2 | Web/IT admin | Desktop 1440x900 | Asset Details and QR Label | specs, service tag, component/custody history, printable label |
| W-A3 | Web/IT admin | Desktop 1440x900 | Register Internal Asset | validation, service tag controlled by IT, optional component inventory |
| W-R1 | Web/service intake | Desktop 1440x900 | Product/RMA Intake | customer/retailer product, external ownership, reported defect, intake source |
| W-R2 | Web/service intake | Desktop 1440x900 | Return / Release | technical disposition read-only, authorization reference, external paperwork, release record |
| D-T1 | WPF/technician | Desktop 1440x900 | Technician Work Queue | assigned tickets/RMA, priority, state, filters, detail preview, keyboard nav |
| D-T2 | WPF/technician | Desktop 1440x900 | Ticket Service Workspace | issue, findings, work logs, safe transitions, print, tabs/history |
| D-T3 | WPF/technician | Desktop 1440x900 | AI Documentation Review | original vs proposed; edit/use/discard, human confirmation |
| D-T4 | WPF/technician | Desktop 1440x900 | RMA Assessment Workspace | intake read-only, diagnosis, repair actions, tech disposition, service report |
| D-T5 | WPF/technician | Desktop 1440x900 | Component Replacement | existing/installed component and traceability, validation, log history |
| M-F1 | Android/field | 393x852dp | Assigned Field Tasks | tasks, work status, short detail, filters |
| M-F2 | Android/field | 393x852dp | Scan Equipment QR | camera frame, flashlight, permission state, retry, manual search fallback |
| M-F3 | Android/field | 393x852dp | Asset Details | service tag, model, location, condition, last maintenance, start inspection |
| M-F4 | Android/field | 393x852dp | Record Inspection | findings, task link, safe form validation, submit/pending/error states |
| M-F5 | Android/field | 393x852dp | Inspection History | appended notes, timestamps, inspectable status history |

## Synthetic data used in all mockups

- Ticket `TCK-2026-0042`, title `Workstation powers on but no display`, request source `Web`, priority `Normal`, status `Assigned`.
- Asset `GT-IT-0027`, `Dell OptiPlex 7090`, site `Sample Office / Floor 2`, custodian `Alex Santos` (fictional).
- Component `SSD-EXAMPLE-014`, `512 GB SSD` (fictional).
- RMA `RMA-2026-0014`, `Wireless keyboard`, serial `DEMO-SERIAL-001` (fictional), source `Sample Retailer`.
- Technician `Jamie Reyes` (fictional). Employee `Alex Santos` (fictional).
- AI drafting input: `PC powers on, no display; restarted once` -> possible refinement `The workstation powers on, but the monitor displays no image. The employee restarted it once; the issue remains.`

Do not add fake company metrics, SLA compliance percentages, real addresses, actual client names, or privileged operational topology.

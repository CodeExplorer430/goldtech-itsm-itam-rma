# Stitch Prototype Flows & Design Review Checklist

Stitch's interactive linking/prototype features should connect actual screens; screenshot images alone are not a working prototype.

## Flow 1 — Employee submits a support request (web)

`My Support` → `Create Support Ticket` → `Refine description` (optional AI preview) → `Accept / edit / discard` → `Submit` → `Ticket Status and History`.

Test: clear summary, asset optional, no invented diagnosis, no automatic AI submission, success/validation states, tracking of requester-visible status.

## Flow 2 — IT registers an internal asset (web) and technician inspects it (Android)

`Asset Registry` → `Register Internal Asset` → `Asset Details and QR Label` → switch to Android `Scan Equipment QR` → `Asset Details` → `Record Inspection` → `Inspection History`.

Test: registration only available to authorized IT users, QR avoids personal data, scanning requires authenticated lookup, field notes don't modify custody/service tag.

## Flow 3 — Technician resolves a ticket (WPF)

`Technician Work Queue` → `Ticket Service Workspace` → `Work Log` → `AI Documentation Review` → `Use/Edit/Discard` → `Save note` → `Resolve` → `Print service report`.

Test: reported problem distinct from verified diagnosis, no approval fabricated, AI cannot change status, errors handled, physical signature space on print form.

## Flow 4 — External product service/RMA

`Product/RMA Intake` (web) → `RMA Assessment Workspace` (WPF) → `Return / Release` (web).

Test: external ownership unmistakable, technician decision not mistaken for management authorization, no financial settlement or full logistics screens.

## Edge cases that deserve screens or variants

- Empty queue; backend unavailable; unauthorized access; validation errors; unsaved changes; no search results; camera permission denied; invalid QR; network retry; AI timeout; AI suggestion discarded; incomplete externally obtained approval reference.

## Human design signoff

- Scope and platform ownership accurate.
- Logo undistorted; colors consistent.
- Synthetic data only.
- Clear user action/feedback and status.
- High-contrast text, keyboard and touch accessibility.
- WPF layouts feasible using WPF UI/Fluent controls.
- Web layouts feasible in React/shadcn/Tailwind.
- Mobile layouts feasible using Flutter Material 3.
- AI suggestion never auto-saved.
- No electronic signature workflow implied.
- Exports and screen IDs recorded to `docs/design/` in implementation repository after review.

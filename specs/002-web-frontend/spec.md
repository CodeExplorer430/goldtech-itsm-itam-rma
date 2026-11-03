# SPEC-002 — Goldtech Web Frontend

**Status:** Approved for frontend prototype implementation on 2026-11-02; production integration blockers remain  
**Evidence classification:** Proposed design derived from the approved project boundaries and the supplied `reqs/` design briefs  
**Owner:** Gabriel / frontend web track  
**Human review:** Approved by the repository owner in the Codex task on 2026-11-02; public landing-page extension requested on 2026-11-03

## Context and problem

The React application is currently a health-check scaffold. The web track needs a coherent, responsive frontend for employee support intake, IT-restricted internal-asset administration, and external product service/RMA intake and return. The backend business endpoints, identity provider, and final authorization matrix are not yet implemented or approved.

This specification authorizes frontend presentation and interaction work only. It does not approve backend behavior, business transitions, data retention, service-level agreements, or production deployment.

## Goals

- Establish the Goldtech Enterprise Fluent visual system in the React application.
- Provide a public product landing page that explains the client boundaries and routes users to the web portal.
- Implement the eight web screens identified in `reqs/screen_plan.md`.
- Keep employee support, internal company assets, and external customer products visually and semantically distinct.
- Provide responsive, accessible loading, empty, validation, error, unavailable, and unauthorized states.
- Isolate synthetic prototype data behind typed frontend service interfaces so reviewed APIs can replace it later.
- Preserve the existing API-first boundary: the browser never accesses PostgreSQL, Ollama, or private storage directly.

## Non-goals

- Implementing authentication, server authorization, database persistence, backend endpoints, or migrations.
- Technician diagnosis, assignment, work logs, repair execution, or RMA technical assessment; those remain WPF-owned.
- Android QR scanning or field inspection.
- Electronic signatures, approval replacement, payments, procurement, warranty settlement, or logistics automation.
- Claiming that hidden navigation or disabled controls provide authorization.
- Inventing SLAs, operational metrics, staff identities, customer records, approval outcomes, or service-tag algorithms.

## Actors and frontend personas

These are proposed UI personas, not an approved authorization policy:

- **Employee requester:** creates a support request and views permitted personal ticket status/history.
- **IT asset administrator:** views and maintains permitted internal asset records and label previews.
- **Product-service intake staff:** records permitted external product intake and return/release information.

The API remains responsible for authenticating actors and authorizing every resource operation. Prototype role/section selection must be visibly identified as a demonstration aid and must not be described as security enforcement.

## Domain boundaries

- `InternalAsset` represents Goldtech-owned equipment, custody, service tags, components, and maintenance history.
- `CustomerProduct` / product-service case represents externally owned products received for service or RMA.
- Ticket technical diagnosis and resolution are read-only on web because technician execution belongs to WPF.
- RMA technical assessment and disposition are read-only on web; intake and permitted release/return are web-owned.

## Functional requirements

### Shared application system

- **WEB-FR-001:** Provide a responsive application shell with the supplied Goldtech logo, stable primary navigation, contextual page headings, user/role context, and mobile navigation behavior.
- **WEB-FR-002:** Implement semantic design tokens for the proposed blue, gold, neutral, status, border, and focus colors. Status must never rely on color alone.
- **WEB-FR-003:** Provide reusable buttons, fields, cards, tables, badges, alerts, dialogs/drawers, skeletons, empty states, and error states with keyboard-visible focus.
- **WEB-FR-004:** Use only synthetic demonstration data and clearly identify prototype/demo behavior where persistence is unavailable.
- **WEB-FR-005:** Until backend identity is available, provide a clearly labeled prototype login using synthetic hardcoded accounts. Authentication state is memory-only, credentials are not real secrets, refresh signs out, and the UI must not claim this provides production security.
- **WEB-FR-006:** After prototype login, show only the navigation owned by the account's synthetic role and provide logout. Client-side route guards are presentation behavior only; the API must eventually authorize every request and resource.
- **WEB-FR-007:** `/` provides a responsive public landing page using the established visual system, a clear sign-in path, and factual descriptions of the Web, WPF, and Android client responsibilities.
- **WEB-FR-008:** The landing page shows APK, MSI, and EXE download actions as disabled placeholders until reviewed signed release artifacts exist. It must not fabricate files, versions, checksums, compatibility, or release status.

### Employee support

- **WEB-FR-010:** `My Support` shows a personal request list, status labels, a no-ticket state, and a prominent New Support Request action without fabricated analytics.
- **WEB-FR-011:** `Create Support Ticket` contains subject, category, description, optional affected internal asset, optional attachment presentation, source `Web`, helper text, and inline validation.
- **WEB-FR-012:** Ticket submission remains usable when AI drafting is unavailable.
- **WEB-FR-013:** `AI Improve Description` presents the original and editable proposed text side by side with Use suggestion and Discard actions plus a factual-review warning. It must not diagnose, save, or submit automatically.
- **WEB-FR-014:** `Ticket Details and Status` presents the preserved original report, requester-visible status timeline, responsible team display when supplied, updates, attachments, and an appropriate next-action area without inventing reopen policy.

### Internal asset administration

- **WEB-FR-020:** `Internal Asset Registry` provides search, department/location/condition filters, a usable table, empty/no-results/error states, and a Register Asset action for the proposed IT-admin persona.
- **WEB-FR-021:** `Register Internal Asset` provides equipment type, manufacturer/model, service-tag presentation, optional component listing, custodian, location, validation, and unsaved-change handling.
- **WEB-FR-022:** The prototype must not invent or locally enforce the authoritative service-tag generation algorithm; system-managed identifiers are displayed as pending or synthetic.
- **WEB-FR-023:** `Internal Asset Details` presents QR/label preview, hardware/component history, custody history, maintenance history, and safe edit affordances. QR content is represented as an opaque reference only.
- **WEB-FR-024:** No external product/RMA fields may appear in internal asset forms.

### External product service/RMA

- **WEB-FR-030:** `Product/RMA Intake` captures external customer/retailer reference, product model, serial/reference, reported fault, received date, receiving staff, optional warranty-related information, validation, and clear external-ownership language.
- **WEB-FR-031:** `Return/Release` displays WPF-originated technical assessment and disposition as read-only information, plus external approval reference metadata, release/return time, receiving party, timeline, and printable paper-signature placeholder.
- **WEB-FR-032:** The web interface must not provide editing controls for technician diagnosis or disposition.
- **WEB-FR-033:** The workflow may illustrate `Intake → Assessment Pending → Ready for Return → Return Recorded`, but must label this as proposed until the backend state model is approved.

## Non-functional requirements

- **WEB-NFR-001 Accessibility:** Target WCAG 2.2 AA for contrast, semantics, labels, error association, keyboard order, and focus visibility.
- **WEB-NFR-002 Responsive behavior:** Employee flows support desktop and approximately 390px mobile browser widths; administrative tables/forms prioritize desktop while remaining operable at smaller widths.
- **WEB-NFR-003 Maintainability:** Keep handwritten files below 500 logical lines where reasonably possible and organize by cohesive feature/component responsibilities.
- **WEB-NFR-004 Type safety:** TypeScript strict mode remains enabled. API-facing models and service results are typed; avoid unchecked casts of server data.
- **WEB-NFR-005 Security:** Do not place secrets in browser variables or fixtures. Treat UI role checks as presentation only. Encode/render untrusted text safely and do not render arbitrary HTML.
- **WEB-NFR-005 Security:** Do not place real secrets in browser variables or fixtures. Synthetic prototype credentials must be explicitly labeled, isolated, and replaced before integration. Treat UI role checks as presentation only. Encode/render untrusted text safely and do not render arbitrary HTML.
- **WEB-NFR-006 Reliability:** Every data-backed surface has explicit loading, success, empty, error, and unauthorized handling. AI failure cannot block ticket composition.
- **WEB-NFR-007 Quality:** Frontend type-check, production build, component tests, and applicable accessibility checks must pass without unresolved warnings.

## Acceptance scenarios

### WEB-AC-01 — Employee request journey

Given an employee persona and synthetic ticket data, when the user opens My Support, creates a valid request, optionally reviews/discards/uses an AI suggestion, and submits in prototype mode, then the UI shows a clear result and preserves the original text without implying backend persistence or AI diagnosis.

### WEB-AC-02 — Validation and AI outage

Given an invalid form or unavailable AI service, when the user attempts refinement or submission, then field-level errors are accessible, the draft remains intact, and ordinary ticket submission remains available.

### WEB-AC-03 — Internal asset separation

Given the IT-admin prototype persona, when the user browses, registers, and opens an internal asset, then the UI consistently identifies it as Goldtech-owned, contains no RMA/customer ownership fields, and treats QR/service-tag values as opaque or synthetic pending approved server rules.

### WEB-AC-04 — External product workflow

Given the product-service intake prototype persona, when the user records external product intake and views a return-ready case, then external ownership is explicit, technical findings are read-only, and the printable return area leaves physical signature/approval outside the application.

### WEB-AC-05 — Permission presentation

Given a persona without access to an administrative section, when the UI represents a forbidden response, then it displays an unauthorized state without exposing protected synthetic record details and explicitly avoids claiming that navigation hiding is authorization.

### WEB-AC-06 — Responsive and keyboard use

Given supported desktop and mobile browser widths, when a keyboard or touch user navigates the implemented screens, then primary tasks, navigation, labels, status text, focus, validation, and dialogs remain operable and understandable.

### WEB-AC-07 — Prototype login boundary

Given a signed-out visitor, when invalid synthetic credentials are submitted, then a generic accessible error is displayed without entering the application. When a listed prototype account signs in, only that role's navigation is shown; logout clears the in-memory session. The screen must state that backend identity and authorization are not implemented.

### WEB-AC-08 — Public landing and release placeholders

Given a public visitor on desktop or mobile, when the landing page loads, then the visitor can understand the three-client ownership model, reach the prototype login, switch theme, and find disabled APK, MSI, and EXE placeholders that do not initiate a download or imply an approved release.

## Privacy and data handling

- Use only the synthetic identifiers and fictional names supplied in `reqs/screen_plan.md` or equivalent synthetic fixtures.
- Do not add client archives, real personnel/customer information, internal addresses, serials, network data, or credentials.
- Attachment controls are presentation-only until upload scanning, limits, storage, and authorization are specified by the backend contract.

## Open blockers for production integration

- Approved identity/session mechanism and resource-scoped authorization matrix.
- Reviewed OpenAPI DTOs, error shapes, pagination, filtering, and concurrency behavior.
- Ticket category, priority, transition, assignment, reopen, and retention policies.
- Authoritative service-tag generation, custody rules, and QR payload contract.
- Product-service/RMA state and disposition vocabulary plus release authorization rules.
- Attachment types, limits, malware scanning, storage, and download policy.
- Approved brand tokens/logo usage and final accessibility validation.


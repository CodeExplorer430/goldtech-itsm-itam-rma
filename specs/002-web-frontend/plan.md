# SPEC-002 — Technical plan

## Architecture and ownership

Implementation is limited to `apps/web/`. The React application consumes typed service interfaces; it never imports backend code or connects directly to PostgreSQL, Ollama, or file storage. Synthetic prototype adapters may implement those interfaces until a reviewed OpenAPI contract exists.

Repository requirements and `reqs/` design briefs remain inputs; generated design or prototype artifacts never override the constitution, platform ownership matrix, or API authority.

## Proposed frontend structure

```text
apps/web/src/
  app/            application shell, navigation, route/view composition
  components/     reusable accessible UI primitives and patterns
  features/
    support/      employee ticket views and AI review interaction
    assets/       internal asset registry, registration, details
    rma/          external product intake and return/release
  lib/            formatting, class helpers, shared utilities
  services/       typed ports and synthetic prototype adapters
  styles/         semantic design tokens and global styles
  test/           shared component-test setup/fixtures
```

Files should remain cohesive and below 500 logical lines where reasonably possible.

## Navigation and routing

Use browser routes for the eight screens so refresh, deep linking, and later authorization guards are feasible. A prototype login maps synthetic hardcoded accounts to the three UI personas. Its session exists only in React memory and refresh returns to `/login`. Administrative routes are absent from navigation for ordinary personas, but client route guards remain presentation-only and service responses are the eventual authority.

Proposed route families:

- `/support`, `/support/new`, `/support/:ticketId`
- `/assets`, `/assets/new`, `/assets/:assetId`
- `/product-service/new`, `/product-service/:caseId/return`
- `/login` for the temporary synthetic prototype login

## Data and service boundaries

Define frontend ports around user-visible use cases rather than reproducing unapproved backend internals:

- `SupportService`: list permitted tickets, load ticket, prepare AI suggestion, create ticket.
- `AssetService`: list permitted assets, load asset, register asset presentation model.
- `ProductService`: load intake reference data, record intake presentation model, load return case, record return presentation model.

Prototype adapters use deterministic synthetic fixtures and simulated result states. They must be easy to delete when generated clients from reviewed OpenAPI become available. No browser local storage will be described as authoritative persistence.

## Design implementation

- Copy the supplied complete Goldtech logo into `apps/web/public/brand/` without altering its pixels or aspect ratio.
- Implement proposed brand colors as CSS custom properties consumed by Tailwind utilities/components.
- Prefer accessible native semantics and focused reusable components. shadcn/ui-compatible patterns may be adopted after reviewing generated files and dependencies.
- Use a light-first design with restrained gold accents, neutral work surfaces, visible focus, text-plus-icon status treatments, and task-first layouts.
- The duplicate logo file is not required; `reqs/image.png` remains a non-primary reference unless separately approved.

## Validation and security

- Use controlled inputs with accessible labels, descriptions, and errors.
- Do not render user-entered HTML.
- Do not infer authorization from client state.
- Do not send prototype data to external services.
- Do not implement functional uploads before backend policy exists.
- Preserve original text separately throughout AI suggestion review.

## Tests and evidence

- TypeScript and production build: `npm run check`.
- Component behavior tests for navigation, validation, AI use/discard/error, domain separation, and unauthorized states.
- Responsive manual checks at approximately 1440×900 and 390×844.
- Keyboard navigation and visible-focus review.
- Record only commands and results actually executed.

## Delivery slices

1. Design tokens, logo asset, application shell, responsive navigation, reusable states/components, routing and test harness.
2. Employee support list/composer/details plus AI review behavior.
3. Internal asset registry/registration/details.
4. External product intake/return-release.
5. Cross-feature accessibility, responsive refinement, tests, build evidence, and documentation.

Each slice must preserve typed service seams and may use only synthetic prototype data until reviewed APIs exist.

## Rollback

Frontend slices are additive and isolated under `apps/web/`. A failing slice can be reverted without backend/database migration. Keep the existing health service available as a diagnostic adapter until superseded deliberately.


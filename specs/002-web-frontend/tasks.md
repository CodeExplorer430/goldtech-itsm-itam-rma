# SPEC-002 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Verification | Status |
|---|---|---|---|---|---|
| WEB-T001 Review and approve frontend spec | Human reviewer | `specs/002-web-frontend/` | Supplied `reqs/` briefs | Human review | Complete — approved 2026-11-02 |
| WEB-T002 Build design foundation and app shell | Frontend owner | `apps/web/` | WEB-T001 | Type-check, build, component tests, responsive/keyboard review | Implemented — automated checks pass; manual visual review pending |
| WEB-T003 Build employee support journey | Frontend owner | `apps/web/` | WEB-T002; unresolved API uses prototype adapter only | Validation and AI review tests | Not started |
| WEB-T004 Build internal asset administration | Frontend owner | `apps/web/` | WEB-T002; no invented tag algorithm | Domain-separation and state tests | Not started |
| WEB-T005 Build external product intake/return | Frontend owner | `apps/web/` | WEB-T002; WPF assessment read-only | Ownership and read-only technical-data tests | Not started |
| WEB-T006 Frontend release verification | Frontend owner/reviewer | `apps/web/`, test evidence | WEB-T002–T005 | `npm run check`, test suite, accessibility/responsive review | Not started |

No task in this specification authorizes changes to the API, WPF, Flutter, database, infrastructure, or production deployment.


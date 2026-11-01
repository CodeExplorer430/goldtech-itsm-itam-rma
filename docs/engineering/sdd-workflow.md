# Spec-driven development operating procedure

This repository follows the human-led loop **inspect → clarify → specify → design → plan → tasks → implementation → tests → review → converge**. Inspired by [GitHub Spec Kit](https://github.github.com/spec-kit/); its external CLI is **not preinstalled or required**.

1. Allocate feature ID under `specs/NNN-short-title`; clone `specs/_templates/`.
2. Define business problem, evidence class, actors, IN/OUT scope, concrete FR/NFR IDs, permission matrix and acceptance cases.
3. Log unresolved client questions in the spec. Stop if decisions change data ownership or security.
4. Write `plan.md` architecture, API paths/contracts, state transition table, data model/migrations, failure modes, rollback and verification strategy. ADR for materially new choices.
5. Create `tasks.md` with exclusive file/module ownership, prerequisites and acceptance/test mapping.
6. Implement a vertical slice; document code reviews and commands actually executed. Do not modify the spec to conceal implementation failure.
7. Run tests, independently review authorization and concurrency, update docs, converge on acceptance evidence.

Never auto-run Spec Kit's initializer over established repo files without reviewing what it will modify. Follow its current official existing-project adoption guide when opting in. Converged does not equal client-approved or production-ready.

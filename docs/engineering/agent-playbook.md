# Agent orchestration and task handoff

**Primary principle:** The six-person team and engineering lead remain accountable. Agents execute scoped tasks, not an unreviewed autonomous development plan.

## Ownership model (proposed, adjust by team skills)

| Track | Suggested owner | Mutually exclusive write scope |
|---|---|---|
| Architecture/infrastructure/AI contract | Lead engineer | `docs/architecture`, `docs/ai`, `infra`, platform contract decisions |
| API business modules | Backend engineer A | `src/Goldtech.Api/Modules/` only after contracts approved |
| WPF workbench | Backend engineer B | `apps/desktop/` |
| Web | Frontend engineer A | `apps/web/` |
| Flutter | Frontend engineer B | `apps/mobile/` |
| QA | QA engineer | `tests/`, test evidence and acceptance review; avoid simultaneously modifying implementation under test |

Cross-boundary changes require a coordination ticket/ADR and explicit owner reassignment. Do not give two agents write access to the same file on parallel branches.

## Task handoff template

- Feature ID / spec version:
- Objective and acceptance cases:
- Allowed file paths / forbidden file paths:
- API contract and data policy:
- Tests that must pass:
- Threat/failure modes:
- Dependencies/blocked decisions:
- Branch/worktree ownership:
- Human review gates:
- Required evidence and cleanup:

## Tools and costs

Use `rg`, git diff, compilers, test runners and schema tools before requesting reasoning-heavy models. Delegate only independent units. Persist decisions in specs/ADRs; never use model memory as authority. No secrets/private ZIPs in coding-agent prompts. Always review generated migrations, auth code, and AI prompt/data boundaries manually.

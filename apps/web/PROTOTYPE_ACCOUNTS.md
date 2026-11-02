# Frontend prototype accounts

These accounts exist only in the React frontend while backend identity and authorization are unavailable. They are synthetic review fixtures, not Goldtech credentials.

| Workspace | Username | Access key |
|---|---|---|
| Employee support | `employee.demo` | `employee-demo` |
| IT asset administration | `asset.admin.demo` | `asset-demo` |
| Product-service intake | `service.intake.demo` | `service-demo` |

## Security boundary

- Authentication state exists only in React memory and is cleared by a page refresh.
- Client-side route checks are presentation behavior, not authorization.
- Do not reuse these values for a backend, deployment, database, or real user account.
- Remove the hardcoded account adapter when reviewed backend identity is integrated.

Source: `src/auth/prototypeAccounts.ts`.

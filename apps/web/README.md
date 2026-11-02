# Goldtech Web (React/Vite)

The included app demonstrates only a development health check. Set `VITE_API_BASE_URL` in untracked `.env.local`. Install packages using `npm install`, review and commit the generated lockfile, then `npm run check` and `npm run dev`.

The `components.json` config is ready for shadcn/ui; components have **not** been generated in this offline bootstrap. Run the official CLI after reviewing component choices. Never place backend secrets in `VITE_` variables.

Temporary frontend-only sign-in accounts are documented in [`PROTOTYPE_ACCOUNTS.md`](PROTOTYPE_ACCOUNTS.md). They are synthetic review fixtures and must be removed when backend identity is integrated.

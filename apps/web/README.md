# Goldtech Web (React/Vite)

Enterprise service portal built with React, TypeScript, and Vite for employee service requests, manual intake, RMA portal workflows, asset administration, and reporting (`src/routes/`), backed by the ASP.NET Core API.

Set `VITE_API_BASE_URL` in untracked `.env.local` (see `.env.example`). Install packages using `npm install`, then run `npm run dev` for local development, `npm run check` (`tsc --noEmit && vite build`) or `npm run build` to verify types and production output, and `npm run test` for unit tests. Never place backend secrets or credentials in `VITE_` variables.

# Cross-platform design standards

Use shared *semantic* tokens and status meanings, not pixel-identical UIs.

- Web: React, TypeScript, Tailwind CSS v4, shadcn/ui components after CLI initialization. Responsive service/request and admin workflows, accessible forms, error/loading/empty states.
- Desktop: WPF .NET 10, WPF UI Fluent theme, MVVM, keyboard navigation, dense service data grids, accessible validation, safe report printing.
- Mobile: Flutter Material 3, accessible touch targets, QR scanning with denial/fallback states, high-contrast field legibility.
- Domain statuses: ticket `Open / Assigned / InProgress / Resolved / Closed`; RMA lifecycle distinct. Colors should not be the only status indicator.

Do not use UI-only checks for permissions. Define tokens centrally in platform-specific sources after design review; current scaffolds demonstrate only a basic style, not a finished design system.

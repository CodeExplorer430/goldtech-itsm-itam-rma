# DESIGN.md — Goldtech Enterprise Fluent

## Identity and boundaries

Product name: Goldtech ITSM, ITAM & RMA. Client: Goldtech International Distributors, Inc. All names, transactions, and metrics used for mockups must be SYNTHETIC. The corporate website https://goldtech.ph/ communicates professional technology distribution and after-sales service; its content informs brand personality, not application navigation or permission policies. The attached logo is a supplied visual reference; do not redraw, stretch, recolor, or substitute the logo with invented marks. Use the original mark at correct aspect ratio and adequate whitespace.

## Experience principles

1. Calm enterprise utility, not e-commerce advertising, gamification, consumer fintech, or generic SaaS analytics.
2. Task-first layouts, clear reading order, useful density, familiar interaction patterns, visible status and owner.
3. One primary purpose per platform: **web = service intake and authorized administration**, **WPF = technical work execution**, **Android = on-site identification and inspection**.
4. Light-first. Provide optional dark-mode variants only after the light design has been reviewed.
5. Realistic synthetic operational content; never invent company SLAs, incident counts, financial KPIs, approvals, or performance results.
6. Status never conveyed by color alone. Provide textual label, icon where useful, and full keyboard/focus behavior.

## Visual tokens — proposals, NOT official brand values

Color values are approximate from the uploaded logo; verify with an authorized brand owner before institutional/production adoption.

| Token | Light | Purpose |
|---|---|---|
| brand.primary | `#13548F` | App navigation, primary buttons, links |
| brand.primary-hover | `#0C426F` | Hover/active |
| brand.gold | `#BD9B48` | Goldtech identity accent, selected motifs; avoid gold-as-warning |
| brand.gold-soft | `#F6F0E0` | Soft editorial accent |
| background.canvas | `#F5F8FC` | Workspace background |
| background.surface | `#FFFFFF` | Cards, tables, form canvases |
| surface.secondary | `#EAF1F8` | Sidebars and subdued panels |
| text.primary | `#233449` | Body copy |
| text.secondary | `#596A7E` | Helper text, metadata |
| border.default | `#D9E3EF` | Dividers and input borders |
| status.success | `#267451` | Resolved/complete, with label |
| status.warning | `#A56713` | Waiting/needs attention, with label |
| status.danger | `#B63C45` | Error/failed, with label |
| focus.ring | `#2174C8` | High-visibility keyboard focus |

Do not use primary blue and brand gold as generic badges for every category. Keep most surfaces neutral. Verify actual contrast ratios (WCAG 2.2 AA goal, 4.5:1 for normal text) and adjust if required.

## Type and spacing

- Typography: Inter or Segoe UI for web; Segoe UI / Segoe UI Variable for WPF; Material 3 typography with Roboto/Noto Sans fallback for Android. Avoid using multiple decorative families.
- Desktop: app title 24–28px; section 18–22px; body 14–16px; table 13–14px where readable. Mobile body 14–16sp, touch controls at least ~48dp tall.
- 8px base spacing system; common: 4, 8, 12, 16, 24, 32. Desktop grid outer gutters 24–32px; mobile 16px.
- Border radius: 6px compact inputs, 8–12px cards, 10px dialogs; no oversized pill UI everywhere.
- Iconography: concise outline icons, consistent stroke, accessible tooltip/label, no mixed icon families.
- Shadows: subtle, avoid floating glassmorphism as the primary visual language.
- Data density: higher WPF than web, highest priority on readability in technician queues; Android uses clear large touch targets.

## Shared components and content conventions

- App shell: stable logo/brand treatment, role and organization label, authenticated user menu.
- Tickets: Ticket ID, subject, requester, source (Web/Viber/manual/Phone/Walk-in), priority, state, assignee, created/updated times; use explicit status text.
- Internal assets: company-owned inventory ID/service tag, description, custodian, location, condition, history.
- External service/RMA: product intake reference, customer/retailer reference, product model/serial, assessment state, disposition, release/return. Visually segregate from internal assets.
- Tables: search, filters, sort, density controls as needed, sticky headers, blank/loading/error states, row actions, pagination.
- Forms: explicit labels, helper text, inline validation, save/cancel, unsaved change handling, avoid destructive actions as primary CTA.
- Documents: printable service forms with fields for external signature/approval where appropriate; do not make a digital-signature feature.
- Human-reviewed AI: side-by-side original text and suggested revision, factual preservation notice, Edit / Use suggestion / Discard; no auto-submit, no invented diagnosis, never default to accepted.
- Alerts: informative inline feedback; no full-screen modal for simple toast-style success.
- Accessibility: visible focus, accessible keyboard order, semantic labels, helpful error text, non-color-only cues, adequate hit targets.

## Platform-specific design

### Web portal: React + Tailwind + shadcn/ui
Responsive browser application. Employee service intake prominent. Distinct IT-only admin navigation. IT admin is a permission boundary, not a different company. Dense tables suitable for desktop, accessible forms on mobile web. Do not copy the public marketing website's hero banners or portfolio sections.

### Windows desktop: C# .NET 10 WPF + WPF UI Fluent
Windows-native technician workbench designed for 1440x900 and 1920x1080 at 100–150% display scaling. Use Fluent-style `NavigationView` sidebar, `DataGrid`, detail pane, tabs and command bar. Keyboard-first, dense but legible. No browser navbar, mobile bottom nav, or Tailwind-like web controls. Stitch represents the *visual and interaction concept*, not WPF-ready source.

### Android: Flutter Material 3
Phone-first 393x852 dp portrait with safe areas. Navigation can use Material 3 bottom destinations (Tasks, Scan, History), with a prominent camera scanner experience and visible permission-denied path. Asset details and inspection forms follow scanning. No admin asset registration on mobile.

## Design governance

Maintain versions `DESIGN.md` and approved screen screenshots in `docs/design/`. Use explicit review status: draft / reviewed / approved / implemented. Connect approved prototype screens to acceptance scenarios. Don't silently alter roles, company scope, record transitions, or technical ownership to fit a prettier mockup. Keep mock data synthetic.

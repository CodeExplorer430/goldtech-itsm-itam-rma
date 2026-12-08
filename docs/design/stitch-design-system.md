---
name: Calm Blue-First Enterprise
colors:
  surface: '#f8f9ff'
  surface-dim: '#cadbf6'
  surface-bright: '#f8f9ff'
  surface-container-lowest: '#ffffff'
  surface-container-low: '#eff4ff'
  surface-container: '#e5eeff'
  surface-container-high: '#dce9ff'
  surface-container-highest: '#d2e4ff'
  on-surface: '#0a1c30'
  on-surface-variant: '#424750'
  inverse-surface: '#203146'
  inverse-on-surface: '#eaf1ff'
  outline: '#727781'
  outline-variant: '#c2c7d1'
  surface-tint: '#26609c'
  primary: '#003d6d'
  on-primary: '#ffffff'
  primary-container: '#13548f'
  on-primary-container: '#a0c9ff'
  inverse-primary: '#a2c9ff'
  secondary: '#765a09'
  on-secondary: '#ffffff'
  secondary-container: '#ffd87f'
  on-secondary-container: '#795d0c'
  tertiary: '#353c42'
  on-tertiary: '#ffffff'
  tertiary-container: '#4c5359'
  on-tertiary-container: '#bfc7cd'
  error: '#ba1a1a'
  on-error: '#ffffff'
  error-container: '#ffdad6'
  on-error-container: '#93000a'
  primary-fixed: '#d3e4ff'
  primary-fixed-dim: '#a2c9ff'
  on-primary-fixed: '#001c38'
  on-primary-fixed-variant: '#004880'
  secondary-fixed: '#ffdf98'
  secondary-fixed-dim: '#e7c26b'
  on-secondary-fixed: '#251a00'
  on-secondary-fixed-variant: '#5a4300'
  tertiary-fixed: '#dce3ea'
  tertiary-fixed-dim: '#c0c7ce'
  on-tertiary-fixed: '#151c21'
  on-tertiary-fixed-variant: '#40484d'
  background: '#f8f9ff'
  on-background: '#0a1c30'
  surface-variant: '#d2e4ff'
  brand-primary-hover: '#0C426F'
  brand-gold-soft: '#F6F0E0'
  canvas-background: '#F5F8FC'
  surface-pure: '#FFFFFF'
  surface-secondary: '#EAF1F8'
  text-primary: '#233449'
  text-secondary: '#596A7E'
  border-default: '#D9E3EF'
  focus-ring: '#2174C8'
  status-success: '#267451'
  status-warning: '#A56713'
  status-danger: '#B63C45'
  status-info: '#13548F'
typography:
  headline-xl:
    fontFamily: Inter
    fontSize: 28px
    fontWeight: '600'
    lineHeight: 36px
    letterSpacing: -0.02em
  headline-lg:
    fontFamily: Inter
    fontSize: 22px
    fontWeight: '600'
    lineHeight: 30px
    letterSpacing: -0.01em
  headline-md:
    fontFamily: Inter
    fontSize: 18px
    fontWeight: '600'
    lineHeight: 26px
    letterSpacing: 0em
  headline-sm:
    fontFamily: Inter
    fontSize: 16px
    fontWeight: '600'
    lineHeight: 24px
    letterSpacing: 0em
  body-lg:
    fontFamily: Inter
    fontSize: 16px
    fontWeight: '400'
    lineHeight: 24px
  body-md:
    fontFamily: Inter
    fontSize: 14px
    fontWeight: '400'
    lineHeight: 20px
  body-sm:
    fontFamily: Inter
    fontSize: 13px
    fontWeight: '400'
    lineHeight: 18px
  label-md:
    fontFamily: Inter
    fontSize: 14px
    fontWeight: '500'
    lineHeight: 20px
  label-sm:
    fontFamily: Inter
    fontSize: 12px
    fontWeight: '500'
    lineHeight: 16px
    letterSpacing: 0.01em
  caption:
    fontFamily: Inter
    fontSize: 11px
    fontWeight: '500'
    lineHeight: 14px
    letterSpacing: 0.02em
rounded:
  sm: 0.125rem
  DEFAULT: 0.25rem
  md: 0.375rem
  lg: 0.5rem
  xl: 0.75rem
  full: 9999px
spacing:
  gutter: 1.5rem
  gutter-dense: 0.75rem
  margin: 2rem
  margin-mobile: 1rem
  space-xs: 0.25rem
  space-sm: 0.5rem
  space-md: 0.75rem
  space-lg: 1rem
  space-xl: 1.5rem
  space-2xl: 2rem
---

## Brand & Style

This design system establishes a unified multi-platform interface for enterprise IT service management, internal asset administration, and external product RMA operations. Rooted in calm operational efficiency rather than marketing flair or consumer fintech gamification, the visual architecture prioritizes task throughput, legible data density, explicit system ownership, and zero ambiguity.

### Design Movement: Modern Corporate Fluent
The aesthetic adapts Microsoft Fluent and modern utility principles:
- **Clean structural grounding**: Rigid layouts with 1px geometric borders (`#D9E3EF`) provide predictable reading lines across dense operational views without visual noise.
- **Tonal restraint**: A cool-tinted canvas (`#F5F8FC`) reduces glare during extended work shifts, punctuated by pure elevated containers (`#FFFFFF`) and subdued command surfaces (`#EAF1F8`).
- **Purposeful hierarchy**: Primary corporate blue (`#13548F`) acts as the anchor for global navigation and primary intents. Warm gold (`#BD9B48`) serves as a selective corporate distinction—marking active selections and verified institutional states without being conflated with warning alerts.

### Multi-Platform Personality Matrices
1. **Web (React + shadcn/ui)**: Clean administrative clarity, scannable forms, accessible high-density data grids, and clear demarcation between employee self-service and IT administrator privilege zones.
2. **Windows Desktop (WPF .NET 10 + Fluent UI)**: High-efficiency technician workbench featuring keyboard-accelerated data grids, command ribbons, multi-tabbed diagnostic inspectors, and subdued Mica/Acrylic visual depth.
3. **Mobile (Flutter Android + Material 3)**: High-contrast single-handed field companion featuring 48dp minimum hit targets, dedicated camera scanner states, physical inspection logs, and robust offline-fallback states.

### Visual Directions Evaluation
- **Direction A: Calm Blue-First Enterprise (Recommended Standard)**: Leverages primary blue for almost all structural chrome, navigation, interactive states, and focus rings. Gold is reserved strictly for the corporate logomark, verified brand status badges, and subtle active selection tabs. This maximizes contrast ratios, preserves accessibility, and prevents visual fatigue.
- **Direction B: Stronger Gold-Accent Executive**: Introduces gold into primary command bars, table sorting indicators, and high-level card headers. While visually distinguished, it risks color-conflation with warning statuses (`#A56713`) in mission-critical technician workflows. Direction A is strictly enforced across technical execution layers.

## Colors

The color palette enforces strict semantic clarity. Every chromatic choice balances strict WCAG 2.2 AA/AAA contrast ratios against high operational readability.

### Semantic Rules & Safeguards
- **Status is Never Communicated by Color Alone**: Every status token (`status-success`, `status-warning`, `status-danger`, `status-info`) must be accompanied by an explicit text descriptor (e.g., "Resolved", "Pending Inspection", "Critical") and a semantic icon.
- **Gold vs. Warning Segregation**: Brand accent gold (`#BD9B48`) and soft gold (`#F6F0E0`) must never be used for system warnings or alert notifications. Amber/Orange (`#A56713`) is reserved exclusively for warning states.
- **Asset Ownership Demarcation**:
  - *Internal Company Assets (`GT-IT-*`)*: Rendered on clean white surfaces with cool blue identifier chips and standard corporate borders.
  - *External RMA / Customer Products (`RMA-*`)*: Highlighted with a dedicated secondary surface strip (`#EAF1F8`), explicit "Third-Party / Retailer Owned" metadata tags, and distinct outlined chips to prevent accidental commingling of enterprise inventory.
- **Focus Rings**: Interactive focus states utilize `#2174C8` with a 2px offset, ensuring clear keyboard navigation visibility across both white and light-blue-gray backgrounds.

## Typography

The typography stack relies on clean, high-legibility geometric sans-serif typefaces engineered for dense screens, complex data tables, and rapid visual inspection.

### Platform Typography Mappings
- **Web (React/Tailwind)**: `Inter`, with fallbacks to system sans-serif (`-apple-system`, `BlinkMacSystemFont`, `Segoe UI`).
- **Windows Desktop (WPF .NET 10)**: Native `Segoe UI Variable` (Text, Small, and Display optical sizes) or standard `Segoe UI`.
- **Android (Flutter)**: Standard Material 3 `Roboto` or `Noto Sans` fallback for on-device native rendering.

### Hierarchy & Functional Rules
- **Headline XL / LG**: Screen titles and primary workspace view headers. Never used inside scrollable data grids or forms.
- **Headline MD / SM**: Section headers, card titles, drawer panels, and modal headers.
- **Body MD / SM**: Core body copy, form helper text, work log timeline entries, and technical notes. Body SM (13px / 18px line height) is specifically optimized for high-density Windows DataGrids and multi-column web inventories.
- **Label SM / Caption**: Column headers, status chip tags, field labels, service tags, and hardware serial numbers. Technical identifiers (e.g., `GT-IT-0027`, `TCK-2026-0042`) use tabular numerical alignment.

## Layout & Spacing

Layout geometry follows an 8px base rhythm with half-step (4px) increments for compact UI elements.

### Screen Targets & Grid Frameworks
- **Web Portal Desktop (1440×900)**: 12-column responsive grid with 24px (`1.5rem`) gutters and 32px (`2rem`) outer margins. Fluid main canvas with fixed left navigation rail (240px expanded, 64px collapsed).
- **Web Portal Mobile (390×844)**: 4-column fluid grid, 16px (`1rem`) outer margins, 12px gutters. Sticky bottom navigation or compact app bar.
- **Windows WPF Technician Workbench (1440×900 / 1920×1080)**: Native desktop split layout. Fixed 220px `NavigationView` sidebar, 380px resizable inspector/detail pane, and high-density central `DataGrid` utilizing 8px (`space-sm`) vertical cell padding.
- **Android Field App (393×852 dp)**: Single-column vertical stream. Minimum interactive hit target size is 48×48dp, 16px safe margins, with fixed bottom action strips for camera scanning operations.

## Elevation & Depth

This design system avoids excessive blur effects, saturated drop shadows, and ornamental skeuomorphism. It utilizes crisp structural containment combined with soft, natural ambient shadowing.

### Elevation Hierarchy
- **Level 0 (Canvas Base)**: `#F5F8FC` flat workspace canvas. No shadow.
- **Level 1 (Surface Containers & Tables)**: `#FFFFFF` cards, data tables, and forms. Enclosed with a 1px solid border (`#D9E3EF`) and an ambient micro-shadow: `0 1px 2px rgba(35, 52, 73, 0.04)`.
- **Level 2 (Popovers, Flyouts & Menus)**: Dropdown menus, filter panels, and autocomplete suggestions. Elevated using `0 4px 12px rgba(35, 52, 73, 0.08)` with a 1px solid border (`#D9E3EF`).
- **Level 3 (Modal Dialogs & Floating Drawers)**: High-priority modals, confirmation sheets, and camera viewfinder overlays. Elevated using `0 12px 32px rgba(19, 84, 143, 0.12)` with a 50% opacity backdrop overlay (`rgba(35, 52, 73, 0.40)`).

### Native Desktop & Mobile Depth
- **WPF (Fluent)**: Acrylic and Mica background materials applied subtly to navigation headers and window chrome, retaining crisp opaque rendering for all table cells and input controls.
- **Android (Material 3)**: Elevation tinting aligned with tonal surfaces, avoiding deep dark drop shadows in favor of surface tonal shifts.

## Shapes

The design system employs a soft, restrained corner radius profile (Level 1) that maintains an orderly enterprise silhouette without sharp industrial brutality or exaggerated consumer pill shapes.

### Corner Radius Tokens
- **Compact Controls (4px - 6px)**: Form text fields, select menus, search bars, table action buttons, and small tags. Provides precise visual alignment along dense grid columns.
- **Standard Containers (8px)**: Cards, data table containers, detail inspector panels, and alert banners.
- **Large Panels & Modals (10px - 12px)**: Dialog overlays, slide-over sheets, and floating barcode inspection surfaces.
- **Badge & Status Pills (Full Round / 9999px)**: Reserved strictly for small status indicators (e.g., "Active", "Assigned", "Resolved") to distinguish inline metadata from actionable rectangular buttons.

## Components

### Buttons & Interactive Controls
- **Primary Button**: Solid `#13548F` background, `#FFFFFF` text, 6px border radius, 36px height (Web/WPF) or 48px height (Mobile). Hover: `#0C426F`. Active: `#093356`.
- **Secondary Button**: Outline with 1px `#D9E3EF` border, `#FFFFFF` background, `#233449` text. Hover: `#EAF1F8`.
- **Subtle / Ghost Button**: Transparent background, `#233449` text. Hover: `#EAF1F8`.
- **Brand Accent Button (Selective)**: Solid `#BD9B48`, `#FFFFFF` text. Used exclusively for verified executive approvals or primary export generation.

### Form Inputs & Validation States
- **Text Inputs**: Height 36px (Desktop), 48px (Mobile). 1px border `#D9E3EF`, `#FFFFFF` background, `#233449` text, `#596A7E` placeholder.
- **Focus State**: 2px solid `#2174C8` outline with 1px inner offset.
- **Validation Error**: 1px solid `#B63C45` border, paired with an inline error icon and `#B63C45` explanatory text beneath the field.
- **Dirty / Unsaved Indicator**: Yellow-gold dot (`#BD9B48`, 6px) placed adjacent to the field label, accompanied by an explicit header banner: "You have unsaved changes in this record."

### High-Density Data Tables
- **Header**: `#EAF1F8` background, 32px height, 1px bottom border `#D9E3EF`. Text: 12px bold `#596A7E` uppercase. Sort arrows always visible when sorted.
- **Rows**: Alternating or clean `#FFFFFF` with `#D9E3EF` row borders. 36px height on desktop, 44px on touch devices. Hover row: `#F5F8FC`. Selected row: `#EAF1F8` with a 2px left border in `#13548F`.
- **Empty States**: Centered illustration-free container with an outline icon, bold state title ("No Tickets in Queue"), and descriptive next action ("Adjust your active filters or create a new request").

### AI Documentation / Description Improvement Component
This component refines technician field notes and user issue descriptions without automated assumptions or autonomous decisions.
- **Layout**: Side-by-side or stacked comparative card container.
  - *Left Column*: "Original Technician/User Note" (Read-only, `#F5F8FC` background, clear monospace or subdued font).
  - *Right Column*: "Suggested Refinement" (Editable text area, `#FFFFFF` background, highlighted with a 1px border in `#BD9B48`).
- **Preservation Notice**: Conspicuous notice strip at top (`#F6F0E0` background, `#233449` text with info icon): *"Review before applying. Verify that all technical facts, serial numbers, and observed fault symptoms remain accurate."*
- **Action Strip**:
  - `Accept Suggestion` (Primary `#13548F` button; overwrites note in draft state).
  - `Edit Suggestion` (Focuses the suggested text field for inline manual revision).
  - `Discard` (Subtle ghost button; immediately removes proposal and leaves original note intact).
- **Operational Guardrails**: AI never auto-saves, never submits records, and never infers diagnostic conclusions or repairs that were not explicitly typed by the human operator.

### Status Badges & Chips
- **Resolved / Complete**: `#267451` text and icon on a 10% opacity `#267451` tint background. Label: "Complete".
- **Waiting / Attention**: `#A56713` text and icon on a 10% opacity `#A56713` tint background. Label: "In Progress / Attention".
- **Failed / Error**: `#B63C45` text and icon on a 10% opacity `#B63C45` tint background. Label: "Requires Escalation".
- **Brand / Verified**: `#BD9B48` text on `#F6F0E0` soft background. Label: "Authorized".

### Mobile QR Camera Viewfinder (Android Field App)
- Full-screen camera preview with a centered 240×240dp target frame bounded by `#FFFFFF` corner brackets.
- Top action bar featuring a dedicated Flashlight Toggle button (Off: outline, On: solid `#BD9B48`) and camera switch control.
- Explicit "Permission Denied" fallback card featuring a manual Service Tag search input field and clear button to open device settings.
# Pharmacy ERP (ForgeERP) Design System

**Document version:** 3.1 — Living Enterprise SaaS Standard  
**Stack:** React 19, TypeScript, Vite, Tailwind CSS 4 (`src/styles/main.css`), Lucide icons, Recharts (lazy-loaded), Sonner toasts  
**Primary sources:** `src/styles/main.css`, `src/components/ui/*`, `src/components/ai/*`, `src/features/ai/*`, `src/layouts/*`, `src/routes/paths.ts`

---

## 1. Visual Craft & UX Evolution Principle

`DESIGN.md` defines the **brand guardrails and consistency baseline**, NOT a rigid freeze on layouts, component polish, or aesthetics.

- **Elevate craft proactively:** Aim for modern SaaS polish (benchmark: Stripe, Linear, modern clinical SaaS) — crisp visual hierarchy, generous whitespace, optical alignment, balanced card/dashboard composition, calm density, and smooth responsiveness across laptop and desktop viewports.
- **User UX goals take precedence:** When the developer requests a visual polish pass, layout improvement, or screen redesign, **the developer's UX goal and modern SaaS quality take precedence over older screen layouts**, as long as brand palette tokens (`src/styles/main.css`), WCAG accessibility, keyboard/scanner workflows, and cross-app consistency are preserved.
- **Upgrade the system, not one-off hacks:** When refining a repeating pattern (tables, badges, filters, modals, cards), apply backwards-compatible upgrades in the shared `src/components/ui/*` or `src/components/ai/*` primitive so the entire product improves together.

---

## 2. Product Identity, Language & Runtime Clarity

### "5-Minute Pharmacy" Plain-Language Standard
- Every label, button, placeholder, badge, empty state, and error message must read like plain clinical/retail pharmacy English — understandable in 5 minutes by a pharmacist or cashier.
- **Zero developer, database, HTTP, or ML jargon:** never surface `payload`, `opaque`, `UUID`, `Cloud Hub`, `BranchLocal`, `model_version`, `422`, or raw uppercase enum strings (`PARTIALLY_REFUNDED`, `ADJUSTMENT_OUT`) in user-facing UI.
- Centralize domain copy in `src/lib/formatters/enumLabels.ts`, `src/lib/formatters/brainLabels.ts`, and `src/lib/formatters/copyHelpers.ts`.

### Runtime & Role Separation
The app operates in two distinct deployment runtimes backed by `src/layouts/navItems.ts` and `src/routes/paths.ts`:

| Runtime | User-facing name | Core responsibilities |
| --- | --- | --- |
| `Cloud` | Central Office | Medicine catalog & pricing governance, multi-branch reporting, **AI Insights (`/ai`)**, Team & Branches (`/team`), Audit & Settings (`/audit`: Sync Issues & Reviews, Batch Audit, Stock Movement Log) |
| `BranchLocal` | Branch Terminal | High-speed 1-screen POS (`/sales-orders`), local sales/returns & cash refund settlement, branch stock adjustments, offline sync queue resilience |

- **Role scoping (`Admin`, `Pharmacist`, `Cashier`):** Sidebar entries, routes, and write actions are strictly gated by role, scope, stage, and runtime.
- **AI Insights visibility:** Top-level **AI Insights (`/ai`)** sits directly beneath **Home** on **Cloud** for `Admin` and `Pharmacist` (showing a live pending-approvals count pill) and is completely hidden from `Cashier` and `BranchLocal` POS sessions.
- **Zero-glitch node switching:** `AppShell` and `LoginPage` remain mounted behind an overlay while switching between Central Office and Branch Terminal so layouts never flash or jump width.

---

## 3. Design Tokens (`src/styles/main.css`)

All design tokens are declared **once** inside `@theme` in `apps/erp-frontend/src/styles/main.css`. Reference Tailwind token utilities (`bg-primary`, `text-text-secondary`, `border-border`, `rounded-lg`, `shadow-sm`) instead of hardcoding raw hex values or re-declaring tokens inside components.

### 3.1 Color Palette

| Role | Token | Value | Standard usage |
| --- | --- | --- | --- |
| Primary | `--color-primary` | `#2563eb` | Primary CTAs, clickable entity links, active focus rings, actual chart series |
| Primary hover | `--color-primary-hover` | `#1d4ed8` | Primary button hover |
| Primary soft | `--color-primary-soft` | `#eff6ff` | Selected highlights, table row hover tint, icon containers |
| AI accent | `--color-ai` | `#6d5bd0` | AI buttons, AI Insights highlights, forecast chart series |
| AI soft | `--color-ai-soft` | `#f2efff` | AI banners, AI icon wells, forecast notices |
| Sidebar | `--color-sidebar` | `#101827` | Fixed dark navigation rail, modal backdrop scrim (`bg-sidebar/40`) |
| Sidebar muted | `--color-sidebar-muted` | `#9ba7ba` | Inactive sidebar labels and group headings |
| Canvas | `--color-background` | `#f6f7f9` | Application canvas, table headers, subtle segmented wells |
| Surface | `--color-surface` | `#ffffff` | Cards, modals, inputs, popovers, active tabs |
| Border | `--color-border` | `#e2e6ec` | Card outlines, dividers, table row hairlines |
| Strong border | `--color-border-strong` | `#cdd3dc` | Inputs, selects, secondary buttons, segmented controls |
| Text primary | `--color-text` | `#172033` | Headings, primary cell values, active labels |
| Text secondary | `--color-text-secondary` | `#5e6879` | Body descriptions, metadata, secondary actions |
| Text muted | `--color-text-muted` | `#8b94a3` | Placeholders, helper hints, uppercase table headers, `—` fallbacks |
| Success | `--color-success` / `--color-success-soft` | `#15803d` / `#ecfdf3` | Active status, paid/completed states, positive stock deltas |
| Warning | `--color-warning` / `--color-warning-soft` | `#b45309` / `#fff7ed` | Expiring soon, pending/partial states, caution callouts |
| Danger | `--color-danger` / `--color-danger-soft` | `#c2413b` / `#fef2f2` | Validation errors, destructive verbs, stockouts, expired batches |
| Info | `--color-info` / `--color-info-soft` | `#0369a1` / `#f0f9ff` | Neutral system notices, read-only context banners |

### 3.2 Typography

Font family: `'Inter Variable', ui-sans-serif, system-ui, sans-serif` (`-webkit-font-smoothing: antialiased`).

| Role | Token | Size / Weight / Line-height | Usage |
| --- | --- | --- | --- |
| Page display | `--text-display` | `24px` / `700` / `1.25` (`-0.025em`) | `PageHeading` titles |
| KPI metric | `--text-metric` | `28px` (`24px` at `<= 1250px`) / `700` / `1.15` (`-0.03em`) | Dashboard & summary KPI values |
| Section / Modal title | `--text-title` | `16px` / `600` / `1.35` | Modal headers, major section titles |
| Card title | `--text-card-title` | `15px` / `600` / `1.35` | Card headers and panel headings |
| Body & controls | `--text-body` | `14px` / `400–600` / `1.5` | Default body copy, primary tabs, modal text |
| Compact body | `--text-body-sm` | `13px` / `400–600` / `1.45` | Table cells, inputs, buttons, inline hints and errors |
| Caption & badges | `--text-caption` | `12px` / `500–600` / `1.35` | Status pills (`Badge`), sidebar footer actions, muted metadata |
| Table headers | `--text-micro` | `11px` / `600` / `1.3` uppercase | `TableHead` column headers (`tracking-wider`) |

- **Numeric discipline:** Always pair currency (`EGP`), stock quantities, counts, percentages, and timestamps with `tabular-nums`, and right-align numeric table columns (`TableHead numeric`, `TableCell numeric`).

### 3.3 Geometry, Elevation & Motion

- **Radii:** `--radius-sm` (`7px`, controls/buttons/inputs), `--radius-md` (`10px`, menus/toasts/nav items), `--radius-lg` (`14px`, cards/modals).
- **Elevation:** `--shadow-xs` (`0 1px 2px rgba(16, 24, 40, 0.04)` for cards/controls), `--shadow-sm` (`0 1px 3px rgba(16, 24, 40, 0.06), 0 1px 2px rgba(16, 24, 40, 0.04)` for elevated panels like the POS cart), `--shadow-md` (`0 8px 24px rgba(16, 24, 40, 0.1)`), `--shadow-lg` (`0 20px 48px rgba(16, 24, 40, 0.16)`).
- **Control height & transitions:** Standard interactive controls (`Input`, `Select`, `Button` `md`, `StatusFilterControl`, `ClearFiltersButton`) align cleanly at `36px` (`h-9`) with crisp `150ms` hover/focus transitions (`ring-2 ring-primary/20 border-primary`) and zero bouncy `active:scale` jitter.
- **Scroll & reduced motion:** `html` sets `scrollbar-gutter: stable` with clean hidden scrollbars; smooth scroll and transitions respect `prefers-reduced-motion: reduce`.

---

## 4. Application Shell & Navigation

- **AppShell (`src/layouts/AppShell.tsx`):** Fixed collapsible left `Sidebar` (`248px` expanded, `68px` collapsed, toggled via `Ctrl/Cmd+B` and persisted per user, composed of `SidebarNavGroup` and `SidebarFooter`), sticky `56px` (`h-14`) `Topbar`, and centered responsive workspace canvas (`max-w-[1440px]`, padding `px-4 sm:px-6 lg:px-8 pt-6 lg:pt-7 pb-12`).
- **Sidebar groups (`src/layouts/navItems.ts`):**
  - **Main:** `Home` (`/`), `AI Insights` (`/ai`, Cloud Admin/Pharmacist)
  - **Sales:** `POS` (`/sales-orders`, BranchLocal), `Sales & Returns` (`/sales-invoices`)
  - **Stock & Catalog:** `Stock` (`/inventory`), `Medicines` (`/products`)
  - **Management:** `Team & Branches` (`/team`, Cloud Admin), `Audit & Settings` (`/audit`, Cloud Admin/Pharmacist)
- **Topbar (`src/layouts/Topbar.tsx`):** Slim `56px` (`h-14`) utility header showing sidebar toggle + calm muted breadcrumb context (`Group / Screen`) on the left (avoiding double-header competition with `PageHeading`), and Cloud-only `BranchContextControl` + calm single-pill `WorkspaceStatusPopover` on the right.
- **Page anatomy:** Clean `PageHeading` (`24px` title + concise 1-line subtitle + max 1 primary CTA, without redundant group-duplicating eyebrows) → optional `Tabs variant="underline"` → executive KPI cards or cohesive integrated Data-Table `Card` (`TableToolbar` + `Table` + `TableCardFooter`). Prevent layout shift (CLS) using `useDelayedLoading`, `Skeleton`, and `UpdatingSurface`.

---

## 5. Shared Component Library

Reuse existing primitives before building new ones; extend them cleanly when a new capability or polish upgrade is needed.

### Core UI Primitives (`src/components/ui/`)

| Category | Primitives | Key details |
| --- | --- | --- |
| Actions | `Button`, `CopyButton`, `ClearFiltersButton`, `Tabs` | `Button` variants: `primary`, `secondary`, `ghost`, `danger`, `ai`; sizes: `md`, `sm`, `xs`, `icon`, `icon-md` (loading preserves width, crisp `150ms` transitions, no scale jitter). `Tabs` supports `variant="underline"` (full-width `border-b` with `2px` `#2563EB` active indicator for all primary page/detail tab bars) and `variant="segmented"` (compact pill switcher strictly for local sub-filters inside cards/toolbars). |
| Form controls | `Input`, `Select`, `Textarea`, `Toggle`, `AddressFields` | `Input` supports `leadingIcon`, `suffix`, `clearable`, password reveal toggle, automatic red `*` when `required`, and inline `error`/`hint`. Use `Toggle` only inside forms/settings — never for inline table deactivation. |
| Data & filters | `Table` (`TableHeader`, `TableBody`, `TableRow`, `TableHead`, `TableCell`), `TableToolbar`, `TableCardFooter`, `Pagination`, `Badge`, `StatusFilterControl`, `Card` / `CardHeader`, `PageHeading` | List screens compose one cohesive SaaS Data Card: `Card` → `TableToolbar` (single horizontal row: search on left, compact inline filters with preserved `aria-label`s on right, optional `secondaryRow`) → `Table` (recessed `bg-background/70` header, `py-3` rows, calm neutral `hover:bg-background/60`, directional sort arrows + `aria-sort`) → `TableCardFooter` (`bg-background/40` tinted footer wrapping `Pagination`). `Badge` supports `neutral`, `success`, `warning`, `danger`, `info`, `ai` (+ optional dot). `StatusFilterControl` provides the standard `Active \| Inactive \| All` segmented control. |
| Overlays & feedback | `Modal`, `StatusConfirmModal`, `Alert`, `ErrorAlert`, `EmptyState`, `Skeleton`, `UpdatingSurface`, `ToastHost`, `AppErrorBoundary` | `Modal` renders via portal (`sm`/`md`/`lg`/`xl`) with distinct header (`px-6 py-4 border-b`), generous body (`px-6 py-5`), and tinted footer (`px-6 py-3.5 bg-background/50 border-t`), traps focus, auto-focuses first form field (`modalFocus.ts`), dismisses on `Escape`, and honors `closeDisabled={isPending}`. `EmptyState` renders a calm centered `h-11 w-11 rounded-lg` icon badge, concise title, 1-line guidance, and recovery CTA. `ErrorAlert` shows `error.title`, hides `Retry` when `isRetryable === false`, and displays `supportRef` on 5xx errors. |

### Shared AI Surfaces (`src/components/ai/` & `src/features/ai/`)

- `ForecastChart` (lazy-loaded Recharts via `ForecastChartHeader`, `ForecastChartCanvas`, `ForecastChartLegend`, `ForecastChartTooltip`), `ForecastQualityNotice`, `InsightCard`.
- Feature barrel (`src/features/ai/index.ts`): `ReorderProposalModal`, `AiInsightRowCard`, `DashboardAiInsightsSection`, `AiStockRiskStrip`, `AiAuditTabPanel`.

---

## 6. Shared Enterprise UX Patterns (Living Baseline)

1. **Clickable Entity Links (No Redundant `View` Buttons):** Navigate to detail screens via clickable blue entity IDs or names (`text-primary hover:underline font-semibold`). Do not add redundant `View` / `View details` / `Open draft` buttons; hide the `Actions` column entirely when a table has no row-level actions for the current user/runtime.
2. **Confirmed Soft-Delete & Segmented Status Filters:** Never put inline Active/Inactive `<Toggle>` switches inside data tables. Display a calm `Badge` (`Active` / `Inactive`), offer explicit `Deactivate` / `Restore` actions backed by `StatusConfirmModal`, and filter lists with `StatusFilterControl` (`Active | Inactive | All`).
3. **Unified Search Debouncing & Actionable Empty States:** Use `useDebouncedValue` with `DEFAULT_DEBOUNCE_DELAY_MS = 300` (`immediateOnEmpty: true`) on all search inputs and tree filters so typing never fires per-keystroke storms while clearing resets immediately. Keep hardware barcode lookups instant. Filtered empty states must include a one-click `Clear filters` recovery action (`ClearFiltersButton`).
4. **Button Hierarchy & Destructive Clarity:** Maximum **one** `primary` CTA per view/modal. Use `danger` exclusively for destructive, cancellation, write-off, or reversal confirmations with clear action verbs (`Deactivate Medicine`, `Reverse Entry`, `Discard Update`).
5. **Dates, Currency & Honest Missing Data:** Format all dates/timestamps via `src/lib/dateUtils.ts` in unified `en-GB` format (`12 Apr 2026`, 24-hour times without noisy `(UTC)` suffixes in retail views). Never convert missing/unavailable values into `0` — display `Unavailable` or `—` honestly.
6. **Forms, Modals & Hardware Workflows:**
   - Required fields display a visual `*` marker; invalid fields show a danger border and inline error directly beneath the control.
   - Modals auto-focus the first editable input (`modalFocus.ts`), trap focus, return focus to the trigger on close, and set `closeDisabled={isPending}` while submitting.
   - Support global hardware barcode scanner buffers (`useBarcodeScanner`, `< 50ms` inter-keystroke interval, ignored for normal typing) and POS shortcuts (`F2` Checkout, `Enter`, `Escape`).
7. **Thermal Receipt Printing (`src/styles/main.css`):** POS receipts (`.sales-document`) format cleanly for **80mm** standard rolls (`74mm` printable width) and **58mm** narrow rolls (`52mm` printable width) in crisp black-on-white monospace with a 1D **Code 128** linear barcode (`ThermalReceiptBarcode`, `.thermal-barcode-svg`) for invoice and return scanning.

---

## 7. Human-in-the-Loop AI UX

- **Recommend, never auto-execute:** AI explains risks, forecasts demand, and drafts proposals; every write action requires explicit human review and approval.
- **Visual language:** Pair `--color-ai` / `--color-ai-soft` accents with `Sparkles` iconography so AI recommendations are immediately distinguishable from core ERP metrics.
- **Transparency & confidence:** Always surface plain-language reasoning, confidence badges, and `ForecastQualityNotice` warnings when historical data is sparse, partial, or stale. Never fabricate confidence scores or zero-fill missing forecasts.
- **Before → After approval gate:** `ReorderProposalModal` displays current vs proposed values in `ProposalDiffTable`, guards against double-submissions and stale hashes, and refreshes affected ERP + AI queries on decision.
- **Graceful degradation:** If the AI service is unavailable or offline, show a calm retryable notice inside AI cards/tabs without disrupting POS, Stock, or Catalog workflows.

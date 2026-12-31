---
name: design-system
description: Use before creating or modifying any UI: pages, components, styles, colors, typography, spacing, icons, states, or visible text. Requires reading DESIGN.md first.
---

# Design System Gate

`DESIGN.md` is the single source of truth for how this product looks and feels.
You must read it BEFORE you create or modify anything visual. No exceptions.

## 1. What counts as UI work

This rule applies whenever a task touches any of the following:

- Pages, layouts, routes (`features/*/pages`, `layouts/`, `routes/`)
- React components, including `features/*/components/*`, `components/ui/*`, and `components/ai/*`
- Styles: CSS, Tailwind classes, theme files, design tokens
- Colors, typography, spacing, radius, shadows, icons, images, animations
- Forms, tables, modals, empty states, loading states, error states
- User-facing text inside the UI (labels, buttons, messages)

If the task is pure logic with zero visual impact (types, API clients, hooks without markup), this rule does not apply.
If you are unsure, treat it as UI work.

## 2. Mandatory pre-flight (do this in order)

1. **Read `DESIGN.md` in full.** Use the file-reading tool on the actual file. Do not rely on memory, on earlier conversation turns, or on assumptions about what it contains.
2. **Re-read it at the start of every new task**, even if you read it earlier in the same session. The file can change between tasks.
3. **State your plan in one short line before writing code**, naming which parts of `DESIGN.md` you will apply (for example: tokens, a specific component pattern, typography scale, spacing rules).
4. Only then create or modify the UI.

## 3. While implementing

- Use the tokens, components, and patterns defined in `DESIGN.md`. Do not hardcode colors, font sizes, spacing, radius, or shadows when a token exists.
- Tokens are defined ONCE as CSS variables in the Tailwind entry — `apps/erp-frontend/src/styles/main.css` (see `STRUCTURE.md`). Reference the variables; never re-declare a token inside a component.
- Reuse existing tokens and `components/ui/*` primitives as the starting baseline to keep the product cohesive.
- **Refine and elevate craft:** You ARE encouraged to refine, modernize, and improve visual hierarchy, layout, whitespace, spacing, alignment, and component styling when it clearly elevates usability and visual quality or when the user asks to improve or redesign a screen — keep it cohesive with the brand tokens (`src/styles/main.css`) and update shared primitives consistently rather than creating one-off visual hacks.
- Keep the same look and behavior across ERP screens. A new screen must feel like part of the same product.
- Cover all states the design defines: default, hover, focus, disabled, loading, empty, and error.

## 4. Accessibility and POS/ERP Keyboard Workflows

High-throughput ERP screens (cashier POS, inventory scanning, order desks) require rapid keyboard navigation and hardware scanner support:

### A. Focus Traps and Modal Dialogs
- All modal dialogs, drawers, and overlay menus (e.g., Radix UI primitives) must trap focus within the modal while open.
- When closed, focus must automatically return to the trigger element that opened the dialog.
- The `Escape` key must dismiss any open modal, dropdown, or popover without submitting data.

### B. Global Key Bindings & POS Shortcuts
- Support standard ERP hotkeys:
  - `Enter`: Submit focused form, complete quick action, or trigger barcode lookup.
  - `Escape`: Cancel operation, dismiss modal, or clear search/cart focus.
  - Function keys (`F1`–`F12`): Cashier action triggers (e.g., `F2` Checkout/Pay, `F4` Discount, `F8` Hold/Park).
- Global key listeners must call `e.preventDefault()` when handling function keys or custom shortcuts to prevent default browser behavior.
- Scoping rule: Global hotkeys must be ignored when the user is typing inside an active `<input>`, `<textarea>`, or content-editable field, unless the shortcut is specifically intended for that field.

### C. Barcode Scanner Input Buffers
- Physical USB/Bluetooth barcode scanners emulate keyboard input, sending rapid alphanumeric keystrokes followed immediately by an `Enter` key (keystroke interval typically < 50ms).
- Do NOT require cashiers to manually click into a specific barcode input field.
- Implement a global buffer listener that detects rapid sequential keystrokes (< 50ms interval):
  - If characters accumulate rapidly and terminate with `Enter`, treat the sequence as a hardware scan.
  - Route the scanned barcode directly to the POS cart/search action and reset the buffer.
  - Normal human typing (keystroke interval > 80ms) must not trigger scanner logic.

## 5. When `DESIGN.md` does not cover the case or the UI evolves

- If `DESIGN.md` is missing, empty, or unreadable: **stop and tell the user.** Do not proceed with your own style.
- If `DESIGN.md` has no specific pattern for what you need: design it cleanly using the brand tokens (`src/styles/main.css`), existing `components/ui/*` primitives, and modern SaaS UX clarity, and note the new pattern in your "Design check" summary.
- When a user request intentionally evolves the UI beyond `DESIGN.md` (such as a visual polish pass, layout refinement, or screen redesign), **the user's request wins** — execute the UX upgrade cleanly while preserving brand identity tokens, accessibility, and cross-app consistency.
- Note any intentional evolution in the "Design check" summary, and suggest syncing `DESIGN.md` (or update it directly if the user requested it).

## 6. Before you finish

Re-check your work against `DESIGN.md`, then end your reply with a short "Design check" section:

- Which parts of `DESIGN.md` you applied
- Any intentional visual evolution or deviation, with the reason (and whether `DESIGN.md` should be synced)
- Any gap you found in `DESIGN.md` that needs a decision from the team
- Confirm that accessibility, focus traps, and keyboard shortcuts follow Section 4


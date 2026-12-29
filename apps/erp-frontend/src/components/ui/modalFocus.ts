// Do not count e.g. hidden inputs, disabled fieldsets or mouse-only controls.
function isDisplayed(node: HTMLElement): boolean {
  if (getComputedStyle(node).visibility === 'hidden') return false;
  for (
    let parent: HTMLElement | null = node;
    parent;
    parent = parent.parentElement
  ) {
    if (getComputedStyle(parent).display === 'none') return false;
  }
  return true;
}

function tabStops(dialog: HTMLElement): HTMLElement[] {
  return Array.from(
    dialog.querySelectorAll<HTMLElement>(
      'a[href],button,input,select,textarea,[tabindex],[contenteditable="true"]'
    )
  ).filter(
    (node) =>
      node.tabIndex >= 0 &&
      !node.matches(':disabled') &&
      !node.closest('[hidden], [inert], [aria-hidden="true"]') &&
      isDisplayed(node)
  );
}

const EDITABLE_CONTROL_SELECTOR = 'input:not([type="hidden"]),textarea,select';

export function focusModal(dialog: HTMLElement): void {
  const items = tabStops(dialog);
  const preferred = items.find(
    (item) =>
      item.hasAttribute('data-autofocus') &&
      item.dataset.autofocus !== 'false' &&
      !item.closest('[aria-disabled="true"]')
  );
  const target =
    preferred ??
    items.find(
      (item) =>
        item.matches(EDITABLE_CONTROL_SELECTOR) &&
        item.dataset.autofocus !== 'false' &&
        !item.closest('[aria-disabled="true"]')
    );
  target?.focus({ preventScroll: true });
  if (!target || document.activeElement !== target) {
    (items[0] ?? dialog).focus({ preventScroll: true });
  }
}

const openModalStack: HTMLElement[] = [];
let previousBodyOverflow: string | null = null;

export function registerOpenModal(dialog: HTMLElement): () => void {
  if (openModalStack.length === 0) {
    previousBodyOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
  }
  openModalStack.push(dialog);
  return () => {
    const stackIndex = openModalStack.lastIndexOf(dialog);
    if (stackIndex !== -1) {
      openModalStack.splice(stackIndex, 1);
    }
    if (openModalStack.length === 0) {
      document.body.style.overflow = previousBodyOverflow ?? '';
      previousBodyOverflow = null;
    }
  };
}

export function isTopOpenModal(dialog: HTMLElement): boolean {
  return openModalStack[openModalStack.length - 1] === dialog;
}

export function cycleModalFocus(
  dialog: HTMLElement,
  event: KeyboardEvent
): void {
  const items = tabStops(dialog);
  const first = items[0] ?? dialog;
  const last = items.at(-1) ?? dialog;
  const current = document.activeElement;
  if (
    !items.some((node) => node === current) ||
    current === (event.shiftKey ? first : last)
  ) {
    event.preventDefault();
    (event.shiftKey ? last : first).focus({ preventScroll: true });
  }
}

import { useEffect } from 'react';
import { isEditableKeyboardTarget } from '../schemas/checkoutSchema';

/**
 * Registers a scoped single-key POS shortcut (e.g. F2 or Enter) that ignores
 * editable inputs and optionally interactive buttons/links.
 */
export function usePosKeyShortcut(
  key: 'F2' | 'Enter',
  enabled: boolean,
  onTrigger: () => void,
  ignoreButtonsAndLinks = false
) {
  useEffect(() => {
    if (!enabled) return undefined;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== key || event.ctrlKey || event.altKey || event.metaKey) {
        return;
      }
      const target = event.target;
      if (
        isEditableKeyboardTarget(target) ||
        isEditableKeyboardTarget(document.activeElement)
      ) {
        return;
      }
      if (
        ignoreButtonsAndLinks &&
        target instanceof HTMLElement &&
        (target.tagName === 'BUTTON' ||
          target.tagName === 'A' ||
          target.closest('button,a'))
      ) {
        return;
      }
      event.preventDefault();
      onTrigger();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [enabled, ignoreButtonsAndLinks, key, onTrigger]);
}

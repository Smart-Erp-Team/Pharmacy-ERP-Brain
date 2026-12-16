import { toast as sonner } from 'sonner';
import { formatShortSupportRef } from './api/errorFormatting';

interface ToastOptions {
  id?: string;
  description?: string;
  supportRef?: string;
}
const durations = { success: 3500, info: 4000, warning: 5000, error: 6000 };

async function copyReference(ref: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(ref);
    toast.dismiss('support-ref-copy-error');
    toast.success('Support reference copied');
  } catch {
    toast.error('Clipboard access was blocked. Allow copying and try again.', {
      id: 'support-ref-copy-error',
    });
  }
}

function notify(level: keyof typeof durations) {
  return (
    message: string,
    { id, description, supportRef }: ToastOptions = {}
  ): string | number => {
    const ref = supportRef?.trim() ? supportRef : undefined;
    return sonner[level](message, {
      id,
      duration: durations[level],
      description: ref
        ? [description, 'Support ref: ' + formatShortSupportRef(ref)]
            .filter(Boolean)
            .join(' · ')
        : description,
      action: ref
        ? {
            label: 'Copy ref',
            onClick: (event) => {
              event.preventDefault();
              void copyReference(ref);
            },
          }
        : undefined,
    });
  };
}

export const toast = {
  success: notify('success'),
  info: notify('info'),
  warning: notify('warning'),
  error: notify('error'),
  dismiss: sonner.dismiss,
};

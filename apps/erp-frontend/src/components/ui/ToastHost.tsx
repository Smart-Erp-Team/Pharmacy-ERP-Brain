import { Toaster } from 'sonner';

export function ToastHost() {
  return (
    <Toaster
      position="bottom-right"
      theme="light"
      richColors
      closeButton
      visibleToasts={4}
      duration={4000}
      offset={20}
      gap={10}
      toastOptions={{
        classNames: {
          toast:
            'font-sans [overflow-wrap:anywhere] rounded-[10px] border border-border bg-surface text-text shadow-md text-[13px]',
          title: 'font-semibold text-[13px] leading-snug',
          description: 'text-[12px] text-text-secondary leading-snug',
        },
      }}
    />
  );
}

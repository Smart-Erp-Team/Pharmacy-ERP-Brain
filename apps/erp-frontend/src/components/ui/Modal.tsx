import {
  cycleModalFocus,
  focusModal,
  isTopOpenModal,
  registerOpenModal,
} from './modalFocus';
import {
  useEffect,
  useEffectEvent,
  useId,
  useRef,
  type ReactNode,
} from 'react';
import { X } from 'lucide-react';
import { createPortal } from 'react-dom';

export interface ModalProps {
  open: boolean;
  size?: keyof typeof widths;
  closeDisabled?: boolean;
  onClose: () => void;
  title: string;
  eyebrow?: string;
  icon?: ReactNode;
  footer?: ReactNode;
  children?: ReactNode;
  labelledBy?: string;
}

const widths = {
  sm: 'max-w-md',
  md: 'max-w-lg',
  lg: 'max-w-2xl',
  xl: 'max-w-4xl',
};

/** Trap focus while open and restore it on close. */
export function Modal({
  open,
  size = 'md',
  closeDisabled = false,
  onClose,
  title,
  eyebrow,
  icon,
  footer,
  children,
  labelledBy,
}: ModalProps) {
  const generatedId = useId();
  const titleId = labelledBy ?? `${generatedId}-title`;
  const dialogRef = useRef<HTMLDivElement>(null);
  const dismiss = useEffectEvent(() => {
    if (!closeDisabled) onClose();
  });

  useEffect(() => {
    if (!open) return;
    const activeElement = document.activeElement;
    const dialog = dialogRef.current;
    if (!dialog) return;

    const unregister = registerOpenModal(dialog);
    focusModal(dialog);

    const handleKeyDown = (event: KeyboardEvent) => {
      if (!isTopOpenModal(dialog)) return;
      if (event.key === 'Escape') {
        event.preventDefault();
        dismiss();
        return;
      }
      if (event.key === 'Tab') cycleModalFocus(dialog, event);
    };

    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.removeEventListener('keydown', handleKeyDown);
      unregister();
      if (activeElement instanceof HTMLElement && activeElement.isConnected) {
        activeElement.focus({ preventScroll: true });
      }
    };
  }, [open]);

  if (!open) return null;

  return createPortal(
    <div
      className="bg-sidebar/45 fixed inset-0 z-50 flex items-center justify-center p-4 backdrop-blur-[2px]"
      onMouseDown={(event) => {
        if (!closeDisabled && event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        className={`border-border bg-surface flex max-h-[92vh] w-full ${widths[size]} flex-col rounded-lg border shadow-lg outline-none`}
      >
        <header className="border-border flex items-start justify-between gap-4 border-b px-6 py-4">
          <div className="flex items-start gap-3">
            {icon ? (
              <span className="text-text-secondary mt-0.5 shrink-0">
                {icon}
              </span>
            ) : null}
            <div className="flex flex-col gap-0.5">
              {eyebrow ? (
                <span className="text-micro text-text-muted font-semibold tracking-wider uppercase">
                  {eyebrow}
                </span>
              ) : null}
              <h2 id={titleId} className="text-title text-text">
                {title}
              </h2>
            </div>
          </div>
          <button
            type="button"
            disabled={closeDisabled}
            onClick={onClose}
            aria-label="Close dialog"
            title="Close dialog"
            className="text-text-muted hover:text-text hover:bg-background focus-visible:ring-primary/30 inline-flex h-8 w-8 shrink-0 cursor-pointer items-center justify-center rounded-sm transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none disabled:cursor-not-allowed"
          >
            <X className="h-4 w-4" aria-hidden="true" />
          </button>
        </header>

        <div className="flex-1 overflow-y-auto px-6 py-5">{children}</div>

        {footer ? (
          <footer className="bg-background/50 border-border flex items-center justify-end gap-2.5 rounded-b-lg border-t px-6 py-3.5">
            {footer}
          </footer>
        ) : null}
      </div>
    </div>,
    document.body
  );
}

import { ChevronDown, Eye } from 'lucide-react';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Link } from 'react-router-dom';
import { buttonVariants } from '../../../components/ui/buttonStyles';

export interface SalesRowActionItem {
  readonly key: string;
  readonly label: string;
  readonly icon?: ReactNode;
  readonly to?: string;
  readonly state?: unknown;
  readonly onClick?: () => void;
  readonly disabled?: boolean;
  readonly hint?: string;
}

export interface SalesRowActionsPopoverProps {
  readonly triggerAriaLabel: string;
  readonly items: readonly SalesRowActionItem[];
}

export function SalesRowActionsPopover({
  triggerAriaLabel,
  items,
}: SalesRowActionsPopoverProps) {
  const menuId = useId();
  const triggerRef = useRef<HTMLButtonElement>(null);
  const menuRef = useRef<HTMLDivElement>(null);
  const [open, setOpen] = useState(false);
  const [coords, setCoords] = useState<{
    top: number;
    right: number;
    openUpward: boolean;
  }>({ top: 0, right: 0, openUpward: false });

  const openMenu = () => {
    const rect = triggerRef.current?.getBoundingClientRect();
    if (rect) {
      const spaceBelow = window.innerHeight - rect.bottom;
      const openUpward = spaceBelow < 180 && rect.top > 180;
      setCoords({
        top: openUpward ? rect.top - 6 : rect.bottom + 6,
        right: Math.max(8, window.innerWidth - rect.right),
        openUpward,
      });
    }
    setOpen(true);
  };

  useEffect(() => {
    if (!open) return;
    const close = () => setOpen(false);
    const onPointerDown = (event: MouseEvent) => {
      if (
        event.target instanceof Node &&
        !triggerRef.current?.contains(event.target) &&
        !menuRef.current?.contains(event.target)
      ) {
        close();
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        close();
        triggerRef.current?.focus();
      }
    };
    document.addEventListener('mousedown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    window.addEventListener('resize', close);
    window.addEventListener('scroll', close, true);
    return () => {
      document.removeEventListener('mousedown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('resize', close);
      window.removeEventListener('scroll', close, true);
    };
  }, [open]);

  const itemBase =
    'flex w-full items-start gap-2 rounded-sm px-2.5 py-2 text-left text-body-sm transition-colors focus-visible:ring-2 focus-visible:ring-primary/40 focus-visible:outline-none';

  return (
    <div className="inline-flex justify-end">
      <button
        ref={triggerRef}
        type="button"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        aria-label={triggerAriaLabel}
        onClick={() => (open ? setOpen(false) : openMenu())}
        className={buttonVariants({ variant: 'ghost', size: 'xs' })}
      >
        <Eye className="h-3.5 w-3.5" aria-hidden="true" />
        <span>View</span>
        <ChevronDown
          className={`text-text-muted h-3 w-3 transition-transform ${open ? 'rotate-180' : ''}`}
          aria-hidden="true"
        />
      </button>

      {open && typeof document !== 'undefined'
        ? createPortal(
            <div
              ref={menuRef}
              id={menuId}
              role="menu"
              aria-label={triggerAriaLabel}
              style={{
                position: 'fixed',
                top: coords.top,
                right: coords.right,
                transform: coords.openUpward ? 'translateY(-100%)' : undefined,
              }}
              className="border-border bg-surface z-50 w-52 rounded-md border p-1 shadow-md"
            >
              {items.map((item) => {
                if (item.to && !item.disabled) {
                  return (
                    <Link
                      key={item.key}
                      role="menuitem"
                      to={item.to}
                      state={item.state}
                      onClick={() => setOpen(false)}
                      className={`${itemBase} text-text hover:bg-background`}
                    >
                      {item.icon ? (
                        <span className="text-text-secondary mt-0.5 shrink-0">
                          {item.icon}
                        </span>
                      ) : null}
                      <span className="flex min-w-0 flex-col">
                        <span className="font-medium">{item.label}</span>
                        {item.hint ? (
                          <span className="text-caption text-text-muted">
                            {item.hint}
                          </span>
                        ) : null}
                      </span>
                    </Link>
                  );
                }
                return (
                  <button
                    key={item.key}
                    type="button"
                    role="menuitem"
                    disabled={item.disabled}
                    title={item.disabled ? item.hint : undefined}
                    onClick={() => {
                      if (item.disabled) return;
                      setOpen(false);
                      item.onClick?.();
                    }}
                    className={`${itemBase} ${
                      item.disabled
                        ? 'text-text-muted cursor-not-allowed opacity-70'
                        : 'text-text hover:bg-background cursor-pointer'
                    }`}
                  >
                    {item.icon ? (
                      <span className="text-text-secondary mt-0.5 shrink-0">
                        {item.icon}
                      </span>
                    ) : null}
                    <span className="flex min-w-0 flex-col">
                      <span className="font-medium">{item.label}</span>
                      {item.hint ? (
                        <span className="text-caption text-text-muted leading-snug">
                          {item.hint}
                        </span>
                      ) : null}
                    </span>
                  </button>
                );
              })}
            </div>,
            document.body
          )
        : null}
    </div>
  );
}

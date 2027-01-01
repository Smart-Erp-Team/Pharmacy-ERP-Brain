export interface PosKeyHintProps {
  children: string;
  tone?: 'on-primary' | 'subtle';
  wrapParensForSr?: boolean;
  ariaHidden?: boolean;
  className?: string;
}

const TONE_CLASSES: Record<'on-primary' | 'subtle', string> = {
  'on-primary': 'border-white/25 bg-white/15 text-white shadow-none',
  subtle: 'border-border-strong bg-background text-text-secondary shadow-xs',
};

/**
 * Subtle keyboard shortcut badge (<kbd>) for high-speed POS and checkout flows.
 */
export function PosKeyHint({
  children,
  tone = 'subtle',
  wrapParensForSr = false,
  ariaHidden,
  className = '',
}: PosKeyHintProps) {
  return (
    <kbd
      aria-hidden={ariaHidden || undefined}
      className={`inline-flex items-center rounded-xs border px-1.5 py-0.5 font-mono text-[10px] leading-none font-semibold tracking-wide ${TONE_CLASSES[tone]} ${className}`.trim()}
    >
      {wrapParensForSr ? <span className="sr-only">(</span> : null}
      {children}
      {wrapParensForSr ? <span className="sr-only">)</span> : null}
    </kbd>
  );
}

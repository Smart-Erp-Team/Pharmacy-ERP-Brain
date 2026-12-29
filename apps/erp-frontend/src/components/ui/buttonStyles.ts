export interface ButtonStyleOptions {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger' | 'ai';
  size?: 'md' | 'sm' | 'xs' | 'icon' | 'icon-md';
  fullWidth?: boolean;
  className?: string;
}

const variants = {
  primary: 'bg-primary text-white shadow-xs hover:bg-primary-hover',
  secondary:
    'border border-border-strong/90 bg-surface text-text shadow-xs hover:bg-background',
  ghost: 'text-text-secondary hover:bg-background hover:text-text',
  danger: 'bg-danger text-white shadow-xs hover:brightness-95',
  ai: 'bg-ai text-white shadow-xs hover:brightness-95',
};
const sizes = {
  md: 'h-9 px-3.5 text-body gap-2',
  sm: 'h-8 px-2.5 text-body-sm gap-1.5',
  xs: 'h-7 px-2 text-body-sm gap-1',
  icon: 'h-7 w-7 px-0 text-body-sm',
  'icon-md': 'h-9 w-9 px-0 text-body-sm',
};

export function buttonVariants({
  variant = 'primary',
  size = 'md',
  fullWidth = false,
  className = '',
}: ButtonStyleOptions = {}): string {
  return [
    'inline-flex select-none cursor-pointer items-center justify-center whitespace-nowrap rounded-sm font-semibold transition-all active:scale-[0.98] disabled:active:scale-100',
    'focus-visible:ring-2 focus-visible:ring-primary/40 focus-visible:ring-offset-2 focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-60',
    variants[variant],
    sizes[size],
    fullWidth ? 'w-full' : '',
    className,
  ]
    .filter(Boolean)
    .join(' ');
}

interface ForgeErpLogoProps {
  compact?: boolean;
  size?: 32 | 40;
  inverse?: boolean;
  subtitle?: string;
}

export function ForgeErpLogo({
  compact = false,
  size = 32,
  inverse = false,
  subtitle = 'Pharmacy Suite',
}: ForgeErpLogoProps) {
  const dimension = compact ? 32 : size;
  return (
    <div className="flex items-center justify-center gap-2.5">
      <img
        src="/favicon.svg"
        width={dimension}
        height={dimension}
        alt={compact ? 'ForgeERP' : ''}
      />
      {!compact && (
        <div className="flex flex-col text-left">
          <span
            className={
              inverse
                ? 'text-title font-bold tracking-tight text-white'
                : 'text-title text-text font-bold tracking-tight'
            }
          >
            ForgeERP
          </span>
          <span
            className={
              inverse
                ? 'text-caption text-sidebar-muted'
                : 'text-caption text-text-secondary'
            }
          >
            {subtitle}
          </span>
        </div>
      )}
    </div>
  );
}

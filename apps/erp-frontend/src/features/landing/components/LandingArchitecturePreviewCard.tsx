import { HERO_PREVIEW } from '../data/landingContent';

export function LandingArchitecturePreviewCard() {
  return (
    <aside
      aria-label="ForgeERP live workspace preview"
      className="border-border-strong/80 bg-surface overflow-hidden rounded-lg border shadow-lg lg:col-span-7"
    >
      <div className="border-border bg-background flex items-center justify-between gap-3 border-b px-4 py-2.5">
        <span className="flex shrink-0 items-center gap-1.5" aria-hidden="true">
          <span className="bg-border-strong h-2.5 w-2.5 rounded-full" />
          <span className="bg-border-strong h-2.5 w-2.5 rounded-full" />
          <span className="bg-border-strong h-2.5 w-2.5 rounded-full" />
        </span>

        <div className="border-border bg-surface text-text-secondary flex min-w-0 items-center gap-2 rounded-full border px-3 py-0.5 text-xs font-medium shadow-xs">
          <span
            className="bg-success h-1.5 w-1.5 shrink-0 rounded-full"
            aria-hidden="true"
          />
          <span className="truncate">{HERO_PREVIEW.windowLabel}</span>
        </div>

        <span className="text-text-muted hidden shrink-0 text-xs font-medium sm:inline">
          ForgeERP
        </span>
      </div>

      <div className="bg-background relative aspect-[16/10] w-full overflow-hidden">
        <img
          src={HERO_PREVIEW.image}
          alt={HERO_PREVIEW.alt}
          width={HERO_PREVIEW.width}
          height={HERO_PREVIEW.height}
          fetchPriority="high"
          loading="eager"
          decoding="sync"
          className="h-full w-full object-cover object-top"
        />
      </div>
    </aside>
  );
}

import { Badge } from '../../../components/ui/Badge';
import { HERO_PREVIEW } from '../data/landingContent';

export function LandingArchitecturePreviewCard() {
  return (
    <aside
      aria-label="ForgeERP live workspace preview"
      className="border-border bg-surface overflow-hidden rounded-lg border shadow-md lg:col-span-6"
    >
      <div className="bg-sidebar flex items-center justify-between gap-3 px-4 py-3 sm:px-5">
        <div className="flex min-w-0 items-center gap-2.5">
          <span
            className="flex shrink-0 items-center gap-1.5"
            aria-hidden="true"
          >
            <span className="h-2 w-2 rounded-full bg-white/25" />
            <span className="h-2 w-2 rounded-full bg-white/25" />
            <span className="h-2 w-2 rounded-full bg-white/25" />
          </span>
          <p className="text-sidebar-muted truncate text-xs font-medium sm:text-[13px]">
            Central Office · Offline-Ready Branch Sync
          </p>
        </div>
        <Badge variant="info" dot className="shrink-0">
          Live Preview
        </Badge>
      </div>

      <div className="bg-background border-border relative aspect-[16/10] w-full overflow-hidden border-b">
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

      <ul className="divide-border grid grid-cols-1 divide-y sm:grid-cols-3 sm:divide-x sm:divide-y-0">
        {HERO_PREVIEW.highlights.map((item) => {
          const Icon = item.icon;
          return (
            <li key={item.title} className="flex flex-col gap-1.5 p-4">
              <div className="flex items-center gap-2">
                <span
                  className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-md ${item.iconTone}`}
                >
                  <Icon
                    className="h-3.5 w-3.5"
                    strokeWidth={1.75}
                    aria-hidden="true"
                  />
                </span>
                <h3 className="text-text text-[13px] leading-snug font-semibold">
                  {item.title}
                </h3>
              </div>
              <p className="text-text-secondary text-xs leading-relaxed">
                {item.description}
              </p>
            </li>
          );
        })}
      </ul>
    </aside>
  );
}

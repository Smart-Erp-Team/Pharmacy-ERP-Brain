import { useState } from 'react';
import { Maximize2 } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { Tabs } from '../../../components/ui/Tabs';
import { MODULE_TOUR_ITEMS, type ModuleTourItem } from '../data/landingContent';
import { LandingScreenshotLightbox } from './LandingScreenshotLightbox';

const TOUR_LABELS = MODULE_TOUR_ITEMS.map((item) => item.tabLabel);

export function LandingModuleShowcaseSection() {
  const [activeLabel, setActiveLabel] = useState<string>(TOUR_LABELS[0] ?? '');
  const [enlargedItem, setEnlargedItem] = useState<ModuleTourItem | null>(null);
  const activeItem =
    MODULE_TOUR_ITEMS.find((item) => item.tabLabel === activeLabel) ??
    MODULE_TOUR_ITEMS[0];

  return (
    <section
      id="tour"
      aria-labelledby="product-tour-heading"
      className="border-border bg-background scroll-mt-20 border-t py-14 sm:py-16"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-primary text-xs font-semibold tracking-wider uppercase">
            Interactive Product Tour
          </p>
          <h2
            id="product-tour-heading"
            className="text-text mt-1.5 text-2xl font-bold tracking-tight sm:text-[28px]"
          >
            See every real workspace screen before you sign in
          </h2>
          <p className="text-text-secondary mt-2 text-sm leading-relaxed sm:text-[15px]">
            Explore actual screenshots from ForgeERP and click any image to
            enlarge it.
          </p>
        </div>

        <div className="mt-7 overflow-x-auto pb-1">
          <Tabs
            labels={TOUR_LABELS}
            activeLabel={activeItem.tabLabel}
            onChange={setActiveLabel}
            className="flex-nowrap whitespace-nowrap"
          />
        </div>

        <Card className="mt-5 overflow-hidden p-5 sm:p-6">
          <div className="grid grid-cols-1 items-start gap-6 lg:grid-cols-12 lg:gap-8">
            <div className="lg:col-span-7">
              <button
                type="button"
                onClick={() => setEnlargedItem(activeItem)}
                aria-label={`Click to enlarge ${activeItem.tabLabel} screenshot`}
                className="group border-border bg-background focus-visible:ring-primary/40 relative block aspect-[16/10] w-full cursor-pointer overflow-hidden rounded-lg border shadow-sm focus-visible:ring-2 focus-visible:outline-none"
              >
                <img
                  src={activeItem.image}
                  alt={activeItem.alt}
                  width={1280}
                  height={800}
                  loading="lazy"
                  decoding="async"
                  className="h-full w-full object-cover object-top transition-transform duration-200 group-hover:scale-[1.015]"
                />
                <span className="bg-sidebar/85 text-surface group-hover:bg-sidebar absolute right-3 bottom-3 inline-flex items-center gap-1.5 rounded-md px-2.5 py-1.5 text-xs font-medium backdrop-blur-xs transition-opacity">
                  <Maximize2 className="h-3.5 w-3.5" aria-hidden="true" />
                  <span>Click to enlarge</span>
                </span>
              </button>
            </div>

            <div className="flex flex-col gap-4 lg:col-span-5">
              <div className="flex flex-col items-start gap-2">
                <Badge variant={activeItem.badgeVariant}>
                  {activeItem.badgeLabel}
                </Badge>
                <h3 className="text-text text-xl leading-snug font-bold">
                  {activeItem.headline}
                </h3>
                <p className="text-text-secondary text-sm leading-relaxed sm:text-[15px]">
                  {activeItem.summary}
                </p>
              </div>

              <ol className="border-border flex flex-col gap-3.5 border-t pt-4">
                {activeItem.callouts.map((callout) => (
                  <li key={callout.number} className="flex items-start gap-3">
                    <span className="bg-primary-soft text-primary mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-xs font-bold">
                      {callout.number}
                    </span>
                    <div>
                      <p className="text-text text-sm font-semibold">
                        {callout.title}
                      </p>
                      <p className="text-text-secondary mt-0.5 text-sm leading-relaxed">
                        {callout.description}
                      </p>
                    </div>
                  </li>
                ))}
              </ol>
            </div>
          </div>
        </Card>
      </div>

      <LandingScreenshotLightbox
        item={enlargedItem}
        onClose={() => setEnlargedItem(null)}
      />
    </section>
  );
}

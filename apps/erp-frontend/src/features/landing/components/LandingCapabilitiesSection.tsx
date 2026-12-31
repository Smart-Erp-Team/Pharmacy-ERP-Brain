import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { LANDING_CAPABILITIES } from '../data/landingContent';
import { LandingAiReadinessBanner } from './LandingAiReadinessBanner';

export function LandingCapabilitiesSection() {
  return (
    <section
      id="capabilities"
      aria-labelledby="capabilities-heading"
      className="border-border bg-background scroll-mt-20 border-t py-16 sm:py-20"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-primary text-xs font-semibold tracking-wider uppercase">
            Core Capabilities
          </p>
          <h2
            id="capabilities-heading"
            className="text-text mt-1.5 text-2xl font-bold tracking-tight sm:text-[28px]"
          >
            Built for multi-branch pharmacy operations
          </h2>
          <p className="text-text-secondary mt-2 text-sm leading-relaxed sm:text-[15px]">
            Everyday pharmacy tools working smoothly across Central Office and
            Branch Terminals, ready for smart forecasting and reorder
            suggestions.
          </p>
        </div>

        <div className="mt-8 grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3">
          {LANDING_CAPABILITIES.map((item) => {
            const Icon = item.icon;
            return (
              <Card
                key={item.title}
                className="hover:border-border-strong flex h-full flex-col gap-3.5 p-5 transition-colors duration-150"
              >
                <div className="flex items-start justify-between gap-3">
                  <span
                    className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-md ${item.iconTone}`}
                  >
                    <Icon
                      className="h-4.5 w-4.5"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                  </span>
                  <Badge variant={item.statusVariant}>{item.statusLabel}</Badge>
                </div>
                <div className="flex flex-col gap-1.5">
                  <h3 className="text-text text-[15px] font-semibold">
                    {item.title}
                  </h3>
                  <p className="text-text-secondary text-sm leading-relaxed">
                    {item.description}
                  </p>
                </div>
              </Card>
            );
          })}
        </div>

        <LandingAiReadinessBanner />
      </div>
    </section>
  );
}

import { Clock, Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { AI_ROADMAP_ITEM, LIVE_AI_FEATURES } from '../data/landingContent';

export function LandingAiReadinessBanner() {
  return (
    <section
      id="ai-insights"
      aria-labelledby="ai-insights-heading"
      className="border-border bg-surface scroll-mt-20 border-t py-16 sm:py-20"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="flex flex-col gap-4 lg:flex-row lg:items-end lg:justify-between">
          <div className="max-w-2xl">
            <div className="flex flex-wrap items-center gap-2.5">
              <span className="text-ai inline-flex items-center gap-1.5 text-xs font-semibold tracking-wider uppercase">
                <Sparkles className="h-3.5 w-3.5" aria-hidden="true" />
                <span>AI Insights</span>
              </span>
              <Badge variant="ai" dot>
                Live in Central Office
              </Badge>
            </div>
            <h2
              id="ai-insights-heading"
              className="text-text mt-2 text-2xl font-bold tracking-[-0.025em] sm:text-[28px]"
            >
              Live AI demand forecasting with human-in-the-loop control
            </h2>
            <p className="text-text-secondary mt-2 text-sm leading-relaxed sm:text-[15px]">
              Available today in Central Office for Admin and Pharmacist teams.
              ForgeERP forecasts 14-day demand and flags branch stock risks
              while keeping every reorder rule change under explicit human
              approval.
            </p>
          </div>
        </div>

        <div className="mt-8 grid grid-cols-1 gap-5 md:grid-cols-3">
          {LIVE_AI_FEATURES.map((feature) => {
            const Icon = feature.icon;
            return (
              <Card
                key={feature.title}
                className="border-l-ai hover:border-border-strong flex h-full flex-col gap-4 border-l-[3px] p-6 transition-colors duration-150"
              >
                <div className="flex items-start justify-between gap-3">
                  <span className="bg-ai-soft text-ai flex h-10 w-10 shrink-0 items-center justify-center rounded-md">
                    <Icon
                      className="h-5 w-5"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                  </span>
                  <Badge variant={feature.badgeVariant}>
                    {feature.badgeLabel}
                  </Badge>
                </div>

                <div className="flex flex-col gap-1.5">
                  <h3 className="text-text text-card-title">{feature.title}</h3>
                  <p className="text-text-secondary text-sm leading-relaxed">
                    {feature.description}
                  </p>
                </div>
              </Card>
            );
          })}
        </div>

        <div className="border-border bg-background mt-6 flex flex-col gap-3 rounded-lg border px-5 py-4 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex items-start gap-3">
            <span className="bg-surface text-text-secondary border-border mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md border">
              <Clock
                className="h-4 w-4"
                strokeWidth={1.75}
                aria-hidden="true"
              />
            </span>
            <div>
              <div className="flex flex-wrap items-center gap-2">
                <p className="text-text text-body-sm font-semibold">
                  {AI_ROADMAP_ITEM.title}
                </p>
                <Badge variant="neutral">{AI_ROADMAP_ITEM.badgeLabel}</Badge>
              </div>
              <p className="text-text-secondary mt-0.5 text-xs leading-relaxed sm:text-[13px]">
                {AI_ROADMAP_ITEM.description}
              </p>
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}

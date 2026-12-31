import { Sparkles } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { AI_READINESS_HIGHLIGHTS } from '../data/landingContent';

export function LandingAiReadinessBanner() {
  return (
    <div id="ai-readiness" className="scroll-mt-24">
      <Card className="border-l-ai mt-8 border-l-[3px] p-6 sm:p-7">
        <div className="flex flex-col gap-6 lg:flex-row lg:items-center lg:justify-between">
          <div className="flex max-w-2xl items-start gap-3.5">
            <span className="bg-ai-soft text-ai flex h-10 w-10 shrink-0 items-center justify-center rounded-md">
              <Sparkles
                className="h-5 w-5"
                strokeWidth={1.75}
                aria-hidden="true"
              />
            </span>
            <div>
              <div className="flex flex-wrap items-center gap-2">
                <h3 className="text-text text-lg font-semibold">
                  AI Readiness &amp; Human-Approved Automation
                </h3>
                <Badge variant="ai">Planned AI</Badge>
              </div>
              <p className="text-text-secondary mt-1.5 text-sm leading-relaxed">
                Core ERP workflows are live today. Upcoming AI demand
                forecasting and smart reorder suggestions will always require
                human review and approval before creating any draft purchase
                order.
              </p>
            </div>
          </div>

          <div className="grid shrink-0 grid-cols-1 gap-3 sm:grid-cols-2 lg:max-w-md">
            {AI_READINESS_HIGHLIGHTS.map((item) => {
              const Icon = item.icon;
              return (
                <div
                  key={item.label}
                  className="border-border bg-background/60 rounded-md border p-3.5"
                >
                  <div className="flex items-center gap-2">
                    <Icon
                      className="text-ai h-4 w-4"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                    <span className="text-text text-xs font-semibold tracking-wide uppercase">
                      {item.label}
                    </span>
                  </div>
                  <p className="text-text-secondary mt-1.5 text-xs leading-relaxed">
                    {item.text}
                  </p>
                </div>
              );
            })}
          </div>
        </div>
      </Card>
    </div>
  );
}

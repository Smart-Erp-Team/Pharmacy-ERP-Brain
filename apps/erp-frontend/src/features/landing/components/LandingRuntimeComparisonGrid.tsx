import { CheckCircle2 } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import {
  OFFLINE_RESILIENCE_FAQ,
  RUNTIME_COMPARISON,
} from '../data/landingContent';

export function LandingRuntimeComparisonGrid() {
  const FaqIcon = OFFLINE_RESILIENCE_FAQ.icon;

  return (
    <div className="mt-6 flex flex-col gap-5">
      <div className="grid grid-cols-1 gap-5 lg:grid-cols-2">
        {RUNTIME_COMPARISON.map((column) => {
          const Icon = column.icon;
          return (
            <Card
              key={column.title}
              className={`flex h-full flex-col gap-4 border-t-[3px] p-6 ${column.accentBorderClass}`}
            >
              <div className="flex items-start justify-between gap-3">
                <div className="flex items-start gap-3">
                  <span
                    className={`flex h-10 w-10 shrink-0 items-center justify-center rounded-md ${column.iconTone}`}
                  >
                    <Icon
                      className="h-5 w-5"
                      strokeWidth={1.75}
                      aria-hidden="true"
                    />
                  </span>
                  <div>
                    <h3 className="text-text text-base font-semibold">
                      {column.title}
                    </h3>
                    <p className="text-text-secondary mt-0.5 text-sm">
                      {column.subtitle}
                    </p>
                  </div>
                </div>
                <Badge variant={column.badgeVariant} className="shrink-0">
                  {column.badgeLabel}
                </Badge>
              </div>

              <ul className="border-border flex flex-col gap-3 border-t pt-4">
                {column.points.map((point) => (
                  <li
                    key={point}
                    className="text-text-secondary flex items-start gap-2.5 text-sm leading-relaxed"
                  >
                    <CheckCircle2
                      className="text-success mt-0.5 h-4 w-4 shrink-0"
                      aria-hidden="true"
                    />
                    <span>{point}</span>
                  </li>
                ))}
              </ul>
            </Card>
          );
        })}
      </div>

      <Card className="border-l-info border-l-[3px] p-5 sm:p-6">
        <div className="flex items-start gap-3.5">
          <span className="bg-info-soft text-info flex h-10 w-10 shrink-0 items-center justify-center rounded-md">
            <FaqIcon
              className="h-5 w-5"
              strokeWidth={1.75}
              aria-hidden="true"
            />
          </span>
          <div>
            <h3 className="text-text text-card-title">
              {OFFLINE_RESILIENCE_FAQ.title}
            </h3>
            <p className="text-text-secondary mt-1.5 text-sm leading-relaxed">
              {OFFLINE_RESILIENCE_FAQ.description}
            </p>
          </div>
        </div>
      </Card>
    </div>
  );
}

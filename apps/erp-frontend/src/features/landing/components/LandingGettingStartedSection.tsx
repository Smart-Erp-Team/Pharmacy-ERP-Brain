import { useState } from 'react';
import { Badge } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';
import { Tabs } from '../../../components/ui/Tabs';
import { GETTING_STARTED_TRACKS } from '../data/landingContent';

const TRACK_LABELS = GETTING_STARTED_TRACKS.map((track) => track.tabLabel);

export function LandingGettingStartedSection() {
  const [activeLabel, setActiveLabel] = useState<string>(TRACK_LABELS[0] ?? '');
  const activeTrack =
    GETTING_STARTED_TRACKS.find((track) => track.tabLabel === activeLabel) ??
    GETTING_STARTED_TRACKS[0];
  const Icon = activeTrack.icon;

  return (
    <section
      id="getting-started"
      aria-labelledby="getting-started-heading"
      className="border-border bg-background scroll-mt-20 border-t py-16 sm:py-20"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-primary text-xs font-semibold tracking-wider uppercase">
            5-Minute Onboarding Guide
          </p>
          <h2
            id="getting-started-heading"
            className="text-text mt-1.5 text-2xl font-bold tracking-[-0.025em] sm:text-[28px]"
          >
            New to ForgeERP? Pick your role to get started
          </h2>
          <p className="text-text-secondary mt-2 text-sm leading-relaxed sm:text-[15px]">
            Follow a clear, jargon-free checklist tailored to whether you are
            configuring Central Office, enrolling a branch counter PC, or
            signing in for a daily shift.
          </p>
        </div>

        <div className="mt-7">
          <Tabs
            variant="underline"
            labels={TRACK_LABELS}
            activeLabel={activeTrack.tabLabel}
            onChange={setActiveLabel}
          />
        </div>

        <Card className="mt-6 p-6 sm:p-8">
          <div className="border-border flex flex-col gap-3 border-b pb-5 sm:flex-row sm:items-start sm:justify-between">
            <div className="flex items-start gap-3.5">
              <span className="bg-primary-soft text-primary flex h-10 w-10 shrink-0 items-center justify-center rounded-md">
                <Icon
                  className="h-5 w-5"
                  strokeWidth={1.75}
                  aria-hidden="true"
                />
              </span>
              <div>
                <h3 className="text-text text-lg font-semibold">
                  {activeTrack.title}
                </h3>
                <p className="text-text-secondary mt-1 max-w-2xl text-sm leading-relaxed">
                  {activeTrack.subtitle}
                </p>
              </div>
            </div>
            <Badge
              variant={activeTrack.targetBadgeVariant}
              className="w-fit shrink-0"
            >
              {activeTrack.targetNodeLabel}
            </Badge>
          </div>

          <ol className="mt-6 grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-4">
            {activeTrack.steps.map((step) => (
              <li
                key={step.number}
                className="border-border bg-background/60 flex flex-col gap-2.5 rounded-md border p-5"
              >
                <span className="bg-primary-soft text-primary inline-flex h-7 w-7 items-center justify-center rounded-md text-xs font-bold tabular-nums">
                  {step.number}
                </span>
                <h4 className="text-text text-card-title">{step.title}</h4>
                <p className="text-text-secondary text-sm leading-relaxed">
                  {step.description}
                </p>
              </li>
            ))}
          </ol>
        </Card>
      </div>
    </section>
  );
}

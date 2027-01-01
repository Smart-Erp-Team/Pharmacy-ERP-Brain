import { ArrowRight, CheckCircle2, Circle, Sparkles, X } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import type {
  NormalizedDashboardOverview,
  RuntimeMode,
} from '../../../types/api';

export interface TrialQuickStartCardProps {
  readonly overview: NormalizedDashboardOverview;
  readonly runtime: RuntimeMode | null;
  readonly productsPath: string;
  readonly inventoryPath: string;
  readonly salesOrdersPath: string;
  readonly employeesPath: string;
  readonly onDismiss: () => void;
}

/** First-run 4-step pharmacy setup checklist for Admins when catalog or sales are empty. */
export function TrialQuickStartCard({
  overview,
  runtime,
  productsPath,
  inventoryPath,
  salesOrdersPath,
  employeesPath,
  onDismiss,
}: TrialQuickStartCardProps) {
  const isLocal = runtime === 'BranchLocal';
  const branchHint = isLocal ? undefined : 'Open on a Branch Terminal';
  const steps = [
    {
      id: 'medicines',
      title: 'Add your first medicines',
      description: 'Build your catalog with prices and box or strip units.',
      done: overview.active_products_count > 0,
      to: `${productsPath}?action=create`,
      actionLabel: 'Add Medicine',
      hint: undefined,
    },
    {
      id: 'stock',
      title: 'Enter opening stock',
      description: 'Record current shelf counts and expiry dates.',
      done: false,
      to: isLocal ? `${inventoryPath}?tab=adjustments` : undefined,
      actionLabel: isLocal ? 'Add Stock' : undefined,
      hint: branchHint,
    },
    {
      id: 'sale',
      title: 'Complete a test sale',
      description: 'Ring up an order in the fast POS and print a receipt.',
      done: overview.month_sales_count > 0,
      to: isLocal ? salesOrdersPath : undefined,
      actionLabel: isLocal ? 'Open POS' : undefined,
      hint: branchHint,
    },
    {
      id: 'staff',
      title: 'Invite your staff',
      description: 'Add pharmacists and cashiers with the right access.',
      done: false,
      to: employeesPath,
      actionLabel: 'Manage Staff',
      hint: undefined,
    },
  ] as const;
  const completedCount = steps.filter((step) => step.done).length;

  return (
    <Card className="border-l-primary border-l-[3px] p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex items-start gap-3">
          <span className="bg-primary-soft text-primary flex h-9 w-9 shrink-0 items-center justify-center rounded-md">
            <Sparkles
              className="h-4 w-4"
              strokeWidth={1.75}
              aria-hidden="true"
            />
          </span>
          <div>
            <h2 className="text-card-title text-text">Quick start checklist</h2>
            <p className="text-body-sm text-text-secondary mt-0.5 tabular-nums">
              Complete these 4 steps to get your pharmacy running smoothly (
              {completedCount} of {steps.length} done).
            </p>
          </div>
        </div>
        <Button
          type="button"
          variant="ghost"
          size="xs"
          leadingIcon={<X className="h-3.5 w-3.5" aria-hidden="true" />}
          onClick={onDismiss}
        >
          Dismiss
        </Button>
      </div>

      <ol className="mt-4 grid grid-cols-1 gap-3 md:grid-cols-2">
        {steps.map((step) => (
          <li
            key={step.id}
            className="border-border bg-background/50 hover:border-border-strong flex items-start justify-between gap-3 rounded-md border p-3.5 transition-colors duration-150"
          >
            <div className="flex items-start gap-2.5">
              {step.done ? (
                <CheckCircle2
                  className="text-success mt-0.5 h-4 w-4 shrink-0"
                  aria-label="Completed"
                />
              ) : (
                <Circle
                  className="text-text-muted mt-0.5 h-4 w-4 shrink-0"
                  aria-hidden="true"
                />
              )}
              <div className="flex flex-col gap-0.5">
                <span
                  className={`text-body-sm font-semibold ${step.done ? 'text-text-secondary line-through' : 'text-text'}`}
                >
                  {step.title}
                </span>
                <span className="text-caption text-text-secondary">
                  {step.description}
                </span>
                {step.hint ? (
                  <span className="text-caption text-text-muted mt-1 italic">
                    {step.hint}
                  </span>
                ) : null}
              </div>
            </div>
            {step.to && step.actionLabel && !step.done ? (
              <Link
                to={step.to}
                className="text-caption text-primary hover:text-primary-hover focus-visible:ring-primary/30 inline-flex shrink-0 items-center gap-1 rounded-sm font-semibold whitespace-nowrap focus-visible:ring-2 focus-visible:outline-none"
              >
                <span>{step.actionLabel}</span>
                <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
              </Link>
            ) : null}
          </li>
        ))}
      </ol>
    </Card>
  );
}

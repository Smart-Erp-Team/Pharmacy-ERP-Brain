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

interface QuickStartStep {
  readonly id: string;
  readonly title: string;
  readonly description: string;
  readonly done: boolean;
  readonly to?: string;
  readonly actionLabel?: string;
  readonly hint?: string;
}

/**
 * First-run 4-step pharmacy setup checklist for Admins when catalog or sales
 * are still empty. Dismiss state is persisted per `organization_id`.
 */
export function TrialQuickStartCard({
  overview,
  runtime,
  productsPath,
  inventoryPath,
  salesOrdersPath,
  employeesPath,
  onDismiss,
}: TrialQuickStartCardProps) {
  const isBranchLocal = runtime === 'BranchLocal';

  const steps: readonly QuickStartStep[] = [
    {
      id: 'medicines',
      title: 'Add your first medicines',
      description: 'Build your catalog with prices and box or strip units.',
      done: overview.active_products_count > 0,
      to: `${productsPath}?action=create`,
      actionLabel: 'Add Medicine',
    },
    {
      id: 'stock',
      title: 'Enter opening stock',
      description: 'Record current shelf counts and expiry dates.',
      done: false,
      to: isBranchLocal ? `${inventoryPath}?tab=adjustments` : undefined,
      actionLabel: isBranchLocal ? 'Add Stock' : undefined,
      hint: isBranchLocal ? undefined : 'Open on a Branch Terminal',
    },
    {
      id: 'sale',
      title: 'Complete a test sale',
      description: 'Ring up an order in the fast POS and print a receipt.',
      done: overview.month_sales_count > 0,
      to: isBranchLocal ? salesOrdersPath : undefined,
      actionLabel: isBranchLocal ? 'Open POS' : undefined,
      hint: isBranchLocal ? undefined : 'Open on a Branch Terminal',
    },
    {
      id: 'staff',
      title: 'Invite your staff',
      description: 'Add pharmacists and cashiers with the right access.',
      done: false,
      to: employeesPath,
      actionLabel: 'Manage Staff',
    },
  ];

  const completedCount = steps.filter((step) => step.done).length;

  return (
    <Card className="border-primary/25 bg-primary-soft/35 p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex items-start gap-3">
          <span className="bg-primary-soft text-primary ring-primary/20 flex h-9 w-9 shrink-0 items-center justify-center rounded-xl ring-1 ring-inset">
            <Sparkles
              className="h-4 w-4"
              strokeWidth={1.75}
              aria-hidden="true"
            />
          </span>
          <div>
            <h2 className="text-card-title text-text">Quick start checklist</h2>
            <p className="text-body-sm text-text-secondary mt-0.5">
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
            className="border-border bg-surface flex items-start justify-between gap-3 rounded-md border p-3.5"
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
                  className={`text-body font-semibold ${step.done ? 'text-text-secondary line-through' : 'text-text'}`}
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
                className="text-caption text-primary hover:text-primary-hover focus-visible:ring-primary/40 inline-flex shrink-0 items-center gap-1 rounded-sm font-semibold whitespace-nowrap focus-visible:ring-2 focus-visible:outline-none"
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

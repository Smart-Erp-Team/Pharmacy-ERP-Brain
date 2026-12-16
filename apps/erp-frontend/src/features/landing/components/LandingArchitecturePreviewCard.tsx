import { Cloud, Sparkles, Store } from 'lucide-react';
import { Badge, type BadgeVariant } from '../../../components/ui/Badge';

interface ArchitecturePillar {
  readonly title: string;
  readonly badgeLabel: string;
  readonly badgeVariant: BadgeVariant;
  readonly description: string;
  readonly icon: typeof Cloud;
  readonly iconTone: string;
}

const ARCHITECTURE_PILLARS: readonly ArchitecturePillar[] = [
  {
    title: 'Cloud Hub',
    badgeLabel: 'Live',
    badgeVariant: 'info',
    description:
      'Multi-tenant RLS isolation, Catalog & multi-UOM pricing, Reorder policies, Staff RBAC.',
    icon: Cloud,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'BranchLocal POS',
    badgeLabel: 'Live',
    badgeVariant: 'success',
    description:
      'Offline-first checkout, FEFO lot allocation, Egyptian GS1 DataMatrix scanning, Full-history sync.',
    icon: Store,
    iconTone: 'bg-success-soft text-success',
  },
  {
    title: 'AI Brain Ready',
    badgeLabel: 'Planned AI',
    badgeVariant: 'ai',
    description:
      'Canonical API feeds shipped today; planned AI demand forecasting & human-in-the-loop draft PO governance.',
    icon: Sparkles,
    iconTone: 'bg-ai-soft text-ai',
  },
] as const;

export function LandingArchitecturePreviewCard() {
  return (
    <aside
      aria-label="ForgeERP dual-runtime architecture preview"
      className="border-border bg-surface overflow-hidden rounded-lg border shadow-md lg:col-span-5"
    >
      <div className="bg-sidebar flex items-center justify-between gap-3 px-5 py-3.5">
        <div className="min-w-0">
          <p className="text-body font-semibold text-white">
            ForgeERP Operational Topology
          </p>
          <p className="text-caption text-sidebar-muted">
            Cloud Hub ↔ BranchLocal POS
          </p>
        </div>
        <Badge variant="info" dot>
          Dual-Runtime
        </Badge>
      </div>

      <ul className="divide-border divide-y">
        {ARCHITECTURE_PILLARS.map((pillar) => {
          const Icon = pillar.icon;
          return (
            <li key={pillar.title} className="flex items-start gap-3.5 p-4">
              <span
                className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-md ${pillar.iconTone}`}
              >
                <Icon className="h-4 w-4" aria-hidden="true" />
              </span>
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h2 className="text-card-title text-text">{pillar.title}</h2>
                  <Badge variant={pillar.badgeVariant}>
                    {pillar.badgeLabel}
                  </Badge>
                </div>
                <p className="text-body-sm text-text-secondary mt-1.5 leading-relaxed">
                  {pillar.description}
                </p>
              </div>
            </li>
          );
        })}
      </ul>
    </aside>
  );
}

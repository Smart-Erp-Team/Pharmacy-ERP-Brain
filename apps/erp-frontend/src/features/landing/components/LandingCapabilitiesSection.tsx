import {
  CalendarClock,
  FileCheck2,
  Layers,
  ShieldCheck,
  ShoppingCart,
  Sparkles,
} from 'lucide-react';
import { Badge, type BadgeVariant } from '../../../components/ui/Badge';
import { Card } from '../../../components/ui/Card';

interface CapabilityItem {
  readonly id?: string;
  readonly title: string;
  readonly description: string;
  readonly statusLabel: string;
  readonly statusVariant: BadgeVariant;
  readonly icon: typeof CalendarClock;
  readonly iconTone: string;
}

const CAPABILITIES: readonly CapabilityItem[] = [
  {
    title: 'FEFO Batch & Expiry Control',
    description:
      'Lot-level tracking, near-expiry alerts, quarantine/scrap dispositions, and non-lot support.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: CalendarClock,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Offline-First Cashier POS',
    description:
      'Continue selling, scanning GS1 DataMatrix barcodes, and processing returns even when Internet drops.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShoppingCart,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-UOM Catalog & Pricing',
    description:
      'Seamless Box / Strip / Tablet conversions with server-authoritative pricing and tax snapshots.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: Layers,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Multi-Branch & Role Governance',
    description:
      'Strict Admin, Pharmacist, and Cashier RBAC with branch-scoped access and instant session revocation.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: ShieldCheck,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    title: 'Immutable Audit & Stock Ledger',
    description:
      'Append-only inventory transactions, weighted-average costing, and tamper-resistant audit logs.',
    statusLabel: 'Live',
    statusVariant: 'success',
    icon: FileCheck2,
    iconTone: 'bg-primary-soft text-primary',
  },
  {
    id: 'ai-readiness',
    title: 'AI-Ready Canonical Layer',
    description:
      'Built-in canonical API feeds are live today; AI demand forecasting and human-approved recommendation boundaries are planned.',
    statusLabel: 'Canonical Live · AI Planned',
    statusVariant: 'ai',
    icon: Sparkles,
    iconTone: 'bg-ai-soft text-ai',
  },
] as const;

export function LandingCapabilitiesSection() {
  return (
    <section
      id="capabilities"
      aria-labelledby="capabilities-heading"
      className="border-border bg-surface scroll-mt-20 border-t py-14 sm:py-16"
    >
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="max-w-2xl">
          <p className="text-caption text-primary font-semibold tracking-wider uppercase">
            Core Capabilities
          </p>
          <h2
            id="capabilities-heading"
            className="text-display text-text mt-1.5 tracking-tight"
          >
            Built for multi-branch pharmacy operations
          </h2>
          <p className="text-body text-text-secondary mt-2 leading-relaxed">
            Verified operational controls live across Cloud Hub and BranchLocal
            POS, paired with a canonical integration layer for planned AI
            workflows.
          </p>
        </div>

        <div className="mt-8 grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3">
          {CAPABILITIES.map((item) => {
            const Icon = item.icon;
            return (
              <div
                key={item.title}
                id={item.id}
                className={item.id ? 'scroll-mt-24' : undefined}
              >
                <Card className="flex h-full flex-col gap-3.5 p-5">
                  <div className="flex items-start justify-between gap-3">
                    <span
                      className={`flex h-10 w-10 shrink-0 items-center justify-center rounded-md ${item.iconTone}`}
                    >
                      <Icon className="h-5 w-5" aria-hidden="true" />
                    </span>
                    <Badge variant={item.statusVariant}>
                      {item.statusLabel}
                    </Badge>
                  </div>
                  <div className="flex flex-col gap-1.5">
                    <h3 className="text-title text-text">{item.title}</h3>
                    <p className="text-body text-text-secondary leading-relaxed">
                      {item.description}
                    </p>
                  </div>
                </Card>
              </div>
            );
          })}
        </div>
      </div>
    </section>
  );
}

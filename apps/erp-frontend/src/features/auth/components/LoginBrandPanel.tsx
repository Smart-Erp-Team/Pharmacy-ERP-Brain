import { Cloud, ShieldCheck, Store, WifiOff } from 'lucide-react';
import { ForgeErpLogo } from '../../../components/ui/ForgeErpLogo';
import type { ApiNodeTarget } from '../../../types/ui';

export interface LoginBrandPanelProps {
  readonly activeNode: ApiNodeTarget;
}

/**
 * Left dark architectural brand column for the desktop 2-column Login screen.
 * Explains Central Office management vs offline-capable Branch Terminal POS.
 */
export function LoginBrandPanel({ activeNode }: LoginBrandPanelProps) {
  const isLocal = activeNode === 'branchLocal';

  return (
    <aside className="bg-sidebar hidden flex-col justify-between border-r border-white/10 p-10 text-white lg:flex xl:p-12">
      <div className="self-start">
        <ForgeErpLogo inverse size={40} subtitle="Pharmacy Operations Suite" />
      </div>

      <div className="my-auto flex max-w-md flex-col gap-7 py-10">
        <div className="flex flex-col gap-2.5">
          <span className="text-caption text-sidebar-muted font-semibold tracking-wider uppercase">
            {isLocal ? 'Branch Terminal' : 'Central Office'}
          </span>
          <h2 className="text-[28px] leading-[1.2] font-bold tracking-tight text-white">
            Every pharmacy branch, fast online and resilient offline.
          </h2>
          <p className="text-body-sm text-sidebar-muted leading-relaxed">
            Unified catalog pricing, expiry tracking, POS checkout, and
            role-based staff permissions built for busy dispensary teams.
          </p>
        </div>

        <div className="flex flex-col gap-3">
          <div
            className={`flex items-start gap-3.5 rounded-lg border p-4 transition-colors duration-150 ${
              !isLocal
                ? 'border-white/20 bg-white/[0.08]'
                : 'border-white/10 bg-white/[0.02]'
            }`}
          >
            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md bg-white/10 text-white">
              <Cloud
                className="h-4 w-4"
                strokeWidth={1.75}
                aria-hidden="true"
              />
            </span>
            <div>
              <p className="text-body-sm font-semibold text-white">
                Central Office
              </p>
              <p className="text-caption text-sidebar-muted mt-0.5 leading-relaxed">
                Manage branches, staff accounts, master catalog, pricing, and
                cross-branch reporting.
              </p>
            </div>
          </div>

          <div
            className={`flex items-start gap-3.5 rounded-lg border p-4 transition-colors duration-150 ${
              isLocal
                ? 'border-white/20 bg-white/[0.08]'
                : 'border-white/10 bg-white/[0.02]'
            }`}
          >
            <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-md bg-white/10 text-white">
              <Store
                className="h-4 w-4"
                strokeWidth={1.75}
                aria-hidden="true"
              />
            </span>
            <div>
              <p className="text-body-sm font-semibold text-white">
                Branch Terminal
              </p>
              <p className="text-caption text-sidebar-muted mt-0.5 leading-relaxed">
                Keep dispensing, selling, and adjusting branch stock when the
                internet drops — syncs automatically to Central Office.
              </p>
            </div>
          </div>
        </div>
      </div>

      <div className="text-caption text-sidebar-muted flex flex-wrap items-center gap-5 border-t border-white/10 pt-5">
        <span className="inline-flex items-center gap-1.5">
          <ShieldCheck
            className="h-3.5 w-3.5 text-white/70"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Role-based staff permissions
        </span>
        <span className="inline-flex items-center gap-1.5">
          <WifiOff
            className="h-3.5 w-3.5 text-white/70"
            strokeWidth={1.75}
            aria-hidden="true"
          />
          Offline-ready POS
        </span>
      </div>
    </aside>
  );
}

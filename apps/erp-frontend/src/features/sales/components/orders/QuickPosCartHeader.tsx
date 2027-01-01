import { Badge } from '../../../../components/ui/Badge';
import { Button } from '../../../../components/ui/Button';

export interface QuickPosCartHeaderProps {
  activeOrderNo?: string;
  heldCount: number;
  canClear: boolean;
  isBusy: boolean;
  onOpenHeldDrawer: () => void;
  onClear: () => void;
}

export function QuickPosCartHeader({
  activeOrderNo,
  heldCount,
  canClear,
  isBusy,
  onOpenHeldDrawer,
  onClear,
}: QuickPosCartHeaderProps) {
  return (
    <header className="border-border flex flex-wrap items-center justify-between gap-2 border-b px-5 py-3.5">
      <div className="flex items-center gap-2">
        <h2 className="text-card-title text-text">Active Sale</h2>
        {activeOrderNo ? (
          <Badge variant="warning">{activeOrderNo}</Badge>
        ) : null}
      </div>
      <div className="flex items-center gap-2">
        <Button variant="secondary" size="sm" onClick={onOpenHeldDrawer}>
          Held Sales ({heldCount})
        </Button>
        {canClear ? (
          <Button variant="ghost" size="sm" disabled={isBusy} onClick={onClear}>
            Clear
          </Button>
        ) : null}
      </div>
    </header>
  );
}

import { RotateCcw } from 'lucide-react';
import { Button } from '../../../components/ui/Button';

export interface ActivateLocalNodeDevResetBarProps {
  isResetting: boolean;
  onReset: () => void;
}

export function ActivateLocalNodeDevResetBar({
  isResetting,
  onReset,
}: ActivateLocalNodeDevResetBarProps) {
  return (
    <div className="border-border flex items-center justify-between gap-3 border-t pt-3">
      <span className="text-caption text-text-muted">Development utility</span>
      <Button
        variant="ghost"
        disabled={isResetting}
        isLoading={isResetting}
        leadingIcon={<RotateCcw className="h-3.5 w-3.5" />}
        onClick={onReset}
      >
        Reset Local Node
      </Button>
    </div>
  );
}

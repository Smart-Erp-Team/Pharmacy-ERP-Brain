import { X } from 'lucide-react';
import { Button } from './Button';

export function ClearFiltersButton({ onClick }: { onClick: () => void }) {
  return (
    <Button
      type="button"
      variant="ghost"
      size="sm"
      onClick={onClick}
      leadingIcon={<X className="h-3.5 w-3.5" aria-hidden="true" />}
    >
      Clear filters
    </Button>
  );
}

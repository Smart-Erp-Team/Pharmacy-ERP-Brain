import { Printer } from 'lucide-react';
import { Button } from '../../../components/ui/Button';

export function SalesPrintButton({
  documentName,
}: {
  documentName: 'Receipt' | 'Invoice' | 'Return';
}) {
  return (
    <Button
      variant="secondary"
      leadingIcon={<Printer className="h-4 w-4" aria-hidden="true" />}
      onClick={() => window.print()}
    >
      Print {documentName}
    </Button>
  );
}

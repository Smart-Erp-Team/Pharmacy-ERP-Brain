import { Card, CardHeader } from '../../../../components/ui/Card';
import type { PickedCatalogLineInput } from '../../schemas/salesOrderSchema';
import { CatalogProductPicker } from './CatalogProductPicker';

export interface CatalogPickerCardProps {
  title: string;
  currencyCode?: string;
  description: string;
  scannerEnabled?: boolean;
  onAddLine: (line: PickedCatalogLineInput) => void;
}

export function CatalogPickerCard({
  title,
  currencyCode,
  description,
  scannerEnabled = true,
  onAddLine,
}: CatalogPickerCardProps) {
  return (
    <Card>
      <CardHeader title={title} description={description} />
      <div className="p-4">
        <CatalogProductPicker
          currencyCode={currencyCode}
          scannerEnabled={scannerEnabled}
          onAddLine={onAddLine}
        />
      </div>
    </Card>
  );
}

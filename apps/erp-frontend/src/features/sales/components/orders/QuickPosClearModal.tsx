import { AlertTriangle } from 'lucide-react';
import { Button } from '../../../../components/ui/Button';
import { Modal } from '../../../../components/ui/Modal';

export interface QuickPosClearModalProps {
  open: boolean;
  orderNo: string;
  isBusy: boolean;
  onClose: () => void;
  onKeepHeld: () => void;
  onCancelHeld: () => void;
}

export function QuickPosClearModal({
  open,
  orderNo,
  isBusy,
  onClose,
  onKeepHeld,
  onCancelHeld,
}: QuickPosClearModalProps) {
  return (
    <Modal
      open={open}
      size="sm"
      closeDisabled={isBusy}
      onClose={onClose}
      eyebrow="Active Held Sale"
      title="Clear active cart?"
      icon={
        <AlertTriangle className="text-warning h-5 w-5" aria-hidden="true" />
      }
      footer={
        <>
          <Button
            data-autofocus
            variant="secondary"
            disabled={isBusy}
            onClick={onKeepHeld}
          >
            Keep in Held Sales
          </Button>
          <Button
            variant="danger"
            isLoading={isBusy}
            disabled={isBusy}
            onClick={onCancelHeld}
          >
            Cancel Held Order
          </Button>
        </>
      }
    >
      <p className="text-body text-text-secondary">
        This cart is linked to held order{' '}
        <strong className="text-text">{orderNo}</strong>. Cancel held order or
        keep in Held Sales?
      </p>
    </Modal>
  );
}

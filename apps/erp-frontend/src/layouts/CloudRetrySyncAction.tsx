import { Wrench } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Button } from '../components/ui/Button';
import { RetrySyncConflictModal } from './RetrySyncConflictModal';

export interface CloudRetrySyncActionProps {
  retrySyncKey: string | null;
}

export function CloudRetrySyncAction({
  retrySyncKey,
}: CloudRetrySyncActionProps) {
  const [retryModalFor, setRetryModalFor] = useState<string | null>(null);
  const isOpen = retryModalFor !== null && retryModalFor === retrySyncKey;

  useEffect(() => {
    return () => {
      setRetryModalFor(null);
    };
  }, [retrySyncKey]);

  if (!retrySyncKey) {
    return null;
  }

  return (
    <>
      <Button
        variant="secondary"
        size="sm"
        title="Retry Sync Conflict"
        aria-label="Retry Sync Conflict"
        leadingIcon={<Wrench className="h-3.5 w-3.5" aria-hidden="true" />}
        onClick={() => setRetryModalFor(retrySyncKey)}
      >
        <span className="hidden @[1100px]:inline">Retry Sync Conflict</span>
      </Button>
      {isOpen ? (
        <RetrySyncConflictModal open onClose={() => setRetryModalFor(null)} />
      ) : null}
    </>
  );
}

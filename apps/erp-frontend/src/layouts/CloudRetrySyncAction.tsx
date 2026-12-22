import { Wrench } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Button } from '../components/ui/Button';
import { useSyncConflictsQuery } from '../lib/api/useLocalNode';
import { RetrySyncConflictModal } from './RetrySyncConflictModal';

export interface CloudRetrySyncActionProps {
  retrySyncKey: string | null;
}

export function CloudRetrySyncAction({
  retrySyncKey,
}: CloudRetrySyncActionProps) {
  const [modalFor, setModalFor] = useState<string | null>(null);
  const isOpen = modalFor !== null && modalFor === retrySyncKey;
  const countQuery = useSyncConflictsQuery(
    { status: 'CONFLICT', page: 1, page_size: 1 },
    { enabled: Boolean(retrySyncKey), refetchInterval: 60_000 }
  );
  const conflictCount = countQuery.isError
    ? 0
    : (countQuery.data?.total_count ?? 0);

  useEffect(() => {
    return () => {
      setModalFor(null);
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
        title="Manage conflicted branch sync operations and reconciliations"
        aria-label="Sync Conflicts"
        leadingIcon={<Wrench className="h-3.5 w-3.5" aria-hidden="true" />}
        onClick={() => setModalFor(retrySyncKey)}
      >
        <span className="hidden @[1100px]:inline">Sync Conflicts</span>
        {conflictCount > 0 ? (
          <span
            aria-label={`${conflictCount} active sync conflicts`}
            className="bg-danger text-surface ml-1 inline-flex min-w-[18px] items-center justify-center rounded-full px-1.5 py-0.5 text-[10px] leading-none font-bold tabular-nums"
          >
            {conflictCount > 99 ? '99+' : conflictCount}
          </span>
        ) : null}
      </Button>
      {isOpen ? (
        <RetrySyncConflictModal open onClose={() => setModalFor(null)} />
      ) : null}
    </>
  );
}

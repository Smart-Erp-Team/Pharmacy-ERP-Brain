import { KeyRound, Pencil, PowerOff, RotateCcw } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { TableCell, TableRow } from '../../../components/ui/Table';
import type { Branch } from '../../../types/api';

export interface BranchTableRowProps {
  branch: Branch;
  isToggling: boolean;
  isGeneratingToken?: boolean;
  canToggleStatus: boolean;
  canEdit: boolean;
  canIssueToken: boolean;
  showActionsColumn: boolean;
  onEdit: (branch: Branch) => void;
  onToggleActive: (branch: Branch, nextActive: boolean) => void;
  onGenerateToken: (branch: Branch) => void;
}

export function BranchTableRow({
  branch,
  isToggling,
  isGeneratingToken = false,
  canToggleStatus,
  canEdit,
  canIssueToken,
  showActionsColumn,
  onEdit,
  onToggleActive,
  onGenerateToken,
}: BranchTableRowProps) {
  const locationText = `${branch.address.city}, ${branch.address.country_code}`;

  return (
    <TableRow>
      <TableCell className="text-text font-mono font-semibold whitespace-nowrap tabular-nums">
        {branch.branch_code}
      </TableCell>
      <TableCell>
        <div className="flex max-w-[260px] flex-col">
          <span
            className="text-text truncate font-semibold"
            title={branch.name}
          >
            {branch.name}
          </span>
          {branch.address.line1 ? (
            <span
              className="text-body-sm text-text-muted truncate"
              title={branch.address.line1}
            >
              {branch.address.line1}
            </span>
          ) : null}
        </div>
      </TableCell>
      <TableCell
        className="text-text-secondary max-w-[180px] truncate"
        title={locationText}
      >
        {locationText}
      </TableCell>
      <TableCell>
        <Badge variant={branch.is_active ? 'success' : 'neutral'} dot>
          {branch.is_active ? 'Active' : 'Inactive'}
        </Badge>
      </TableCell>
      {showActionsColumn ? (
        <TableCell>
          {canEdit || canIssueToken || canToggleStatus ? (
            <div className="flex items-center justify-end gap-1 whitespace-nowrap">
              {canEdit ? (
                <Button
                  variant="ghost"
                  size="xs"
                  onClick={() => onEdit(branch)}
                  leadingIcon={
                    <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
                  }
                >
                  Edit
                </Button>
              ) : null}
              {canIssueToken ? (
                <Button
                  variant="ghost"
                  size="xs"
                  onClick={() => onGenerateToken(branch)}
                  disabled={!branch.is_active || isGeneratingToken}
                  isLoading={isGeneratingToken}
                  title={
                    branch.is_active
                      ? 'Generate one-time device activation code'
                      : 'Activate branch before getting an activation code'
                  }
                  leadingIcon={
                    <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
                  }
                >
                  Get Activation Code
                </Button>
              ) : null}
              {canToggleStatus ? (
                <Button
                  variant="ghost"
                  size="xs"
                  disabled={isToggling}
                  className={
                    branch.is_active
                      ? 'text-danger! hover:bg-danger-soft! hover:text-danger!'
                      : 'text-primary! hover:bg-primary-soft! hover:text-primary!'
                  }
                  leadingIcon={
                    branch.is_active ? (
                      <PowerOff className="h-3.5 w-3.5" aria-hidden="true" />
                    ) : (
                      <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" />
                    )
                  }
                  onClick={() => onToggleActive(branch, !branch.is_active)}
                >
                  {branch.is_active ? 'Deactivate' : 'Restore'}
                </Button>
              ) : null}
            </div>
          ) : (
            <span className="text-body-sm text-text-muted block text-right">
              —
            </span>
          )}
        </TableCell>
      ) : null}
    </TableRow>
  );
}

import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';

export interface ActivateLocalNodeCloudPromptProps {
  isSwitching: boolean;
  onSwitchToBranchLocal: () => void;
}

export function ActivateLocalNodeCloudPrompt({
  isSwitching,
  onSwitchToBranchLocal,
}: ActivateLocalNodeCloudPromptProps) {
  return (
    <>
      <Alert variant="info" title="Switch to Branch Terminal to activate">
        Device activation runs on a Branch Terminal. Switch from Central Office
        to Branch Terminal to check status or activate with a one-time device
        activation code.
      </Alert>
      <Button
        variant="primary"
        fullWidth
        isLoading={isSwitching}
        disabled={isSwitching}
        onClick={onSwitchToBranchLocal}
      >
        Switch to Branch Terminal
      </Button>
    </>
  );
}

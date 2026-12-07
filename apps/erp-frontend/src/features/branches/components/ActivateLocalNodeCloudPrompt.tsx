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
      <Alert variant="info" title="Switch to BranchLocal to activate">
        Local-node activation targets a BranchLocal terminal runtime. Switch
        from Cloud Hub to BranchLocal to check enrollment status or redeem a
        single-use enrollment token.
      </Alert>
      <Button
        variant="primary"
        fullWidth
        isLoading={isSwitching}
        disabled={isSwitching}
        onClick={onSwitchToBranchLocal}
      >
        Switch to BranchLocal
      </Button>
    </>
  );
}

import { useState } from 'react';
import { ArrowLeftRight } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { useAuth } from '../../../hooks/useAuth';

export function CloudAdjustmentsBanner() {
  const { switchNode } = useAuth();
  const [isSwitching, setIsSwitching] = useState(false);

  const handleSwitchToBranchLocal = async () => {
    setIsSwitching(true);
    try {
      await switchNode('branchLocal');
    } finally {
      setIsSwitching(false);
    }
  };

  return (
    <Card>
      <CardHeader
        title="Adjust Stock"
        description="Add opening or new stock, fix a count difference, or write off damaged or expired items."
      />
      <div className="p-4">
        <Alert variant="info" title="Branch Terminal required">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <p>
              Stock updates can only be made from a Branch Terminal. Switch
              modes to continue.
            </p>
            <Button
              variant="primary"
              isLoading={isSwitching}
              leadingIcon={
                <ArrowLeftRight className="h-4 w-4" aria-hidden="true" />
              }
              onClick={() => void handleSwitchToBranchLocal()}
            >
              Switch to Branch Terminal
            </Button>
          </div>
        </Alert>
      </div>
    </Card>
  );
}

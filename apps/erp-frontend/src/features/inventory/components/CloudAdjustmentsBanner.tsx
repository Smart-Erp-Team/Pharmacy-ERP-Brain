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
        title="Stock Adjustments & Opening Balance"
        description="Post atomic opening balances, stock adjustments, or reversals of posted ledger transactions."
      />
      <div className="p-4">
        <Alert variant="info" title="BranchLocal runtime required">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <p>
              Stock adjustments &amp; opening balances can only be posted on a
              BranchLocal node.
            </p>
            <Button
              variant="primary"
              isLoading={isSwitching}
              leadingIcon={
                <ArrowLeftRight className="h-4 w-4" aria-hidden="true" />
              }
              onClick={() => void handleSwitchToBranchLocal()}
            >
              Switch to BranchLocal
            </Button>
          </div>
        </Alert>
      </div>
    </Card>
  );
}

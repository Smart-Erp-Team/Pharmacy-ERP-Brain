import { Component, type ReactNode } from 'react';
import { Alert } from './Alert';
import { Button } from './Button';
import { Card } from './Card';
import { buttonVariants } from './buttonStyles';

interface Props {
  children: ReactNode;
  homePath: string;
}

// The router itself may have failed. Recovery here must work without its context.
export class AppErrorBoundary extends Component<Props, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() {
    return { failed: true };
  }
  render() {
    if (!this.state.failed) return this.props.children;
    return (
      <main className="bg-background text-text flex min-h-screen items-center justify-center p-6">
        <Card className="flex w-full max-w-lg flex-col gap-4 p-6">
          <h1 className="text-title font-semibold">
            ForgeERP could not open this screen
          </h1>
          <Alert variant="danger">
            Reload the page to try again. Check the status of any pending
            transaction before resubmitting.
          </Alert>
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => window.location.reload()}>
              Reload page
            </Button>
            <a
              className={buttonVariants({ variant: 'secondary' })}
              href={this.props.homePath}
            >
              Back to overview
            </a>
          </div>
        </Card>
      </main>
    );
  }
}

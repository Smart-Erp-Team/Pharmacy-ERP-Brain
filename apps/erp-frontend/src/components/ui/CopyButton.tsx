import { useEffect, useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';
import { toast } from '../../lib/toast';
import { Button } from './Button';

interface CopyButtonProps {
  value: string;
  label: string;
  failureMessage?: string;
  withText?: boolean;
  disabled?: boolean;
  onError?: (message: string | null) => void;
}

export function CopyButton(props: CopyButtonProps) {
  return <CopyAction key={props.value} {...props} />;
}

function CopyAction({
  value,
  label,
  failureMessage,
  withText = false,
  disabled = false,
  onError,
}: CopyButtonProps) {
  const [copied, setCopied] = useState(false);
  const attempt = useRef(0);
  const reset = useRef<number | undefined>(undefined);
  useEffect(
    () => () => {
      attempt.current++;
      window.clearTimeout(reset.current);
    },
    []
  );

  const handleCopy = async () => {
    if (disabled) return;
    const current = ++attempt.current;
    window.clearTimeout(reset.current);
    setCopied(false);
    onError?.(null);
    try {
      await navigator.clipboard.writeText(value);
      if (current !== attempt.current) return;
      setCopied(true);
      toast.success(label + ' copied to clipboard');
      reset.current = window.setTimeout(() => setCopied(false), 1500);
    } catch {
      if (current !== attempt.current) return;
      setCopied(false);
      const message =
        failureMessage ??
        'Clipboard access was blocked. Select and copy the ' +
          label.toLowerCase() +
          ' manually.';
      if (onError) onError(message);
      else toast.error(message);
    }
  };

  return (
    <Button
      variant={withText ? 'secondary' : 'ghost'}
      size={withText ? 'sm' : 'icon'}
      aria-label={withText ? undefined : 'Copy ' + label}
      title={copied ? 'Copied' : 'Copy ' + label}
      disabled={disabled}
      onClick={handleCopy}
      leadingIcon={
        copied ? (
          <Check aria-hidden="true" size={14} className="text-success" />
        ) : (
          <Copy aria-hidden="true" size={14} />
        )
      }
    >
      {withText ? (copied ? 'Copied' : 'Copy') : null}
    </Button>
  );
}

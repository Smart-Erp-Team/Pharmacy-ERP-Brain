import { Alert } from '../../../components/ui/Alert';
import { getBrainQualityFlagMessage } from '../../../lib/formatters/brainLabels';

export interface ForecastQualityNoticeProps {
  readonly flags: readonly string[];
}

/**
 * Translates live Brain `quality_flags` into plain pharmacy estimate notes
 * without exposing ML/model jargon.
 */
export function ForecastQualityNotice({ flags }: ForecastQualityNoticeProps) {
  if (flags.length === 0) {
    return null;
  }

  const messages: string[] = [];
  for (const flag of flags) {
    const text = getBrainQualityFlagMessage(flag);
    if (!messages.includes(text)) {
      messages.push(text);
    }
  }

  if (messages.length === 0) {
    return null;
  }

  return (
    <Alert
      variant="ai"
      title={messages.length === 1 ? 'Estimate note' : 'Estimate notes'}
    >
      {messages.length === 1 ? (
        <p>{messages[0]}</p>
      ) : (
        <ul className="list-disc space-y-1 pl-4">
          {messages.map((message) => (
            <li key={message}>{message}</li>
          ))}
        </ul>
      )}
    </Alert>
  );
}

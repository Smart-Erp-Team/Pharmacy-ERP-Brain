import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { ModuleTourItem } from '../data/landingContent';

export interface LandingScreenshotLightboxProps {
  readonly item: ModuleTourItem | null;
  readonly onClose: () => void;
}

export function LandingScreenshotLightbox({
  item,
  onClose,
}: LandingScreenshotLightboxProps) {
  return (
    <Modal
      open={item !== null}
      size="xl"
      onClose={onClose}
      eyebrow={item?.tabLabel}
      title={item?.headline ?? 'Screenshot Preview'}
      footer={
        <Button variant="secondary" onClick={onClose}>
          Close preview
        </Button>
      }
    >
      {item ? (
        <div className="flex flex-col gap-4">
          <div className="border-border bg-background aspect-[16/10] w-full overflow-hidden rounded-lg border">
            <img
              src={item.image}
              alt={item.alt}
              width={1280}
              height={800}
              className="h-full w-full object-cover object-top"
            />
          </div>
          <p className="text-text-secondary text-sm leading-relaxed sm:text-[15px]">
            {item.summary}
          </p>
        </div>
      ) : null}
    </Modal>
  );
}

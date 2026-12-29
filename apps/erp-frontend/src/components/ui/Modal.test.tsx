/** @vitest-environment jsdom */
import { describe, it, expect, afterEach } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { Modal } from './Modal';

afterEach(() => {
  cleanup();
});

function ModalHarness() {
  const [open, setOpen] = useState(false);

  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        Open dialog
      </button>
      <Modal open={open} onClose={() => setOpen(false)} title="Edit branch">
        <input aria-label="Branch name" />
        <button type="button">Save</button>
      </Modal>
    </>
  );
}

describe('Modal', () => {
  it('renders an accessible dialog with the title as its accessible name', async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);

    await user.click(screen.getByRole('button', { name: 'Open dialog' }));

    const dialog = screen.getByRole('dialog');
    expect(dialog.getAttribute('aria-modal')).toBe('true');
    expect(dialog.getAttribute('aria-labelledby')).toBeTruthy();
    expect(
      document.getElementById(dialog.getAttribute('aria-labelledby') ?? '')
    ).not.toBeNull();
  });

  it('auto-focuses the first editable form control when no data-autofocus is set', async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);

    await user.click(screen.getByRole('button', { name: 'Open dialog' }));

    const dialog = screen.getByRole('dialog');
    expect(dialog.contains(document.activeElement)).toBe(true);
    expect(document.activeElement).toBe(screen.getByLabelText('Branch name'));
    expect(
      screen.getByRole('button', { name: 'Close dialog' }).getAttribute('title')
    ).toBe('Close dialog');
  });

  it('traps the focus inside the dialog', async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);

    await user.click(screen.getByRole('button', { name: 'Open dialog' }));

    const saveButton = screen.getByRole('button', { name: 'Save' });
    saveButton.focus();
    await user.tab();

    expect(document.activeElement).toBe(
      screen.getByRole('button', { name: 'Close dialog' })
    );
  });

  it('closes on the Escape key and returns the focus to the trigger', async () => {
    const user = userEvent.setup();
    render(<ModalHarness />);

    const trigger = screen.getByRole('button', { name: 'Open dialog' });
    await user.click(trigger);

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(trigger);
  });
});

it.each([
  ['sm', 'max-w-md'],
  ['md', 'max-w-lg'],
  ['lg', 'max-w-2xl'],
  ['xl', 'max-w-4xl'],
] as const)(
  'sizes a %s dialog, focuses an available target and wraps reverse Tab',
  async (size, width) => {
    const user = userEvent.setup();
    render(
      <Modal open size={size} title="Edit" onClose={() => undefined}>
        <input hidden data-autofocus />
        <div style={{ display: 'none' }}>
          <input data-autofocus />
        </div>
        <fieldset disabled>
          <input data-autofocus />
        </fieldset>
        <input data-autofocus disabled />
        <input aria-label="Preferred" data-autofocus />
        <button>Last</button>
      </Modal>
    );
    expect(screen.getByRole('dialog').classList.contains(width)).toBe(true);
    expect(document.activeElement).toBe(screen.getByLabelText('Preferred'));
    await user.tab({ shift: true });
    expect(document.activeElement).toBe(
      screen.getByRole('button', { name: 'Close dialog' })
    );
    await user.tab({ shift: true });
    expect(document.activeElement).toBe(
      screen.getByRole('button', { name: 'Last' })
    );
  }
);
it('retains the default size and falls back when autofocus is disabled', () => {
  render(
    <Modal open title="Details" onClose={() => undefined}>
      <input disabled data-autofocus />
    </Modal>
  );
  expect(screen.getByRole('dialog').classList.contains('max-w-lg')).toBe(true);
  expect(document.activeElement).toBe(
    screen.getByRole('button', { name: 'Close dialog' })
  );
});

it('skips false autofocus markers and unavailable targets', () => {
  render(
    <Modal open title="Select" onClose={() => undefined}>
      <input data-autofocus={false} />
      <button data-autofocus aria-disabled="true">
        Pending
      </button>
      <input aria-label="Usable" data-autofocus />
    </Modal>
  );
  expect(document.activeElement).toBe(screen.getByLabelText('Usable'));
});

it('portals to document.body, locks scroll, and dismisses only the topmost stacked modal on Escape', async () => {
  const user = userEvent.setup();
  let outerClosed = 0;
  let innerClosed = 0;
  const { container, rerender } = render(
    <div>
      <Modal
        open
        title="Outer"
        onClose={() => {
          outerClosed += 1;
        }}
      >
        <button>Outer button</button>
      </Modal>
      <Modal
        open
        title="Inner"
        onClose={() => {
          innerClosed += 1;
        }}
      >
        <button>Inner button</button>
      </Modal>
    </div>
  );

  expect(container.querySelector('[role="dialog"]')).toBeNull();
  expect(document.body.querySelectorAll('[role="dialog"]').length).toBe(2);
  expect(document.body.style.overflow).toBe('hidden');

  await user.keyboard('{Escape}');
  expect(innerClosed).toBe(1);
  expect(outerClosed).toBe(0);

  rerender(
    <div>
      <Modal
        open
        title="Outer"
        onClose={() => {
          outerClosed += 1;
        }}
      >
        <button>Outer button</button>
      </Modal>
    </div>
  );
  expect(document.body.style.overflow).toBe('hidden');

  await user.keyboard('{Escape}');
  expect(outerClosed).toBe(1);

  rerender(<div />);
  expect(document.body.style.overflow).toBe('');
});

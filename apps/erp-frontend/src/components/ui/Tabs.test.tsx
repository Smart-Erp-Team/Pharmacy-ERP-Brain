/** @vitest-environment jsdom */
import { describe, it, expect, vi, afterEach } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Tabs } from './Tabs';

afterEach(() => {
  cleanup();
});

describe('Tabs', () => {
  it('marks the active tab as selected', () => {
    render(
      <Tabs
        labels={['Stock Overview', 'Stock Balances & Batches']}
        activeLabel="Stock Overview"
        onChange={() => undefined}
      />
    );

    const tabs = screen.getAllByRole('tab');
    expect(tabs).toHaveLength(2);
    expect(tabs[0].getAttribute('aria-selected')).toBe('true');
    expect(tabs[1].getAttribute('aria-selected')).toBe('false');
  });

  it('reports the clicked tab', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();

    render(
      <Tabs
        labels={['Stock Overview', 'Stock Balances & Batches']}
        activeLabel="Stock Overview"
        onChange={onChange}
      />
    );

    await user.click(
      screen.getByRole('tab', { name: 'Stock Balances & Batches' })
    );

    expect(onChange).toHaveBeenCalledWith('Stock Balances & Batches');
  });
});

it('provides one tab stop, wraps arrow navigation and waits for keyboard activation', async () => {
  const user = userEvent.setup();
  const change = vi.fn();
  render(
    <>
      <Tabs
        labels={['One', 'Two', 'Three']}
        activeLabel="Two"
        onChange={change}
      />
      <button>After</button>
    </>
  );
  const [first, active, last] = screen.getAllByRole('tab');
  await user.tab();
  expect(document.activeElement).toBe(active);
  await user.keyboard('{End}{ArrowRight}');
  expect(document.activeElement).toBe(first);
  await user.keyboard('{ArrowLeft}');
  expect(document.activeElement).toBe(last);
  await user.keyboard('{Home}');
  expect(document.activeElement).toBe(first);
  expect(change).not.toHaveBeenCalled();
  await user.keyboard('{Enter}');
  expect(change).toHaveBeenCalledExactlyOnceWith('One');
  await user.tab();
  expect(document.activeElement).toBe(screen.getByText('After'));
});

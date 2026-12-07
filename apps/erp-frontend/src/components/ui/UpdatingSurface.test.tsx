// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { UpdatingSurface } from './UpdatingSurface';

describe('UpdatingSurface', () => {
  afterEach(() => {
    cleanup();
  });

  it('keeps children mounted and toggles aria-busy only when updating', () => {
    const { rerender } = render(
      <UpdatingSurface isUpdating={false}>
        <p>Visible rows</p>
      </UpdatingSurface>
    );

    const content = screen.getByText('Visible rows');
    expect(content).toBeDefined();
    expect(content.parentElement?.getAttribute('aria-busy')).toBeNull();

    rerender(
      <UpdatingSurface isUpdating={true}>
        <p>Visible rows</p>
      </UpdatingSurface>
    );

    expect(screen.getByText('Visible rows')).toBeDefined();
    expect(content.parentElement?.getAttribute('aria-busy')).toBe('true');

    rerender(
      <UpdatingSurface isUpdating={false}>
        <p>Visible rows</p>
      </UpdatingSurface>
    );

    expect(content.parentElement?.getAttribute('aria-busy')).toBeNull();
  });
});

/** @vitest-environment jsdom */
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { Button } from './Button';

afterEach(() => {
  cleanup();
});

describe('Button', () => {
  it('renders label normally when idle', () => {
    render(<Button>Save changes</Button>);
    const button = screen.getByRole('button', { name: 'Save changes' });
    expect(button.hasAttribute('disabled')).toBe(false);
    expect(button.getAttribute('aria-busy')).toBeNull();
  });

  it('locks layout label inside invisible wrapper with centered loader while loading', () => {
    render(<Button isLoading>Save changes</Button>);
    const button = screen.getByRole('button', { name: 'Save changes' });
    expect(button.hasAttribute('disabled')).toBe(true);
    expect(button.getAttribute('aria-busy')).toBe('true');
    expect(button.classList.contains('relative')).toBe(true);
    const labelSpan = screen.getByText('Save changes');
    expect(labelSpan.classList.contains('invisible')).toBe(true);
  });
});

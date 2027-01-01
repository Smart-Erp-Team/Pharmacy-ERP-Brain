/** @vitest-environment jsdom */
import { createRef, useState } from 'react';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { Input } from './Input';

afterEach(cleanup);

it('clears a controlled search once, refocuses its forwarded ref and stays out of Tab order', async () => {
  const user = userEvent.setup();
  const ref = createRef<HTMLInputElement>();
  function Search() {
    const [query, setQuery] = useState('SKU');
    return (
      <>
        <Input
          label="Find"
          ref={ref}
          clearable
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          onClear={() => setQuery('')}
        />
        <button>Next</button>
      </>
    );
  }
  render(<Search />);
  const clear = screen.getByRole('button', { name: 'Clear search' });
  await user.tab();
  expect(document.activeElement).toBe(ref.current);
  await user.tab();
  expect(document.activeElement).toBe(screen.getByText('Next'));
  await user.click(clear);
  expect(ref.current?.value).toBe('');
  expect(document.activeElement).toBe(screen.getByLabelText('Find'));
  expect(screen.queryByRole('button', { name: 'Clear search' })).toBeNull();
});

it('does not add clear controls to data entry, disabled, blank or read-only fields', () => {
  render(
    <>
      <Input type="number" value="7" onChange={() => undefined} />
      <Input clearable disabled value="test" />
      <Input clearable readOnly value="test" />
      <Input clearable value="" onChange={() => undefined} />
    </>
  );
  expect(screen.queryByRole('button')).toBeNull();
});

it('reveals and masks the original password input without submitting or losing its value', async () => {
  const user = userEvent.setup();
  const submit = vi.fn();
  render(
    <form onSubmit={submit}>
      <Input label="Secret" type="password" defaultValue="demo" />
      <Input type="password" showPasswordToggle={false} />
    </form>
  );
  const secret = screen.getByLabelText('Secret');
  const showBtn = screen.getByRole('button', { name: 'Show password' });
  expect(showBtn.getAttribute('title')).toBe('Show password');
  await user.click(showBtn);
  expect(secret).toHaveProperty('type', 'text');
  const hideBtn = screen.getByRole('button', { name: 'Hide password' });
  expect(hideBtn.getAttribute('title')).toBe('Hide password');
  await user.click(hideBtn);
  expect(secret).toHaveProperty('type', 'password');
  expect(secret).toHaveProperty('value', 'demo');
  expect(submit).not.toHaveBeenCalled();
});

it('renders a visual required marker without changing accessible name and supports suffix', () => {
  render(<Input label="Tax rate" required suffix="%" />);
  const input = screen.getByLabelText('Tax rate');
  expect(input).toHaveProperty('required', true);
  expect(screen.getByText('*').getAttribute('aria-hidden')).toBe('true');
  expect(screen.getByText('%')).toBeDefined();
});

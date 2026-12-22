import { describe, expect, it } from 'vitest';
import {
  getEnumLabelMeta,
  getPaymentStatusBadgeVariant,
  getRefundStatusBadgeVariant,
  humanizeEnumCode,
} from './enumLabels';

describe('enumLabels', () => {
  it('humanizes explicit domain enums and generic SCREAMING_SNAKE_CASE codes', () => {
    expect(humanizeEnumCode('NOT_REFUNDED')).toBe('Pending Refund');
    expect(humanizeEnumCode('CUSTOMER_EXCHANGE')).toBe('Customer Exchange');
    expect(humanizeEnumCode('SALES_RETURN_IN')).toBe('Sales Return In');
    expect(humanizeEnumCode('CUSTOM_AUDIT_REASON')).toBe('Custom Audit Reason');
    expect(humanizeEnumCode(null)).toBe('Unavailable');
    expect(humanizeEnumCode('   ', '—')).toBe('—');
  });

  it('exposes the raw code in title metadata when humanized', () => {
    expect(getEnumLabelMeta('NOT_REFUNDED')).toEqual({
      label: 'Pending Refund',
      title: 'NOT_REFUNDED',
    });
    expect(getEnumLabelMeta('Already readable')).toEqual({
      label: 'Already readable',
    });
  });

  it('unifies REFUNDED badge variant across payment and refund statuses', () => {
    expect(getPaymentStatusBadgeVariant('REFUNDED')).toBe('info');
    expect(getRefundStatusBadgeVariant('REFUNDED')).toBe('info');
    expect(getPaymentStatusBadgeVariant('PARTIALLY_REFUNDED')).toBe('warning');
    expect(getRefundStatusBadgeVariant('PARTIALLY_REFUNDED')).toBe('warning');
    expect(getPaymentStatusBadgeVariant('PAID')).toBe('success');
    expect(getRefundStatusBadgeVariant('NOT_REFUNDED')).toBe('neutral');
  });
});

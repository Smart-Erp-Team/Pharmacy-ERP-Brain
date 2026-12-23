import { describe, expect, it } from 'vitest';
import {
  getBatchQualityLabel,
  getEnumLabelMeta,
  getInventoryTxnTypeLabel,
  getLocationTypeLabel,
  getPaymentMethodLabel,
  getPaymentStatusBadgeVariant,
  getRefundStatusBadgeVariant,
  getReturnDispositionLabel,
  getSalesOrderStatusLabel,
  humanizeEnumCode,
} from './enumLabels';

describe('enumLabels', () => {
  it('humanizes explicit domain enums and generic SCREAMING_SNAKE_CASE codes', () => {
    expect(humanizeEnumCode('NOT_REFUNDED')).toBe('Pending Refund');
    expect(humanizeEnumCode('CUSTOMER_EXCHANGE')).toBe('Customer Exchange');
    expect(humanizeEnumCode('SALES_RETURN_IN')).toBe('Customer Return');
    expect(humanizeEnumCode('DRAFT')).toBe('Draft');
    expect(humanizeEnumCode('ISSUED')).toBe('Completed');
    expect(humanizeEnumCode('POSTED')).toBe('Completed');
    expect(humanizeEnumCode('CUSTOM_AUDIT_REASON')).toBe('Custom Audit Reason');
    expect(humanizeEnumCode(null)).toBe('Unavailable');
    expect(humanizeEnumCode('   ', '—')).toBe('—');
  });

  it('provides plain-language typed helpers', () => {
    expect(getSalesOrderStatusLabel('DRAFT')).toBe('Held');
    expect(getSalesOrderStatusLabel('COMPLETED')).toBe('Completed');
    expect(getSalesOrderStatusLabel('CANCELLED')).toBe('Cancelled');
    expect(getReturnDispositionLabel('RESTOCK')).toBe('Return to Shelf');
    expect(getReturnDispositionLabel('QUARANTINE')).toBe('Hold for Inspection');
    expect(getReturnDispositionLabel('SCRAP')).toBe('Damaged / Dispose');
    expect(getLocationTypeLabel('SELLABLE')).toBe('Sellable Shelf');
    expect(getLocationTypeLabel('DAMAGED')).toBe('Damaged Area');
    expect(getBatchQualityLabel('AVAILABLE')).toBe('Available');
    expect(getInventoryTxnTypeLabel('OPENING_BALANCE')).toBe('Opening Stock');
    expect(getInventoryTxnTypeLabel('SCRAP_OUT')).toBe('Disposed');
    expect(getPaymentMethodLabel('CASH')).toBe('Cash');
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

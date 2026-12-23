import { describe, expect, it } from 'vitest';
import { formatFallbackEntityLabel } from './copyHelpers';

describe('formatFallbackEntityLabel', () => {
  it('returns plain-language fallback labels and puts trimmed ID in title only', () => {
    expect(formatFallbackEntityLabel('branch', '  br-1234-uuid  ')).toEqual({
      label: 'Selected branch',
      title: 'br-1234-uuid',
    });
    expect(formatFallbackEntityLabel('product', 'prod-99')).toEqual({
      label: 'Unknown medicine',
      title: 'prod-99',
    });
    expect(formatFallbackEntityLabel('employee', 'emp-42')).toEqual({
      label: 'Staff member',
      title: 'emp-42',
    });
    expect(formatFallbackEntityLabel('unit', 'uom-1')).toEqual({
      label: 'Unit',
      title: 'uom-1',
    });
  });

  it('omits title when id is missing or blank', () => {
    expect(formatFallbackEntityLabel('branch', null)).toEqual({
      label: 'Selected branch',
    });
    expect(formatFallbackEntityLabel('employee', '   ')).toEqual({
      label: 'Staff member',
    });
  });
});

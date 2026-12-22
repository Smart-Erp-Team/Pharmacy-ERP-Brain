import { useEffect, useMemo, useState } from 'react';
import { useDashboardOverviewQuery } from '../../../lib/dashboardCache';
import {
  businessDayStart,
  RETURN_WINDOW_DAYS,
  toOrgBusinessDate,
} from '../../../lib/api/salesDateRange';

export function useSalesBusinessDate(branchId: string, enabled = true) {
  const active = enabled && Boolean(branchId);
  const { data, dataUpdatedAt, refetch } = useDashboardOverviewQuery(branchId, {
    enabled: active,
  });
  const [today, setToday] = useState(() => toOrgBusinessDate(new Date()));
  useEffect(() => {
    if (!active) return;
    let timer: ReturnType<typeof setTimeout>;
    const schedule = () => {
      const day = toOrgBusinessDate(new Date());
      setToday(day);
      timer = setTimeout(
        () => {
          void refetch();
          schedule();
        },
        Math.max(1, Date.parse(businessDayStart(day, 1)) - Date.now())
      );
    };
    schedule();
    return () => clearTimeout(timer);
  }, [active, refetch]);
  // Ignore a cached overview from the previous calendar day while refetching.
  return data && toOrgBusinessDate(new Date(dataUpdatedAt)) === today
    ? data.as_of_business_date
    : today;
}

export function useReturnWindowStart(branchId: string, enabled = true): string {
  const day = useSalesBusinessDate(branchId, enabled);
  return useMemo(() => businessDayStart(day, -RETURN_WINDOW_DAYS), [day]);
}

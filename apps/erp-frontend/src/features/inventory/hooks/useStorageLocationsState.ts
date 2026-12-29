import { useMemo, useRef, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm, useWatch } from 'react-hook-form';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  getServerSupportTraceId,
  queryErrorFeedback,
  type ErrorFeedback,
} from '../../../lib/api/errorFormatting';
import { hasNextNumberedPage } from '../../../lib/api/pagination';
import { toast } from '../../../lib/toast';
import type { InventoryLocation } from '../../../types/api';
import {
  applyCreateLocationFormApiError,
  applyEditLocationFormApiError,
  formatInventoryMutationError,
  inventoryFormErrorFeedback,
} from '../schemas/inventoryErrorMapper';
import {
  createEditLocationFormSchema,
  createLocationFormSchema,
  DEFAULT_LOCATION_FORM_VALUES,
  locationDtoToFormValues,
  toCreateLocationPayload,
  toLocationPatchPayload,
  type CreateLocationFormValues,
  type EditLocationFormValues,
} from '../schemas/inventoryLocationSchema';
import {
  useCreateInventoryLocationMutation,
  usePatchInventoryLocationMutation,
} from './useInventoryMutations';
import { useInventoryLocationsQuery } from './useInventoryQueries';

export type SellableFilter = 'ALL' | 'SELLABLE' | 'NON_SELLABLE';

export const STORAGE_LOCATIONS_PAGE_SIZE = 20;

export const LOCATION_SELLABLE_OPTIONS = [
  { value: 'ALL', label: 'All' },
  { value: 'SELLABLE', label: 'Sellable only' },
  { value: 'NON_SELLABLE', label: 'Non-sellable only' },
] as const;

export function parseSellableFilter(value: string): SellableFilter {
  if (value === 'SELLABLE' || value === 'NON_SELLABLE') return value;
  return 'ALL';
}

export function useStorageLocationsState(branchId: string) {
  const { hasAnyRole, can, runtime, canAccessBranch } = useAuth();
  const canReadLocations =
    Boolean(branchId.trim()) &&
    can('inventory:read') &&
    canAccessBranch(branchId);
  const hasWritePermission =
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:write') &&
    canAccessBranch(branchId);
  const canWrite = hasWritePermission && runtime === 'Cloud';
  const readOnlyNotice = canWrite
    ? null
    : hasWritePermission
      ? {
          title: 'Managed at Central Office',
          message:
            'Storage locations are managed from Central Office and synced automatically.',
        }
      : {
          title: 'Read-only access',
          message:
            'Your role can inspect branch storage locations, but only Admins and Pharmacists with inventory write permission can create or update them.',
        };

  const [sellableFilter, setSellableFilter] = useState<SellableFilter>('ALL');
  const [includeInactive, setIncludeInactive] = useState(false);
  const [paging, setPaging] = useState<{ scope: string; page: number }>({
    scope: '',
    page: 1,
  });
  const [modal, setModal] = useState<{
    open: boolean;
    location: InventoryLocation | null;
  }>({ open: false, location: null });
  const [togglingIds, setTogglingIds] = useState<string[]>([]);
  const togglingRef = useRef<Set<string>>(new Set());

  const scopeKey = `${branchId}|${sellableFilter}|${String(includeInactive)}`;
  const page = paging.scope === scopeKey ? paging.page : 1;

  const locationsQ = useInventoryLocationsQuery(
    {
      branch_id: branchId,
      is_sellable:
        sellableFilter === 'ALL' ? undefined : sellableFilter === 'SELLABLE',
      include_inactive: includeInactive,
      page,
      page_size: STORAGE_LOCATIONS_PAGE_SIZE,
    },
    { enabled: canReadLocations }
  );
  const showInitialSkeleton = useDelayedLoading(locationsQ.isLoading);
  const isUpdating = useDelayedLoading(locationsQ.isPlaceholderData);
  const patchMutation = usePatchInventoryLocationMutation();

  const totalCount = locationsQ.data?.total_count ?? null;
  const hasNextPage = hasNextNumberedPage(locationsQ.data);

  const handlePageChange = (nextPage: number) => {
    if (nextPage < 1) return;
    if (nextPage > page && !hasNextPage) return;
    setPaging({ scope: scopeKey, page: nextPage });
  };

  const handleToggleActive = async (
    location: InventoryLocation,
    nextActive: boolean
  ) => {
    if (!canWrite || togglingRef.current.has(location.location_id)) return;
    togglingRef.current.add(location.location_id);
    setTogglingIds((prev) =>
      prev.includes(location.location_id)
        ? prev
        : [...prev, location.location_id]
    );
    try {
      await patchMutation.mutateAsync({
        locationId: location.location_id,
        payload: { is_active: nextActive },
      });
      toast.success(
        `${location.name} marked ${nextActive ? 'active' : 'inactive'}`
      );
    } catch (error: unknown) {
      const msg = formatInventoryMutationError(
        error,
        'Unable to update location status.'
      );
      toast.error(msg, { supportRef: getServerSupportTraceId(error) });
    } finally {
      togglingRef.current.delete(location.location_id);
      setTogglingIds((prev) =>
        prev.filter((id) => id !== location.location_id)
      );
    }
  };

  const locationsErrorFeedback = locationsQ.isError
    ? queryErrorFeedback(locationsQ.error, {
        fallbackTitle: 'Could not load storage locations',
        fallbackMessage: 'Unable to load storage locations for this branch.',
      })
    : null;

  return {
    canWrite,
    readOnlyNotice,
    sellableFilter,
    setSellableFilter,
    includeInactive,
    setIncludeInactive,
    page,
    totalCount,
    hasNextPage,
    locations: locationsQ.data?.items ?? [],
    isLoading: locationsQ.isLoading,
    showInitialSkeleton,
    isUpdating,
    isRetrying: locationsQ.isFetching,
    paginationProps: {
      page,
      pageSize: STORAGE_LOCATIONS_PAGE_SIZE,
      itemCount: totalCount,
      hasNextPage,
      isDisabled: locationsQ.isPlaceholderData,
      onPageChange: handlePageChange,
    },
    isError: locationsQ.isError,
    errorFeedback: locationsErrorFeedback,
    errorMessage: locationsErrorFeedback?.message ?? null,
    supportRef: locationsErrorFeedback?.supportRef,
    retry: () => void locationsQ.refetch(),
    modal,
    openCreateModal: () => {
      if (!branchId.trim()) return;
      setModal({ open: true, location: null });
    },
    openEditModal: (location: InventoryLocation) =>
      setModal({ open: true, location }),
    closeModal: () => setModal({ open: false, location: null }),
    togglingIds,
    handlePageChange,
    handleToggleActive,
  };
}

export interface UseLocationModalFormOptions {
  branchId: string;
  location: InventoryLocation | null;
  onClose: () => void;
}

const DEFAULT_EDIT_LOCATION_VALUES: EditLocationFormValues = {
  name: '',
  is_sellable: true,
  is_active: true,
};

export function useLocationModalForm({
  branchId,
  location,
  onClose,
}: UseLocationModalFormOptions) {
  const isEdit = location !== null;
  const createMutation = useCreateInventoryLocationMutation();
  const patchMutation = usePatchInventoryLocationMutation();
  const isPending = createMutation.isPending || patchMutation.isPending;
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);

  const editSchema = useMemo(
    () => createEditLocationFormSchema(location?.location_type ?? 'SELLABLE'),
    [location?.location_type]
  );

  const createForm = useForm<CreateLocationFormValues>({
    resolver: zodResolver(createLocationFormSchema),
    mode: 'onTouched',
    defaultValues: DEFAULT_LOCATION_FORM_VALUES,
  });

  const editForm = useForm<EditLocationFormValues>({
    resolver: zodResolver(editSchema),
    mode: 'onTouched',
    defaultValues: location
      ? locationDtoToFormValues(location)
      : DEFAULT_EDIT_LOCATION_VALUES,
  });

  const watchedCreateType = useWatch({
    control: createForm.control,
    name: 'location_type',
  });
  const watchedCreateSellable = useWatch({
    control: createForm.control,
    name: 'is_sellable',
  });
  const watchedEditSellable = useWatch({
    control: editForm.control,
    name: 'is_sellable',
  });
  const watchedEditActive = useWatch({
    control: editForm.control,
    name: 'is_active',
  });

  const handleClose = () => {
    if (!isPending) onClose();
  };

  const handleCreateSubmit = createForm.handleSubmit(async (values) => {
    if (isPending || !branchId.trim()) return;
    setSubmitError(null);
    try {
      await createMutation.mutateAsync({
        payload: toCreateLocationPayload(values, branchId),
      });
      toast.success(`Location "${values.name.trim()}" created`);
      createForm.reset(DEFAULT_LOCATION_FORM_VALUES);
      onClose();
    } catch (error: unknown) {
      const formError = applyCreateLocationFormApiError(
        error,
        createForm.setError
      );
      if (formError) {
        setSubmitError(
          inventoryFormErrorFeedback(
            error,
            formError,
            'Could not save location'
          )
        );
      }
    }
  });

  const handleEditSubmit = editForm.handleSubmit(async (values) => {
    if (!location || isPending || !editForm.formState.isDirty) return;
    setSubmitError(null);
    try {
      await patchMutation.mutateAsync({
        locationId: location.location_id,
        payload: toLocationPatchPayload(values),
      });
      toast.success(`Location "${values.name.trim()}" updated`);
      onClose();
    } catch (error: unknown) {
      const formError = applyEditLocationFormApiError(error, editForm.setError);
      if (formError) {
        setSubmitError(
          inventoryFormErrorFeedback(
            error,
            formError,
            'Could not save location'
          )
        );
      }
    }
  });

  return {
    isEdit,
    isPending,
    isDirty: isEdit ? editForm.formState.isDirty : createForm.formState.isDirty,
    submitError,
    locationType: isEdit ? location.location_type : watchedCreateType,
    isSellable: isEdit ? watchedEditSellable : watchedCreateSellable,
    isActive: watchedEditActive,
    createRegister: createForm.register,
    editRegister: editForm.register,
    onCreateLocationTypeChange: (nextType: string) => {
      createForm.setValue('is_sellable', nextType === 'SELLABLE', {
        shouldValidate: true,
        shouldDirty: true,
      });
    },
    onIsSellableChange: (checked: boolean) => {
      if (isEdit) {
        editForm.setValue('is_sellable', checked, {
          shouldDirty: true,
          shouldValidate: true,
        });
      } else {
        createForm.setValue('is_sellable', checked, {
          shouldDirty: true,
          shouldValidate: true,
        });
      }
    },
    onIsActiveChange: (checked: boolean) => {
      editForm.setValue('is_active', checked, {
        shouldDirty: true,
        shouldValidate: true,
      });
    },
    errors: isEdit
      ? {
          name: editForm.formState.errors.name?.message,
          is_sellable: editForm.formState.errors.is_sellable?.message,
          is_active: editForm.formState.errors.is_active?.message,
        }
      : {
          location_code: createForm.formState.errors.location_code?.message,
          name: createForm.formState.errors.name?.message,
          location_type: createForm.formState.errors.location_type?.message,
          is_sellable: createForm.formState.errors.is_sellable?.message,
        },
    handleClose,
    handleFormSubmit: isEdit ? handleEditSubmit : handleCreateSubmit,
  };
}

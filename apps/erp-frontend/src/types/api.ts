/**
 * Pharmacy ERP — Authoritative Stage 1 + Stage 2 API Type Aliases & Re-exports
 *
 * Strict architectural rules:
 *  - All domain types derive exclusively from `src/types/generated/`.
 *  - `types` imports NOTHING outside `src/types/` (STRUCTURE.md §5).
 *  - NO handwritten API shapes, NO duplicates, NO `any`.
 */

// 1. Re-export generated Stage 1 + OpenAPI domain contracts, widening
//    PermissionScope, ErrorCode, and CanonicalCapabilitiesDto for Stage 2
//    without hand-editing `src/types/generated/*`.
export type {
  Uuid,
  Timestamp,
  DateOnly,
  BusinessDate,
  IdempotencyKey,
  AddressDto,
  UserRole,
  BranchScope,
  ErpRuntimeMode,
  ApiErrorDetailDto,
  ApiErrorBodyDto,
  ApiErrorEnvelopeDto,
  PagedResult,
} from './generated/common';
export * from './generated/auth';
export type {
  OrganizationDto,
  CreateOrganizationRequest,
  BranchDto,
  BranchDtoPagedResult,
  CreateBranchRequest,
  UpdateBranchRequest,
  EnrollmentTokenResponse,
  RedeemBranchEnrollmentRequest,
  RedeemBranchEnrollmentResponse,
  EmployeeDto,
  EmployeeDtoPagedResult,
  CreateEmployeeRequest,
  UserDto,
  UserDtoPagedResult,
  CreateUserRequest,
  UpdateUserRequest,
  ResetPasswordRequest,
  Customer,
} from './generated/identity';
export * from './generated/catalog';
export * from './generated/inventory';
export type {
  CatalogConfigurationAction,
  CanonicalUomConversionDto,
  CanonicalProductDto,
  CanonicalProductDtoPagedResult,
  CanonicalUomItemDto,
  CanonicalProductConfigurationRequest,
  CanonicalReorderRuleConfigurationRequest,
  CanonicalWriteResultDto,
  CanonicalInventoryLotDto,
  CanonicalInventoryItemDto,
  CanonicalInventoryItemDtoPagedResult,
} from './generated/canonical';
export * from './generated/api-paths';

import type {
  AddressDto,
  ApiErrorBodyDto,
  ApiErrorDetailDto,
  ApiErrorEnvelopeDto,
  ErpRuntimeMode,
  ErrorCode as GeneratedErrorCode,
  PermissionScope as GeneratedPermissionScope,
  UserRole,
} from './generated/common';
import type {
  CurrentUserDto,
  LoginRequest,
  LoginResponse,
} from './generated/auth';
import type {
  BranchDto,
  EmployeeDto,
  EnrollmentTokenResponse,
  OrganizationDto,
  RedeemBranchEnrollmentResponse,
  UserDto,
} from './generated/identity';
import type {
  ProductCategoryDto,
  ProductDto,
  ProductUomDto,
  ReorderRuleDto,
} from './generated/catalog';
import type {
  InventoryBatchDto,
  InventoryLocationDto,
  InventorySummaryDto,
  InventoryTxnDto,
  InventoryTxnLineDto,
  StockBalanceDto,
} from './generated/inventory';
import type { CanonicalCapabilitiesDto as GeneratedCanonicalCapabilitiesDto } from './generated/canonical';
import type { components, operations, paths } from './generated/api-paths';

// 2. OpenAPI Contract Top-Level Type Aliases
export type ApiPaths = paths;
export type ApiOperations = operations;
export type ApiComponents = components;

type ApiSchemas = components['schemas'];

// 3. Stage 2 Activation Widened Vocabularies & Capabilities (FRONTEND.md §9)
export type Stage1PermissionScope = GeneratedPermissionScope;

export type PermissionScope =
  GeneratedPermissionScope | 'return:read' | 'return:write' | 'sync:retry';

export type Stage1ErrorCode = GeneratedErrorCode;

export type ErrorCode = GeneratedErrorCode | 'SYNC_CURSOR_EXPIRED';

export type ErpStage = 1 | 2 | 3;

export type CanonicalCapabilitiesDto = Required<
  Omit<GeneratedCanonicalCapabilitiesDto, 'stage' | 'runtime_mode'>
> & {
  stage: ErpStage;
  runtime_mode: ErpRuntimeMode;
};

export type NormalizedCanonicalCapabilities = CanonicalCapabilitiesDto;
export type CanonicalCapabilities = CanonicalCapabilitiesDto;

// 4. Stage 2 Sales, Invoices, Returns, Sync & Canonical OpenAPI Types
//    (derived exclusively from `./generated/api-paths`)

// 4a. Stage 2 Closed Enums
export type OrderChannel = ApiSchemas['OrderChannel'];
export type SalesOrderStatus = ApiSchemas['SalesOrderStatus'];
export type SalesInvoiceStatus = ApiSchemas['SalesInvoiceStatus'];
export type SalesPaymentStatus = ApiSchemas['SalesPaymentStatus'];
export type PaymentStatus = SalesPaymentStatus;
export type PaymentMethod = ApiSchemas['PaymentMethod'];
export type SalesReturnStatus = ApiSchemas['SalesReturnStatus'];
export type SalesRefundStatus = ApiSchemas['SalesRefundStatus'];
export type ReturnDisposition = ApiSchemas['ReturnDisposition'];
export type SalesReturnDisposition = ReturnDisposition;
export type SyncOperationType = ApiSchemas['SyncOperationType'];
export type SyncDeliveryOutcome = ApiSchemas['SyncDeliveryOutcome'];
export type SyncProcessingStatus = ApiSchemas['SyncProcessingStatus'];
export type SyncResultCode = ApiSchemas['SyncResultCode'];
export type SyncConflictStatusFilter = ApiSchemas['SyncConflictStatusFilter'];
export type SyncOperationStatusLookupOutcome =
  ApiSchemas['SyncOperationStatusLookupOutcome'];
export type SyncReconciliationStatus = ApiSchemas['SyncReconciliationStatus'];
export type SyncOperationReconciliationState =
  ApiSchemas['SyncOperationReconciliationState'];
export type BarcodeFormatType = ApiSchemas['BarcodeFormatType'];
export type InventoryStockStatusFilter =
  ApiSchemas['InventoryStockStatusFilter'];

// 4b. Stage 2 POS, Auth, Identity & Local-Node Request DTOs
// Note: `openapi-typescript` marks defaulted properties (`method`, `refund_method`,
// `issue_cash_refund`) as required even when omitted from `required` in OpenAPI/JSON
// Schema (`FRONTEND.md §§8.3, 8.5`). Derived via `Omit` + `Partial<Pick<...>>` so
// callers may either supply or omit server-defaulted fields cleanly.
export type UpdateEmployeeRequest = ApiSchemas['UpdateEmployeeRequest'];
export type ChangePasswordRequest = ApiSchemas['ChangePasswordRequest'];
export type ActivateLocalNodeRequest = ApiSchemas['ActivateLocalNodeRequest'];
export type ReauthorizeLocalNodeRequest =
  ApiSchemas['ReauthorizeLocalNodeRequest'];
export type SalesOrderLineRequest = ApiSchemas['SalesOrderLineRequest'];
export type CreateSalesOrderRequest = ApiSchemas['CreateSalesOrderRequest'];
export type ReplaceSalesOrderLinesRequest =
  ApiSchemas['ReplaceSalesOrderLinesRequest'];
export type CancelSalesOrderRequest = ApiSchemas['CancelSalesOrderRequest'];
export type CompleteSalesOrderRequest = Omit<
  ApiSchemas['CompleteSalesOrderRequest'],
  'method'
> &
  Partial<Pick<ApiSchemas['CompleteSalesOrderRequest'], 'method'>>;
export type SalesReturnLineRequest = ApiSchemas['SalesReturnLineRequest'];
export type CreateSalesReturnRequest = Omit<
  ApiSchemas['CreateSalesReturnRequest'],
  'refund_method' | 'issue_cash_refund'
> &
  Partial<
    Pick<
      ApiSchemas['CreateSalesReturnRequest'],
      'refund_method' | 'issue_cash_refund'
    >
  >;
export type SettleSalesReturnRefundRequest = Omit<
  ApiSchemas['SettleSalesReturnRefundRequest'],
  'refund_method'
> &
  Partial<Pick<ApiSchemas['SettleSalesReturnRefundRequest'], 'refund_method'>>;
export type RetrySyncOperationRequest = ApiSchemas['RetrySyncOperationRequest'];
export type ParkSyncOperationRequest = ApiSchemas['ParkSyncOperationRequest'];
export type DiscardSyncOperationRequest =
  ApiSchemas['DiscardSyncOperationRequest'];
export type ResolveSyncReconciliationRequest =
  ApiSchemas['ResolveSyncReconciliationRequest'];

// 4c. Stage 2 POS, Dashboard, Barcode & Inventory Query Parameter Types (derived from `paths`)
export type ListSalesOrdersQueryParams = NonNullable<
  paths['/api/v1/sales-orders']['get']['parameters']['query']
>;
export type ListSalesOrdersParams = ListSalesOrdersQueryParams;
export type SalesOrdersQueryParams = ListSalesOrdersQueryParams;

export type ListSalesInvoicesQueryParams = NonNullable<
  paths['/api/v1/sales-invoices']['get']['parameters']['query']
>;
export type ListSalesInvoicesParams = ListSalesInvoicesQueryParams;
export type SalesInvoicesQueryParams = ListSalesInvoicesQueryParams;

export type SalesInvoicesSummaryQueryParams = NonNullable<
  paths['/api/v1/sales-invoices/summary']['get']['parameters']['query']
>;

export type ListSalesReturnsQueryParams = NonNullable<
  paths['/api/v1/sales-returns']['get']['parameters']['query']
>;
export type ListSalesReturnsParams = ListSalesReturnsQueryParams;
export type SalesReturnsQueryParams = ListSalesReturnsQueryParams;

export type EligibleReturnApproversQueryParams = NonNullable<
  paths['/api/v1/sales-returns/eligible-approvers']['get']['parameters']['query']
>;

export type DashboardOverviewQueryParams = NonNullable<
  paths['/api/v1/dashboard/overview']['get']['parameters']['query']
>;

export type ResolveBarcodeQueryParams = NonNullable<
  paths['/api/v1/products/resolve-barcode']['get']['parameters']['query']
>;

export type ListInventoryBalancesQueryParams = NonNullable<
  paths['/api/v1/inventory/balances']['get']['parameters']['query']
>;

export type ListInventoryBatchesQueryParams = NonNullable<
  paths['/api/v1/inventory/batches']['get']['parameters']['query']
>;

export type ListSyncConflictsQueryParams = NonNullable<
  paths['/api/v1/sync/conflicts']['get']['parameters']['query']
>;

export type ListSyncReconciliationsQueryParams = NonNullable<
  paths['/api/v1/sync/reconciliations']['get']['parameters']['query']
>;

// 4d. Stage 2 Raw OpenAPI Response DTOs
export type SalesOrderLineDto = ApiSchemas['SalesOrderLineDto'];
export type SalesOrderDto = ApiSchemas['SalesOrderDto'];
export type SalesOrderSummaryDto = ApiSchemas['SalesOrderSummaryDto'];
export type SalesOrderSummaryDtoPagedResult =
  ApiSchemas['SalesOrderSummaryDtoPagedResult'];

export type SalesPaymentDto = ApiSchemas['SalesPaymentDto'];
export type CompletedSaleLineDto = ApiSchemas['CompletedSaleLineDto'];
export type CompleteSalesOrderResultDto =
  ApiSchemas['CompleteSalesOrderResultDto'];

export type SalesInvoiceLineDto = ApiSchemas['SalesInvoiceLineDto'];
export type SalesInvoicePaymentSummaryDto =
  ApiSchemas['SalesInvoicePaymentSummaryDto'];
export type SalesInvoiceRefundSummaryDto =
  ApiSchemas['SalesInvoiceRefundSummaryDto'];
export type SalesInvoiceDto = ApiSchemas['SalesInvoiceDto'];
export type SalesInvoiceSummaryDto = ApiSchemas['SalesInvoiceSummaryDto'];
export type SalesInvoiceSummaryDtoPagedResult =
  ApiSchemas['SalesInvoiceSummaryDtoPagedResult'];

export type SalesReturnLineDto = ApiSchemas['SalesReturnLineDto'];
export type SalesRefundDto = ApiSchemas['SalesRefundDto'];
export type SalesReturnDto = ApiSchemas['SalesReturnDto'];
export type SalesReturnSummaryDto = ApiSchemas['SalesReturnSummaryDto'];
export type SalesReturnSummaryDtoPagedResult =
  ApiSchemas['SalesReturnSummaryDtoPagedResult'];
export type SalesReturnLineDetailDto = ApiSchemas['SalesReturnLineDetailDto'];
export type SalesReturnStockMovementDto =
  ApiSchemas['SalesReturnStockMovementDto'];
export type SalesReturnRefundSummaryDto =
  ApiSchemas['SalesReturnRefundSummaryDto'];
export type SalesReturnDetailDto = ApiSchemas['SalesReturnDetailDto'];

// Stage 2 Dashboard, Barcode, Approvers, Invoices Summary & Local-Node Response DTOs
export type DashboardOverviewDto = ApiSchemas['DashboardOverviewDto'];
export type EligibleReturnApproverDto = ApiSchemas['EligibleReturnApproverDto'];
export type SalesInvoicesSummaryDto = ApiSchemas['SalesInvoicesSummaryDto'];
export type ResolvedBarcodeDto = ApiSchemas['ResolvedBarcodeDto'];
export type ActivateLocalNodeResponse = ApiSchemas['ActivateLocalNodeResponse'];
export type ReauthorizeLocalNodeResponse =
  ApiSchemas['ReauthorizeLocalNodeResponse'];
export type LocalNodeStatusDto = ApiSchemas['LocalNodeStatusDto'];
export type LocalNodeSyncNowResponse = ApiSchemas['LocalNodeSyncNowResponse'];
export type LocalNodeResetResponse = ApiSchemas['LocalNodeResetResponse'];

// Stage 2 Sync & Canonical Feed DTOs (external/service boundaries)
export type SyncOperationItemRequest = ApiSchemas['SyncOperationItemRequest'];
export type SyncOperationBatchRequest = ApiSchemas['SyncOperationBatchRequest'];
export type SyncOperationResultDto = ApiSchemas['SyncOperationResultDto'];
export type SyncOperationBatchResponse =
  ApiSchemas['SyncOperationBatchResponse'];
export type SyncBootstrapCursorDto = ApiSchemas['SyncBootstrapCursorDto'];
export type SyncBootstrapResponse = ApiSchemas['SyncBootstrapResponse'];
export type SyncChangeItemDto = ApiSchemas['SyncChangeItemDto'];
export type SyncChangesResponse = ApiSchemas['SyncChangesResponse'];
export type SyncDocumentSummaryDto = ApiSchemas['SyncDocumentSummaryDto'];
export type SyncConflictItemDto = ApiSchemas['SyncConflictItemDto'];
export type SyncConflictItemDtoPagedResult =
  ApiSchemas['SyncConflictItemDtoPagedResult'];
export type SyncDiscardOperationResponse =
  ApiSchemas['SyncDiscardOperationResponse'];
export type SyncParkOperationResponse = ApiSchemas['SyncParkOperationResponse'];
export type SyncConflictReconciliationDto =
  ApiSchemas['SyncConflictReconciliationDto'];
export type SyncConflictReconciliationDtoPagedResult =
  ApiSchemas['SyncConflictReconciliationDtoPagedResult'];

export type CanonicalSaleLineDto = ApiSchemas['CanonicalSaleLineDto'];
export type CanonicalSaleDto = ApiSchemas['CanonicalSaleDto'];
export type CanonicalSaleDtoPagedResult =
  ApiSchemas['CanonicalSaleDtoPagedResult'];
export type CanonicalSalesOrderLineDto =
  ApiSchemas['CanonicalSalesOrderLineDto'];
export type CanonicalSalesOrderDto = ApiSchemas['CanonicalSalesOrderDto'];
export type CanonicalSalesOrderDtoPagedResult =
  ApiSchemas['CanonicalSalesOrderDtoPagedResult'];
export type CanonicalSaleReturnLineDto =
  ApiSchemas['CanonicalSaleReturnLineDto'];
export type CanonicalSaleReturnDto = ApiSchemas['CanonicalSaleReturnDto'];
export type CanonicalSaleReturnDtoPagedResult =
  ApiSchemas['CanonicalSaleReturnDtoPagedResult'];

// 5. Normalized strict DTO types derived directly from OpenAPI generated types
//    (used by src/lib/api/*Normalizers.ts to enforce required runtime fields
//    for OpenAPI schemas that omit `required`).

// Stage 1 Normalized DTOs
export type NormalizedApiErrorDetail = Required<ApiErrorDetailDto>;

export type NormalizedApiErrorBody = Required<
  Omit<ApiErrorBodyDto, 'code' | 'details'>
> & {
  code: ErrorCode;
  details: NormalizedApiErrorDetail[];
};

export type NormalizedApiErrorEnvelope = Required<
  Omit<ApiErrorEnvelopeDto, 'error'>
> & {
  error: NormalizedApiErrorBody;
};

export type NormalizedCurrentUser = Required<Omit<CurrentUserDto, 'scopes'>> & {
  scopes: PermissionScope[];
};

export type NormalizedLoginResponse = Required<Omit<LoginResponse, 'user'>> & {
  user: NormalizedCurrentUser;
};

export type NormalizedAddress = AddressDto;

export type NormalizedOrganization = Required<OrganizationDto>;

export type NormalizedBranch = Required<Omit<BranchDto, 'address'>> & {
  address: NormalizedAddress;
};

export type NormalizedEnrollmentToken = Required<EnrollmentTokenResponse>;

export type NormalizedRedeemEnrollment =
  Required<RedeemBranchEnrollmentResponse>;

export type NormalizedEmployee = Required<Omit<EmployeeDto, 'address'>> & {
  address: NormalizedAddress;
};

export type NormalizedUser = Required<UserDto>;

export type NormalizedProductCategory = Required<ProductCategoryDto>;

export type NormalizedProductUom = Required<ProductUomDto>;

export type NormalizedProduct = Required<
  Omit<ProductDto, 'uoms' | 'image_url'>
> & {
  uoms: NormalizedProductUom[];
};

export type NormalizedReorderRule = Required<ReorderRuleDto>;

export type NormalizedInventoryLocation = Required<InventoryLocationDto>;

export type NormalizedInventoryBatch = Required<InventoryBatchDto>;

export type NormalizedStockBalance = Required<StockBalanceDto>;

export type NormalizedInventorySummary = Required<
  Omit<InventorySummaryDto, 'locations_and_lots'>
> & {
  locations_and_lots: NormalizedStockBalance[];
};

export type NormalizedInventoryTxnLine = Required<InventoryTxnLineDto>;

export type NormalizedInventoryTxn = Required<
  Omit<InventoryTxnDto, 'lines'>
> & {
  lines: NormalizedInventoryTxnLine[];
};

// Stage 2 Normalized Sales, Invoice & Return DTOs
export type NormalizedSalesOrderLine = Required<SalesOrderLineDto>;

export type NormalizedSalesOrder = Required<Omit<SalesOrderDto, 'lines'>> & {
  lines: NormalizedSalesOrderLine[];
};

export type NormalizedSalesOrderSummary = Required<SalesOrderSummaryDto>;

export type NormalizedSalesPayment = Required<SalesPaymentDto>;

export type NormalizedCompletedSaleLine = Required<CompletedSaleLineDto>;

export type NormalizedCompleteSalesOrderResult = Required<
  Omit<CompleteSalesOrderResultDto, 'payment' | 'lines'>
> & {
  payment: NormalizedSalesPayment;
  lines: NormalizedCompletedSaleLine[];
};

export type NormalizedSalesInvoiceLine = Required<SalesInvoiceLineDto>;

export type NormalizedSalesInvoicePaymentSummary =
  Required<SalesInvoicePaymentSummaryDto>;

export type NormalizedSalesInvoiceRefundSummary =
  Required<SalesInvoiceRefundSummaryDto>;

export type NormalizedSalesInvoice = Required<
  Omit<SalesInvoiceDto, 'lines' | 'payments' | 'refunds'>
> & {
  lines: NormalizedSalesInvoiceLine[];
  payments: NormalizedSalesInvoicePaymentSummary[];
  refunds: NormalizedSalesInvoiceRefundSummary[];
};

export type NormalizedSalesInvoiceSummary = Required<SalesInvoiceSummaryDto>;

export type NormalizedSalesReturnLine = Required<SalesReturnLineDto>;

export type NormalizedSalesRefund = Required<SalesRefundDto>;
export type NormalizedSalesReturnRefund = NormalizedSalesRefund;

export type NormalizedSalesReturn = Required<
  Omit<SalesReturnDto, 'refund' | 'lines'>
> & {
  refund: NormalizedSalesRefund | null;
  lines: NormalizedSalesReturnLine[];
};

export type NormalizedSalesReturnSummary = Required<SalesReturnSummaryDto>;

export type NormalizedSalesReturnLineDetail =
  Required<SalesReturnLineDetailDto>;

export type NormalizedSalesReturnStockMovement =
  Required<SalesReturnStockMovementDto>;

export type NormalizedSalesReturnRefundSummary =
  Required<SalesReturnRefundSummaryDto>;

export type NormalizedSalesReturnDetail = Required<
  Omit<SalesReturnDetailDto, 'lines' | 'stock_movements' | 'refunds'>
> & {
  lines: NormalizedSalesReturnLineDetail[];
  stock_movements: NormalizedSalesReturnStockMovement[];
  refunds: NormalizedSalesReturnRefundSummary[];
};

export type NormalizedDashboardOverview = Required<DashboardOverviewDto>;
export type NormalizedEligibleReturnApprover =
  Required<EligibleReturnApproverDto>;
export type NormalizedSalesInvoicesSummary = Required<SalesInvoicesSummaryDto>;
export type NormalizedResolvedBarcode = Required<
  Omit<ResolvedBarcodeDto, 'product' | 'matched_batch'>
> & {
  product: NormalizedProduct | null;
  matched_batch: NormalizedInventoryBatch | null;
};
export type NormalizedActivateLocalNodeResult =
  Required<ActivateLocalNodeResponse>;
export type NormalizedReauthorizeLocalNodeResult =
  Required<ReauthorizeLocalNodeResponse>;
export type NormalizedLocalNodeStatus = Required<LocalNodeStatusDto>;
export type NormalizedLocalNodeSyncNowResult =
  Required<LocalNodeSyncNowResponse>;
export type NormalizedLocalNodeResetResult = Required<LocalNodeResetResponse>;

export type NormalizedSyncDocumentSummary = Required<SyncDocumentSummaryDto>;
export type NormalizedSyncConflictItem = Required<
  Omit<SyncConflictItemDto, 'document_summary'>
> & {
  document_summary: NormalizedSyncDocumentSummary;
};
export type NormalizedSyncDiscardOperationResponse =
  Required<SyncDiscardOperationResponse>;
export type NormalizedSyncParkOperationResponse =
  Required<SyncParkOperationResponse>;
export type NormalizedSyncConflictReconciliation =
  Required<SyncConflictReconciliationDto>;

// 6. Clean Stage 1 + Stage 2 ergonomic aliases for UI, stores, and feature modules
export type Role = UserRole;
export type RuntimeMode = ErpRuntimeMode;
export type UserPermission = PermissionScope;
export type CurrentUser = NormalizedCurrentUser;
export type TokenPair = NormalizedLoginResponse;
export type AuthCredentials = LoginRequest;
export type ApiError = NormalizedApiErrorEnvelope;

export type Organization = NormalizedOrganization;
export type Branch = NormalizedBranch;
export type EnrollmentToken = NormalizedEnrollmentToken;
export type RedeemEnrollment = NormalizedRedeemEnrollment;
export type Employee = NormalizedEmployee;
export type User = NormalizedUser;

export type ProductCategory = NormalizedProductCategory;
export type ProductUom = NormalizedProductUom;
export type Product = NormalizedProduct;
export type ReorderRule = NormalizedReorderRule;

export type InventoryLocation = NormalizedInventoryLocation;
export type InventoryBatch = NormalizedInventoryBatch;
export type StockBalance = NormalizedStockBalance;
export type InventorySummary = NormalizedInventorySummary;
export type InventoryTxnLine = NormalizedInventoryTxnLine;
export type InventoryTxn = NormalizedInventoryTxn;

export type SalesOrderLine = NormalizedSalesOrderLine;
export type SalesOrder = NormalizedSalesOrder;
export type SalesOrderSummary = NormalizedSalesOrderSummary;
export type SalesPayment = NormalizedSalesPayment;
export type CompletedSaleLine = NormalizedCompletedSaleLine;
export type CompleteSalesOrderResult = NormalizedCompleteSalesOrderResult;

export type SalesInvoiceLine = NormalizedSalesInvoiceLine;
export type SalesInvoicePaymentSummary = NormalizedSalesInvoicePaymentSummary;
export type SalesInvoiceRefundSummary = NormalizedSalesInvoiceRefundSummary;
export type SalesInvoice = NormalizedSalesInvoice;
export type SalesInvoiceSummary = NormalizedSalesInvoiceSummary;

export type SalesReturnLine = NormalizedSalesReturnLine;
export type SalesRefund = NormalizedSalesRefund;
export type SalesReturnRefund = NormalizedSalesReturnRefund;
export type SalesReturn = NormalizedSalesReturn;
export type SalesReturnSummary = NormalizedSalesReturnSummary;
export type SalesReturnLineDetail = NormalizedSalesReturnLineDetail;
export type SalesReturnStockMovement = NormalizedSalesReturnStockMovement;
export type SalesReturnRefundSummary = NormalizedSalesReturnRefundSummary;
export type SalesReturnDetail = NormalizedSalesReturnDetail;

export type DashboardOverview = NormalizedDashboardOverview;
export type EligibleReturnApprover = NormalizedEligibleReturnApprover;
export type SalesInvoicesSummary = NormalizedSalesInvoicesSummary;
export type ResolvedBarcode = NormalizedResolvedBarcode;
export type ActivateLocalNodeResult = NormalizedActivateLocalNodeResult;
export type ReauthorizeLocalNodeResult = NormalizedReauthorizeLocalNodeResult;
export type LocalNodeStatus = NormalizedLocalNodeStatus;
export type LocalNodeSyncNowResult = NormalizedLocalNodeSyncNowResult;
export type LocalNodeResetResult = NormalizedLocalNodeResetResult;

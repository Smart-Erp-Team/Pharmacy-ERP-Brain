# STRUCTURE.md

Single source of truth for where files go in the frontend.
Frontend only. Stack: Vite + React + TypeScript + react-router. No Next.js anywhere in the project (the backend is .NET).
Unless stated otherwise, every path below is relative to `src/`.
Note: Shared API contracts live at the repo root (`../../contracts/`) and are accessed via the `@contracts/*` alias.

## 1. Folder tree

```
src/
├── main.tsx
├── App.tsx                        QueryClientProvider + RouterProvider + session initialize (useAuthStore)
├── styles/
│   └── main.css                   the Tailwind entry (Tailwind v4) + the DESIGN.md tokens as @theme
│
├── routes/                        routing
│   ├── index.ts                   route helper exports
│   ├── lazyPages.ts               lazy-loaded route page definitions
│   ├── router.tsx                 ALL routes are defined here
│   ├── paths.ts                   path constants, aliases & redirect resolver
│   ├── RootEntryRoute.tsx         runtime-aware `/` entry (public LandingPage, BranchLocal boot, or persistent AppShell)
│   ├── LocalNodeBootGuard.tsx     redirects unenrolled BranchLocal sessions to /activate-branch
│   ├── ProtectedRoute.tsx
│   ├── PublicOnlyRoute.tsx        sends an already-authenticated user away from /login
│   ├── RoleGate.tsx               role gate → renders the 403 screen
│   ├── RuntimeGate.tsx            runtime gate (Cloud / BranchLocal) → renders the 403 screen
│   ├── ScopeGate.tsx              permission scope gate → renders the 403 screen
│   ├── SessionLoading.tsx         session initialization loading view
│   ├── SessionRecovery.tsx        session initialization error recovery view
│   └── StageGate.tsx              Stage 2 `/canonical/capabilities` gate → renders `StageStatusPage` (not 403) when `stage < minStage`
│
├── layouts/                       the application shell
│   ├── AppShell.tsx               sidebar + topbar + <Outlet />
│   ├── Sidebar.tsx                fixed dark navigation rail (`SidebarNavGroup` + `SidebarFooter`)
│   ├── SidebarNavGroup.tsx        sidebar navigation group & active item renderer
│   ├── SidebarFooter.tsx          sidebar bottom account card, Change password & Logout controls
│   ├── Topbar.tsx                 56px (`h-14`) utility bar: calm section breadcrumb & workspace context
│   ├── RouteTitle.tsx             route-driven document title sync
│   ├── BranchContextControl.tsx   active-branch selector/badge in topbar
│   ├── NodeRuntimeControl.tsx     active node badge, pending sync count, Sync Now, Terminal Settings, Cloud Retry Sync Conflict & node switcher
│   ├── CloudRetrySyncAction.tsx   Cloud-only topbar trigger & lifecycle wrapper for `RetrySyncConflictModal`
│   ├── NodeStatusBadges.tsx       compact runtime/sync status badges for the topbar
│   ├── RetrySyncConflictModal.tsx Cloud-only Org Admin `POST /sync/operations/{operationId}/retry` modal
│   ├── SyncAdminPanel.tsx         shared Sync Issues & Reviews panel (modal + Audit page)
│   ├── useSyncAdminState.ts       shared controlled state hook for Sync Issues & Reviews
│   ├── RetrySyncOutcomeAlert.tsx  inline `SyncOperationResultDto` outcome badge/details alert
│   ├── TerminalSettings.tsx       BranchLocal unlink/reset & sync settings dialog
│   ├── terminalMessages.ts        BranchLocal reset summary/error formatting helpers
│   └── navItems.ts                the navigation model + the role/scope/runtime rules
│
├── features/                      one folder per domain module
│   ├── landing/                   public Cloud landing page, step-by-step onboarding guide & real screenshot tour
│   │   ├── data/landingContent.ts static landing copy, onboarding tracks, tour metadata & ES-imported `.webp` screenshots
│   │   ├── components/            `LandingNavbar`, `LandingMobileNav`, `LandingSignInLink`, `LandingHeroSection`, `LandingArchitecturePreviewCard`, `LandingGettingStartedSection`, `LandingModuleShowcaseSection`, `LandingScreenshotLightbox`, `LandingCapabilitiesSection`, `LandingAiReadinessBanner`, `LandingArchitectureSection`, `LandingRuntimeComparisonGrid`, `LandingClosingCtaBand`, `LandingOnboardingModal`, `LandingFooter`
│   │   └── pages/LandingPage.tsx
│   ├── auth/                      login, self-service change password, token refresh lifecycle, user context & branch selection
│   │   ├── pages/LoginPage.tsx, ChangePasswordPage.tsx
│   │   ├── components/LoginForm.tsx, LoginNodeSwitcher.tsx, LoginBrandPanel.tsx, ChangePasswordForm.tsx, ChangePasswordPolicyCard.tsx
│   │   ├── hooks/useLoginForm.ts, useChangePassword.ts
│   │   ├── schemas/loginSchema.ts, changePasswordSchema.ts
│   │   └── api/authService.ts
│   ├── dashboard/                 Phase 5: live workspace overview KPIs, stock-alert deep links & BranchLocal sync
│   │   ├── api/dashboardApi.ts
│   │   ├── hooks/                 `dashboardKeys.ts`, `useDashboardOverview.ts`, `useDashboardPageState.ts` (+ `useDashboardOverview.test.tsx`)
│   │   ├── components/            `dashboardFormatters.ts`, `DashboardKpiTile.tsx`, `DashboardAlertsHeroCard.tsx`, `DashboardLoadingSkeleton.tsx`, `DashboardNeedsAttentionStrip.tsx`, `DashboardQuickActions.tsx`, `DashboardSalesSection.tsx`, `DashboardStockAlertsSection.tsx`, `DashboardOperationsSection.tsx`, `TrialQuickStartCard.tsx`
│   │   └── pages/                 `DashboardPage.tsx` (+ `DashboardPage.test.tsx`)
│   ├── branches/                  Stage 1 + Phase 2: branch directory, Cloud enrollment & BranchLocal activation
│   │   ├── index.ts               public read-only barrel (`useBranchesQuery`, `useAllBranchesQuery`)
│   │   ├── api/branchesApi.ts
│   │   ├── hooks/                 `branchesKeys.ts`, `useBranches.ts`, `useBranchesPageState.ts`, `useBranchForm.ts`, `useActivateBranchState.ts`, `useActivateLocalNodeForm.ts`, `useReauthorizeLocalNodeForm.ts`
│   │   ├── schemas/               `branchSchema.ts`, `branchErrorMapper.ts`, `activateLocalNodeSchema.ts`
│   │   ├── components/            `BranchesFilterBar`, `BranchesTable`, `BranchesTableSkeleton`, `BranchesTableEmptyState`, `BranchTableRow`, `BranchFormFields`, `BranchFormModal`, `EnrollmentTokenDisplay`, `EnrollmentTokenModal`, `BranchEnrollmentForm`, `BranchEnrollmentSuccessView`, `ActivateSetupSteps`, `ActivateLocalNodeForm`, `ActivateLocalNodeSuccessCard`, `ActivateLocalNodeEnrolledCard`, `ActivateLocalNodeReauthorizeCard`, `ActivateLocalNodeReauthorizeSummary`, `ActivateLocalNodeSwitcher`, `ActivateLocalNodeCloudPrompt`, `ActivateLocalNodeStatusFallback`
│   │   ├── pages/BranchesPage.tsx
│   │   ├── pages/BranchEnrollmentPage.tsx
│   │   └── pages/ActivateBranchPage.tsx
│   ├── employees/                 Stage 1: employee register
│   │   ├── index.ts               public read-only barrel (`useEmployeesQuery`, `useAllEmployeesQuery`, `EmployeeDto`)
│   │   ├── api/employeesApi.ts
│   │   ├── hooks/                 `employeesKeys.ts`, `useEmployees.ts`, `useEmployeeForm.ts`, `useEmployeesPageState.ts`
│   │   ├── schemas/               `employeeSchema.ts`, `employeeErrorMapper.ts`
│   │   ├── components/            `EmployeesFilterBar`, `EmployeesTable`, `EmployeesTableSkeleton`, `EmployeesTableEmptyState`, `EmployeeTableRow`, `EmployeeRowActionsCell`, `EmployeesPageModals`, `EmployeeFormFields`, `EmployeeFormStatusSection`, `EmployeeFormModal`, `EmployeeDeactivateConfirmModal`
│   │   └── pages/EmployeesPage.tsx
│   ├── users/                     Stage 1: user accounts, roles, branch scope, unified Team & Branches + 2-step staff wizard
│   │   ├── api/usersApi.ts
│   │   ├── hooks/                 `usersKeys.ts`, `useUsers.ts`, `useUsersPageState.ts`, `userEditHelpers.ts`, `useAddStaffWizard.ts`, `useAddStaffProfileStep.ts`, `useCreateUserForm.ts`, `useEditUserForm.ts`
│   │   ├── schemas/               `userSchema.ts`, `userErrorMapper.ts`, `staffWizardSchema.ts`
│   │   ├── components/            `UsersFilterBar`, `UsersTable`, `UsersTableSkeleton`, `UsersTableEmptyState`, `UsersPageFooter`, `UserTableRow`, `BranchAccessSelector`, `UserFormFields`, `UserDirectoryAlerts`, `UserFormModalShell`, `CreateUserIdentityFields`, `CreateUserFormModal`, `EditUserIdentityFields`, `EditUserStatusField`, `EditUserFormFields`, `EditUserFormModal`, `UserFormModal`, `ResetPasswordModal`, `RevokeSessionsModal`, `AddStaffWizardModal`, `AddStaffStepIndicator`, `AddStaffProfileStep`, `AddStaffAddressSection`, `AddStaffLoginStep`, `AddStaffScopeFields`, `AddStaffPasswordField`
│   │   └── pages/                 `UsersPage.tsx`, `TeamAndBranchesPage.tsx`
│   ├── audit/                     Cloud-only Audit & Settings power room
│   │   ├── components/            `SyncAuditTabPanel.tsx`
│   │   └── pages/                 `AuditAndSettingsPage.tsx`
│   ├── errors/                    403, 404, stage-status and route error recovery screens
│   │   └── pages/ForbiddenPage.tsx, NotFoundPage.tsx, RouteErrorPage.tsx, StageStatusPage.tsx
│   ├── sales/                     Stage 2: POS cashier checkout, invoices, sales returns & refunds
│   │   ├── api/                   `salesOrdersApi.ts`, `salesInvoicesApi.ts`, `salesReturnsApi.ts`
│   │   ├── hooks/                 `salesKeys.ts`, `useSalesOrders.ts`, `useSalesInvoices.ts`, `useSalesReturns.ts`, `useSalesInvoicesFilters.ts`, `useSalesReturnsHistoryFilters.ts`, `useSalesReturnsHistoryList.ts`, `useSalesReturnSubmission.ts`, `usePosCartSubmit.ts`, `usePosStagingQueue.ts`, `usePosBarcodeLookup.ts`, `useCatalogPickerController.ts`, `useSalesBranches.ts`, `useSalesBusinessDate.ts`, `useCashCheckoutForm.ts`, `useCreateSalesReturnController.ts`, `useOrdersHistoryPanel.ts`, `usePosKeyShortcut.ts`, `useQuickPosWorkspace.ts`, `useSalesHubNavigation.ts`, `useSalesInvoiceDetail.ts`, `useSalesOrderDetail.ts`, `useSettleRefundModal.ts`
│   │   ├── schemas/               `salesOrderSchema.ts`, `salesOrderErrorMapper.ts`, `salesReturnSchema.ts`, `salesReturnErrorMapper.ts`, `settleRefundSchema.ts`, `checkoutSchema.ts`, `checkoutErrorMapper.ts`
│   │   ├── components/
│   │   │   ├── SalesPrintButton.tsx, `PosKeyHint.tsx`, `SalesDateRangeInputs.tsx`, `ThermalReceiptBarcode.tsx`, `ThermalReceiptLayout.tsx`, `thermalReceiptBuilders.ts`
│   │   │   ├── orders/            `CatalogProductPicker.tsx`, `PosStagingQueue.tsx` (+ `PosStagingQueue.test.tsx`), `PosStagingQueueRow.tsx`, `PosStagingRowStockStatus.tsx`, `CatalogPickerCard.tsx`, `CatalogProductList.tsx`, `PosCartPanel.tsx`, `PosCartFormCard.tsx`, `PosCartLinesTable.tsx`, `PosCartLineRow.tsx`, `PosCartSummaryFooter.tsx`, `posCartTotals.ts`, `QuickPosWorkspace.tsx`, `QuickPosCatalogPane.tsx`, `QuickPosCartPane.tsx`, `QuickPosTotalsBox.tsx`, `OrderLinesEditor.tsx`, `OrdersHistoryPanel.tsx`, `SalesHubHeldTab.tsx`, `SalesHubHeldTable.tsx`, `CancelOrderModal.tsx`, detail/state cards
│   │   │   ├── invoices/          `salesDatePresets.ts`, `SalesDatePresetBar.tsx`, `SalesInvoicesSummaryBar.tsx`, `InvoicesFilterBar.tsx`, `SalesInvoicesHeader.tsx`, `SalesHubCompletedTab.tsx`, `SalesInvoicesTable.tsx`, `SalesInvoicesTableHeader.tsx`, `salesInvoiceColumns.ts`, `SalesInvoiceTableRow.tsx`, `invoiceFilters.ts`, `invoiceFormatters.ts`, detail cards
│   │   │   ├── returns/           `CreateSalesReturnForm.tsx` (+ `CreateSalesReturnForm.test.tsx`), `CreateSalesReturnSection.tsx`, `ReturnEstimatedRefundBar.tsx`, `ReturnFormMetadataFields.tsx`, `EligibleApproverSelect.tsx`, `ApproverComboboxField.tsx`, `ApproverOptionsList.tsx`, `ReturnInvoicePicker.tsx`, `ReturnInvoicePickerEmpty.tsx`, `ReturnInvoicePickerTable.tsx`, `ReturnInvoicePickerRow.tsx`, `SalesReturnLinesFieldList.tsx`, `SalesReturnLineRow.tsx`, `ReturnLineControlsGrid.tsx`, `SalesReturnsSummaryBar.tsx`, `SettleRefundModal.tsx` (+ `SettleRefundModal.test.tsx`), `SalesReturnsFilterBar.tsx`, `SalesReturnsHistoryCard.tsx`, `SalesReturnsTable.tsx`, `SalesReturnTableRow.tsx`, `SalesReturnHeaderCard.tsx`, `SalesReturnRefundsCard.tsx`, `SalesReturnLinesTable.tsx`, `SalesReturnStockMovementsCard.tsx`, `PendingSalesReturn.tsx`, `ReturnInvoiceContextBar.tsx`, `returnDisplay.ts`
│   │   │   └── checkout/          `CashCheckoutModal.tsx`, `QuickCashButtons.tsx`, `CheckoutChangePreviewBox.tsx`, `CheckoutFormBody.tsx`, `CheckoutNoteFields.tsx`, `CheckoutModalFooter.tsx`, `CheckoutPendingAttemptBanner.tsx`, `CheckoutReceiptView.tsx`, `CheckoutTotalsSummary.tsx`, `OrderCheckoutSection.tsx`, `OrderCheckoutWorkspace.tsx`, `OrderOutOfStockAlert.tsx`
│   │   └── pages/                 `SalesHubPage.tsx`, `SalesOrdersPage.tsx`, `SalesOrderDetailPage.tsx`, `SalesInvoicesPage.tsx`, `SalesInvoiceDetailPage.tsx`, `SalesReturnsPage.tsx`, `SalesReturnDetailPage.tsx`
│   ├── purchasing/                (planned) Stage 3: suppliers, purchase orders, one-step receiving, payments & vendor returns
│   ├── products/                  Stage 1 + Phase 6: catalog, categories, pricing, GS1 barcode resolution, UOMs, reorder rules
│   │   ├── index.ts               public read-only barrel (`useProductCategoriesQuery`, `useAllProductCategoriesQuery`, `useProductsQuery`, `useAllProductsQuery`, `useProductQuery`, `useProductUomsQuery`, `useReorderRuleQuery`, `useResolveBarcodeQuery`, `useResolveBarcodeLookup`)
│   │   ├── api/catalogApi.ts
│   │   ├── hooks/                 `productsKeys.ts`, `useCatalogQueries.ts`, `useCatalogMutations.ts`, `useCategoryForm.ts`, `useProductForms.ts`, `useProductBarcodeField.ts`, `useProductsPageState.ts`, `useProductUomsTab.ts`, `useProductUomForm.ts`, `useReorderRuleForm.ts`
│   │   ├── schemas/               `catalogDecimalUtils.ts`, `categorySchema.ts`, `productSchema.ts`, `uomReorderSchema.ts`, `catalogErrorMapper.ts`
│   │   ├── components/            `ProductsCatalogView`, `ProductsFilterBar`, `ProductsTable`, `ProductsTableEmptyState`, `ProductTableRow`, `CategoryTreePanel`, `CategoryTreeListSection`, `CategoryTreeNode`, `CategoryFormModal`, `CreateProductModal`, `CreateProductFormFields`, `ProductBarcodeField`, `ProductBaseUomFields`, `ProductSubUnitsFields`, `EditProductModal`, `EditProductFormFields`, `ProductDetailsView`, `ProductDetailsHeader`, `ProductInfoTab`, `productInfoSections`, `ProductUomsTab`, `ProductUomTableRow`, `ProductUomFormModal`, `ProductUomFormBody`, `ProductUomFormFields`, `BranchReorderTab`, `BranchStockSummaryPill`, `ReorderRuleForm`, `ProductForecastTab`
│   │   └── pages/ProductsPage.tsx
│   ├── inventory/                 Stage 1 + Phase 6: inventory ledger, batch tracking (FEFO), balances, locations, GS1 barcode adjustments
│   │   ├── api/inventoryApi.ts
│   │   ├── hooks/                 `inventoryKeys.ts`, `useInventoryQueries.ts`, `useInventoryMutations.ts`, `useInventoryBranchState.ts`, `useInventoryBranchSelector.ts`, `useStockOverviewData.ts`, `useStockBalancesState.ts`, `useBatchAuditState.ts`, `useStorageLocationsState.ts`, `useAdjustmentForm.ts`, `useAdjustmentLineState.ts`, `useAdjustmentExistingLots.ts`, `adjustmentLotHelpers.ts`, `useLedgerHistoryState.ts`
│   │   ├── schemas/               `inventoryLocationSchema.ts`, `inventoryAdjustmentSchema.ts`, `inventoryErrorMapper.ts`
│   │   ├── components/            `InventoryBranchBar`, `InventoryBranchWorkspace`, `InventoryTabLoadingState`, `StockOverviewTab`, `StockOverviewKpiCards`, `StockOverviewMetaStrips`, `StockAlertSummaryBar`, `StockBalancesTab`, `StockBalancesFilterBar`, `StockBalanceProductRow`, `StockBalanceBatchTable`, `StockBalanceBranchTotals`, `BatchAuditTab`, `BatchAuditFilterBar`, `BatchAuditTableSection`, `BatchAuditTableRow`, `StorageLocationsTab`, `StorageLocationsTableSection`, `LocationTableRow`, `LocationFormFields`, `LocationFormModal`, `StockAdjustmentsTab`, `AdjustmentTaskSelector`, `AdjustmentTaskSubControls`, `AdjustmentLinesSection`, `CloudAdjustmentsBanner`, `AdjustmentBarcodeScanBar`, `AdjustmentFormHeader`, `AdjustmentReasonField`, `AdjustmentLineRow`, `AdjustmentLineFieldGrid`, `AdjustmentExistingLotPicker`, `LedgerHistoryTab`, `LedgerHistoryFilterBar`, `LedgerHistoryTableSection`, `LedgerTxnTableRow`, `LedgerTxnDetailModal`, `LedgerTxnMetaSummary`
│   │   └── pages/InventoryPage.tsx
│   └── ai/                        Cloud-only Brain AI UI components & `/ai` hub (alerts, approvals, forecasts, job health — imports only from `components`, `hooks`, `lib`, `stores`, `types`, and `features/branches`)
│       ├── index.ts               public barrel (`ReorderProposalModal`, `DashboardAiInsightsSection`, `AiInsightRowCard`, `AiStockRiskStrip`, `AiAuditTabPanel`)
│       ├── hooks/                 `useAiAuditTab.ts`, `useAiInsightsPage.ts`, `useAiForecastExplorer.ts`, `useDashboardAiInsights.ts`, `useReorderProposalModal.ts`
│       ├── components/            `ReorderProposalModal.tsx`, `ProposalDiffTable.tsx`, `proposalDiffHelpers.ts`, `ProposalOutcomeBanner.tsx`, `AiInsightRowCard.tsx`, `DashboardAiHeader.tsx`, `DashboardAiInsightsSection.tsx`, `AiStockRiskStrip.tsx`, `AiAuditTabPanel.tsx`, `AiSummaryMetricsStrip.tsx`, `AiPageStatusBadges.tsx`, `AiListToolbar.tsx`, `AiBranchSelect.tsx`, `AiProposalsReviewPanel.tsx`, `AiInsightsListPanel.tsx`, `AiDemandForecastExplorer.tsx`, `AiForecastMedicinePicker.tsx`, `AiSystemHealthCard.tsx`
│       └── pages/                 `AiInsightsPage.tsx`
│
├── components/                    shared across features
│   ├── ui/                        design system primitives (DESIGN.md): Button, `buttonStyles.ts`, Input, `InputTrailingControls.tsx`, Textarea,
│   │                              Select, Toggle, Card, Badge, Alert, ErrorAlert, Table, `TableToolbar.tsx`, `TableCardFooter.tsx`, Tabs, Modal, `modalFocus.ts`, Pagination,
│   │                              PageHeading, EmptyState, Skeleton, StatusFilterControl, StatusConfirmModal, UpdatingSurface, AddressFields, ClearFiltersButton, CopyButton, ForgeErpLogo, ToastHost, AppErrorBoundary
│   └── ai/                        live: `InsightCard.tsx`, `ForecastChart.tsx`, `ForecastChartCanvas.tsx`, `ForecastChartHeader.tsx`, `ForecastChartLegend.tsx`, `ForecastChartTooltip.tsx`, `forecastChartTheme.ts`, `forecastChartUtils.ts`, `ForecastQualityNotice.tsx` (planned: AssistantChatPanel, ApprovalModal)
│
├── lib/
│   ├── barcode/
│   │   └── gs1Parser.ts                    client-side GS1 DataMatrix / GTIN-14 / EAN-13 parser & search/catalog normalizers (+ `gs1Parser.test.ts`)
│   ├── toast.ts                            shared notifications, stable IDs and support reference copy action
│   ├── dateUtils.ts                        local/UTC calendar date helpers & cached `formatUtcTimestamp`
│   ├── formatCurrencyAmount.ts             cached currency, numeric, quantity & `formatBranchLabel` formatters
│   ├── formatters/
│   │   ├── enumLabels.ts                   humanized enum/reason labels (`getEnumLabelMeta`, `humanizeEnumCode`) & unified payment/refund badge variants
│   │   ├── brainLabels.ts                  plain-language Brain severity, insight, quality flag, proposal status, job, and relative expiry formatters
│   │   └── reorderUnitMath.ts              shared pure `formatReorderEquivalent` base-to-pack formatter (re-exported by `features/products/schemas/productUnitMath.ts`)
│   ├── api/
│   │   ├── client.ts                        the single ERP Axios instance, interceptors, `toInvalidResponseError`, `normalizeContractResponse`, and shared Cloud refresh exports
│   │   ├── brainSchemas.ts                  strict Zod v4 schemas & inferred types for all 9 live Brain endpoints
│   │   ├── brainClient.ts                   dedicated Cloud-only Brain Axios instance (`/brain/api/v1/brain`), BranchLocal guard, HTML guard, sanitized `BrainClientError`
│   │   ├── brainErrorFormatting.ts          standalone Brain error & `ActionResult` plain-language formatter (`supportRef` on 5xx only)
│   │   ├── brainApi.ts                      pure typed functions for all 9 live Brain endpoints
│   │   ├── catalogLookup.ts                 read-only ERP product & reorder-rule lookup hooks sharing `['products', ...]` cache keys (keeps `features/ai` acyclic)
│   │   ├── useBrain.ts                      quadruple-locked Cloud-only Brain TanStack Query/Mutation hooks & `useBrainAccess`
│   │   ├── errorFormatting.ts               API message formatting and HTTP 5xx support references
│   │   ├── idempotency.ts                   the Idempotency-Key generator, attempt-key tracking, and mutation rules
│   │   ├── normalizers.ts                   runtime contract normalizers (auth, common, errors) and enum predicates (never imports `client.ts`)
│   │   ├── identityNormalizers.ts           Stage 1 identity & branch enrollment runtime contract normalizers
│   │   ├── catalogInventoryNormalizers.ts   Stage 1 catalog & inventory runtime contract normalizers
│   │   ├── inventorySummary.ts              shared read-only `getInventorySummary` & `useInventorySummaryLookup` (imported by `inventory`, `sales`, `products`)
│   │   ├── salesNormalizers.ts              Stage 2 sales, invoices & returns runtime contract normalizers
│   │   ├── salesDateRange.ts                sales UTC/org-timezone date-range helpers with cached `Intl.DateTimeFormat`
│   │   ├── localNodeApi.ts                  Phase 2 BranchLocal status, activate, sync-now, reset & Cloud sync retry API functions
│   │   ├── localNodeNormalizers.ts          Phase 2 BranchLocal & `SyncOperationResultDto` runtime contract normalizers
│   │   ├── dashboardApi.ts                  Phase 5 live dashboard overview API client
│   │   ├── dashboardNormalizers.ts          Phase 5 live dashboard overview runtime contract normalizers (+ `dashboardNormalizers.test.ts`)
│   │   ├── useLocalNode.ts                  Phase 2 BranchLocal & Cloud sync retry TanStack Query hooks & `localNodeKeys`
│   │   ├── posSessionStorage.ts             dedicated `sessionStorage` module owning non-token POS cart & owner-scoped pending `Idempotency-Key` attempts; auth tokens remain exclusively in `lib/auth/tokenStorage.ts`
│   │   └── pagination.ts                    PagedResult<T> page/page_size validator and page-draining helper
│   ├── brainCache.ts              shared Brain query key factory (`brainKeys`), `BRAIN_CACHE_ROOT`, `PRODUCTS_REORDER_RULES_KEY`, and `invalidateAfterProposalDecision`
│   ├── dashboardCache.ts          shared dashboard overview cache-invalidation keys/helper imported by `dashboard` and `sales`
│   ├── inventoryCache.ts          shared inventory/batch/barcode cache keys & `invalidateInventoryMutationQueries` (Stage 2 + Stage 3 ready)
│   ├── uomSelection.ts            Phase 6 smart default sellable/stock UOM selection helpers (`pickDefaultSellableUom`, `pickDefaultStockUom`, + `uomSelection.test.ts`)
│   ├── usersCache.ts              shared user-account cache-invalidation keys/helper imported by `employees`
│   ├── queryClient.ts             the single QueryClient and its defaults
│   ├── schemas/
│   │   └── addressSchema.ts       shared 6-field AddressDto Zod schema and DTO normalizers
│   └── auth/
│       ├── tokenStorage.ts        the only file that touches browser storage
│       ├── permissions.ts         role/scope map, runtime gating, branch gating
│       ├── capabilities.ts        `/canonical/capabilities` fetcher + TanStack Query hook (`useCapabilitiesQuery`)
│       └── sessionEvents.ts       the session-end registry (transport → app shell)
│
├── test/                          shared tests + Phase 0 fixture conformance
│   ├── contract-fixtures.test.ts  Phase 0 fixture conformance test (tests @contracts/fixtures)
│   ├── brain-contract-fixtures.test.ts  Live Brain contract fixture conformance test (tests @contracts/ai-output/fixtures)
│   ├── authService.test.ts, authStore.test.ts
│   ├── routingGuards.test.tsx, runtimeGate.test.tsx, scopeGate.test.tsx, appRouter.test.tsx
│   ├── permissions.test.ts, idempotency.test.ts, queryClient.test.ts, apiClientRefresh.test.ts
│   └── renderWithProviders.tsx    shared render helper (QueryClientProvider + Router + MSW)
│
├── mocks/                         MSW for dev and tests
│   ├── handlers.ts                the shared mock handlers
│   ├── brainHandlers.ts           Live Brain MSW request handlers for all 9 `/brain/api/v1/brain/*` endpoints + `resetMockBrainState`
│   ├── branchHandlers.ts          Stage 1 mock handlers for branches & enrollment
│   ├── employeeHandlers.ts        Stage 1 mock handlers for employees
│   ├── userHandlers.ts            Stage 1 mock handlers for user accounts & security actions
│   ├── productHandlers.ts         Stage 1 Slice 3 + Phase 6 mock handlers for categories, products, UOMs, reorder rules & GS1 barcode resolution (+ `productHandlers.test.ts`)
│   ├── inventoryHandlers.ts       Stage 1 Slice 4 mock handlers for locations, batches, balances, ledger & adjustments
│   ├── salesSeed.ts               Stage 2 POS seeded catalog, orders, invoices & returns dataset
│   ├── salesHandlers.ts           Stage 2 POS MSW request handlers (11 endpoints + BranchLocal/Cloud gating)
│   ├── localNodeHandlers.ts       Phase 2 BranchLocal MSW request handlers (`status`, `activate`, `sync-now`, `reset`)
│   ├── dashboardHandlers.ts       Phase 5 live dashboard overview MSW request handler (`GET /dashboard/overview`, + `dashboardHandlers.test.ts`)
│   ├── browserDevSeed.ts          extended browser-dev-only MSW seed dataset loaded by browser.ts during `npm run dev`
│   └── browser.ts                 the dev worker started in main.tsx
│
├── hooks/                         generic custom hooks, shared by several features
│   ├── useAuth.ts                 the session entry point (roles, scopes, runtime, branch, auth actions)
│   ├── useBarcodeScanner.ts       Phase 6 global HID/wedge barcode scanner keystroke burst hook (+ `useBarcodeScanner.test.ts`)
│   ├── useDebouncedValue.ts       shared generic debounce hook (default 300ms, instant empty clear)
│   ├── useDelayedLoading.ts       shared delayed-loading hook (default 150ms) to suppress fast loading flashes
│   ├── useDocumentTitle.ts        document title helper hook
│   ├── useOnlineStatus.ts         browser online/offline status hook
│   └── useSearchShortcut.ts       `/` keyboard shortcut hook for focusing search fields
│
├── stores/                        Zustand
│   ├── authStore.ts               authenticated user session, active node (`activeNode`/`switchNode`), active branch & logout cleanup
│   └── cartStore.ts               Stage 2 POS cart (scoped to user + branch via posSessionStorage)
│
├── types/
│   ├── generated/                 mirrors the repo-root contracts (read-only)
│   │   ├── api-paths.ts           openapi-typescript output (`npm run codegen:paths`)
│   │   ├── auth.ts, canonical.ts, catalog.ts, common.ts, identity.ts
│   │   ├── inventory.ts, index.ts
│   │   ├── sales.ts, purchasing.ts   deferred empty placeholders for Stage 2 / Stage 3
│   │   └── tsconfig.json
│   ├── api.ts                     short aliases of generated contract types
│   └── ui.ts                      frontend-only types
│
└── assets/
    └── landing/                   6 bundled 1280×800 `.webp` screenshots captured via `scripts/capture-landing-screenshots.mjs` (`dashboard-overview`, `branch-activation`, `products-catalog`, `inventory-fefo`, `pos-checkout`, `sales-returns`)
```

Anything marked **(planned)** does not exist yet — do not assume the file is there, and create it only when you have the code for it.
Create subfolders only when you have a file to put in them. No empty folders.

**Regenerating the API types:** run `npm run codegen:paths` (writes `types/generated/api-paths.ts` from `../../contracts/openapi.erp.yaml`) **and then `npm run format`** — the generator emits its own formatting, and Prettier is what keeps the committed file stable. Skip the format step and the diff will be full of noise.
`types/generated/` is never hand-edited; if a shape is wrong, fix the contract and regenerate (skill `contracts-types`).

Playwright E2E lives outside `src/`: `tests/e2e/` at the app root (`apps/erp-frontend/tests/e2e/`).

## 2. Where each kind of file goes

| What                                                             | Where                                                                                                                                                                                                                              |
| ---------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| A screen                                                         | `features/<feature>/pages/<Name>Page.tsx`                                                                                                                                                                                          |
| A component used by one feature                                  | `features/<feature>/components/`                                                                                                                                                                                                   |
| A component used by several features                             | A generic building block → `components/ui/` (follow `DESIGN.md`); otherwise ask the developer (see section 5)                                                                                                                      |
| A generic building block                                         | `components/ui/` (design system — follow `DESIGN.md`, skill `design-system`)                                                                                                                                                       |
| An AI surface component                                          | `components/ai/` (follow `DESIGN.md`, skill `design-system`)                                                                                                                                                                       |
| A query or mutation hook and its query keys                      | `features/<feature>/hooks/`                                                                                                                                                                                                        |
| A hook used by one feature only                                  | `features/<feature>/hooks/`                                                                                                                                                                                                        |
| An API function                                                  | `features/<feature>/api/<feature>Api.ts`                                                                                                                                                                                           |
| A Zod validation schema                                          | `features/<feature>/schemas/<name>Schema.ts`                                                                                                                                                                                       |
| Application notifications                                        | `lib/toast.ts` for callers and `components/ui/ToastHost.tsx` for the single mounted host                                                                                                                                           |
| User-facing API errors and support references                    | `lib/api/errorFormatting.ts` for messages and reference rules. Keep field mappings in feature schemas.                                                                                                                             |
| Render and routing failures                                      | `components/ui/AppErrorBoundary.tsx` outside the router and `features/errors/pages/RouteErrorPage.tsx` on the root route                                                                                                           |
| The Axios instance                                               | `lib/api/client.ts`                                                                                                                                                                                                                |
| The `Idempotency-Key` helper                                     | `lib/api/idempotency.ts`                                                                                                                                                                                                           |
| POS unsaved cart & pending idempotency attempt storage           | `lib/api/posSessionStorage.ts` (dedicated `sessionStorage` module; auth tokens remain exclusively in `lib/auth/tokenStorage.ts`)                                                                                                   |
| Runtime contract normalizers & pagination helpers                | `lib/api/normalizers.ts`, `lib/api/identityNormalizers.ts`, `lib/api/catalogInventoryNormalizers.ts`, `lib/api/salesNormalizers.ts`, `lib/api/localNodeNormalizers.ts`, `lib/api/dashboardNormalizers.ts`, `lib/api/pagination.ts` |
| Shared dashboard overview cache-invalidation keys/helper         | `lib/dashboardCache.ts` (shared by `dashboard` and `sales`)                                                                                                                                                                        |
| Shared inventory cache-invalidation keys/helper                  | `lib/inventoryCache.ts` (shared by `inventory` and `sales`)                                                                                                                                                                        |
| Shared smart default UOM selection helpers                       | `lib/uomSelection.ts` (+ `uomSelection.test.ts`, shared by `sales` and `inventory`)                                                                                                                                                |
| Shared user-account cache-invalidation keys/helper               | `lib/usersCache.ts` (shared by `employees` and `users`)                                                                                                                                                                            |
| The QueryClient                                                  | `lib/queryClient.ts`                                                                                                                                                                                                               |
| Token storage, permissions, and stage capabilities               | `lib/auth/`                                                                                                                                                                                                                        |
| The session-end registry (transport → app shell)                 | `lib/auth/sessionEvents.ts`                                                                                                                                                                                                        |
| `useAuth`                                                        | `hooks/useAuth.ts`                                                                                                                                                                                                                 |
| A generic custom hook (shared by several features, no API calls) | `hooks/use<Name>.ts` (e.g. `useBarcodeScanner.ts`, `useDebouncedValue.ts`, `useDelayedLoading.ts`)                                                                                                                                 |
| A Zustand store                                                  | `stores/<name>Store.ts`                                                                                                                                                                                                            |
| A route, a protected route, a path constant                      | `routes/`                                                                                                                                                                                                                          |
| A route guard (role, runtime, scope, or stage)                   | `routes/RoleGate.tsx`, `routes/RuntimeGate.tsx`, `routes/ScopeGate.tsx`, `routes/StageGate.tsx`                                                                                                                                    |
| The 403 and 404 screens                                          | `features/errors/pages/ForbiddenPage.tsx`, `NotFoundPage.tsx`                                                                                                                                                                      |
| A layout                                                         | `layouts/`                                                                                                                                                                                                                         |
| A frontend-only type                                             | `types/ui.ts`, or next to the component that uses it                                                                                                                                                                               |
| Contracts & OpenAPI spec (read-only; frontend slice = ask first) | `../../contracts/` at repo root (accessed in app via `@contracts/*` alias)                                                                                                                                                         |
| Generated API domain types (read-only)                           | `types/generated/` (mirroring repo-root contracts/schemas)                                                                                                                                                                         |
| Generated path/operation types (read-only)                       | `types/generated/api-paths.ts` — regenerate with `npm run codegen:paths`, then `npm run format`                                                                                                                                    |
| A component or hook unit test                                    | Next to the file it tests: `Name.test.tsx`                                                                                                                                                                                         |
| Shared test harness (custom render helper)                       | `src/test/renderWithProviders.tsx` (exists — wraps QueryClientProvider + Router)                                                                                                                                                   |
| Shared mock handlers (MSW)                                       | `src/mocks/handlers.ts`, `src/mocks/browser.ts`                                                                                                                                                                                    |
| A Playwright E2E test                                            | `tests/e2e/` inside the frontend app: `apps/erp-frontend/tests/e2e/`                                                                                                                                                               |

**Hooks:** a hook used by one feature stays inside that feature's `hooks/` folder. `hooks/` at the top level is only for generic hooks shared by several features (`useAuth`, `useDebounce`, `useMediaQuery`...). Hooks in `hooks/` never call the API and never hold server data.

Each AI page lives in `features/ai/pages/`. The routes are plain react-router routes (for example `/insights`, `/assistant`, `/approvals`), registered in `routes/router.tsx`. There are no route groups.

## 3. Ownership map

The frontend team owns `apps/erp-frontend/` as ONE unit — any member may edit any folder below (skill `ownership`). Only these entries are special:

| Folder / path                         | Rule                                                                                                                   |
| ------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| Everything under `apps/erp-frontend/` | Frontend team — editable, following the skills                                                                         |
| `features/customers/`                 | **EXCLUDED FROM MVP** (Walk-in Cashier sales only; no customer CRM)                                                    |
| `types/generated/`                    | Read-only: mirrors repo-root `contracts/schemas` — never edited by hand                                                |
| `../../contracts/` (repo root)        | Outside the app: read-only System of Record (multi-team). The frontend-owned slice needs ask-first (router Scope rule) |

## 4. Naming

| Kind                  | Rule                                    | Example             |
| --------------------- | --------------------------------------- | ------------------- |
| Component file        | PascalCase, same name as the component  | `SaleRow.tsx`       |
| Page file             | PascalCase ending in `Page`             | `PosPage.tsx`       |
| Hook file             | camelCase starting with `use`           | `useSales.ts`       |
| Query keys file       | `<feature>Keys.ts`                      | `salesKeys.ts`      |
| API file              | `<feature>Api.ts`                       | `salesApi.ts`       |
| Store file            | `<name>Store.ts`; hook `use<Name>Store` | `cartStore.ts`      |
| Test file             | Same name plus `.test`                  | `SaleRow.test.tsx`  |
| Folders               | lowercase                               | `features/sales/`   |
| Constants             | `UPPER_SNAKE_CASE`                      | `DEFAULT_PAGE_SIZE` |
| Types and interfaces  | PascalCase, no `I` prefix               | `SaleFilters`       |
| Environment variables | Start with `VITE_`                      | `VITE_API_BASE_URL` |

One component per file. Use named exports unless a file already follows a different convention.

## 5. Import direction

A folder may import only from the folders listed next to it. No circular imports.

| Folder          | May import from                                                                                                                                                                                                                                                   |
| --------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `features/<x>`  | `components/ui`, `components/ai`, `hooks`, `lib`, `stores`, `types`. **Never** from another feature, except the exception below                                                                                                                                   |
| `components/ui` | `types`, `lib` (helpers only). **Never** from `features`, `components/ai`, or `stores`                                                                                                                                                                            |
| `components/ai` | `components/ui`, `types`, `lib` (pure formatting helpers only)                                                                                                                                                                                                    |
| `lib`           | `types`, `stores/authStore` (`useLocalNode.ts` active-node key & reset cleanup — documented exception)                                                                                                                                                            |
| `stores`        | `types`, `lib`, `features/auth/api` (auth session actions — documented exception)                                                                                                                                                                                 |
| `hooks`         | `lib`, `stores`, `types`. **Never** from `features` or `components`                                                                                                                                                                                               |
| `routes`        | `features/*/pages`, `layouts`, `hooks`, `lib/auth`, `lib/api`, `stores`, `components/ui` (guard loading and recovery UI only)                                                                                                                                     |
| `layouts`       | `components`, `hooks`, `lib/auth`, `lib/api`, `lib/toast`, `types`, `routes/paths` (the path constants only — never `routes/router.tsx`, which would be a cycle), and read-only `features/branches` barrel (`useBranchesQuery` + types for Topbar branch context) |
| `types`         | Nothing                                                                                                                                                                                                                                                           |

**Notifications and API errors.** Only `lib/toast.ts` and `components/ui/ToastHost.tsx` import `sonner`. All callers use `lib/toast.ts`. Layers that consume API errors can import `lib/api/errorFormatting.ts` directly. Use a field error or inline alert for a failed form (`ErrorAlert` pairs the message and support reference with an optional retry action) and keep toasts for success and actions without an inline message. Only HTTP 5xx errors with a trace have a copyable support reference.

**Paths inside a feature page:** a page never imports `routes/paths` — that would close the cycle `features → routes → features`. The router passes the paths a page needs as props (`homePath`, `loginPath`), and the page renders them as links.

**Cross-feature exception (read-only data only):**
A feature may import from another feature ONLY through that feature's public barrel (`features/<x>/index.ts`), and ONLY the items allowed below.

- Allowed: read-only query hooks (`useQuery` based) and types.
- Forbidden: mutation hooks, API functions, stores, components, pages, and deep imports such as `features/products/hooks/...`. Always import from the barrel (`features/products`).
- The barrel is the exporting feature's public interface. The importing feature only reads it — never edit another feature's files just to export something. If a hook you need is not exported through the barrel, ask the developer.

| Importing feature | May import from |
| ----------------- | --------------- |
| `dashboard`       | `branches`, `ai`                                                                                                      |
| `employees`       | `branches`                                                                                                            |
| `users`           | `employees`                                                                                                           |
| `users`           | `branches`                                                                                                            |
| `audit`           | `branches`, `inventory`, `ai`, `layouts` (`SyncAdminPanel`, `useSyncAdminState`) — page-level Cloud power-room composition |
| `products`        | `branches`, `ai`                                                                                                      |
| `inventory`       | `branches`, `ai`                                                                                                      |
| `inventory`       | `products`                                                                                                            |
| `inventory`       | `employees`                                                                                                           |
| `ai`              | `branches`                                                                                                            |
| `sales`           | `products`                                                                                                            |
| `sales`           | `branches`                                                                                                            |
| `purchasing`      | `products`                                                                                                            |

Any other pair needs the developer's approval and a new row in this table.

**Page-level shell composition exceptions:**
- `features/users/pages/TeamAndBranchesPage.tsx` composes `BranchesPage` (`features/branches` barrel) and `EmployeesPage` (`features/employees` barrel), and `features/users/hooks/useAddStaffWizard.ts` reuses `useCreateEmployeeMutation` (`features/employees` barrel) so employee creation stays owned by `features/employees`.
- `features/audit/pages/AuditAndSettingsPage.tsx` and `features/audit/components/SyncAuditTabPanel.tsx` compose `BatchAuditTab`, `LedgerHistoryTab`, and `StorageLocationsTab` (`features/inventory` barrel) plus `SyncAdminPanel` / `useSyncAdminState` (`layouts/`).

Apart from this exception, hooks and API files inside a feature are imported by that feature's own pages and components only.
If two features need the same piece and it is not covered by the exception, do not import across features and do not copy it. Ask the developer how to share it.

## 6. Environment

- Values are read only through `import.meta.env.VITE_*`.
- `.env.example` belongs to infrastructure (Ali). Real `.env` files are never committed.
- Anything with the `VITE_` prefix is public in the browser bundle. No secrets.

## 7. Scope Boundaries & MVP Invariants

1. **Excluded from MVP (Out of Scope per ERP-Backend-Blueprint-v1.1.md):**
   - **Customer CRM / Accounts Receivable:** Retail POS is strictly walk-in cashier transactions. No `features/customers/` folder is to be created.
   - **Multi-step Goods Receipt:** Stage 3 strictly enforces atomic **One-Step Receiving** (`PURCHASE_RECEIPT` directly creates batches and ledger rows).
   - **General Ledger / Double-Entry:** Accounting is ledger-backed stock movements only, not full GL.
   - **Controlled Substances / Prescriptions:** Standard retail pharmacy inventory only.

2. **Runtime Deployment Topology (Cloud vs. BranchLocal):**
   - The POS cashier flow (`features/sales`) is designed to operate against a **Branch-Local API** instance to ensure continuous offline capability.
   - Administrative, catalog, purchasing, and reporting views operate against the central **Cloud ERP API**.

3. **External Brain / AI Client:**
   - As recorded in §13 of the Blueprint, Brain endpoints (`/brain/api/v1/brain/*`) are separate from the core Pharmacy ERP backend. The ERP frontend interacts with the core ERP API via `lib/api/client.ts` and with the Cloud-only Brain service via `lib/api/brainClient.ts` (`brainClient → client` strictly one-way for shared Cloud token refresh).

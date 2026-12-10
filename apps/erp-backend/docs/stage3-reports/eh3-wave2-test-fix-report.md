# Stage 3 Wave 2 Transitional Test Fix Report (`stage3/el-hosseiny`)

- **Prepared for:** Ahmed Hassan (Team Lead)
- **Branch:** `stage3/el-hosseiny` (rebased onto `origin/stage3-dev`, after `EH3-07` & `EH3-08`)
- **Scope:** Test-only adjustments + `contracts/README.md` EOF whitespace hygiene (zero edits to `src/`, `contracts/openapi.v1.json`, `PurchaseReceivingAndVendorReturnsEndpointsTests.cs`, or repo-root `contracts/`).

---

## 1. Context & Root Cause of the Two Baseline Failures

After `EH3-07` added the 8 Purchasing Receiving & Vendor Return endpoints (bringing live `openapi.v1.json` from `76` to `84` endpoints and adding partial controller actions to `PurchaseOrdersController.Receiving.cs`), two Wave 1 / Wave 3 transitional assertions failed on `stage3/el-hosseiny`:

1. **`Stage3RuntimeModeGuardAndAuthzTests.ModularStage3DiExtensions_And_PurchaseOrdersControllerShell_AreConfiguredCleanly` (`tests/PharmacyERP.UnitTests/API/Middleware/Stage3RuntimeModeGuardAndAuthzTests.cs:295`)**
   - **Root Cause:** Wave 1 (`AH3-03`) asserted `Assert.Empty(controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))` while `PurchaseOrdersController` was still an empty shell. In Wave 2 (`EH3-07`), `PurchaseOrdersController.Receiving.cs` legitimately added `ReceivePurchaseOrder` and `CancelRemaining` as `partial class PurchaseOrdersController` actions using `[FromServices]`.
2. **`ContractsArtifactSyncTests.RootContractsPackage_MatchesBackendArtifactsAndLiveRuntime` (`tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs:492, 576`)**
   - **Root Cause:** During Wave 2 (`EH3-07`, `YA3-07`, `AS3-07`), backend `apps/erp-backend/contracts/openapi.v1.json` grows incrementally (`76 -> 84 -> 107`), while repo-root `contracts/openapi.erp.yaml` (`76` endpoints, `168` component schemas) and `contracts/schemas/canonical-capabilities.schema.json` (`"stage": { "const": 2 }`) intentionally stay locked at the Stage 1+2 baseline until Ahmed Hassan executes `AH3-05` in Wave 3.
   - `RootContractsPackage_MatchesBackendArtifactsAndLiveRuntime` previously compared `erpPaths` operation count against `ExpectedLiveEndpoints.Length` (`84` vs `76`), looped over `ExpectedLiveEndpoints` expecting Stage 3 routes inside `openapi.erp.yaml`, and asserted exact `schemasV1 == schemasErp` set equality unconditionally.
3. **Diff Hygiene (`contracts/README.md:888`)**
   - `git diff --check origin/stage3-dev..HEAD -- contracts/README.md` flagged a trailing blank line at EOF (`line 888`).

---

## 2. Exact Changes Made

### A. `tests/PharmacyERP.UnitTests/API/Middleware/Stage3RuntimeModeGuardAndAuthzTests.cs`
- Added `using Microsoft.AspNetCore.Mvc.Routing;` (line 5).
- Replaced `Assert.Empty(controllerType.GetMethods(...))` (lines 297-326) with a Wave-2-compatible reflection guard on `typeof(PurchaseOrdersController)`:
  - Keeps asserting `[ApiController]`, `[Route("api/v1/purchase-orders")]`, `[Authorize]`, and a single parameterless constructor (`Assert.Single` + `Assert.Empty(ctor.GetParameters())`).
  - Asserts every public declared instance method on `PurchaseOrdersController` is a valid MVC HTTP action (`!method.IsSpecialName` and at least one `HttpMethodAttribute` such as `[HttpGet]` / `[HttpPost]` / `[HttpPatch]`).
  - Asserts every injected `ICurrentUser` or `PharmacyERP.*` interface parameter on those actions carries `[FromServicesAttribute]`.

### B. `tests/PharmacyERP.IntegrationTests/Api/ContractsArtifactSyncTests.cs`
- Split endpoint expectations (lines 24-149) into:
  - `ExpectedStage1And2Endpoints` (`76` frozen Stage 1+2 baseline endpoints),
  - `ExpectedStage3Endpoints` (`8` `EH3-07` endpoints; `YA3-07` and `AS3-07` append here),
  - `ExpectedLiveEndpoints = [.. ExpectedStage1And2Endpoints, .. ExpectedStage3Endpoints]` (`84` endpoints currently).
- Added `typeof(PurchaseOrderStatus)` and `typeof(VendorReturnStatus)` to the string-only wire enum checks in `OpenApiV1Artifact_MatchesLiveSwaggerExactly_CoversAllLiveEndpoints_AndHasConcreteSchemas` (lines 292-293).
- Updated `RootContractsPackage_MatchesBackendArtifactsAndLiveRuntime` (lines 438-640) to be **stage-aware** via `rootStage = capRootNode["properties"]!["stage"]!["const"]!.GetValue<int>()` (`Assert.Contains(rootStage, new[] { 2, 3 })`):
  - **When `rootStage == 2` (Wave 2 pre-`AH3-05`):**
    - Verifies root `openapi.erp.yaml` remains locked at **exact count = `76`** (`ExpectedStage1And2Endpoints.Length`) with `48` Stage 1 + `24` Stage 2 Core + `4` Stage 2 `local-node` + `13` `201 Created` operations, and verifies 100% parameter parity (GA-032), `201 Location` headers (GA-033), `local-node` `BranchLocal` runtime, `canonical` `CanonicalReader` roles, and `inventory/locations` `Cloud`-only runtime against live `openapi.v1.json`.
    - Verifies all **`168`** Stage 1+2 component schemas in `openapi.erp.yaml` (`Assert.Equal(168, schemasErp.Count)`) still exist in `openapi.v1.json`, match via `AssertSemanticSchemaEqual`, and remain referenced in `openapi.erp.yaml`.
    - Preserves `purchasing.json` non-live preview labeling checks on root `contracts/README.md` & `contracts/FRONTEND.md`.
  - **When `rootStage >= 3` (post-`AH3-05`):**
    - Automatically enforces full parity across **all** `ExpectedLiveEndpoints` (`107` endpoints), verifies `x-stage == 3` counts match `ExpectedStage3Endpoints.Length`, verifies `purchasing.json` is promoted to live (`nonLiveSchemas` empty), and enforces exact key + semantic equality across `schemasV1` and `schemasErp`.

### C. `contracts/README.md`
- Removed the trailing blank lines at EOF (lines 888-889) so `git diff --check` reports zero whitespace/EOF errors; touched nothing else.

---

## 3. Why Stage 1+2, Wave 0, and `AH3-05` Protections Remain 100% Intact

1. **Wave 0 Controller Shell Protection:** `PurchaseOrdersController` still fails unit tests immediately if any developer adds constructor injection, omits `[ApiController]` / `[Route]` / `[Authorize]`, exposes a non-HTTP public method/property, or forgets `[FromServices]` on an injected service / `ICurrentUser`.
2. **Stage 1+2 Zero-Regression Protection:** `OpenApiV1Artifact_MatchesLiveSwaggerExactly_CoversAllLiveEndpoints_AndHasConcreteSchemas` still enforces 1:1 exact equality between live `/swagger/v1/swagger.json` and `apps/erp-backend/contracts/openapi.v1.json` across all `84` endpoints, and `RootContractsPackage_MatchesBackendArtifactsAndLiveRuntime` still enforces 100% semantic & parameter parity for all `76` Stage 1+2 endpoints and all `168` Stage 1+2 baseline schemas against repo-root `contracts/openapi.erp.yaml`.
3. **Automatic `AH3-05` Wave 3 Enforcement:** No manual flag or test rewrite is needed in `AH3-05` — the moment `canonical-capabilities.schema.json` updates `"stage": { "const": 3 }`, the test suite automatically switches to full `107`-endpoint and full schema-set equality between `openapi.v1.json` and repo-root `contracts/openapi.erp.yaml`.

---

## 4. Compatibility Note for Teammates (`YA3-07`, `AS3-07`, `AH3-05`)

- **`YA3-07` (`17` endpoints):** Add actions in `PurchaseOrdersController.Orders.cs` using `[FromServices]` (zero constructor params), and append the `17` routes to `ExpectedStage3Endpoints` in `ContractsArtifactSyncTests.cs` (`84 -> 101`).
- **`AS3-07` (`6` endpoints):** Append the `6` routes to `ExpectedStage3Endpoints` (`101 -> 107`) after `YA3-07` or on rebase onto `stage3-dev`.
- **`AH3-05` (Wave 3):** Flip `canonical-capabilities.schema.json` `stage` to `3`, promote `purchasing.json`, sync `contracts/openapi.erp.yaml` to `107` endpoints + all Stage 3 schemas — `ContractsArtifactSyncTests` will automatically enforce full `107`-endpoint parity.

---

## 5. Verification Proof

Executed after the final edit via `.\.agent\skills\execute-stage-task\scripts\verify-task.ps1 -Full -BootCheck`:

- **`git diff --check -- .`:** `0` whitespace/EOF errors.
- **`dotnet build PharmacyERP.sln --no-restore`:** **`0 Warning(s), 0 Error(s)`**
- **`PharmacyERP.UnitTests`:** **`2,246 Passed, 0 Failed, 0 Skipped`**
- **`PharmacyERP.IntegrationTests`:** **`306 Passed, 0 Failed, 0 Skipped`**
- **Combined Test Total:** **`2,552 Passed, 0 Failed, 0 Skipped`**
- **Live API Boot-Check:**
  - `GET /.well-known/jwks.json` -> **`200 OK`**
  - `GET /swagger/v1/swagger.json` -> **`200 OK`** (`553,273 bytes`)

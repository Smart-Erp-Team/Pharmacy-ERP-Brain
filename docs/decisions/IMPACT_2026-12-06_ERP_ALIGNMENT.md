# Brain vs live ERP contract alignment (6 Dec 2026)

**Status:** gaps verified; direction for risk and recommendations **pending Ibrahim's decision** (section 3).
**Input:** an alignment review of `apps/brain/` against the ERP contracts (GAP-01 to GAP-07).
**Checked against:** `main` at `8aaf8f0`: `contracts/openapi.erp.yaml`, `contracts/schemas/{canonical,common,auth}.json`,
`contracts/README.md`, `apps/brain/brain/ports.py`, `apps/brain/brain_db/ddl/brain_db_mvp.sql`. The `stage2-dev`
branch was not checked; where the review cites Stage 2 values that `main` does not contain, that is noted.

## 1. Verdict per gap

| Gap | Verdict | Evidence on `main` | Consequence |
| --- | --- | --- | --- |
| GAP-01 No purchasing in Stage 1/2 | **Confirmed** | No `/suppliers` or `/purchase-orders` path in `openapi.erp.yaml`; `schemas/purchasing.json` is titled Stage 3. `CanonicalProductDto` has no preferred supplier, lead time, pack multiple or max order quantity. Capabilities: writes are `configuration.products`, `configuration.reorder-rules` | D-07 and D-21 (draft-PO order quantity from supplier, lead time and open POs) cannot run against the live ERP. `create_purchase_order` proposals (D-18) have no endpoint |
| GAP-02 Raw feeds, cursor paging | **Confirmed** | `/canonical/sales` and `/canonical/returns` return invoices and returns as `PagedResult<T>` with an opaque `next_cursor`; there is no daily-total read | `DailySalesRow`/`SalesPage` in `ports.py` do not match. The Brain needs its own daily aggregation (sales minus returns, base units, business date). Ingestion work (BB-06, BB-07) |
| GAP-03 Branch-scoped stock and writes | **Confirmed; it contradicts D-48 and D-49** | `/canonical/inventory` items carry `branch_id` and `location_id`; the reorder-rule write takes `branch_id` | Under D-49 the Brain never sums branch stock and needs an `OrganizationInventory` the ERP does not serve, so every product is `INVENTORY_UNAVAILABLE`. Either the grain moves to branch level or risk produces nothing |
| GAP-04 JWT claims and `agent:approve` | **Confirmed** | Tenant claim is `organization_id`; `common.json` `PermissionScope` has 5 scopes and no `agent:approve`; `ck_action_approval__scope` requires `agent:approve` | Approval cannot be recorded with real ERP tokens. Affects BB-15, BB-17, BB-18 |
| GAP-05 Write-back auth | **Confirmed, with an extra conflict** | Configuration writes are `Admin,Pharmacist` human JWT only | D-11 (service token for the write) is not possible. Forwarding the approver's JWT (15-minute lifetime) also breaks D-44's worker retries for up to 24 h: the write must run inside the approve request, and a later retry needs a new human action |
| GAP-06 Error-code names | **Partly wrong** | `ports.py` `ErrorCode` is the Brain API's own vocabulary. `common.json` on `main` has no `DUPLICATE_RESOURCE`, `CONCURRENCY_CONFLICT` or `SYNC_CURSOR_EXPIRED` (it has `CONFLICT`, `EXPIRY_POLICY_VIOLATION`) | The Brain should map ERP error codes it receives in the Canonical client; renaming the Brain's own codes is not required |
| GAP-07 Brain contracts not in the repo | **Confirmed, fixed here** | `contracts/ai-output/` held only `.gitkeep` | Brain contracts imported into `contracts/ai-output/` (proposed) |

**Errors in the review itself:** the reorder-rule body on `main` is `branch_id, product_id, reorder_point_base,
reorder_quantity_base, max_quantity_base, is_active, request_id, source_prompt_id, idempotency_key`, not
`min_stock_base`/`target_stock_base`. The `return:*` and `sync:retry` scopes are not in `main`'s `common.json`.

## 2. Gap not raised by the review: lead time

Risk (D-22) compares days of cover with the supplier lead time, and no ERP stage before Stage 3 provides a lead
time. Until then the only honest source is a per-tenant configured value (`rule_config`), stored as configured,
never shown as measured.

## 3. Pending decision: direction for risk and recommendations

| Option | Grain | Recommendation output | Schema impact |
| --- | --- | --- | --- |
| A (recommended) | Branch and product | A suggested reorder rule (`reorder_point_base`, `reorder_quantity_base`) that a human approves and the Brain writes through `PUT /api/v1/canonical/configuration/reorder-rules` | Migration `0009`: `branch_id` on ingest/feature/intel/agent tables; new tool `upsert_reorder_rule`; replaces D-48 and the inventory part of D-49 |
| B | Branch and product | Draft PO, blocked (`NO_SUPPLIER`) until Stage 3 | Same `branch_id` migration; no new tool |
| C | Organization (D-48 stays) | None against the live ERP | None |

This file is updated with the chosen option, and a decision row is added to the register, before any
contract, port or migration changes.

## 4. Change order after the decision

1. Decision row and this file updated.
2. Contracts PR: `contracts/ai-output` schemas and `brain_ports.py` (then the copy in `apps/brain/brain/ports.py`
   and the SHA-256 in `.github/workflows/ci.yml`, which `/.github/` owners approve).
3. Migration `0009` through the generator (`brain_db/tools/schema_gen`, OD-24), then the DB verification suites.
4. Pure engines: risk (BB-13), recommendation (BB-14), with tests.
5. Later, separate tasks: JWT/JWKS auth (GAP-04), Canonical client and daily aggregator (GAP-02), write executor (GAP-05).

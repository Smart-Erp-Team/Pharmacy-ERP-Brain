# Decisions, 6 Dec 2026: aligning risk and recommendations with the live ERP (D-52 to D-56)

**Status:** D-52 decided by Ibrahim on 6 Dec 2026 (option A in `IMPACT_2026-12-06_ERP_ALIGNMENT.md` §3).
D-53 to D-55 are implementation choices that follow from D-52; each carries its open point.
D-56 decided by Ibrahim on 8 Dec 2026; applied in the internal contract v1.4 (`brain_ports.py`,
`forecast.schema.json`, the forecast read in `brain.openapi.yaml`).
**Applied in:** `contracts/ai-output/internal/brain_ports.py` (v1.1.0-proposed) and its copy `apps/brain/brain/ports.py`,
`apps/brain/brain_db/python/brain/db/contracts_jsonb.py`, `contracts/ai-output/schemas/brain/recommendation.schema.json`,
the risk and recommendation engines (`apps/brain/brain/risk/`, `apps/brain/brain/recommendation/`).
**Applied in migration `0009` (D-56):** `branch_id` on the seven pipeline tables with keys and indexes per branch,
per-branch sales day coverage, and the `upsert_reorder_rule` recommendation type (D-52).
**Not yet applied:** the `upsert_reorder_rule` tool itself, JWT/JWKS auth, Canonical client and daily aggregator,
write executor. They are listed in §3.

| ID | Topic | Decision | Replaces or amends |
| --- | --- | --- | --- |
| D-52 | Grain and output of risk and recommendations | Risk and recommendations are computed per **(tenant, branch, product)**. The tenant stays the ERP organization (D-34). A recommendation suggests a **reorder rule** for one branch and product (`reorder_point_base`, `reorder_quantity_base`, optional `max_quantity_base`), which a human approves and the Brain writes through `PUT /api/v1/canonical/configuration/reorder-rules` (tool `upsert_reorder_rule`). `create_purchase_order` stays in the contracts for ERP Stage 3 and is not produced while the ERP capabilities do not list purchasing | Replaces D-48 for risk and recommendations (forecasting grain is revisited with the ingestion task). Replaces D-49 (3)-(5): the Brain no longer needs `OrganizationInventory`, and `BRANCH_DECISION_REQUIRED` no longer applies to reorder rules. Amends D-18 and D-21: the deterministic output is a reorder rule |
| D-53 | Branch stock input | The engines take one checked `BranchStock` per branch and product: `available` is the ERP's `available_quantity_base` for that branch, as of `stock_as_of`, plus the branch's current `reorder_point_base` when the ERP has one. Stock is never summed across branches. **Open:** how ingestion combines a branch's locations (only `SELLABLE` locations is the proposal) is decided in the Canonical client task (GAP-02) | Replaces the D-49 §7.13 checks for risk inputs |
| D-54 | Lead time before ERP Stage 3 | The ERP has no supplier lead time before Stage 3. The job passes a **configured** lead time (`platform.default_lead_time_days`, per tenant, no default: unset means `LEAD_TIME_UNKNOWN`), and every result records `lead_time_source = "configured"`. A supplier lead time (`"supplier"`) replaces it when Stage 3 ships | New |
| D-55 | Reorder-rule formula (rule set `recommendation`) | `safety_stock = ceil(z * sigma_daily * sqrt(lead_time))`, or `safety_stock_days * demand_per_day` when sigma is unknown (D-21). `reorder_point = ceil(demand_per_day * lead_time + safety_stock)`. `reorder_quantity = ceil(demand_per_day * order_cycle_days)`, rounded up to `pack_multiple` when known. A suggestion is made only when no rule exists or the new reorder point differs from the current one by at least `min_change_ratio`. **Open (defaults to confirm):** `order_cycle_days = 7`, `min_change_ratio = 0.10`, `service_level_z = 1.65` | Amends D-21 for the reorder-rule output; D-21 stays the formula for Stage 3 draft POs |
| D-56 | Base grain of the Brain database | Sales facts, sales day coverage, daily features, forecasts, anomalies, risk assessments and recommendations are stored per **(tenant, branch, product)**; coverage per **(tenant, branch, day)**, so one branch's day can be complete while another's is open. The branch is the ERP branch id: no Brain branch table and no foreign key, and no row is stored without a branch. `intel.model_registry` stays per product (shared or product models, D-31); a forecast carries its branch and points at the product's model. Feature jobs build every (branch, product) seen in `ingest.sales_fact` | Closes the forecast grain left open in the D-48 row below (GAP-02). Extends D-52 from risk and recommendations to every demand and decision table |

## Superseded or amended

| Older | Now |
| --- | --- |
| D-48 organization-level grain | Risk and recommendations: branch level (D-52). Forecast grain: branch and product (D-56) |
| D-49 (3)-(5) organization inventory checks, Option D, `BRANCH_DECISION_REQUIRED` | Replaced by D-52, D-53 for reorder rules. Kept for Stage 3 draft POs if they return |
| D-11 service token for the ERP write | The live ERP accepts configuration writes only with an `Admin` or `Pharmacist` user JWT (GAP-05). Decided with the write-executor task |

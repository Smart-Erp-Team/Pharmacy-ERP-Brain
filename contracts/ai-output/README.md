# Brain contracts (`contracts/ai-output/`)

The Brain's own contracts: the wire shapes the Brain API returns to the frontend, the internal ports every Brain
module codes against, and the fixtures that pin them down. Imported on 6 Dec 2026 from the team workspace
(`Business Brain Project/contracts/`, kit v1.0.0-proposed), unchanged, so they are reviewed in git like every
other contract.

Status: **proposed**. They become binding when the `/contracts/` CODEOWNERS approve this folder.

## What is here

| Path | What it is | Owner |
| --- | --- | --- |
| `internal/BRAIN_CONTRACTS.md` | Brain-internal rules: module map, jobs, errors, idempotency, tenant isolation, approval path | Brain team |
| `internal/brain_ports.py` | Domain types and ports. `apps/brain/brain/ports.py` is a verbatim copy; CI checks its SHA-256 (D-6b) | Brain team |
| `internal/brain.env.example` | Brain environment variables (no secrets) | Brain team |
| `openapi/brain.openapi.yaml` | Brain API (`/api/v1/brain/...`) for the frontend | Brain team, frontend reviews |
| `schemas/brain/*.schema.json` | JSON Schema (draft 2020-12) for every Brain API body | Brain team |
| `schemas/common/` | Shared definitions and the Brain error envelope used by `schemas/brain` | Brain team |
| `fixtures/valid`, `fixtures/invalid` | One file per case; valid ones must pass and invalid ones must fail their schema | Brain team |
| `fixtures/hash/golden_vectors.json` | RFC 8785 hash vectors for proposal arguments (D-13) | Brain team |

## Path mapping

Brain documents cite the workspace layout. In this repository:

| Cited as | Is here |
| --- | --- |
| `contracts/internal/...` | `contracts/ai-output/internal/...` |
| `contracts/openapi/brain.openapi.yaml` | `contracts/ai-output/openapi/brain.openapi.yaml` |
| `contracts/schemas/brain/...`, `contracts/schemas/common/...` | `contracts/ai-output/schemas/brain/...`, `.../common/...` |
| `contracts/fixtures/{valid,invalid}/brain/...`, `contracts/fixtures/hash/...` | `contracts/ai-output/fixtures/...` |

## What was deliberately not imported

The workspace kit also held a Brain-proposed Canonical ERP contract (`schemas/canonical/*`,
`openapi/canonical.openapi.yaml`: daily sales totals, organization inventory, suppliers, draft purchase orders)
and event schemas (`schemas/events/*`). They are **superseded**: the ERP's real Canonical API is
`contracts/openapi.erp.yaml` with `contracts/schemas/canonical.json`, and events are out of the MVP (D-23).
The gaps between the two are listed in `docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md`.

## Known mismatches with the live ERP (open)

These files still describe draft purchase orders, organization-level stock and an `agent:approve` scope.
The live ERP (Stage 1 and 2) has no purchasing, serves stock per branch, and issues no `agent:approve`.
See `docs/decisions/IMPACT_2026-12-06_ERP_ALIGNMENT.md` for the verdict on each gap and the pending decision.

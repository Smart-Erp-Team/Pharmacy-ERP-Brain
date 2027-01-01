# Pharmacy ERP — Docker Operator Cheat-Sheet

Run all commands below from the **repository root** (`Pharmacy-ERP/`) in **Windows PowerShell**.

> **Port Map (kept fixed across all environments):**
> - `http://localhost` (`:80`) — Nginx Gateway (`/` Frontend, `/api/` Cloud ERP, `/brain/` AI Brain, `/swagger` Swagger UI)
> - `http://localhost:5001` — Cloud ERP Backend (`pharmacy-backend`)
> - `http://localhost:5002` — BranchLocal ERP Backend (`pharmacy-backend-local`)
> - `localhost:5432` — Cloud ERP Postgres (`erp_db`)
> - `localhost:5433` — AI Brain Postgres (`brain_db`)
> - `localhost:5434` — BranchLocal ERP Postgres (`erp_local_db`)
> - `localhost:6379` — Redis (`pharmacy-redis`)

---

## 1. Start / Rebuild the Full Stack (Cloud + Local Branch + AI Brain)

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build
```

Check container health status:

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml ps
```

---

## 2. Fast Rebuild — Frontend Only

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build --no-deps erp-frontend
```

---

## 3. Fast Rebuild — Backend Only (Cloud + Local Branch + Migrators)

*(Thanks to `apps/erp-backend/Dockerfile` stage caching, `.cs` edits reuse cached NuGet packages and `dotnet-ef`.)*

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build erp-migrator erp-local-migrator erp-backend erp-backend-local
```

---

## 4. Fast Rebuild — AI Brain Only

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build brain-migrator brain-dev-provisioner brain_api brain_worker
```

---

## 5. Trigger Immediate Brain `end_of_day` Run (MedCare Dev Tenant)

Populates forecasts, anomalies, stockout risks, and reorder recommendations right away instead of waiting for the scheduled tick:

```powershell
docker exec pharmacy-brain-worker python -m brain.worker run end_of_day --tenant 11111111-1111-4111-8111-111111111101
```

---

## 6. Safe Reset — Local Branch Only (Cloud ERP Untouched)

Wipes only `erp_local_db_data`, `erp_local_node_data`, and `erp_local_dp_keys` so you can re-enroll a clean local branch terminal:

```powershell
# 1. Stop & remove only local branch containers
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml rm -sf erp-backend-local erp-local-migrator erp-local-db

# 2. Confirm exact volume names, then remove ONLY the 3 local branch volumes
docker volume ls --filter name=erp_local_
docker volume rm infrastructure_erp_local_db_data infrastructure_erp_local_node_data infrastructure_erp_local_dp_keys

# 3. Recreate local branch stack
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build erp-local-db erp-local-migrator erp-backend-local
```

---

## 7. Safe Reset — AI Brain DB Only (ERP DBs Untouched)

Wipes only `brain_db_data` so `init-brain-roles.sh`, `brain-migrator`, and `brain-dev-provisioner` re-run cleanly:

```powershell
# 1. Stop & remove only Brain containers
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml rm -sf brain_worker brain_api brain-dev-provisioner brain-migrator brain_db

# 2. Confirm exact volume name, then remove ONLY brain_db_data
docker volume ls --filter name=brain_db_data
docker volume rm infrastructure_brain_db_data

# 3. Recreate Brain stack
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build brain_db brain-migrator brain-dev-provisioner brain_api brain_worker
```

---

## 8. Full Clean Reset (Wipe ALL Dev Volumes & Rebuild)

> **Warning:** Permanently deletes all local databases (`erp_db`, `erp_local_db`, `brain_db`), DataProtection keys, branch enrollment state, and cached Brain model artifacts.

```powershell
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml down -v
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml up -d --build
```

---

## 9. Quick Health Check Commands

```powershell
# Container health overview
docker compose -f infrastructure/docker-compose.yml -f infrastructure/docker-compose.local.yml ps

# Cloud ERP Backend (via direct port & Gateway)
curl.exe -i http://localhost:5001/.well-known/jwks.json
curl.exe -i http://localhost/api/v1/canonical/capabilities

# Local Branch ERP Backend
curl.exe -i http://localhost:5002/.well-known/jwks.json

# AI Brain (liveness & DB-verified readiness through Gateway)
curl.exe -i http://localhost/brain/health/live
curl.exe -i http://localhost/brain/health/ready
```

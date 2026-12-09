# brain_db integration tests

PostgreSQL 16, pytest, psycopg 3, SQLAlchemy 2, SQLModel, Alembic. No test connection is a superuser (D-50): the
harness refuses to start if `BB_ADMIN_DSN` or `BB_OWNER_DSN` is SUPERUSER or BYPASSRLS, and every check runs through a
test login granted exactly one runtime role.

## One-time cluster setup (infrastructure, not part of the tests)

Run once per test cluster by whoever administers it (in CI: the PostgreSQL service's bootstrap user, in the job's
service-setup step):

```sql
CREATE ROLE bb_admin LOGIN CREATEROLE;           -- role administrator: CREATEROLE only, nothing else
CREATE ROLE brain_migrator LOGIN;                -- migration owner: no role attributes
CREATE DATABASE brain_it OWNER brain_migrator;   -- test database; its contents are dropped and rebuilt by the tests
```

`bb_admin` must be the role that creates the runtime roles (`ddl/bootstrap_roles.sql`; the harness runs it), so it holds
ADMIN OPTION on them and can grant them to test logins. If the runtime roles already exist from another creator, the
cluster administrator grants them once: `GRANT brain_app, brain_worker, brain_retention, brain_readonly,
brain_provisioner TO bb_admin WITH ADMIN OPTION;`

## Run

```sh
cd brain_db
export BB_ADMIN_DSN="host=localhost port=5432 user=bb_admin password=..."
export BB_OWNER_DSN="host=localhost port=5432 user=brain_migrator password=..."
export BB_TEST_DB=brain_it
pytest
```

Missing variables fail the run; integration tests are never skipped.

### Locally, in a throwaway container

Any PostgreSQL 16 works. One way, on a port of its own so nothing else on 5432/5433 is touched (choose your own
passwords and keep them out of the repository):

```sh
docker run -d --rm --name bb-pg16 -p 127.0.0.1:55432:5432 -e POSTGRES_PASSWORD=<superuser password> postgres:16-alpine
docker exec -i bb-pg16 psql -U postgres <<'SQL'
CREATE ROLE bb_admin LOGIN CREATEROLE PASSWORD '<admin password>';
CREATE ROLE brain_migrator LOGIN PASSWORD '<owner password>';
CREATE DATABASE brain_it OWNER brain_migrator;
SQL
export BB_ADMIN_DSN="host=127.0.0.1 port=55432 user=bb_admin password=<admin password>"
export BB_OWNER_DSN="host=127.0.0.1 port=55432 user=brain_migrator password=<owner password>"
export BB_TEST_DB=brain_it BB_TEST_ROLE_PASSWORD=<test login password>
python -m pytest -q -p no:cacheprovider
docker stop bb-pg16   # --rm removes the container and its data
```

The container superuser is used only for the three setup statements; the tests themselves never connect as it.

## What runs

* `test_session.py`: `brain/db/session.py` against real logins: the startup login check, the unit of work's tenant
  context, cross-tenant reads and writes, rollback, the worker's registry scan, and audited rule-set changes carrying
  the RunContext's actor and trace id. Pooled-connection reset, the checkout guard and thread interleaving are BB-24
  group 7, in `tests/isolation/` (README there).
* `test_verification_suites.py`: the five scripts in `verification/` (49, 20, 69, 49 and 115 checks), each on a
  freshly migrated database, through the same superuser-free setup (`verification/bbsetup.py`).
  `branch_grain_checks.py` covers the seven tables on the branch grain (D-56): one row per branch for the same key,
  duplicates within a branch refused, `branch_id` required and a UUID but never validated, no foreign key, no tenant
  leak, row-level security unchanged, and the `upsert_reorder_rule` recommendation and proposal (D-52).
* `test_migration_0009.py`: migration 0009 as an operator runs it. The upgrade is refused while the seven tables hold
  rows (in two tenants), naming the tables, with the revision, rows, catalog and forced row-level security unchanged;
  an empty upgrade passes `alembic check` and equals a fresh 0009; the downgrade is refused without
  `BRAIN_ALLOW_DESTRUCTIVE_DOWNGRADE=1`, and with it while one key has rows in two branches (naming table and key) or a
  `upsert_reorder_rule` recommendation exists (naming the type); an empty round trip 0009 -> 0008 -> 0009 equals a
  fresh database at each revision. Catalogs are compared with `catalog_snapshot()`.
* `test_branch_grain_repositories.py`: the application's sales page writer (`ingestion/postgres.py`) and feature
  repository (`brain/features/repositories.py`) at the branch grain, through `brain_worker` logins on two tenants:
  one sales row per branch, coverage per listed branch, a row of an unlisted branch refused before any write, feature
  rows per branch with a correction staling only its own branch, and history built from each branch's own coverage.

Each test module (and each case of `test_migration_0009.py`) starts from `fresh_database()` (fixtures in `tests/conftest.py`, helpers in `tests/harness.py`): the owner drops every Brain object, `bootstrap_roles.sql` runs as the
administrator, then `alembic upgrade head` and `alembic check` run as the owner. Tenants A and B are provisioned
through the `brain_provisioner` login and their rows written by the `brain_worker` and `brain_app` logins.

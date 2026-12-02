# Pharmacy ERP & AI — Docker Setup & Testing Guide

This guide is for all team members (**Frontend, Backend, AI, QA**) to run the entire stack locally and test the full integration with a single command—without needing to install `.NET`, `Node.js`, `Python`, or `PostgreSQL` on your machine.

---

## 1. Prerequisites (One-Time Setup)

If you do not have **Docker** installed yet, follow the steps for your operating system:

### Windows
1. Download **Docker Desktop for Windows** from [docker.com/products/docker-desktop](https://www.docker.com/products/docker-desktop/).
2. Run the installer and keep **"Use WSL 2 instead of Hyper-V"** checked.
3. Restart your computer after installation finishes.
4. Open **Docker Desktop** and wait until the bottom-left status turns green (**Engine running**).
   - *Tip:* If prompted to update WSL, open PowerShell and run `wsl --update`, then reopen Docker Desktop.
5. Use **Git Bash** (recommended) to run the commands in this guide.

### macOS
1. Download **Docker Desktop for Mac** (choose **Apple Silicon** for M1/M2/M3/M4 or **Intel**).
2. Drag Docker to your `Applications` folder and open it until it shows **Engine running**.

---

## 2. First-Time Project Setup

Open your terminal (**Git Bash** on Windows) and navigate to the **repository root** (`Pharmacy-ERP-Brain`).

### Step 1: Pull the latest changes
```bash
git pull origin main
```

### Step 2: Create your local `.env` file
Copy the template file to create your local environment configuration:
```bash
cp .env.example .env
```
> **Note:** Open `.env` and make sure `POSTGRES_PASSWORD=postgres` (not a placeholder text). Never commit `.env` to Git—it is already ignored in `.gitignore`.

### Step 3: Build and start the entire stack
Run the following command from the repository root:
```bash
docker compose -f infrastructure/docker-compose.yml --env-file .env up -d --build
```
- **What happens automatically:** Docker builds and starts `erp_db`, `brain_db`, and `redis`, provisions the least-privilege PostgreSQL roles (`erp_migrator` and `erp_app`), runs EF Core database migrations, and starts the Backend, Frontend, AI Brain, and Nginx Gateway.
- *First run takes around **3–7 minutes** depending on your internet speed. Subsequent runs take only a few seconds.*

---

## 3. Verify Everything Is Running

Check the status of all containers:
```bash
docker compose -f infrastructure/docker-compose.yml --env-file .env ps -a
```

**Expected healthy state:**
- `pharmacy-erp-migrator`: **`Exited (0)`** *(This is expected—it applies database migrations and exits cleanly).*
- All other containers (`pharmacy-erp-db`, `pharmacy-brain-db`, `pharmacy-redis`, `pharmacy-backend`, `pharmacy-frontend`, `pharmacy-brain`, `pharmacy-gateway`): **`Up`** or **`Up (healthy)`**.

---

## 4. Testing URLs & Login Credentials

Open your browser and test the services through the centralized Nginx Gateway (no CORS issues):

| Service | URL | Description |
| :--- | :--- | :--- |
| **Frontend (React)** | http://localhost/ | Main Pharmacy ERP web application |
| **Backend API (Swagger)** | http://localhost/swagger | .NET 10 API documentation & testing UI |
| **AI Brain Service** | http://localhost/brain/api/v1/system/info | FastAPI service status & metadata |

### Default Test Account (Dev Seeder)
In `Development` mode, the backend automatically seeds test data:
- **Tenant / Organization:** `MEDCARE`
- **Email:** `admin@medcare.test`
- **Password:** `MedCare@2026!`

*(For additional test accounts and data, see `apps/erp-backend/FRONTEND_TEST_DATA_GUIDE.md`.)*

---

## 5. Daily Commands

Always run these commands from the **repository root** (`Pharmacy-ERP-Brain`):

- **Stop containers at the end of the day (keeps your database data safe):**
  ```bash
  docker compose -f infrastructure/docker-compose.yml --env-file .env down
  ```

- **Start the stack again (fast, no rebuild):**
  ```bash
  docker compose -f infrastructure/docker-compose.yml --env-file .env up -d
  ```

- **Rebuild after pulling new code (`git pull`):**
  ```bash
  docker compose -f infrastructure/docker-compose.yml --env-file .env up -d --build
  ```

- **View live logs for a specific service (e.g., Backend):**
  ```bash
  docker logs -f pharmacy-backend
  ```
  *(Press `Ctrl + C` to exit logs.)*

- **Reset databases from scratch (WARNING: deletes all local test data):**
  ```bash
  docker compose -f infrastructure/docker-compose.yml --env-file .env down -v
  docker compose -f infrastructure/docker-compose.yml --env-file .env up -d --build
  ```

---

## 6. Troubleshooting

1. **`couldn't find env file`:**
   - Make sure you ran `cp .env.example .env` and that you are in the repository root (`Pharmacy-ERP-Brain`), not inside `infrastructure/`.

2. **`Cannot connect to the Docker daemon`:**
   - **Docker Desktop** is not running. Open it and wait until it shows **Engine running**.

3. **`Bind for 0.0.0.0:80 failed: port is already allocated`:**
   - Another app on your machine is using port `80` (e.g., XAMPP, IIS, or Apache). Stop that service and re-run the command.

4. **Where is my test data stored?**
   - All database data is stored locally on your machine inside **Docker Volumes** (`erp_db_data` and `brain_db_data`). It is completely isolated from other teammates and is never pushed to GitHub.
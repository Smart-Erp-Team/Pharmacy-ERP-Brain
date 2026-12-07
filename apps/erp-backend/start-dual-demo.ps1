<#
.SYNOPSIS
    Starts a local dual-node PharmacyERP demo environment:
      - Cloud API       on http://localhost:5001 (erp_db, DevSeed enabled)
      - BranchLocal API on http://localhost:5002 (erp_branch_local_db, DevSeed disabled, self-enrolling)
.DESCRIPTION
    Ensures the dedicated empty migrated PostgreSQL database 'erp_branch_local_db' exists with
    least-privilege 'erp_migrator' and 'erp_app' roles, builds the API once, launches both nodes
    side-by-side without hardcoded ENROLLED_BRANCH_ID, and cleanly terminates both processes on exit.
#>
[CmdletBinding()]
param(
    [string]$PgHost = "localhost",
    [int]$PgPort = 5432,
    [string]$CloudDbName = "erp_db",
    [string]$BranchDbName = "erp_branch_local_db",
    [int]$CloudPort = 5001,
    [int]$BranchPort = 5002,
    [switch]$ResetBranchState
)

$ErrorActionPreference = "Stop"

$repoBackendRoot = $PSScriptRoot
$infraProj = Join-Path $repoBackendRoot "src\PharmacyERP.Infrastructure\PharmacyERP.Infrastructure.csproj"
$apiProj = Join-Path $repoBackendRoot "src\PharmacyERP.Api\PharmacyERP.Api.csproj"
$sqlScript = Join-Path $repoBackendRoot "src\PharmacyERP.Infrastructure\Persistence\Security\provision_db_roles.sql"
$localStateDir = Join-Path $repoBackendRoot ".local-state"
$signingKeyPath = Join-Path $localStateDir "dev-cloud-signing-key.pem"
$branchStatePath = Join-Path $localStateDir "branch-node-state-$BranchPort.json"

$migratorPwd = "DevMigratorPass123!"
$appPwd = "DevAppPass123!"

function Encode-Asn1Length([int]$length) {
    if ($length -lt 128) {
        return [byte[]]@([byte]$length)
    }

    $bytes = New-Object System.Collections.Generic.List[byte]
    $temp = $length
    while ($temp -gt 0) {
        $bytes.Insert(0, [byte]($temp -band 0xFF))
        $temp = $temp -shr 8
    }

    $result = New-Object System.Collections.Generic.List[byte]
    $result.Add([byte](0x80 -bor $bytes.Count))
    $result.AddRange($bytes)
    return $result.ToArray()
}

function Encode-Asn1Integer([byte[]]$value) {
    $start = 0
    while ($start -lt ($value.Length - 1) -and $value[$start] -eq 0) {
        $start++
    }

    $trimmed = $value[$start..($value.Length - 1)]
    $payload = New-Object System.Collections.Generic.List[byte]
    if (($trimmed[0] -band 0x80) -ne 0) {
        $payload.Add(0x00)
    }
    $payload.AddRange([byte[]]$trimmed)

    $out = New-Object System.Collections.Generic.List[byte]
    $out.Add(0x02)
    $out.AddRange([byte[]](Encode-Asn1Length $payload.Count))
    $out.AddRange($payload)
    return $out.ToArray()
}

function Ensure-DevSigningKeyPem([string]$path) {
    if (Test-Path $path) {
        return
    }

    $rsa = [System.Security.Cryptography.RSA]::Create(3072)
    try {
        $p = $rsa.ExportParameters($true)
        $seqBody = New-Object System.Collections.Generic.List[byte]
        $seqBody.AddRange([byte[]](Encode-Asn1Integer ([byte[]]@(0x00))))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.Modulus))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.Exponent))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.D))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.P))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.Q))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.DP))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.DQ))
        $seqBody.AddRange([byte[]](Encode-Asn1Integer $p.InverseQ))

        $der = New-Object System.Collections.Generic.List[byte]
        $der.Add(0x30)
        $der.AddRange([byte[]](Encode-Asn1Length $seqBody.Count))
        $der.AddRange($seqBody)

        $b64 = [Convert]::ToBase64String($der.ToArray())
        $lines = New-Object System.Collections.Generic.List[string]
        $lines.Add("-----BEGIN RSA PRIVATE KEY-----")
        for ($i = 0; $i -lt $b64.Length; $i += 64) {
            $chunkLen = [Math]::Min(64, $b64.Length - $i)
            $lines.Add($b64.Substring($i, $chunkLen))
        }
        $lines.Add("-----END RSA PRIVATE KEY-----")

        [System.IO.File]::WriteAllText($path, ($lines -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))
    }
    finally {
        $rsa.Dispose()
    }
}

function Try-ExtractPasswordFromConnectionString([string]$connStr) {
    if ([string]::IsNullOrWhiteSpace($connStr)) {
        return $null
    }

    foreach ($part in $connStr.Split(';')) {
        $trimmed = $part.Trim()
        if ($trimmed -match '^(?i)(Password|Pwd)=(.+)$') {
            return $Matches[2]
        }
    }

    return $null
}

function Test-PostgresConnection([string]$dbName, [string]$username, [string]$password) {
    $prevPwd = $env:PGPASSWORD
    try {
        $env:PGPASSWORD = $password
        $null = & psql -h $PgHost -p $PgPort -U $username -d $dbName -tAc "SELECT 1;" 2>$null
        return ($LASTEXITCODE -eq 0)
    }
    finally {
        if ($null -eq $prevPwd) {
            Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        }
        else {
            $env:PGPASSWORD = $prevPwd
        }
    }
}

function Wait-ForHttpReady([string]$url, [string]$label, [System.Diagnostics.Process]$process, [int]$timeoutSeconds = 60) {
    $deadline = (Get-Date).AddSeconds($timeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) {
            throw "$label process exited prematurely with code $($process.ExitCode)."
        }

        try {
            $resp = Invoke-RestMethod -Uri $url -Method Get -TimeoutSec 3
            return $resp
        }
        catch {
            Start-Sleep -Milliseconds 700
        }
    }

    throw "Timed out waiting for $label at $url after ${timeoutSeconds}s."
}

function Start-ErpNodeProcess(
    [string]$workingDirectory,
    [string]$projectPath,
    [hashtable]$environmentOverrides,
    [string]$stdoutLogPath,
    [string]$stderrLogPath
) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = "dotnet"
    $psi.Arguments = "run --no-build --no-launch-profile --project `"$projectPath`""
    $psi.WorkingDirectory = $workingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    # Remove any inherited ENROLLED_BRANCH_ID or Sync overrides unless explicitly specified below.
    foreach ($keyToClear in @("ENROLLED_BRANCH_ID", "ERP_RUNTIME_MODE", "Sync__CloudBaseUrl", "Sync__EnrollmentToken", "Sync__OrganizationId", "Sync__StateFilePath", "Jwt__SigningKeyPath")) {
        if ($psi.EnvironmentVariables.ContainsKey($keyToClear)) {
            $psi.EnvironmentVariables.Remove($keyToClear)
        }
    }

    foreach ($entry in $environmentOverrides.GetEnumerator()) {
        $psi.EnvironmentVariables[$entry.Key] = [string]$entry.Value
    }

    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $psi

    $outWriter = New-Object System.IO.StreamWriter($stdoutLogPath, $false, (New-Object System.Text.UTF8Encoding($false)))
    $errWriter = New-Object System.IO.StreamWriter($stderrLogPath, $false, (New-Object System.Text.UTF8Encoding($false)))
    $outWriter.AutoFlush = $true
    $errWriter.AutoFlush = $true

    $outEvent = Register-ObjectEvent -InputObject $process -EventName OutputDataReceived -MessageData $outWriter -Action {
        if ($null -ne $EventArgs.Data) {
            $Event.MessageData.WriteLine($EventArgs.Data)
        }
    }
    $errEvent = Register-ObjectEvent -InputObject $process -EventName ErrorDataReceived -MessageData $errWriter -Action {
        if ($null -ne $EventArgs.Data) {
            $Event.MessageData.WriteLine($EventArgs.Data)
        }
    }

    $null = $process.Start()
    $process.BeginOutputReadLine()
    $process.BeginErrorReadLine()

    return [pscustomobject]@{
        Process   = $process
        OutWriter = $outWriter
        ErrWriter = $errWriter
        OutEvent  = $outEvent
        ErrEvent  = $errEvent
    }
}

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "  PharmacyERP Dual-Node Local Demo Launcher (Cloud + BranchLocal)" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

if (-not (Get-Command "psql" -ErrorAction SilentlyContinue)) {
    Write-Error "psql was not found in PATH. Ensure PostgreSQL bin folder is on PATH."
    exit 1
}

if (-not (Get-Command "dotnet-ef" -ErrorAction SilentlyContinue)) {
    Write-Error "dotnet-ef was not found in PATH. Run setup-local-db.ps1 first or install dotnet-ef."
    exit 1
}

New-Item -ItemType Directory -Path $localStateDir -Force | Out-Null
Ensure-DevSigningKeyPem $signingKeyPath

if ($ResetBranchState -and (Test-Path $branchStatePath)) {
    Remove-Item -Path $branchStatePath -Force
    Write-Host "[Reset] Removed persisted BranchLocal state file: $branchStatePath" -ForegroundColor Yellow
}

# 1. Ensure both Cloud and BranchLocal databases exist and have roles provisioned.
Write-Host "`n[1/4] Verifying PostgreSQL databases ('$CloudDbName' and '$BranchDbName')..." -ForegroundColor Yellow

$branchDbReady = Test-PostgresConnection -dbName $BranchDbName -username "erp_migrator" -password $migratorPwd
$cloudDbReady = Test-PostgresConnection -dbName $CloudDbName -username "erp_app" -password $appPwd

if (-not $branchDbReady -or -not $cloudDbReady) {
    $postgresPwd = Try-ExtractPasswordFromConnectionString $env:ERP_IT_POSTGRES
    if ([string]::IsNullOrWhiteSpace($postgresPwd)) {
        $userItConn = [Environment]::GetEnvironmentVariable("ERP_IT_POSTGRES", "User")
        $postgresPwd = Try-ExtractPasswordFromConnectionString $userItConn
    }
    if ([string]::IsNullOrWhiteSpace($postgresPwd)) {
        $securePwd = Read-Host "Enter your local PostgreSQL (postgres) superuser password to provision '$BranchDbName'" -AsSecureString
        $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePwd)
        $postgresPwd = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
    }

    $env:PGPASSWORD = $postgresPwd
    try {
        foreach ($targetDb in @($CloudDbName, $BranchDbName)) {
            $exists = & psql -h $PgHost -p $PgPort -U postgres -tAc "SELECT 1 FROM pg_database WHERE datname='$targetDb'"
            if ($exists -ne "1") {
                & psql -h $PgHost -p $PgPort -U postgres -c "CREATE DATABASE `"$targetDb`";" | Out-Null
                Write-Host "  Created database '$targetDb'." -ForegroundColor Green
            }

            & psql -h $PgHost -p $PgPort -U postgres -d $targetDb `
                -v migrator_password="$migratorPwd" `
                -v app_password="$appPwd" `
                -f $sqlScript | Out-Null
            if ($LASTEXITCODE -ne 0) {
                throw "Failed to provision roles on database '$targetDb'."
            }
        }
    }
    finally {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    }
}
else {
    Write-Host "  Both databases and least-privilege roles are already provisioned." -ForegroundColor Gray
}

# 2. Apply EF Core migrations to both databases.
Write-Host "`n[2/4] Applying EF Core migrations to '$CloudDbName' and '$BranchDbName'..." -ForegroundColor Yellow
foreach ($targetDb in @($CloudDbName, $BranchDbName)) {
    $env:ERP_MIGRATOR_CONNECTION = "Host=$PgHost;Port=$PgPort;Database=$targetDb;Username=erp_migrator;Password=$migratorPwd"
    try {
        & dotnet ef database update --project $infraProj --startup-project $apiProj
        if ($LASTEXITCODE -ne 0) {
            throw "EF Core migration failed for database '$targetDb'."
        }
    }
    finally {
        Remove-Item Env:ERP_MIGRATOR_CONNECTION -ErrorAction SilentlyContinue
    }
}

# 3. Build API once so both instances run concurrently with --no-build.
Write-Host "`n[3/4] Building PharmacyERP.Api..." -ForegroundColor Yellow
& dotnet build $apiProj --no-restore
if ($LASTEXITCODE -ne 0) {
    throw "Failed to build PharmacyERP.Api."
}

$cloudBaseUrl = "http://localhost:$CloudPort"
$branchBaseUrl = "http://localhost:$BranchPort"
$cloudConn = "Host=$PgHost;Port=$PgPort;Database=$CloudDbName;Username=erp_app;Password=$appPwd"
$branchConn = "Host=$PgHost;Port=$PgPort;Database=$BranchDbName;Username=erp_app;Password=$appPwd"

$cloudHandle = $null
$branchHandle = $null

try {
    Write-Host "`n[4/4] Launching Cloud ($cloudBaseUrl) and BranchLocal ($branchBaseUrl)..." -ForegroundColor Yellow

    $cloudHandle = Start-ErpNodeProcess `
        -workingDirectory $repoBackendRoot `
        -projectPath $apiProj `
        -environmentOverrides @{
            "ASPNETCORE_ENVIRONMENT"              = "Development"
            "ASPNETCORE_URLS"                     = $cloudBaseUrl
            "ERP_RUNTIME_MODE"                    = "Cloud"
            "DevSeed__Enabled"                    = "true"
            "ConnectionStrings__DefaultConnection" = $cloudConn
            "Jwt__SigningKeyPath"                 = $signingKeyPath
        } `
        -stdoutLogPath (Join-Path $localStateDir "cloud-$CloudPort.out.log") `
        -stderrLogPath (Join-Path $localStateDir "cloud-$CloudPort.err.log")

    $branchHandle = Start-ErpNodeProcess `
        -workingDirectory $repoBackendRoot `
        -projectPath $apiProj `
        -environmentOverrides @{
            "ASPNETCORE_ENVIRONMENT"              = "Development"
            "ASPNETCORE_URLS"                     = $branchBaseUrl
            "ERP_RUNTIME_MODE"                    = "BranchLocal"
            "DevSeed__Enabled"                    = "false"
            "Sync__CloudBaseUrl"                  = $cloudBaseUrl
            "Sync__StateFilePath"                 = $branchStatePath
            "Sync__WorkerEnabled"                 = "true"
            "ConnectionStrings__DefaultConnection" = $branchConn
        } `
        -stdoutLogPath (Join-Path $localStateDir "branch-$BranchPort.out.log") `
        -stderrLogPath (Join-Path $localStateDir "branch-$BranchPort.err.log")

    $cloudCaps = Wait-ForHttpReady -url "$cloudBaseUrl/api/v1/canonical/capabilities" -label "Cloud API" -process $cloudHandle.Process
    $branchStatus = Wait-ForHttpReady -url "$branchBaseUrl/api/v1/local-node/status" -label "BranchLocal API" -process $branchHandle.Process

    Write-Host "`n=================================================================" -ForegroundColor Green
    Write-Host "  Dual-Node Demo Environment is LIVE!" -ForegroundColor Green
    Write-Host "=================================================================" -ForegroundColor Green
    Write-Host "  Cloud API       : $cloudBaseUrl  (Swagger: $cloudBaseUrl/swagger)" -ForegroundColor White
    Write-Host "    Mode / Stage  : $($cloudCaps.runtime_mode) / Stage $($cloudCaps.stage)  (DB: $CloudDbName)" -ForegroundColor Gray
    Write-Host "  BranchLocal API : $branchBaseUrl  (Swagger: $branchBaseUrl/swagger)" -ForegroundColor White
    Write-Host "    Mode / Status : $($branchStatus.runtime_mode) / Enrolled=$($branchStatus.is_enrolled)  (DB: $BranchDbName)" -ForegroundColor Gray
    if ($branchStatus.is_enrolled) {
        Write-Host "    Bound Branch  : $($branchStatus.branch_code) ($($branchStatus.branch_id))" -ForegroundColor Gray
    }
    Write-Host "  Logs Directory  : $localStateDir" -ForegroundColor Gray
    Write-Host "`n  Next Steps (in a second PowerShell terminal inside apps/erp-backend):" -ForegroundColor Cyan
    Write-Host "    1) Provision a fresh Organization + mint a Branch Enrollment Token:" -ForegroundColor White
    Write-Host "       .\provision-demo-org.ps1" -ForegroundColor Yellow
    Write-Host "    2) Or provision AND auto-activate BranchLocal in one step:" -ForegroundColor White
    Write-Host "       .\provision-demo-org.ps1 -ActivateBranch" -ForegroundColor Yellow
    Write-Host "    3) Check BranchLocal status anytime:" -ForegroundColor White
    Write-Host "       Invoke-RestMethod $branchBaseUrl/api/v1/local-node/status" -ForegroundColor Yellow
    Write-Host "    4) Reset BranchLocal state for a fresh demo (Development-only):" -ForegroundColor White
    Write-Host "       Invoke-RestMethod -Method Post $branchBaseUrl/api/v1/local-node/reset" -ForegroundColor Yellow
    Write-Host "`n  Press Ctrl+C to stop BOTH Cloud and BranchLocal APIs cleanly." -ForegroundColor Cyan

    while (-not $cloudHandle.Process.HasExited -and -not $branchHandle.Process.HasExited) {
        Start-Sleep -Milliseconds 500
    }

    if ($cloudHandle.Process.HasExited) {
        Write-Warning "Cloud API exited unexpectedly (code $($cloudHandle.Process.ExitCode)). Check $localStateDir\cloud-$CloudPort.err.log"
    }
    if ($branchHandle.Process.HasExited) {
        Write-Warning "BranchLocal API exited unexpectedly (code $($branchHandle.Process.ExitCode)). Check $localStateDir\branch-$BranchPort.err.log"
    }
}
finally {
    Write-Host "`nStopping dual-node demo processes..." -ForegroundColor Yellow
    foreach ($handle in @($branchHandle, $cloudHandle)) {
        if ($null -ne $handle) {
            try {
                if ($null -ne $handle.Process -and -not $handle.Process.HasExited) {
                    $handle.Process.Kill()
                    $handle.Process.WaitForExit(5000) | Out-Null
                }
            }
            catch { }

            try { if ($null -ne $handle.OutEvent) { Unregister-Event -SubscriptionId $handle.OutEvent.Id -ErrorAction SilentlyContinue } } catch { }
            try { if ($null -ne $handle.ErrEvent) { Unregister-Event -SubscriptionId $handle.ErrEvent.Id -ErrorAction SilentlyContinue } } catch { }
            try { if ($null -ne $handle.OutWriter) { $handle.OutWriter.Dispose() } } catch { }
            try { if ($null -ne $handle.ErrWriter) { $handle.ErrWriter.Dispose() } } catch { }
            try { if ($null -ne $handle.Process) { $handle.Process.Dispose() } } catch { }
        }
    }
    Write-Host "All demo processes stopped cleanly." -ForegroundColor Green
}

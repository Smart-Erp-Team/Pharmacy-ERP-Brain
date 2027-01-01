using System.Security;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Npgsql;
using PharmacyERP.Infrastructure.BackgroundServices.Sync;

namespace PharmacyERP.Infrastructure.Services.Context;

/// <summary>
/// Persists a <c>BranchLocal</c> node's self-enrolled state in a local JSON file while protecting
/// <see cref="BranchNodeState.RuntimeCredential"/> using <see cref="IDataProtectionProvider"/> so
/// plaintext runtime credentials are never written to disk or emitted to logs (GA-014).
/// </summary>
public sealed class FileBranchNodeStateStore : IBranchNodeStateStore
{
    private const string ProtectorPurpose = "PharmacyERP.BranchLocal.NodeState.RuntimeCredential.v1";

    private static readonly JsonSerializerOptions StorageJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly IDataProtector _protector;
    private readonly ILogger<FileBranchNodeStateStore> _logger;
    private readonly object _syncLock = new();

    private bool _loadedFromDisk;
    private BranchNodeState? _cachedState;

    public FileBranchNodeStateStore(
        IConfiguration configuration,
        IOptions<BranchSyncWorkerOptions> syncOptions,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<FileBranchNodeStateStore> logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(syncOptions);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        StateFilePath = ResolveStateFilePath(configuration, syncOptions.Value);
    }

    /// <inheritdoc />
    public string StateFilePath { get; }

    /// <inheritdoc />
    public BranchNodeState? GetCurrentState()
    {
        lock (_syncLock)
        {
            if (!_loadedFromDisk)
            {
                _cachedState = TryLoadFromDiskLocked();
                _loadedFromDisk = true;
            }

            return _cachedState;
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(BranchNodeState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ct.ThrowIfCancellationRequested();

        if (state.OrganizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(state));
        if (state.BranchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(state));
        if (string.IsNullOrWhiteSpace(state.CloudBaseUrl))
            throw new ArgumentException("CloudBaseUrl is required.", nameof(state));
        if (string.IsNullOrWhiteSpace(state.RuntimeCredential))
            throw new ArgumentException("RuntimeCredential is required.", nameof(state));

        var normalizedState = state with
        {
            BranchCode = string.IsNullOrWhiteSpace(state.BranchCode) ? null : state.BranchCode.Trim(),
            BranchName = string.IsNullOrWhiteSpace(state.BranchName) ? null : state.BranchName.Trim(),
            CloudBaseUrl = state.CloudBaseUrl.Trim().TrimEnd('/'),
            RuntimeCredential = state.RuntimeCredential.Trim()
        };

        var protectedCredential = _protector.Protect(normalizedState.RuntimeCredential);
        var document = new PersistedBranchNodeStateDocument(
            OrganizationId: normalizedState.OrganizationId,
            BranchId: normalizedState.BranchId,
            BranchCode: normalizedState.BranchCode,
            BranchName: normalizedState.BranchName,
            CloudBaseUrl: normalizedState.CloudBaseUrl,
            ProtectedRuntimeCredential: protectedCredential,
            CredentialExpiresAt: normalizedState.CredentialExpiresAt,
            EnrolledAtUtc: normalizedState.EnrolledAtUtc,
            LastBootstrapAtUtc: normalizedState.LastBootstrapAtUtc,
            CredentialIssuedAtUtc: normalizedState.CredentialIssuedAtUtc);

        var serialized = JsonSerializer.Serialize(document, StorageJsonOptions);

        lock (_syncLock)
        {
            ct.ThrowIfCancellationRequested();
            WriteAtomicallyLocked(serialized);
            _cachedState = normalizedState;
            _loadedFromDisk = true;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateBootstrapMetadataAsync(
        Guid organizationId,
        Guid branchId,
        string? branchCode,
        string? branchName,
        DateTimeOffset lastBootstrapAtUtc,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        lock (_syncLock)
        {
            if (!_loadedFromDisk)
            {
                _cachedState = TryLoadFromDiskLocked();
                _loadedFromDisk = true;
            }

            if (_cachedState is null
                || _cachedState.OrganizationId != organizationId
                || _cachedState.BranchId != branchId)
            {
                return Task.CompletedTask;
            }

            var updated = _cachedState with
            {
                BranchCode = string.IsNullOrWhiteSpace(branchCode) ? _cachedState.BranchCode : branchCode.Trim(),
                BranchName = string.IsNullOrWhiteSpace(branchName) ? _cachedState.BranchName : branchName.Trim(),
                LastBootstrapAtUtc = lastBootstrapAtUtc
            };

            var protectedCredential = _protector.Protect(updated.RuntimeCredential);
            var document = new PersistedBranchNodeStateDocument(
                OrganizationId: updated.OrganizationId,
                BranchId: updated.BranchId,
                BranchCode: updated.BranchCode,
                BranchName: updated.BranchName,
                CloudBaseUrl: updated.CloudBaseUrl,
                ProtectedRuntimeCredential: protectedCredential,
                CredentialExpiresAt: updated.CredentialExpiresAt,
                EnrolledAtUtc: updated.EnrolledAtUtc,
                LastBootstrapAtUtc: updated.LastBootstrapAtUtc,
                CredentialIssuedAtUtc: updated.CredentialIssuedAtUtc);

            var serialized = JsonSerializer.Serialize(document, StorageJsonOptions);
            WriteAtomicallyLocked(serialized);
            _cachedState = updated;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task UpdateCredentialAsync(
        Guid organizationId,
        Guid branchId,
        string runtimeCredential,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct = default)
    {
        if (organizationId == Guid.Empty)
            throw new ArgumentException("OrganizationId is required.", nameof(organizationId));
        if (branchId == Guid.Empty)
            throw new ArgumentException("BranchId is required.", nameof(branchId));
        if (string.IsNullOrWhiteSpace(runtimeCredential))
            throw new ArgumentException("RuntimeCredential is required.", nameof(runtimeCredential));

        ct.ThrowIfCancellationRequested();

        var normalizedCredential = runtimeCredential.Trim();

        lock (_syncLock)
        {
            if (!_loadedFromDisk)
            {
                _cachedState = TryLoadFromDiskLocked();
                _loadedFromDisk = true;
            }

            if (_cachedState is null
                || _cachedState.OrganizationId != organizationId
                || _cachedState.BranchId != branchId)
            {
                throw new InvalidOperationException(
                    "Cannot update runtime credential because no matching enrolled branch state exists in the local node state store.");
            }

            var updated = _cachedState with
            {
                RuntimeCredential = normalizedCredential,
                CredentialIssuedAtUtc = issuedAtUtc,
                CredentialExpiresAt = expiresAtUtc
            };

            var protectedCredential = _protector.Protect(updated.RuntimeCredential);
            var document = new PersistedBranchNodeStateDocument(
                OrganizationId: updated.OrganizationId,
                BranchId: updated.BranchId,
                BranchCode: updated.BranchCode,
                BranchName: updated.BranchName,
                CloudBaseUrl: updated.CloudBaseUrl,
                ProtectedRuntimeCredential: protectedCredential,
                CredentialExpiresAt: updated.CredentialExpiresAt,
                EnrolledAtUtc: updated.EnrolledAtUtc,
                LastBootstrapAtUtc: updated.LastBootstrapAtUtc,
                CredentialIssuedAtUtc: updated.CredentialIssuedAtUtc);

            var serialized = JsonSerializer.Serialize(document, StorageJsonOptions);
            WriteAtomicallyLocked(serialized);
            _cachedState = updated;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        lock (_syncLock)
        {
            if (File.Exists(StateFilePath))
            {
                File.Delete(StateFilePath);
            }

            _cachedState = null;
            _loadedFromDisk = true;
        }

        return Task.CompletedTask;
    }

    private BranchNodeState? TryLoadFromDiskLocked()
    {
        if (!File.Exists(StateFilePath))
        {
            return null;
        }

        try
        {
            var rawJson = File.ReadAllText(StateFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return null;
            }

            var document = JsonSerializer.Deserialize<PersistedBranchNodeStateDocument>(rawJson, StorageJsonOptions);
            if (document is null
                || document.OrganizationId == Guid.Empty
                || document.BranchId == Guid.Empty
                || string.IsNullOrWhiteSpace(document.CloudBaseUrl)
                || string.IsNullOrWhiteSpace(document.ProtectedRuntimeCredential))
            {
                _logger.LogWarning(
                    "Local branch node state file at {StateFilePath} is incomplete; treating node as unenrolled.",
                    StateFilePath);
                return null;
            }

            var clearCredential = _protector.Unprotect(document.ProtectedRuntimeCredential);
            if (string.IsNullOrWhiteSpace(clearCredential))
            {
                return null;
            }

            return new BranchNodeState(
                OrganizationId: document.OrganizationId,
                BranchId: document.BranchId,
                BranchCode: document.BranchCode,
                BranchName: document.BranchName,
                CloudBaseUrl: document.CloudBaseUrl.Trim().TrimEnd('/'),
                RuntimeCredential: clearCredential,
                CredentialExpiresAt: document.CredentialExpiresAt,
                EnrolledAtUtc: document.EnrolledAtUtc,
                LastBootstrapAtUtc: document.LastBootstrapAtUtc,
                CredentialIssuedAtUtc: document.CredentialIssuedAtUtc);
        }
        catch (CryptographicException)
        {
            // Never log the ciphertext or credential value; key-ring rotation simply requires re-enrollment.
            _logger.LogWarning(
                "Could not decrypt local branch node credential at {StateFilePath} (DataProtection key mismatch). Treating node as unenrolled.",
                StateFilePath);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or SecurityException)
        {
            _logger.LogWarning(
                ex,
                "Failed to read local branch node state file at {StateFilePath}; treating node as unenrolled.",
                StateFilePath);
            return null;
        }
    }

    private void WriteAtomicallyLocked(string serializedJson)
    {
        var directory = Path.GetDirectoryName(StateFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{StateFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, serializedJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, StateFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    internal static string ResolveStateFilePath(IConfiguration configuration, BranchSyncWorkerOptions syncOptions)
    {
        var configuredPath = !string.IsNullOrWhiteSpace(syncOptions.StateFilePath)
            ? syncOptions.StateFilePath
            : configuration["Sync:StateFilePath"];

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return Path.GetFullPath(configuredPath.Trim());
        }

        var instanceDiscriminator = BuildInstanceDiscriminator(configuration);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(instanceDiscriminator));
        var shortHash = Convert.ToHexString(hashBytes)[..12].ToLowerInvariant();
        var fileName = $"branch-node-state-{shortHash}.json";

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var appDataDir = Path.Combine(localAppData, "PharmacyERP");
            if (CanWriteDirectory(appDataDir))
            {
                return Path.Combine(appDataDir, fileName);
            }
        }

        return Path.Combine(AppContext.BaseDirectory, ".local-state", fileName);
    }

    private static string BuildInstanceDiscriminator(IConfiguration configuration)
    {
        var rawConnection = configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
        var dbIdentity = rawConnection;

        if (!string.IsNullOrWhiteSpace(rawConnection))
        {
            try
            {
                var builder = new NpgsqlConnectionStringBuilder(rawConnection);
                dbIdentity = $"{builder.Host?.Trim().ToLowerInvariant()}:{builder.Port}/{builder.Database?.Trim().ToLowerInvariant()}";
            }
            catch (ArgumentException)
            {
                // Fall back to raw connection string hash input without ever exposing it.
            }
        }

        var urls = (configuration["ASPNETCORE_URLS"] ?? configuration["urls"] ?? string.Empty).Trim().ToLowerInvariant();
        return $"{dbIdentity}|{urls}";
    }

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probePath = Path.Combine(directory, $".state-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probePath, "ok");
            File.Delete(probePath);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
            return false;
        }
    }

    private sealed record PersistedBranchNodeStateDocument(
        Guid OrganizationId,
        Guid BranchId,
        string? BranchCode,
        string? BranchName,
        string CloudBaseUrl,
        string ProtectedRuntimeCredential,
        DateTimeOffset? CredentialExpiresAt,
        DateTimeOffset EnrolledAtUtc,
        DateTimeOffset? LastBootstrapAtUtc,
        DateTimeOffset? CredentialIssuedAtUtc = null);
}

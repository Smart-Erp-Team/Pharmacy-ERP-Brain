"""Safe, tenant-isolated model artifact storage (D-33, OD-13, BB-24 group 5).

Security invariants enforced here:
* Only non-executable formats `'lightgbm_txt'` (`.txt`) and `'json'` (`.json`) are accepted.
  Pickle and joblib are strictly forbidden.
* Every persisted path is relative to the artifact root and strictly contained under
  `models/{tenant_id}/<filename>` (matches `ck_model_registry__artifact_path_relative`).
* Absolute paths, drive letters, `..` traversal, backslashes, null bytes, and symlinks escaping
  the tenant directory are rejected with `ArtifactIntegrityError`.
* Writes are atomic (`temp file -> flush -> fsync -> os.replace`).
* Reads verify lowercase 64-hex SHA-256 using constant-time `hmac.compare_digest` before returning.
"""

from __future__ import annotations

import hashlib
import hmac
import os
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Literal, Protocol
from uuid import UUID, uuid4

from brain.forecasting.errors import ArtifactIntegrityError, ArtifactNotFoundError

ArtifactFormat = Literal["lightgbm_txt", "json"]

ALLOWED_ARTIFACT_FORMATS: frozenset[str] = frozenset({"lightgbm_txt", "json"})
FORMAT_EXTENSIONS: dict[ArtifactFormat, str] = {
    "lightgbm_txt": ".txt",
    "json": ".json",
}
_SAFE_FILENAME_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$")
_SHA256_RE = re.compile(r"^[0-9a-f]{64}$")


@dataclass(frozen=True, slots=True)
class StoredArtifact:
    """Metadata returned after an atomic, integrity-checked artifact write."""

    relative_path: str
    artifact_format: ArtifactFormat
    sha256: str
    size_bytes: int


class ArtifactStore(Protocol):
    """Storage abstraction decoupling forecasting from local disk vs future object storage."""

    def write(
        self,
        tenant_id: UUID,
        filename: str,
        payload: bytes,
        *,
        artifact_format: ArtifactFormat,
    ) -> StoredArtifact: ...

    def read_verified(
        self,
        tenant_id: UUID,
        relative_path: str,
        expected_sha256: str,
    ) -> bytes: ...

    def exists(self, tenant_id: UUID, relative_path: str) -> bool: ...

    def delete(self, tenant_id: UUID, relative_path: str) -> bool: ...


def compute_bytes_sha256(payload: bytes) -> str:
    """Return 64 lowercase hex SHA-256 digest of `payload`."""
    return hashlib.sha256(payload).hexdigest()


def validate_sha256_hex(digest: str) -> str:
    """Ensure `digest` matches PostgreSQL CHECK `^[0-9a-f]{64}$`."""
    if not _SHA256_RE.match(digest):
        raise ArtifactIntegrityError("expected_sha256 must be 64 lowercase hexadecimal characters")
    return digest


def validate_artifact_format(artifact_format: str) -> ArtifactFormat:
    """Allow only `'lightgbm_txt'` and `'json'` (D-33 / OD-13); refuse pickle/joblib."""
    if artifact_format not in ALLOWED_ARTIFACT_FORMATS:
        raise ArtifactIntegrityError(
            f"unsupported or unsafe artifact_format {artifact_format!r}; "
            "only 'lightgbm_txt' and 'json' are permitted (D-33, OD-13)"
        )
    return artifact_format  # type: ignore[return-value]


def validate_filename(filename: str, artifact_format: ArtifactFormat) -> str:
    """Validate a single-segment filename and its extension for `artifact_format`."""
    if (
        not filename
        or "\x00" in filename
        or "/" in filename
        or "\\" in filename
        or ".." in filename
    ):
        raise ArtifactIntegrityError(f"unsafe artifact filename: {filename!r}")
    if not _SAFE_FILENAME_RE.match(filename):
        raise ArtifactIntegrityError(f"invalid artifact filename format: {filename!r}")
    expected_ext = FORMAT_EXTENSIONS[artifact_format]
    if not filename.endswith(expected_ext):
        raise ArtifactIntegrityError(
            f"artifact filename {filename!r} must end with {expected_ext!r} for format {artifact_format!r}"
        )
    return filename


def validate_relative_path_for_tenant(tenant_id: UUID, relative_path: str) -> str:
    """Enforce `models/{tenant_id}/<filename>` with no traversal, drive letters, or cross-tenant access."""
    if not relative_path or "\x00" in relative_path:
        raise ArtifactIntegrityError("artifact path must be a non-empty string without null bytes")
    if (
        "\\" in relative_path
        or relative_path.startswith("/")
        or re.match(r"^[A-Za-z]:", relative_path)
    ):
        raise ArtifactIntegrityError(
            f"artifact path must be relative POSIX path without drive prefix: {relative_path!r}"
        )
    if ".." in relative_path.split("/"):
        raise ArtifactIntegrityError(
            f"parent traversal is forbidden in artifact path: {relative_path!r}"
        )

    expected_prefix = f"models/{tenant_id}/"
    if not relative_path.startswith(expected_prefix):
        raise ArtifactIntegrityError(
            f"artifact path {relative_path!r} escapes tenant prefix {expected_prefix!r}"
        )
    filename = relative_path[len(expected_prefix) :]
    if "/" in filename or not _SAFE_FILENAME_RE.match(filename):
        raise ArtifactIntegrityError(
            f"artifact path must point to a direct file under {expected_prefix!r}: {relative_path!r}"
        )
    if not any(filename.endswith(ext) for ext in FORMAT_EXTENSIONS.values()):
        raise ArtifactIntegrityError(f"artifact path has disallowed extension: {relative_path!r}")
    return relative_path


class LocalFilesystemArtifactStore:
    """Local volume implementation of `ArtifactStore` rooted at `MODEL_ARTIFACT_ROOT`."""

    def __init__(self, root_dir: str | Path) -> None:
        root = Path(root_dir)
        if not str(root_dir).strip():
            raise ArtifactIntegrityError("artifact root_dir must not be empty")
        self._root = root.resolve()

    @property
    def root_dir(self) -> Path:
        return self._root

    def _tenant_dir(self, tenant_id: UUID) -> Path:
        return (self._root / "models" / str(tenant_id)).resolve()

    def _resolve_target(self, tenant_id: UUID, relative_path: str) -> Path:
        clean_rel = validate_relative_path_for_tenant(tenant_id, relative_path)
        tenant_dir = self._tenant_dir(tenant_id)
        candidate = self._root / clean_rel
        # Check symlink before resolving to prevent symlink escape attacks.
        if candidate.is_symlink():
            raise ArtifactIntegrityError(
                f"symlinks are forbidden in artifact storage: {clean_rel!r}"
            )
        resolved = candidate.resolve()
        if not resolved.is_relative_to(tenant_dir):
            raise ArtifactIntegrityError(
                f"resolved artifact path escapes tenant directory: {clean_rel!r}"
            )
        return resolved

    def write(
        self,
        tenant_id: UUID,
        filename: str,
        payload: bytes,
        *,
        artifact_format: ArtifactFormat,
    ) -> StoredArtifact:
        validated_format = validate_artifact_format(artifact_format)
        clean_name = validate_filename(filename, validated_format)
        relative_path = f"models/{tenant_id}/{clean_name}"
        target = self._resolve_target(tenant_id, relative_path)
        tenant_dir = target.parent
        tenant_dir.mkdir(parents=True, exist_ok=True)

        if target.is_symlink():
            raise ArtifactIntegrityError(
                f"refusing to overwrite symlink artifact: {relative_path!r}"
            )

        digest = compute_bytes_sha256(payload)
        tmp_path = tenant_dir / f".tmp-{uuid4().hex}"
        try:
            with open(tmp_path, "wb") as handle:
                handle.write(payload)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(tmp_path, target)
        except Exception:
            if tmp_path.exists():
                tmp_path.unlink(missing_ok=True)
            raise

        return StoredArtifact(
            relative_path=relative_path,
            artifact_format=validated_format,
            sha256=digest,
            size_bytes=len(payload),
        )

    def read_verified(
        self,
        tenant_id: UUID,
        relative_path: str,
        expected_sha256: str,
    ) -> bytes:
        expected = validate_sha256_hex(expected_sha256)
        target = self._resolve_target(tenant_id, relative_path)
        if not target.exists() or not target.is_file():
            raise ArtifactNotFoundError(f"model artifact not found: {relative_path!r}")
        if target.is_symlink():
            raise ArtifactIntegrityError(
                f"symlinks are forbidden in artifact storage: {relative_path!r}"
            )

        payload = target.read_bytes()
        actual = compute_bytes_sha256(payload)
        if not hmac.compare_digest(actual, expected):
            raise ArtifactIntegrityError(
                f"SHA-256 mismatch for artifact {relative_path!r}: "
                f"expected {expected}, got {actual}"
            )
        return payload

    def exists(self, tenant_id: UUID, relative_path: str) -> bool:
        target = self._resolve_target(tenant_id, relative_path)
        return target.exists() and target.is_file() and not target.is_symlink()

    def delete(self, tenant_id: UUID, relative_path: str) -> bool:
        target = self._resolve_target(tenant_id, relative_path)
        if not target.exists():
            return False
        if target.is_symlink() or not target.is_file():
            raise ArtifactIntegrityError(
                f"refusing to delete non-regular artifact: {relative_path!r}"
            )
        target.unlink()
        return True

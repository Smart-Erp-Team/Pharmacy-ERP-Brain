from __future__ import annotations

from pathlib import Path
from uuid import UUID

import pytest

from brain.forecasting.artifacts import (
    LocalFilesystemArtifactStore,
    compute_bytes_sha256,
    validate_artifact_format,
)
from brain.forecasting.errors import ArtifactIntegrityError, ArtifactNotFoundError

TENANT_A = UUID("00000000-0000-0000-0000-000000000001")
TENANT_B = UUID("00000000-0000-0000-0000-000000000002")


def test_local_artifact_store_atomic_write_read_exists_delete(tmp_path: Path) -> None:
    store = LocalFilesystemArtifactStore(tmp_path)
    payload = b"tree\nversion=v4\n"

    stored = store.write(
        TENANT_A,
        "shared-lgbm-v1.txt",
        payload,
        artifact_format="lightgbm_txt",
    )
    assert stored.relative_path == f"models/{TENANT_A}/shared-lgbm-v1.txt"
    assert stored.artifact_format == "lightgbm_txt"
    assert stored.sha256 == compute_bytes_sha256(payload)
    assert stored.size_bytes == len(payload)

    assert store.exists(TENANT_A, stored.relative_path) is True
    loaded = store.read_verified(TENANT_A, stored.relative_path, stored.sha256)
    assert loaded == payload

    assert store.delete(TENANT_A, stored.relative_path) is True
    assert store.exists(TENANT_A, stored.relative_path) is False
    assert store.delete(TENANT_A, stored.relative_path) is False


def test_artifact_store_refuses_pickle_joblib_and_bad_extensions(tmp_path: Path) -> None:
    store = LocalFilesystemArtifactStore(tmp_path)

    for bad_format in ("pickle", "joblib", "onnx", ""):
        with pytest.raises(ArtifactIntegrityError):
            validate_artifact_format(bad_format)

    with pytest.raises(ArtifactIntegrityError):
        store.write(TENANT_A, "model.pkl", b"data", artifact_format="lightgbm_txt")

    with pytest.raises(ArtifactIntegrityError):
        store.write(TENANT_A, "model.txt", b"{}", artifact_format="json")


@pytest.mark.parametrize(
    "bad_path",
    [
        "/var/lib/brain/models/x.txt",
        "C:/models/x.txt",
        f"models/{TENANT_A}/../{TENANT_B}/x.txt",
        f"models/{TENANT_A}\\x.txt",
        f"models/{TENANT_B}/x.txt",
        "models/shared.txt",
        "",
    ],
)
def test_artifact_store_enforces_tenant_containment_and_blocks_traversal(
    tmp_path: Path, bad_path: str
) -> None:
    store = LocalFilesystemArtifactStore(tmp_path)
    dummy_sha = "a" * 64

    with pytest.raises(ArtifactIntegrityError):
        store.read_verified(TENANT_A, bad_path, dummy_sha)

    with pytest.raises(ArtifactIntegrityError):
        store.exists(TENANT_A, bad_path)

    with pytest.raises(ArtifactIntegrityError):
        store.delete(TENANT_A, bad_path)


def test_artifact_store_detects_tampering_and_missing_files(tmp_path: Path) -> None:
    store = LocalFilesystemArtifactStore(tmp_path)
    stored = store.write(TENANT_A, "m1.txt", b"original-booster", artifact_format="lightgbm_txt")

    # Tenant B cannot read Tenant A's artifact even with the valid SHA-256
    with pytest.raises(ArtifactIntegrityError):
        store.read_verified(TENANT_B, stored.relative_path, stored.sha256)

    # Tamper bytes on disk -> SHA-256 verification must fail
    disk_file = tmp_path / stored.relative_path
    disk_file.write_bytes(b"tampered-booster")
    with pytest.raises(ArtifactIntegrityError):
        store.read_verified(TENANT_A, stored.relative_path, stored.sha256)

    # Non-existent file under valid tenant path raises ArtifactNotFoundError
    with pytest.raises(ArtifactNotFoundError):
        store.read_verified(TENANT_A, f"models/{TENANT_A}/missing.txt", stored.sha256)

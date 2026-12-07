"""Every Brain contract fixture validates (or fails) against its schema.

Covers contracts/ai-output/fixtures/{valid,invalid}: valid files must pass, invalid files must fail
(BB-02 criterion (b), limited to the Brain contracts).
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator
from referencing import Registry, Resource

AI_OUTPUT = Path(__file__).resolve().parents[4] / "contracts" / "ai-output"


def _registry() -> Registry:
    resources = []
    for path in (AI_OUTPUT / "schemas").rglob("*.json"):
        contents = json.loads(path.read_text(encoding="utf-8"))
        resources.append((path.as_uri(), Resource.from_contents(contents)))
    return Registry().with_resources(resources)


REGISTRY = _registry()


def _validator(schema_ref: str) -> Draft202012Validator:
    uri = (AI_OUTPUT / schema_ref).as_uri()
    return Draft202012Validator(
        {"$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": uri}, registry=REGISTRY
    )


def _fixtures(kind: str) -> list[Path]:
    return sorted((AI_OUTPUT / "fixtures" / kind / "brain").rglob("*.json"))


@pytest.mark.parametrize("path", _fixtures("valid"), ids=lambda p: str(p.relative_to(AI_OUTPUT)))
def test_valid_fixture_passes(path: Path) -> None:
    fixture = json.loads(path.read_text(encoding="utf-8"))
    errors = list(_validator(fixture["$schema_ref"]).iter_errors(fixture["document"]))
    assert errors == [], [e.message for e in errors]


@pytest.mark.parametrize("path", _fixtures("invalid"), ids=lambda p: str(p.relative_to(AI_OUTPUT)))
def test_invalid_fixture_fails(path: Path) -> None:
    fixture = json.loads(path.read_text(encoding="utf-8"))
    assert list(_validator(fixture["$schema_ref"]).iter_errors(fixture["document"])) != []


def test_schemas_are_valid_draft_2020_12() -> None:
    for path in (AI_OUTPUT / "schemas").rglob("*.json"):
        Draft202012Validator.check_schema(json.loads(path.read_text(encoding="utf-8")))

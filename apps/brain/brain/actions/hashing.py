"""SHA-256 of the RFC 8785 (JCS) canonical JSON of a proposal's arguments (D-13).

Approvals and executions are bound to this hash in the database, so it must match
``contracts/ai-output/fixtures/hash/golden_vectors.json`` byte for byte. Arguments hold only objects, arrays,
strings, numbers, booleans and null.
"""

from __future__ import annotations

import hashlib
import json
import math
from collections.abc import Mapping
from decimal import Decimal
from typing import Any


def _number(value: float | int | Decimal) -> str:
    if isinstance(value, bool):  # pragma: no cover - handled by the caller
        raise TypeError("bool is not a number")
    if isinstance(value, Decimal):
        value = float(value)
    if isinstance(value, int):
        if abs(value) > 2**53:
            raise ValueError("integer outside the IEEE 754 double range used by JCS")
        return str(value)
    if not math.isfinite(value):
        raise ValueError("NaN and infinity have no JSON form")
    if value == 0:
        return "0"
    if value.is_integer() and abs(value) < 1e21:
        return str(int(value))
    text = repr(value)  # shortest round-trip form, as ECMAScript Number.prototype.toString
    if "e" in text:
        mantissa, exponent = text.split("e")
        exp = int(exponent)
        if -7 < exp < 21:
            return format(Decimal(text), "f")
        return f"{mantissa}e{'+' if exp > 0 else '-'}{abs(exp)}"
    return text


def _utf16_key(key: str) -> list[int]:
    return list(key.encode("utf-16-be"))


def _write(value: Any, out: list[str]) -> None:
    if value is None:
        out.append("null")
    elif value is True:
        out.append("true")
    elif value is False:
        out.append("false")
    elif isinstance(value, str):
        out.append(json.dumps(value, ensure_ascii=False))
    elif isinstance(value, (int, float, Decimal)):
        out.append(_number(value))
    elif isinstance(value, Mapping):
        out.append("{")
        for i, key in enumerate(sorted(value, key=_utf16_key)):
            if not isinstance(key, str):
                raise TypeError("object keys must be strings")
            if i:
                out.append(",")
            out.append(json.dumps(key, ensure_ascii=False))
            out.append(":")
            _write(value[key], out)
        out.append("}")
    elif isinstance(value, (list, tuple)):
        out.append("[")
        for i, item in enumerate(value):
            if i:
                out.append(",")
            _write(item, out)
        out.append("]")
    else:
        raise TypeError(f"{type(value).__name__} has no JSON form")


class JcsHasher:
    """``brain.ports.ArgumentsHasher``."""

    def canonical_json(self, arguments: Mapping[str, object]) -> str:
        out: list[str] = []
        _write(arguments, out)
        return "".join(out)

    def sha256(self, arguments: Mapping[str, object]) -> str:
        return hashlib.sha256(self.canonical_json(arguments).encode("utf-8")).hexdigest()

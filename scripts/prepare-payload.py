"""Build fixed resource data for the C# runtime; never writes a game directory."""
from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import struct
import sys
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]
WORKSPACE = PROJECT.parent
LEGACY = WORKSPACE / "ZeusTools/reference/localization"
sys.path.insert(0, str(LEGACY))
from installer.payload import Payload, RESOLUTIONS


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def differences(base, target):
    if len(base) != len(target):
        raise ValueError("canonical image size changed")
    result = []
    start = None
    for index, (left, right) in enumerate(zip(base, target)):
        if left != right and start is None:
            start = index
        elif left == right and start is not None:
            result.append([start, target[start:index].hex()])
            start = None
    if start is not None:
        result.append([start, target[start:].hex()])
    return result


DELTA_MAGIC = b"ZTDLT01\0"
MAX_DELTA_BYTES = 8 * 1024 * 1024
TEXT_ASSETS = (
    "model-capabilities.json", "model-field-schema.json", "figure-field-schema.json",
    "t20-version-identities.json", "model-bilingual-labels.json", "entity-contract.json",
)


def encode_delta(base, target):
    patches = differences(base, target)
    result = bytearray(DELTA_MAGIC + struct.pack("<II", len(target), len(patches)))
    for offset, value in patches:
        raw = bytes.fromhex(value)
        result.extend(struct.pack("<II", offset, len(raw)))
        result.extend(raw)
    if len(result) > MAX_DELTA_BYTES:
        raise ValueError("delta exceeds fixed maximum")
    return bytes(result)


def apply_delta(base, encoded, expected_length):
    if len(base) != expected_length or not 16 <= len(encoded) <= MAX_DELTA_BYTES or encoded[:8] != DELTA_MAGIC:
        raise ValueError("invalid delta header or base length")
    length, count = struct.unpack_from("<II", encoded, 8)
    if length != expected_length or count > length:
        raise ValueError("invalid delta declaration")
    result = bytearray(base)
    cursor, end = 16, 0
    for _ in range(count):
        if cursor + 8 > len(encoded):
            raise ValueError("truncated delta range")
        offset, size = struct.unpack_from("<II", encoded, cursor)
        cursor += 8
        if not size or offset < end or offset > length or size > length - offset or size > len(encoded) - cursor:
            raise ValueError("overlapping, out-of-range or truncated delta")
        result[offset:offset + size] = encoded[cursor:cursor + size]
        cursor += size
        end = offset + size
    if cursor != len(encoded):
        raise ValueError("trailing delta bytes")
    return bytes(result)


def write_compressed_text(destination, metadata_bytes):
    rows = []
    values = [("ZeusTweaker." + ("version-identities.json" if name == "t20-version-identities.json" else name),
               PROJECT / "assets" / name, "text-resources/" + name + ".gz") for name in TEXT_ASSETS]
    values.append(("ZeusTools.unified-payload.json", destination / "unified-payload.json", "unified-payload.json.gz"))
    for resource, source, packed_path in values:
        raw = metadata_bytes if resource == "ZeusTools.unified-payload.json" else source.read_bytes()
        if len(raw) > 8 * 1024 * 1024:
            raise ValueError("compressed text exceeds fixed maximum")
        json.loads(raw.decode("utf-8-sig"))
        compressed = gzip.compress(raw, compresslevel=9, mtime=0)
        if gzip.decompress(compressed) != raw:
            raise ValueError("compressed text round trip differs")
        output = destination / packed_path
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_bytes(compressed)
        rows.append({"name": resource, "source": source.relative_to(WORKSPACE).as_posix(),
                     "bytes": len(raw), "sha256": digest(raw), "packed_path": packed_path,
                     "packed_bytes": len(compressed), "packed_sha256": digest(compressed)})
    identity = "using System;\nusing System.Collections.Generic;\nnamespace ZeusTweaker { internal static class CompressedTextIdentity {\n"
    identity += " internal static readonly IDictionary<string, CompressedTextRecord> Records = new Dictionary<string, CompressedTextRecord>(StringComparer.Ordinal) {\n"
    for row in rows:
        identity += '  {"%s", new CompressedTextRecord(%s, "%s", %s, "%s")},\n' % (
            row["name"], row["packed_bytes"], row["packed_sha256"], row["bytes"], row["sha256"])
    identity += " };\n} }\n"
    (PROJECT / "src/ZeusTools/CompressedTextIdentity.Generated.cs").write_text(identity, encoding="utf-8")
    (destination / "compressed-text-resources.json").write_text(json.dumps({"schema": 1, "resources": rows}, indent=2) + "\n", encoding="utf-8")
    return rows


def build(destination):
    destination = destination.resolve()
    destination.relative_to(WORKSPACE / "dist")
    frozen_path = WORKSPACE / "dist/ZeusTools/0.1-beta/payload/unified-payload.json"
    if destination == frozen_path.parent:
        raise ValueError("the schema1 payload is a read-only baseline")
    frozen_bytes = frozen_path.read_bytes()
    frozen = json.loads(frozen_bytes)
    frozen_images = {row["key"]: row for row in frozen["canonical_images"]}
    destination.mkdir(parents=True, exist_ok=True)
    payload = Payload.load(LEGACY / "installer_payload")
    records = {}
    resource_sets = {}
    generations = {}
    canonical = []
    known = {path: sorted(values) for path, values in payload.resource_hashes().items()}
    identity_sizes = {key: value["bytes"] for key, value in {
        **payload.manifest["objects"], **payload.manifest.get("identification_objects", {})
    }.items()}
    pack_path = destination / "unified-payload.bin"
    with pack_path.open("wb") as pack:
        def add(raw, delta_base=None):
            key = digest(raw)
            if key not in records:
                encoded = raw if delta_base is None else encode_delta(delta_base, raw)
                compressed = gzip.compress(encoded, compresslevel=9, mtime=0)
                record = {"encoding": "gzip", "offset": pack.tell(), "packed_bytes": len(compressed), "bytes": len(raw)}
                if delta_base is not None:
                    basis = digest(delta_base)
                    if basis not in records or records[basis]["encoding"] != "gzip":
                        raise ValueError("delta base must be an already registered full object")
                    record.update(encoding="gzip-delta-ranges-v1", base_object=basis,
                                  delta_bytes=len(encoded), delta_sha256=digest(encoded))
                    if apply_delta(delta_base, encoded, len(raw)) != raw:
                        raise ValueError("historical base reconstruction differs")
                records[key] = record
                pack.write(compressed)
                identity_sizes[key] = len(raw)
                if gzip.decompress(compressed) != encoded:
                    raise ValueError("resource round trip differs")
            return key

        for chinese in (False, True):
            for resolution in (None, *RESOLUTIONS):
                key = ("zh" if chinese else "en") + ":" + (resolution or "original")
                resource_sets[key] = {path: add(raw) for path, raw in sorted(
                    payload.desired_files(chinese, resolution, False).items())}
                generations[key] = [
                    {path: value[1] for path, value in variant.items()}
                    for variant in payload.resource_identities(chinese, resolution)
                ]
        ddraw = {path: add(raw) for path, raw in sorted(payload.ddraw_files().items())}
        current_compact = payload._image_for_layout("compact")
        for layout in ("source", "compact", "b042", "compact_previous", "compact_titles_previous"):
            try:
                base = payload._image_for_layout(layout)
            except ValueError:
                continue
            base_key = add(base, current_compact if layout in ("compact_previous", "compact_titles_previous") else None)
            chinese = layout != "source"
            for resolution in (None, *RESOLUTIONS):
                for animation in (False, True):
                    raw = payload._canonical_for_layout(layout, chinese, resolution, animation)
                    patches = differences(base, raw)
                    restored = bytearray(base)
                    for offset, value in patches:
                        b = bytes.fromhex(value)
                        restored[offset:offset + len(b)] = b
                    if bytes(restored) != raw:
                        raise ValueError("canonical reconstruction differs")
                    key = f"{layout}:{resolution or 'original'}:{int(animation)}"
                    if key not in frozen_images or digest(raw) != frozen_images[key]["sha256"]:
                        raise ValueError("canonical differs from the frozen schema1 identity: " + key)
                    canonical.append({
                        "key": key,
                        "layout": layout, "chinese": chinese, "resolution": resolution,
                        "animation": animation, "sha256": digest(raw),
                        "base_object": base_key, "patches": patches,
                    })
    packed = pack_path.read_bytes()
    metadata = {
        "schema": 2, "resources": resource_sets, "resource_generations": generations,
        "known_hashes": known, "identity_sizes": identity_sizes, "ddraw": ddraw,
        "resolutions": list(RESOLUTIONS), "canonical_images": canonical,
        "objects": records, "pack_bytes": len(packed), "pack_sha256": digest(packed),
        "source_manifest_sha256": digest((LEGACY / "installer_payload/manifest.json").read_bytes()),
        "source_archive_sha256": payload.manifest["archive"]["sha256"],
    }
    if set(records) != set(frozen["objects"]) or any(row["bytes"] != frozen["objects"][key]["bytes"] for key, row in records.items()):
        raise ValueError("decoded object set or sizes differ from schema1")
    if {row["key"]: row["sha256"] for row in canonical} != {key: row["sha256"] for key, row in frozen_images.items()}:
        raise ValueError("canonical key set differs from schema1")
    for field in ("resources", "resource_generations", "known_hashes", "identity_sizes", "ddraw", "resolutions"):
        if metadata[field] != frozen[field]:
            raise ValueError("retained identity metadata differs from schema1: " + field)
    encoded = (json.dumps(metadata, ensure_ascii=False, sort_keys=True, separators=(",", ":")) + "\n").encode("utf-8")
    (destination / "unified-payload.json").write_bytes(encoded)
    text_rows = write_compressed_text(destination, encoded)
    generated = PROJECT / "src/ZeusTools/UnifiedPayloadIdentity.Generated.cs"
    generated.write_text(
        'namespace ZeusTweaker { internal static class UnifiedPayloadIdentity {\n'
        f' internal const string ManifestSha256 = "{digest(encoded)}";\n'
        f' internal const string PackSha256 = "{digest(packed)}";\n'
        f' internal const long PackLength = {len(packed)}L;\n'
        '} }\n', encoding="utf-8")
    report = {
        "passed": True, "resource_objects": len(records), "resource_sets": len(resource_sets),
        "canonical_images": len(canonical), "decoded_object_sha256_verified": True,
        "canonical_reconstruction_verified": True, "pack_bytes": len(packed),
        "schema1_manifest_sha256": digest(frozen_bytes),
        "schema1_sets_equal": True, "delta_objects": sum(row["encoding"] != "gzip" for row in records.values()),
        "compressed_text_resources": text_rows,
        "text_bytes_saved": sum(row["bytes"] - row["packed_bytes"] for row in text_rows),
        "pack_sha256": digest(packed), "manifest_sha256": digest(encoded),
        "generator_sha256": digest(Path(__file__).read_bytes()),
        "scope": "fixed offline resource conversion; no game deployment or gameplay",
    }
    (destination / "payload-verification.json").write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, required=True)
    build(parser.parse_args().output.resolve())

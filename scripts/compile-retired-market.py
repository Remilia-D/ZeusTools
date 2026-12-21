#!/usr/bin/env python3
"""Compile the exact T202 recovery archive; never generate activation code."""
from pathlib import Path
import argparse
import gzip
import hashlib
import io
import json
import struct

SOURCE_SHA256 = 'b4eaa31742220d30aeb4c07d1d6c867a8ac0b082d78f39d5cc5189bf41460cf4'
SOURCE_LENGTH = 448385
SOURCE_EXE_SHA256 = 'd27947091236e7a57cea4efd25548bbb9730027ed5b15c715bd5a0d2052e0b49'
FAMILIES = ('EngGog', 'ChineseCompact')
MAPS = ('V4', 'V5', 'V6', 'Current')

def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError('Duplicate recovery key: ' + key)
        result[key] = value
    return result

def keys(value, expected):
    if not isinstance(value, dict) or set(value) != set(expected):
        raise ValueError('Unexpected recovery object keys')

def encode(root):
    keys(root, ('schema', 'source_exe_sha256', 'families', 'logistics_maps'))
    if type(root['schema']) is not int or root['schema'] != 1 or root['source_exe_sha256'] != SOURCE_EXE_SHA256:
        raise ValueError('Recovery source identity differs')
    keys(root['families'], FAMILIES)
    keys(root['logistics_maps'], MAPS)
    texts = []
    indexes = {}
    def collect(value):
        if isinstance(value, str):
            if value not in indexes:
                indexes[value] = len(texts)
                texts.append(value)
        elif isinstance(value, dict):
            for item in value.values():
                collect(item)
        elif isinstance(value, list):
            for item in value:
                collect(item)
        elif type(value) is not int:
            raise ValueError('Unsupported recovery value')
    collect(root)
    output = io.BytesIO()
    def i32(value):
        if type(value) is not int or not -2147483648 <= value <= 2147483647:
            raise ValueError('Recovery Int32 out of range')
        output.write(struct.pack('<i', value))
    def u32(value):
        if type(value) is not int or not 0 <= value <= 4294967295:
            raise ValueError('Recovery UInt32 out of range')
        output.write(struct.pack('<I', value))
    def text(value):
        if not isinstance(value, str):
            raise ValueError('Recovery string required')
        i32(indexes[value])
    def array(values, writer):
        if not isinstance(values, list) or len(values) > 100000:
            raise ValueError('Recovery array required or too large')
        i32(len(values))
        for value in values:
            writer(value)
    def hexadecimal(value):
        if not isinstance(value, str) or len(value) % 2 or any(c not in '0123456789abcdefABCDEF' for c in value):
            raise ValueError('Invalid recovery hexadecimal bytes')
        text(value)
    def span(value, original_required=True):
        keys(value, ('offset', 'original', 'patched') if original_required else ('offset', 'patched'))
        if (type(value['offset']) is not int or value['offset'] < 0 or
                not isinstance(value['patched'], str) or
                (original_required and (not isinstance(value['original'], str) or
                                        len(value['original']) != len(value['patched'])))):
            raise ValueError('Invalid recovery byte range')
        i32(value['offset'])
        hexadecimal(value['original']) if original_required else i32(-1)
        hexadecimal(value['patched'])
    def variant(value):
        keys(value, ('id', 'name', 'ranges'))
        text(value['id'])
        text(value['name'])
        array(value['ranges'], span)
    def feature(value):
        keys(value, ('id', 'name', 'original', 'history'))
        text(value['id'])
        text(value['name'])
        variant(value['original'])
        array(value['history'], variant)
    def selection(value, supply=False):
        keys(value, ('ranges',) if supply else ('name', 'ranges'))
        i32(-1) if supply else text(value['name'])
        array(value['ranges'], (lambda item: span(item, False)) if supply else span)
    def reference(value):
        keys(value, ('offset', 'target'))
        i32(value['offset'])
        u32(value['target'])
    def shape(value):
        keys(value, ('name', 'start', 'code', 'refs'))
        text(value['name'])
        i32(value['start'])
        hexadecimal(value['code'])
        array(value['refs'], reference)
    output.write(b'ZTMR0001')
    output.write(bytes.fromhex(SOURCE_SHA256))
    i32(root['schema'])
    output.write(bytes.fromhex(root['source_exe_sha256']))
    i32(len(texts))
    for value in texts:
        data = value.encode('utf-8')
        i32(len(data))
        output.write(data)
    i32(len(FAMILIES))
    for name in FAMILIES:
        # Family keys are fixed in this format and checked by the reader.
        value = root['families'][name]
        keys(value, ('features', 'walker_history', 'stock_without_cargo', 'walker_frame_original', 'walker_selection', 'supply_shapes', 'walker_core', 'walker_assistant', 'walker_frame'))
        array(value['features'], feature)
        array(value['walker_history'], variant)
        array(value['stock_without_cargo'], variant)
        array(value['walker_frame_original'], span)
        array(value['walker_selection'], selection)
        array(value['supply_shapes'], lambda item: selection(item, True))
        array(value['walker_core'], shape)
        array(value['walker_assistant'], shape)
        array(value['walker_frame'], shape)
    i32(len(MAPS))
    for name in MAPS:
        value = root['logistics_maps'][name]
        keys(value, ('offsets', 'targets'))
        if len(value['offsets']) != len(value['targets']):
            raise ValueError('Recovery map operands differ')
        array(value['offsets'], i32)
        array(value['targets'], u32)
    return output.getvalue()

def compile_archive(source, output, generated):
    packed_source = Path(source).read_bytes()
    if len(packed_source) != SOURCE_LENGTH or hashlib.sha256(packed_source).hexdigest() != SOURCE_SHA256:
        raise ValueError('Only the exact pinned T202 archive is accepted')
    root = json.loads(gzip.decompress(packed_source).decode('utf-8'), object_pairs_hook=unique_object)
    expanded = encode(root)
    packed = io.BytesIO()
    with gzip.GzipFile(fileobj=packed, mode='wb', filename='', mtime=0) as stream:
        stream.write(expanded)
    data = packed.getvalue()
    payload_sha = hashlib.sha256(data).hexdigest()
    Path(output).parent.mkdir(parents=True, exist_ok=True)
    Path(output).write_bytes(data)
    Path(generated).parent.mkdir(parents=True, exist_ok=True)
    Path(generated).write_text('''// Generated by scripts/compile-retired-market.py from the pinned T202 archive.
namespace ZeusTweaker {
 internal static class RetiredMarketPayload {
  internal const string Resource="ZeusTweaker.retired-market-trees.bin.gz";
  internal const string SourceArchiveSha256="%s";
  internal const string SourceExeSha256="%s";
  internal const string PayloadSha256="%s";
  internal const int SourceLength=%d, Length=%d, ExpandedLength=%d;
 }
}
''' % (SOURCE_SHA256, SOURCE_EXE_SHA256, payload_sha, SOURCE_LENGTH, len(data), len(expanded)))
    return dict(source_sha256=SOURCE_SHA256, payload_sha256=payload_sha, bytes=len(data), expanded_bytes=len(expanded))

def main():
    project = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=project / 'assets/retired-market-recovery.json.gz')
    parser.add_argument('--output', type=Path, default=project / 'assets/retired-market-trees.bin.gz')
    parser.add_argument('--generated', type=Path, default=project / 'src/ZeusTools/RetiredMarketPayload.Generated.cs')
    args = parser.parse_args()
    print(json.dumps(compile_archive(args.source, args.output, args.generated), sort_keys=True))

if __name__ == '__main__':
    main()

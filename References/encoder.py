from argparse import ArgumentParser
from json import dumps, loads
from pathlib import Path
from struct import pack
from lz4.block import compress


def encode_references(input_json: Path, output_dat: Path) -> None:
    raw = dumps(loads(input_json.read_text(encoding='utf-8')), ensure_ascii=False, separators=(',', ':')).encode('utf-8')
    size_bytes = pack('<I', len(raw))
    compressed = compress(raw, mode='high_compression', compression=9)
    if compressed.startswith(size_bytes):
        compressed = compressed[4:]

    payload = compressed + size_bytes
    encrypted = bytes(x ^ 0x63 for x in payload)
    output_dat.parent.mkdir(parents=True, exist_ok=True)
    output_dat.write_bytes(encrypted)


def main() -> None:
    parser = ArgumentParser(description='Encode references JSON to .dat')
    parser.add_argument('input_json', nargs='?', type=Path)
    parser.add_argument('output_dat', nargs='?', type=Path)
    args = parser.parse_args()
    encode_references(args.input_json, args.output_dat)


if __name__ == '__main__':
    main()

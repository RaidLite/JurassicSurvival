from pathlib import Path
from json import dumps, loads
from lz4.block import decompress
from settings import versions

_dat_dir = Path('dat')
_json_dir = Path('json')


def _decode(file_path: Path) -> bytes:
    raw = file_path.read_bytes()
    xored = bytes(b ^ 0x63 for b in raw)[:-4]
    return decompress(xored, uncompressed_size=len(xored) * 32)


def _iter_version_keys() -> list[str]:
    if isinstance(versions, dict):
        return list(versions.keys())

    return list(getattr(versions, 'keys', lambda: [])())


def _main() -> None:
    for key, dat_name in versions.items():
        if key.endswith('J'):
            continue

        json_key = f'{key}J'
        if json_key not in versions:
            continue

        dat_path = _dat_dir / dat_name
        json_path = _json_dir / versions[json_key]

        if not dat_path.exists():
            continue

        decompressed = _decode(dat_path)
        parsed = loads(decompressed.decode('utf-8'))
        json_path.write_text(dumps(parsed, ensure_ascii=False, indent=2), encoding='utf-8')


if __name__ == '__main__':
    _main()

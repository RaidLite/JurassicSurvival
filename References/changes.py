from json import load, dumps
from pathlib import Path
from settings import previous_json, latest_json, _get_path_of_file


def _compare_json(_old, _new, _path='$', _changes=None):
    if _changes is None:
        _changes = []

    if type(_old) != type(_new):
        _changes.append(f'[type changed] {_path}\n  old: {dumps(_old, ensure_ascii=False)}\n  new: {dumps(_new, ensure_ascii=False)}')
        return _changes

    if isinstance(_old, dict):
        old_keys = set(_old.keys())
        new_keys = set(_new.keys())

        for key in sorted(new_keys - old_keys):
            _changes.append(f'[added] {_path}.{key}\n  value: {dumps(_new[key], ensure_ascii=False, indent=2)}')

        for key in sorted(old_keys - new_keys):
            _changes.append(f'[removed] {_path}.{key}\n  old value: {dumps(_old[key], ensure_ascii=False, indent=2)}')

        for key in sorted(old_keys & new_keys):
            _compare_json(_old[key], _new[key], f'{_path}.{key}', _changes)

    elif isinstance(_old, list):
        min_len = min(len(_old), len(_new))

        for i in range(min_len):
            _compare_json(_old[i], _new[i], f'{_path}[{i}]', _changes)

        for i in range(min_len, len(_new)):
            _changes.append(f'[added] {_path}[{i}]\n  value: {dumps(_new[i], ensure_ascii=False, indent=2)}')

        for i in range(min_len, len(_old)):
            _changes.append(f'[removed] {_path}[{i}]\n  old value: {dumps(_old[i], ensure_ascii=False, indent=2)}')

    elif _old != _new:
        _changes.append(f'[modified] {_path}\n  old: {dumps(_old, ensure_ascii=False)}\n  new: {dumps(_new, ensure_ascii=False)}')

    return _changes


def _main():
    for _filename in (_get_path_of_file(previous_json, False), _get_path_of_file(latest_json, False)):
        if not Path(_filename).exists():
            print(f'error: file not found: {_filename}')
            return

    with open(_get_path_of_file(previous_json, False), 'r', encoding='utf-8') as _file:
        _old_data = load(_file)

    with open(_get_path_of_file(latest_json, False), 'r', encoding='utf-8') as _file:
        _new_data = load(_file)

    _changes = _compare_json(_old_data, _new_data)
    with open('changes.txt', 'w', encoding='utf-8') as _file:
        if _changes:
            _file.write('\n\n'.join(_changes))
            _file.write(f'\n\ntotal changes: {len(_changes)}\n')
        else:
            _file.write('no changes found.\n')


if __name__ == '__main__':
    _main()

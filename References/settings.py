from pathlib import Path


def _create_version(version: int, dat: bool) -> str:
    return f'jurassic_references_{version}.dat' if dat else f'jurassic_references_{version}.json'


versions = dict(
    V130=_create_version(130, True),
    V170=_create_version(170, True),
    V172=_create_version(172, True),
    V173=_create_version(173, True),
    V174=_create_version(174, True),
    V175=_create_version(175, True),
    V176=_create_version(176, True),
    V177=_create_version(177, True),
    V178=_create_version(178, True),
    V179=_create_version(179, True),
    V180=_create_version(180, True),
    V181=_create_version(181, True),
    V182=_create_version(182, True),
    V183=_create_version(183, True),
    V184=_create_version(184, True),
    V185=_create_version(185, True),
    V186=_create_version(186, True),
    V187=_create_version(187, True),
    V188=_create_version(188, True),
    V189=_create_version(189, True),
    V190=_create_version(190, True),
    V191=_create_version(191, True),
    V192=_create_version(192, True),
    V193=_create_version(193, True),
    V130J=_create_version(130, False),
    V170J=_create_version(170, False),
    V172J=_create_version(172, False),
    V173J=_create_version(173, False),
    V174J=_create_version(174, False),
    V175J=_create_version(175, False),
    V176J=_create_version(176, False),
    V177J=_create_version(177, False),
    V178J=_create_version(178, False),
    V179J=_create_version(179, False),
    V180J=_create_version(180, False),
    V181J=_create_version(181, False),
    V182J=_create_version(182, False),
    V183J=_create_version(183, False),
    V184J=_create_version(184, False),
    V185J=_create_version(185, False),
    V186J=_create_version(186, False),
    V187J=_create_version(187, False),
    V188J=_create_version(188, False),
    V189J=_create_version(189, False),
    V190J=_create_version(190, False),
    V191J=_create_version(191, False),
    V192J=_create_version(192, False),
    V193J=_create_version(193, False)
)

latest_dat = versions['V193']
previous_dat = versions['V192']
latest_json = versions['V193J']
previous_json = versions['V192J']
dat_path = Path('dat')
json_path = Path('json')

def _get_path_of_file(file: str, dat: bool):
    return dat_path / file if dat else json_path / file

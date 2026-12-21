#!/usr/bin/env python3
"""Collect KenomaGMK disk-loader resources from an expanded Assets tree."""
import argparse
import json
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


def legacy200_frames():
    """Optional CGM extension, separate from the four stock note skins."""
    counts = dict(asset_frame=2, asset_receptors=5, bumper=3, bumper_mine=3, bumper_timing=3,
                  chip=2, chip_mine=2, combofont=95, coursescore_overlay=1, diamonddust=4,
                  frame_lower=1, frame_upper=1, holdFill=3, holdbody=2, noteparticle=5,
                  notetypes=8, playfield_frame=1, press=2, receptors=1)
    for group, count in counts.items():
        for frame in range(count):
            yield f'sp_lg_{group}_{frame}.png'


def references(value, extensions):
    if isinstance(value, dict):
        value = value.values()
    elif isinstance(value, str):
        if value.lower().endswith(extensions):
            yield value
        return
    elif not isinstance(value, list):
        return
    for child in value:
        yield from references(child, extensions)


def collect(root):
    files = set()

    def add(path):
        if not path.is_file() or path.resolve() != path or not path.is_relative_to(root):
            raise ValueError(f'Missing or unsafe asset: {path}')
        files.add(path.relative_to(root))
        if path.suffix == '.json':
            return json.loads(path.read_text(encoding='utf-8-sig'))

    for name in ('jackets', 'legacy-per-frame-bindings', 'room-associations'):
        add(root / 'Catalog' / (name + '.json'))
    # NativeSongIndex uses this lookup for charts detached from the VSD library.
    # The frozen ec6698c tree predates it and must still collect without it.
    song_ids = root / 'Catalog' / 'song-ids.json'
    if song_ids.exists():
        index = add(song_ids)
        if not isinstance(index, dict) or not index or any(
            not key.strip() or type(value) is not int or not 0 <= value <= 2147483647
            for key, value in index.items()
        ):
            raise ValueError(f'Invalid native song index: {song_ids}')
    add(root / 'GameCommon/song_generic.png')
    for name in ('filter-definitions', 'scene_gameplay.runtime.fx'):
        add(root / 'GimmickExtras' / (name + '.json'))
    for i in range(3):
        add(root / f'GimmickExtras/sp_angelstar_checker_{i}.png')
    for name in ('heathaze_noise_sprite', 'large_blur_noise', 'old_film_texture',
                 'underwater_noise_sprite', 'zoom_blur_noise'):
        add(root / 'GameFX' / f'_filter_{name}.png')
    add(root / 'GameFX/sp_noise2.png')
    if (root / 'Legacy200/sp_lg_asset_frame_0.png').is_file():
        for frame in legacy200_frames():
            add(root / 'Legacy200' / frame)
    rooms = list((root / 'RoomFX').glob('scene_gameplay*.fx.json'))
    # Some native variants have a suffix after _gimmick, notably Credits Encore.
    objects = list((root / 'Gimmicks').glob('obj_*/manifest.json'))
    if len(rooms) < 9 or len(objects) < 30:
        raise ValueError('Expected at least 9 room profiles and 30 objects')
    if not any(path.parent.name == 'obj_credits_gimmick_encore' for path in objects):
        raise ValueError('Missing Credits Encore object profile')
    for room in rooms:
        add(room)
    skin = root / 'NoteSkinFull/NotesExact'
    manifest = add(skin / 'manifest.json')
    # NoteSkinProfile.LoadRawV2 reads origins AND target offsets outside the
    # manifest. Falling back to symmetric padding moves asymmetric bumpers.
    geometry = skin.parent / 'metadata'
    if geometry.exists():
        frames = add(geometry / 'frames.json')
        sprites = add(geometry / 'sprites.json')
        targets = {(f['sprite'], f['frame']) for f in frames
                   if {'x', 'y', 'width', 'height'} <= f.get('target', {}).keys()}
        origins = {s['name'] for s in sprites if 'origin_x' in s and 'origin_y' in s}
        for entry in manifest['files']:
            key = entry['source_sprite'], entry.get('source_frame', 0)
            if key not in targets or key[0] not in origins:
                raise ValueError(f'Missing note geometry: {key}')
    for ref in references(manifest, ('.png',)):
        add(skin / ref)
    for manifest in objects:
        data = add(manifest)
        if data['objectName'] != manifest.parent.name:
            raise ValueError(f'Object name mismatch: {manifest}')
        for ref in references(data, ('.png', '.frag', '.ogg', '.wav')):
            add(manifest.parent / ref)
    return sorted(files)


def main(root=ROOT):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets', type=Path, default=root / 'Assets')
    parser.add_argument('--output', type=Path, default=root / 'dist/KenomaGMK-Assets.zip')
    args = parser.parse_args()
    root = args.assets.resolve()
    # CLI snapshots are current baselines. Only pack.py's historical recipe
    # calls collect() directly on a pre-index, pre-geometry tree.
    for required in ('Catalog/song-ids.json', 'NoteSkinFull/metadata/frames.json', 'NoteSkinFull/metadata/sprites.json'):
        if not (root / required).is_file():
            parser.error(f'Missing runtime data: {required}')
    files = collect(root)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(args.output, 'x', zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
        for path in files:
            archive.write(root / path, 'Assets/' + path.as_posix())
    print(f'{len(files)} files: {args.output}')


if __name__ == '__main__':
    main()

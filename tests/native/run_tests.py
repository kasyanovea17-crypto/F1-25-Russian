r"""Windows / Python 3.11+. Run against clean, private Steam or EA 1.27 inputs.

python -I tests/native/run_tests.py --work D:\QA-r10 --steam D:\copies\steam --ea D:\copies\ea
The two game arguments are optional. With neither, run just the bridge and journal tests.
A fresh scratch directory is required. Do not distribute it; it contains game files.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import stat
import subprocess
from pathlib import Path

SOURCE = Path(__file__).resolve().parents[2]
INPUTS = {
    'F1_25.exe', 'EAAntiCheat.GameServiceLauncher.exe', 'EAAntiCheat.cfg', 'game.dat',
    r'2025_asset_groups\ui_package\fonts_japanese.erp',
    r'2025_asset_groups\ui_package\fonts_efigs_r_p.erp',
}


def require(ok: bool, what: str) -> None:
    if not ok:
        raise RuntimeError(what)


def digest(path: Path) -> str:
    with path.open('rb') as source:
        return hashlib.file_digest(source, 'sha256').hexdigest()


def copy_checked(source: Path, dest: Path, work: Path, allowed=None) -> str:
    require(source.is_file() and not (source.lstat().st_file_attributes &
            stat.FILE_ATTRIBUTE_REPARSE_POINT), f'Invalid input: {source.name}')
    sha = digest(source)
    require(allowed is None or sha in allowed, f'Unrecognized input: {source.name}')
    require(not dest.exists() and dest.resolve().is_relative_to(work), 'Unsafe destination')
    dest.parent.mkdir(parents=True, exist_ok=True)
    with source.open('rb') as src, dest.open('xb') as out:
        shutil.copyfileobj(src, out, 1024 * 1024)
    require(sha == digest(dest), f'Copy mismatch: {source.name}')
    return sha


def compile_test(work: Path, output: str, main: str, test: str) -> Path:
    csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    names = (SOURCE / '.release/package-v0.33.txt').read_text('utf-8-sig').splitlines()
    sources = [SOURCE / name for name in names if name.endswith('.cs')]
    require(len(sources) == 30 and all(p.resolve().is_relative_to(SOURCE) and p.is_file()
                                        for p in sources), 'Unexpected list of C# sources')
    output_file = work / output
    args = [csc, '/nologo', '/utf8output', '/platform:x64', '/target:exe', '/optimize+',
            '/warn:4', '/warnaserror+', '/main:' + main, '/out:' + str(output_file),
            '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
            '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
            *sources, SOURCE / test]
    subprocess.run(args, cwd=work, check=True, timeout=120)
    return output_file


def prepare_package(work: Path, manifest: dict, package: Path | None) -> Path:
    base = package or SOURCE
    area = work / 'package'
    for name in ['NativeText.cs', 'CatalogFeed.cs', 'Compatibility.cs', 'updates/catalog-seed.signed']:
        copy_checked(base / name, area / name, work, {digest(SOURCE / name)})
    orig = SOURCE / 'manifest.base.json'
    copy_checked(base / 'manifest.json' if package else orig, area / 'manifest.json', work,
                 {digest(orig)})
    for name, expected in manifest['payload'].items():
        require(bool(re.fullmatch(r'(?:fonts_russian(?:_r_p)?\.erp|language(?:-1\.[0-9]{2})?(?:-original-names)?\.lng)', name)), 'Unexpected payload name')
        copy_checked(base / 'payload' / name, area / 'payload' / name, work, {expected})
    return area


def round_trip(work: Path, binary: Path, package: Path, manifest: dict,
               client: str, source: Path) -> None:
    profiles = [p for p in manifest['native_profiles']
                if p['game_version'] == '1.27' and p.get('platform') == client]
    require(len(profiles) == 1, 'Missing or duplicate test profile')
    profile = profiles[0]
    files = {**profile['protected'], 'game.dat': [profile['dat_original']],
             **{key: [value] for key, value in profile['stock_files'].items()}}
    require(set(files) == INPUTS, 'Unexpected game file list')
    target = work / ('test-game-' + client)
    hashes = {name: copy_checked(source / name, target / name, work, allowed)
              for name, allowed in files.items()}
    for mode in ['inspect', 'cycle', 'faults', 'interrupt', 'resume']:
        result = subprocess.run([binary, work, package, client, mode], cwd=work, timeout=600)
        expected = 86 if mode == 'interrupt' else 0
        require(result.returncode == expected, f'{client}/{mode} exit {result.returncode}')
    for rel, sha in hashes.items():
        require(sha == digest(source / rel) == digest(target / rel), f'Changed file: {rel}')
    print(f'RESTORED {client} files={len(hashes)} original_inputs_unchanged=true', flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--work', type=Path, required=True, help='New directory named QA-<lowercase id>')
    parser.add_argument('--steam', type=Path)
    parser.add_argument('--ea', type=Path)
    parser.add_argument('--package', type=Path, help='Optional staged dist directory')
    args = parser.parse_args()
    require(os.name == 'nt', 'Windows required')
    work = args.work.resolve()
    require(bool(re.fullmatch(r'QA-[a-z0-9-]+', work.name)), 'Work name must be QA-<lowercase id>')
    require(not work.is_relative_to(SOURCE), 'Keep test files outside the source tree')
    for base in (args.steam, args.ea, args.package):
        if base is not None:
            require(base.is_dir() and not work.is_relative_to(base.resolve()), 'Invalid input or work path')
    work.mkdir(exist_ok=False)
    (work / 'test-copy.flag').write_text('Disposable test copies only.', 'ascii')
    bridge = compile_test(work, 'Launcher.exe', 'PrepareBridgeTests', 'tests/repair1115/prepare_bridge.cs')
    subprocess.run([bridge, SOURCE, work / 'ipc'], cwd=work, check=True, timeout=120)
    diag = compile_test(work, 'journal.exe', 'ProtectionFlowTests', 'tests/diagnostics/ProtectionFlowTests.cs')
    subprocess.run([diag, work / 'reports'], cwd=work, check=True, timeout=120)
    if args.steam or args.ea:
        manifest = json.loads((SOURCE / 'manifest.base.json').read_text('utf-8-sig'))
        package = prepare_package(work, manifest, args.package)
        binary = compile_test(work, 'TextRoundTrip.exe', 'TextRoundTrip', 'tests/native/TextRoundTrip.cs')
        for client, directory in [('steam', args.steam), ('ea', args.ea)]:
            if directory is not None:
                round_trip(work, binary, package, manifest, client, directory.resolve())
    print('R10_TEST_PASS clients=' + str(int(bool(args.steam)) + int(bool(args.ea))))


if __name__ == '__main__':
    main()

"""Verify the staged r10 package, receipt and archive after running build.ps1.
This offline check does not start the release executable or modify any files.
"""
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import zipfile


def need(condition, label):
    if not condition:
        raise ValueError(label)


def read(path):
    return json.loads(path.read_text('utf-8-sig'))


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def main():
    src = Path(__file__).resolve().parents[2]
    stage = src / 'dist' / 'F1_25_RU_v0.33.2'
    exe = stage.with_name(stage.name + '.exe')
    build = stage.with_name(stage.name + '.build')
    receipt = read(build / 'BUILD_RECEIPT.json')
    manifest = read(build / 'bundle.json')
    names = (src / '.release/package-v0.33.txt').read_text('utf-8-sig').splitlines()
    need(len(names) == len({n.casefold() for n in names}) == 75, 'allowlist')
    for name in names:
        path = PurePosixPath(name)
        need(name == str(path) and name and not path.is_absolute() and '..' not in path.parts
             and '\\' not in name and ':' not in name, 'invalid allowlist path')
    need('NativeText.cs' in names and 'Engine.ps1' not in names, 'text engine')
    need({p.relative_to(stage).as_posix() for p in stage.rglob('*') if p.is_file()}
         == set(names), 'staged file list')
    need(receipt['status'] == 'PASS' and receipt['requestedExecutionLevel'] == 'asInvoker'
         and receipt['textUpdates'] is True and receipt['files'] == 75, 'build receipt')
    need(receipt['exeBytes'] == exe.stat().st_size and digest(exe) == receipt['exeSha256'], 'exe')
    need(digest(build / 'bundle.json') == receipt['manifestSha256'], 'manifest')
    archive = build / 'bundle.zip'
    need(digest(archive) == manifest['archiveSha256'] == receipt['archiveSha256'], 'archive')
    need(manifest['version'] == receipt['version'] == '0.33.2'
         and manifest['textUpdates'] is True and manifest['entryPoint'] == 'Launcher.exe', 'entry point')
    rows = {row['path']: row for row in manifest['files']}
    need(set(rows) == set(names) and len(manifest['files']) == len(names), 'manifest entries')
    pins = (build / 'BundlePins.cs').read_text('utf-8-sig')
    need(receipt['manifestSha256'] in pins and receipt['archiveSha256'] in pins, 'bootstrap pins')
    need(digest(stage / 'NativeText.cs') in (stage / 'Launcher.cs').read_text('utf-8-sig'), 'text pin')
    sums = (stage / 'SHA256SUMS.txt').read_text('utf-8-sig').splitlines()
    need(len(sums) == 74 and all(re.match(r'^[0-9a-f]{64}  .+$', line) for line in sums), 'internal sums')
    recorded = {line[66:]: line[:64] for line in sums}
    need(set(recorded) == set(names) - {'SHA256SUMS.txt'}, 'missing internal sum')
    generated = {'Launcher.exe', 'SHA256SUMS.txt', 'UI_VERIFICATION.txt'}
    byte_count = 0
    with zipfile.ZipFile(archive) as z:
        need(len(z.infolist()) == 75 and set(z.namelist()) == set(names), 'ZIP paths')
        for name in names:
            local = stage / name
            size = local.stat().st_size
            sha = digest(local)
            need(size == rows[name]['bytes'] == z.getinfo(name).file_size, name + ' size')
            need(sha == rows[name]['sha256'], name + ' manifest digest')
            if name != 'SHA256SUMS.txt':
                need(sha == recorded[name], name + ' internal sum')
            if name not in generated:
                source = src / ('manifest.base.json' if name == 'manifest.json' else name)
                need(sha == digest(source), name + ' differs from checkout')
            with z.open(name) as entry:
                need(hashlib.file_digest(entry, 'sha256').hexdigest() == sha, name + ' ZIP digest')
            byte_count += size
    need(byte_count == manifest['totalBytes'] == receipt['uncompressedBytes'], 'total bytes')
    need((stage / 'UI_VERIFICATION.txt').read_text('utf-8-sig').strip()
         == 'UI_TEST_PASS checks=252 real_game_writes=false', 'UI check')
    print(f'PACKAGE_PASS files={len(names)} sources=72 checksums=74 bytes={byte_count} text=native')
    print('EXE_SHA256=' + receipt['exeSha256'])
    print('LAUNCHER_SHA256=' + digest(stage / 'Launcher.exe'))


if __name__ == '__main__':
    main()

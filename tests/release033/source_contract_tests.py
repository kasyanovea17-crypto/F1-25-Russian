"""Assert release033 scope and exercise its actual protected-file guard on pure fixtures."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import subprocess

ROOT = Path(__file__).resolve().parents[2]
OLD_ENGINE_NORMALIZED_SHA = 'd1ffd297abd0f96d2aaf4fc860477eb379c5fcb461571cf4641fab6c1e9a7ae7'
OLD_MANIFEST_CANONICAL_SHA = 'cb6b9c2c247e6580204496a97ee318f1464e087ac82cfbfc637dbca318e31dad'
STEAM_EXE = 'd873a1c8d2044cef2fd76c99c9d5a97649c5b815d055540995105f46619865ae'
EA_REVISIONS = ['7f18801344a49dff2b3bc9cd818ea1a0a6cc50b63d4bcfa68fd62047cadc7d55',
                '63304b515dc5bfd95d23756053b839cb720955ec820af12530f99fa6e6f9a0c6',
                'b8c1df3cd45f362df88c5a5aa3aeca23e06be1a48c09b292bede7aedf2d87a0d']


def digest(value):
    return hashlib.sha256(value).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--work', required=True, type=Path)
    args = parser.parse_args()
    work = Path(os.path.abspath(args.work))
    if work.exists() or not work.is_relative_to(ROOT):
        raise RuntimeError('Use a fresh work directory inside the checkout')
    work.mkdir(parents=True)
    checks = []

    def check(value, label):
        if not value:
            raise AssertionError(label)
        checks.append(label)

    manifest_path = ROOT / 'manifest.base.json'
    manifest = json.loads(manifest_path.read_text('utf-8-sig'))
    check(manifest['version'] == '0.33.2', 'manifest version033')
    ea_profiles = [p for p in manifest['native_profiles'] if p.get('game_version') == '1.27' and p.get('platform') == 'ea']
    check(len(ea_profiles) == 1, 'one exact EA app 1.27 profile')
    ea = ea_profiles[0]
    check(ea['exe_sha256'] == '8361a266d7aa1f43bdb35da89ccfe66010901e43dddd44b6d5cb8c9f090a99f7' and
          sum(p['exe_sha256'] == ea['exe_sha256'] for p in manifest['native_profiles']) == 1 and
          not ea.get('micro_compatibility') and ea['accepted_dat'] == [], 'EA app 1.27 exact pair only')
    check(ea['protected'] == {'F1_25.exe': [ea['exe_sha256']],
          'EAAntiCheat.GameServiceLauncher.exe': ['fd6fe2849ac3ded893af219407657e3bd8995fbebc38b5a63cb58976e2791a25', 'a7e72cc8c390e8a9036d4663d45cab7411a15217a9ebf04ad163b82548c4e136'],
          'EAAntiCheat.cfg': ['a470ffdb8b308a896eea300fa0224940ee3d3df1bd7c277a94402ad91d6530f5']}, 'EA app 1.27 authentic reference protection only')
    check(digest(json.dumps(ea, ensure_ascii=False, sort_keys=True, separators=(',', ':')).encode('utf-8')) ==
          '9b57eff097335547bbdcdd2a0f90b0e395bd5e8b6366b8db8ae286ac03a8a015', 'EA app 1.27 exact audited resource profile')
    check(ea['protected_signatures'] == {'EAAntiCheat.GameServiceLauncher.exe': 'Electronic Arts, Inc.'} and
          sum('protected_signatures' in p for p in manifest['native_profiles']) == 2 and
          json.dumps(manifest).count('a7e72cc8c390e8a9036d4663d45cab7411a15217a9ebf04ad163b82548c4e136') == 1, 'EA app 1.27 exclusive digest and two signed profiles')
    december = '0596c7790193648594f748900d08b16d209aa02d738a501a684e54192984ecb2'
    check(json.dumps(manifest).count(december) == 1, 'December digest appears exactly once across all profiles')
    manifest['native_profiles'].remove(ea)
    new_profiles = [p for p in manifest['native_profiles'] if p.get('game_version') == '1.27']
    check(len(new_profiles) == 1, 'one exact Steam127 profile')
    check(new_profiles[0].get('platform') == 'steam' and
          new_profiles[0].get('protected_signatures') == ea['protected_signatures'],
          'Steam127 requires the same exact publisher policy as EA app')
    ea_127_new = 'fd6fe2849ac3ded893af219407657e3bd8995fbebc38b5a63cb58976e2791a25'
    ea_127_launchers = new_profiles[0]['protected']['EAAntiCheat.GameServiceLauncher.exe']
    check(ea_127_launchers == [EA_REVISIONS[-1], ea_127_new, december, '50b14db983fcd4dd4240065694a31b31a77959b5e48bf8600ac17e07c7019ba6'], 'Steam127 exact original and updated EA launchers')
    check(json.dumps(manifest).count(ea_127_new) == 1, 'updated EA launcher scoped only to Steam127')
    assert json.dumps(manifest).count('50b14db983fcd4dd4240065694a31b31a77959b5e48bf8600ac17e07c7019ba6') == 1
    ea_127_launchers.pop()
    # Only normalize the audited additions after checking their exact values.
    del new_profiles[0]['protected_signatures']
    ea_127_launchers.pop()
    ea_127_launchers.pop()
    check(digest(json.dumps(new_profiles[0], ensure_ascii=False, sort_keys=True, separators=(',', ':')).encode('utf-8')) == '539bb2ce0183d67ec0edd423cb0c17a11d9aebc187535121dc411af69b1dda51', 'Steam127 exact audited resource profile')
    manifest['native_profiles'].remove(new_profiles[0])
    matching = [p for p in manifest['native_profiles'] if p['exe_sha256'] == STEAM_EXE]
    check(len(matching) == 1 and matching[0]['game_version'] == '1.26' and
          matching[0].get('platform', 'steam') == 'steam', 'one exact Steam126 profile')
    approved = matching[0]['protected']['EAAntiCheat.GameServiceLauncher.exe']
    check(all(approved.count(h) == 1 for h in EA_REVISIONS), 'three explicit audited component revisions')
    for profile in manifest['native_profiles']:
        if profile is matching[0]:
            continue
        protected = profile.get('protected', {}).get('EAAntiCheat.GameServiceLauncher.exe', [])
        if isinstance(protected, str):
            protected = [protected]
        check(not set(protected).intersection(EA_REVISIONS), 'other profile does not acquire added revisions ' + profile['exe_sha256'])
    # Reconstruct the prior public metadata; this forbids accidental lobby/product/physics edits.
    manifest['version'] = '0.32'
    for h in EA_REVISIONS:
        approved.remove(h)
    canonical = json.dumps(manifest, ensure_ascii=False, sort_keys=True, separators=(',', ':')).encode('utf-8')
    check(digest(canonical) == OLD_MANIFEST_CANONICAL_SHA, 'all other public manifest fields unchanged')

    engine_path = ROOT / 'Engine.ps1'
    engine = engine_path.read_text('utf-8-sig')
    old = "  if(!$profile.micro_compatibility -or !(ValidPublisher (Inside $p.Name) $profile.micro_compatibility.publisher_organization)){throw ('Подпись обновлённого файла не прошла проверку: '+$p.Name)}"
    new = "  if(!$profile.micro_compatibility){throw ('Файл не соответствует профилю совместимости; исходный файл сохранён: '+$p.Name)}\n  if(!(ValidPublisher (Inside $p.Name) $profile.micro_compatibility.publisher_organization)){throw ('Подпись обновлённого файла не прошла проверку: '+$p.Name)}"
    check(engine.count(new) == 1, 'exact diagnostic split present once')
    # The old whole-file checksum is intentionally superseded: prepare and IPC
    # changed in 0.33.2. Keep the actual path/patch/recovery/publisher rules pinned.
    import re
    guard_functions = ['Inside', 'Payload', 'Patch', 'ValidateJournal', 'RecoverPending', 'ValidPublisher', 'HeaderCompatible', 'ResolveMicroArchive']
    protected_source = '\n'.join(re.search(r'(?ms)^function ' + name +
        r'\b.*?(?=^function |^\$lock=)', engine.replace('Emit ', 'Write-Output ')).group(0).strip()
        for name in guard_functions)
    check(digest(protected_source.encode('utf-8')) == '9e3aa103f512b20d655df8d5336374dc46d6622982a4cd3ae3f172e42123d6ea',
          'path, patch, recovery, publisher and archive validation rules unchanged')
    gate = engine.index(' $signatureHold=OpenExactPublisherGuard $profile')
    check(engine.count(' $signatureHold=OpenExactPublisherGuard $profile') == 1 and
          gate < engine.index('  [IO.Directory]::CreateDirectory($backup)') and
          engine.count(' if($signatureHold){$signatureHold.Dispose()}') == 1,
          'publisher gate runs before install and handle is always released')
    begin = engine.index(' $protected=@{}\n')
    end = engine.index(' # Inventory only:', begin)
    guard = engine[begin:end]
    fixture = r'''$ErrorActionPreference='Stop'
$script:HashCalls=0;$script:PublisherCalls=0;$script:HeaderCalls=0
function Inside([string]$name){return $name}
function Emit([string]$text){Write-Output $text}
function Hash([string]$name){$script:HashCalls++;if($script:Unknown){return ('b'*64)};return ('a'*64)}
function ValidPublisher([string]$file,[string]$organization){$script:PublisherCalls++;return $script:Publisher}
function HeaderCompatible($profile,[string]$file){$script:HeaderCalls++;return $script:Header}
$guard=[scriptblock]::Create(@'
''' + guard + r'''
'@)
$checks=0
foreach($name in @('F1_25.exe','EAAntiCheat.GameServiceLauncher.exe','EAAntiCheat.GameServiceLauncher.dll')){
 foreach($unknown in @($false,$true)){foreach($micro in @($false,$true)){foreach($publisher in @($false,$true)){foreach($header in @($false,$true)){
  $script:Unknown=$unknown;$script:Publisher=$publisher;$script:Header=$header
  $script:HashCalls=0;$script:PublisherCalls=0;$script:HeaderCalls=0
  $profile=[pscustomobject]@{protected=[pscustomobject]@{$name=@(('a'*64))};micro_compatibility=$null}
  if($micro){$profile.micro_compatibility=[pscustomobject]@{publisher_organization='Fixture Organization'}}
  $accepted=$false;$errorText=''
  try{& $guard | Out-Null;$accepted=$true}catch{$errorText=$_.Exception.Message}
  $wanted=(!$unknown -or ($micro -and $publisher -and ($name-ne'F1_25.exe'-or$header)))
  if($accepted-ne$wanted){throw ('Guard acceptance changed: '+$name+','+$unknown+','+$micro+','+$publisher+','+$header)}
  $checks++
  if($unknown-and!$micro){if($errorText-notlike'*профилю совместимости*'-or$script:PublisherCalls-ne0){throw 'Missing profile misreported or publisher called'};$checks++}
  if($unknown-and$micro-and!$publisher){if($errorText-notlike'*Подпись*'){throw 'Invalid signer diagnostic lost'};$checks++}
  if(!$unknown-and($script:PublisherCalls-ne0-or$script:HeaderCalls-ne0)){throw 'Known pinned file unnecessarily rejected'}
  if($script:HashCalls-ne1){throw 'Guard hash observation changed'}
 }}}}
}
Write-Output ('PROTECTED_GUARD_FIXTURES_PASS checks='+$checks+' matrix_cases=48 filesystem_writes=0 protection_changes=0')
'''
    gate_source = re.search(r'(?ms)^function OpenExactPublisherGuard\b.*?^\}', engine).group(0)
    fixture += '\n' + gate_source + r'''
# Test the production decision and handle lifetime on an inert fixture only.
$fixturePath=Join-Path $PSScriptRoot 'publisher-fixture.txt'
[IO.File]::WriteAllText($fixturePath,'inert test data')
$target='EAAntiCheat.GameServiceLauncher.exe'
function Inside($name){if($name -cne $target){throw 'Wrong path'};return $fixturePath}
function Hash($file){
 if($file -cne $fixturePath){throw 'Unexpected file'}
 $script:HashCalls++
 if($case -eq 'unknown' -or ($case -eq 'changed' -and $script:HashCalls -gt 1)){return ('b'*64)}
 return ('a'*64)
}
function ValidPublisher($file,$organization){
 $script:PublisherCalls++
 return ($file -ceq $fixturePath -and $organization -ceq 'Electronic Arts, Inc.' -and $case -ne 'invalid')
}
$cases=0
foreach($platform in 'steam','ea'){
 foreach($case in 'valid','unknown','invalid','changed','missing','null','wrongIssuer','extraRule','micro','otherPlatform','otherVersion'){
  $profile=[pscustomobject]@{
   platform=$platform; game_version='1.27'; micro_compatibility=$null
   protected=[pscustomobject]@{$target=@(('a'*64))}
   protected_signatures=[pscustomobject]@{$target='Electronic Arts, Inc.'}
  }
  switch($case){
   'missing' {$profile.PSObject.Properties.Remove('protected_signatures')}
   'null' {$profile.protected_signatures=$null}
   'wrongIssuer' {$profile.protected_signatures.$target='Other'}
   'extraRule' {$profile.protected_signatures | Add-Member NoteProperty Other 'Other'}
   'micro' {$profile.micro_compatibility=$true}
   'otherPlatform' {$profile.platform='unknown'}
   'otherVersion' {$profile.game_version='1.26'}
  }
  $script:HashCalls=0;$script:PublisherCalls=0;$held=$null;$rejected=$false
  try{$held=OpenExactPublisherGuard $profile}catch{$rejected=$true}
  try{
   if($rejected -ne ($case -ne 'valid')){throw "Incorrect decision: $platform $case"}
   if(!$rejected -and (!($held -is [IO.FileStream]) -or !$held.CanRead -or $held.CanWrite -or
      $script:HashCalls -ne 2 -or $script:PublisherCalls -ne 1)){throw 'Missing read handle or incomplete verification'}
   if($case -eq 'invalid' -and $script:PublisherCalls -ne 1){throw 'Publisher not checked'}
   if($case -eq 'changed' -and $script:HashCalls -ne 2){throw 'Final hash not checked'}
   if($case -eq 'unknown' -and $script:PublisherCalls -ne 0){throw 'Unexpected publisher fallback'}
  }finally{if($held -is [IO.FileStream]){$held.Dispose()}}
  # Exclusive read must succeed after every failure and after caller disposal.
  [IO.File]::Open($fixturePath,'Open','Read','None').Dispose()
  $cases++
 }
}
Write-Output ('EXACT_PUBLISHER_PASS cases='+$cases)
'''
    ps1 = work / 'protected_guard_fixtures.ps1'
    ps1.write_text(fixture, encoding='utf-8-sig')
    powershell = Path(os.environ['WINDIR']) / 'System32/WindowsPowerShell/v1.0/powershell.exe'
    argv = [str(powershell), '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', str(ps1)]
    result = subprocess.run(argv, stdin=subprocess.DEVNULL, capture_output=True, text=True,
                            encoding='utf-8', errors='replace', timeout=60)
    check(result.returncode == 0 and 'PROTECTED_GUARD_FIXTURES_PASS checks=66 matrix_cases=48' in result.stdout,
          'actual guard pure fixture matrix')
    check('EXACT_PUBLISHER_PASS cases=22' in result.stdout.splitlines(), 'exact publisher guard matrix on Steam and EA')
    launcher = (ROOT / 'Launcher.cs').read_text('utf-8-sig')
    check('Text="F1 25 · На русском · 0.33.2 · новый интерфейс"' in launcher, 'UI release version')
    check('"Голос инженера · выбор озвучки"' in launcher and 'engineerVoiceButton.Click+=(a,e)=>ShowEngineerVoiceChild();' in launcher,
          'engineer choice exposed')
    child = launcher[launcher.index(' void ShowEngineerVoiceChild(){'):launcher.index('\n void RefreshVoice()', launcher.index(' void ShowEngineerVoiceChild(){'))]
    ink = (ROOT / 'InkHome.cs').read_text('utf-8-sig')
    radio = (ROOT / 'EngineerVoiceUI.cs').read_text('utf-8-sig')
    resume = ink[ink.index('public void ResumeRadio()'):ink.index('internal void PickTab(')]
    check('if(busy)return;' in child and
          'String.IsNullOrWhiteSpace(path.Text)||!Directory.Exists(path.Text.Trim())' in child and
          'ShowPage("settings")' in child and 'ShowPage("install");' in child and
          'ink.PickTab(1);' in child and 'ShowDialog' not in child and
          'catch(Exception ex)' in resume and 'ForgetRadio();tab=0;' in resume and
          'StartupDiagnostics.Message(ex)' in resume and 'ShowPage("error")' in resume,
          'engineer tab busy/empty-path/error guards and cleanup on failure')
    check('EngineerVoicePanel : UserControl' in radio and 'Controls.Add(radio);' in ink and
          'radio.CanLeave()' in ink, 'engineer panel embedded with navigation guard')
    check('if(args.Length==2&&args[0]=="--engineer-voice-self-test")return EngineerVoicePanel.SelfTest' in launcher,
          'engineer automated test entry')
    check(launcher.count('StartupDiagnostics.Message(ex)') >= 3, 'typed startup and operation diagnostics integrated')
    report = dict(status='PASS', checks=len(checks) + 66, source_assertions=checks,
                  guard_fixture_matrix_cases=48, guard_checks=66, exact_publisher_cases=22, game_modified=False,
                  production_data_used=False, protection_changes=0,
                  command=dict(argv=argv, input='pure synthetic hash/publisher/header fixtures; stdin empty',
                               stdout=result.stdout, stderr=result.stderr, exit_status=result.returncode),
                  source_hashes={name: digest((ROOT / name).read_bytes()) for name in
                      ['Launcher.cs', 'Engine.ps1', 'manifest.base.json']})
    out = work / 'artifact.json'
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    check(json.loads(out.read_text('utf-8')) == report, 'result reopened')
    print(result.stdout.strip())
    print('SOURCE_CONTRACTS_PASS checks=' + str(report['checks']) + ' production_data_used=false game_modified=false protection_changes=0')


if __name__ == '__main__':
    main()

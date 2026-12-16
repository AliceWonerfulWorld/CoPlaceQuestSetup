"""Build CoPlace's complete rollout candidate and isolated synthetic acceptance files."""
import argparse
from base64 import b64encode
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess
import sys
from zipfile import ZIP_DEFLATED, ZipFile

sys.dont_write_bytecode = True
from verify_hold_gas_compatibility import fixture

ROOT = Path(__file__).resolve().parents[1]
FORM_CONFIG = re.compile(r'const CP_FORMS = \{.*?\n\};', re.DOTALL)


def write_bundle(output, base, production_copy):
    gas = ROOT / 'gas'
    if output.exists():
        raise SystemExit(f'Output already exists. Choose a new directory: {output}')
    candidate = subprocess.run(
        ['patch', '-s', '--fuzz=0', '--batch', '-o', '-', str(base), str(gas / 'Code-v1.1.1-evaluation.patch')],
        capture_output=True, check=True,
    ).stdout
    source = candidate.decode('utf-8')
    qa_config = '''const CP_FORMS = Object.fromEntries(['pre', 'post', 'final'].map(kind =>
  [kind, PropertiesService.getScriptProperties().getProperty('CP_QA_' + kind.toUpperCase()) || '']));'''
    sandbox, changed = FORM_CONFIG.subn(qa_config, source)
    if changed != 1:
        raise SystemExit('Expected one CP_FORMS configuration block')
    evaluation = (gas / 'Evaluation.gs').read_bytes()
    checks = (gas / 'SandboxAcceptance.gs').read_bytes()
    for script in [candidate, evaluation, sandbox.encode(), checks]:
        subprocess.run(['node', '--check'], input=script, check=True, capture_output=True)
    output.mkdir(mode=0o700, parents=True)
    baseline = base.read_bytes()
    comparison = 'not provided'
    if production_copy:
        live = production_copy.read_bytes()
        normalized = lambda data: data.decode('utf-8-sig').replace('\r\n', '\n').rstrip('\n')
        if baseline == live:
            comparison = 'identical'
        elif normalized(baseline) == normalized(live):
            comparison = 'text identical after normalizing line endings/BOM'
        elif len(live) < len(baseline) and normalized(baseline).startswith(normalized(live)):
            comparison = 'incomplete prefix; comparison unverified'
        else:
            comparison = 'different; verify that the live copy is complete and review the diff'
    report = {'baseline_sha256': sha256(baseline).hexdigest(), 'production_comparison': comparison}
    for name, content in {
        'review/Code.gs': candidate,
        'review/Evaluation.gs': evaluation,
        'sandbox/Code.gs': sandbox.encode(),
        'sandbox/Evaluation.gs': evaluation,
        'sandbox/SandboxAcceptance.gs': checks,
    }.items():
        target = output / name
        target.parent.mkdir(mode=0o700, exist_ok=True)
        target.write_bytes(content)
        target.chmod(0o600)
        report[name] = sha256(content).hexdigest()
    for category, pair, ids, session_chars in [('Pilot', '999', ('P99001', 'P99002'), '12'),
                                                ('Main', '998', ('P99003', 'P99004'), '34')]:
        with ZipFile(output / 'sandbox' / f'{category}-fixture.zip', 'x', ZIP_DEFLATED) as archive:
            for name, original in fixture().items():
                order = int(name.split('/', 1)[0])
                content = original.replace(str(order) * 32, session_chars[order - 1] * 32)
                content = content.replace('P991', ids[0]).replace('P992', ids[1])
                if name.endswith('session_metadata.json'):
                    data = json.loads(content)
                    data['plan'].update(experimentType=category, pairId=pair)
                    content = json.dumps(data)
                archive.writestr(name, content)
    combined = output / 'sandbox/Combined-QA.gs'
    zips = {category: b64encode((output / 'sandbox' / f'{category}-fixture.zip').read_bytes()).decode()
            for category in ('Pilot', 'Main')}
    fixture_code = ('const CP_QA_ZIPS = ' + json.dumps(zips) + ';\n').encode()
    fixtures = output / 'sandbox/FixtureZips.gs'
    fixtures.write_bytes(fixture_code)
    fixtures.chmod(0o600)
    combined.write_bytes(b'\n'.join([sandbox.encode(), evaluation, fixture_code, checks]))
    combined.chmod(0o600)
    subprocess.run(['node', '--check'], input=combined.read_bytes(), check=True, capture_output=True)
    report['sandbox/Combined-QA.gs'] = sha256(combined.read_bytes()).hexdigest()
    (output / 'manifest.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f'Review and sandbox bundles written to {output}.')
    print(f'Production source comparison: {comparison}.')


if __name__ == '__main__':
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('base', type=Path)
    cli.add_argument('output', type=Path)
    cli.add_argument('--production-copy', type=Path, help='Complete byte-preserving copy of live Code.gs')
    args = cli.parse_args()
    write_bundle(args.output, args.base, args.production_copy)

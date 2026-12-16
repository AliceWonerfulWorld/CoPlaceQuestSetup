"""Verify the local Apps Script candidate without contacting Google services."""
import argparse
import csv
from hashlib import sha256
import io
import json
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile

sys.dont_write_bytecode = True
from verify_hold_gas_compatibility import fixture, zip_and_unzip


ROOT = Path(__file__).resolve().parents[1]
ALLOWED = {
    'session_metadata.json', 'session.csv', 'card_set.csv', 'phase_events.csv', 'card_operations.csv',
    'participant_bindings.csv', 'final_placements.csv', 'independent_answers.csv',
}


def local_logs(folder):
    files = {}
    for metadata in sorted(folder.glob('**/session_metadata.json')):
        for name in ALLOWED:
            path = metadata.with_name(name)
            if path.is_file():
                files[str(path.relative_to(folder))] = path.read_text(encoding='utf-8-sig')
    return files


def prepare_input(files):
    return {
        name: json.dumps(list(csv.reader(io.StringIO(value)))) if name.endswith('.csv') else value
        for name, value in files.items()
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('base', type=Path)
    parser.add_argument('--pilot-folder', type=Path, help='Optional authorized Pair_017 Unity-log directory')
    parser.add_argument('--bundle', type=Path, help='Verify generated Pilot/Main fixture ZIPs as well')
    args = parser.parse_args()
    patch = ROOT / 'gas/Code-v1.1.1-evaluation.patch'
    base = subprocess.run(['patch', '-s', '--fuzz=0', '--batch', '-o', '-', str(args.base), str(patch)],
                          capture_output=True, text=True, check=True).stdout
    source = base + '\n' + (ROOT / 'gas/Evaluation.gs').read_text()
    files = local_logs(args.pilot_folder) if args.pilot_folder else fixture()
    before = sha256(json.dumps(files, sort_keys=True).encode()).hexdigest()
    payload = {'source': source, 'files': prepare_input(files), 'pilot': bool(args.pilot_folder)}
    if not args.pilot_folder:
        payload['hold'] = {
            name: json.dumps(value) if isinstance(value, list) else value
            for name, value in zip_and_unzip(files, True).items()
        }
    if args.bundle:
        if args.pilot_folder:
            parser.error('--bundle tests synthetic data and cannot be used with --pilot-folder')
        if (args.bundle / 'review/Code.gs').read_text() != base:
            raise SystemExit('The review bundle does not match the current applied diff.')
        payload['releaseFixtures'] = {}
        for category in ('Pilot', 'Main'):
            with ZipFile(args.bundle / 'sandbox' / (category + '-fixture.zip')) as archive:
                if archive.testzip() is not None:
                    raise SystemExit('Invalid fixture ZIP')
                payload['releaseFixtures'][category] = prepare_input({
                    name: archive.read(name).decode('utf-8') for name in archive.namelist()
                })
    subprocess.run(['node', str(ROOT / 'AgentScripts/verify_evaluation.cjs')],
                   input=json.dumps(payload), text=True, check=True)
    if args.pilot_folder:
        after = sha256(json.dumps(local_logs(args.pilot_folder), sort_keys=True).encode()).hexdigest()
        if before != after:
            raise SystemExit('Source log data changed during verification.')
        print('Unity log inputs unchanged.')


if __name__ == '__main__':
    main()

"""Compare the local GAS parser on two synthetic ZIPs without using Google services."""
import argparse
import csv
import io
import json
from pathlib import Path
import subprocess
from zipfile import ZipFile


def csv_text(rows):
    stream = io.StringIO(newline='')
    csv.writer(stream).writerows(rows)
    return stream.getvalue()


def fixture():
    files = {}
    for order, mode, card_set in [(1, 'Normal', 'A'), (2, 'Proposed', 'B')]:
        sid = str(order) * 32
        folder = f'{order}/'
        start = f'2026-01-01T00:0{order}:10Z'
        end = f'2026-01-01T00:0{order}:20Z'
        cards = [f'{card_set}{i:02}' for i in range(1, 9)]

        def put(name, columns, rows):
            files[folder + name] = csv_text([['session_id', *columns], *([sid, *row] for row in rows)])

        files[folder + 'session_metadata.json'] = json.dumps(dict(
            schemaVersion=1, sessionId=sid, epoch=order, condition=mode, cardSetId=card_set,
            status='completed', saveStatus='complete', startedAtUtc=start, actualParticipantCount=2,
            expectedParticipantCount=2, participantsAtStart=[11, 12],
            plan=dict(experimentType='Pilot', pairId='999', participant1Id='P991',
                      participant2Id='P992', allocationGroup='G1', trialOrder=order)))
        put('session.csv', ['session_epoch', 'condition', 'participants_at_start'], [[order, mode, '11;12']])
        put('card_set.csv', ['card_set_id'], [[card_set]])
        phase = [('EXPERIMENT_STARTED', 2), ('CARD_LOG_INITIALIZED', 2)]
        if mode == 'Proposed':
            phase.extend([('ANSWERS_REVEALED', 4), ('SHARED_CLASSIFICATION_STARTED', 5)])
        phase.append(('BOARD_CONFIRMED', 12))
        put('phase_events.csv', ['event_type', 'event_id', 'session_elapsed_seconds', 'observer_run_id', 'event_time_utc'],
            [[kind, index, sec, 'fake-run', end if kind == 'BOARD_CONFIRMED' else start]
             for index, (kind, sec) in enumerate(phase)])
        put('final_placements.csv', ['card_id', 'final_tier'], [[card, 'B'] for card in cards])
        put('participant_bindings.csv', ['participant_id', 'participant_client_id', 'confirmed_at_utc',
                                        'observer_run_id', 'reason', 'device_key', 'role_at_confirmation'],
            [[pid, client, '2026-01-01T00:00:00Z', 'fake-run', 'synthetic', f'fake-{client}', 'Participant']
             for pid, client in [('P991', 11), ('P992', 12)]])
        put('card_operations.csv', ['operation_id', 'participant_id', 'participant_client_id', 'card_id', 'from_tier', 'to_tier',
                                    'phase', 'event_type', 'observer_run_id', 'session_elapsed_seconds'],
            [['fake-operation', 'P991', 11, cards[0], 'A', 'B', 'shared_classification',
              'CARD_PLACEMENT_COMMITTED', 'fake-run', 7]])
        if mode == 'Proposed':
            put('independent_answers.csv', ['participant_client_id', 'card_id', 'initial_tier'],
                [[client, card, 'B'] for client in [11, 12] for card in cards])
    return files


def zip_and_unzip(files, sidecar):
    stream = io.BytesIO()
    with ZipFile(stream, 'w') as archive:
        for name, value in files.items():
            archive.writestr(name, value)
        if sidecar:
            archive.writestr('1/card_hold_observations.csv', csv_text([
                ['schema_version', 'session_id', 'session_epoch', 'observer_run_id', 'condition', 'card_set_id',
                 'observation_id', 'event_id', 'event_type', 'participant_client_id', 'participant_id', 'card_id',
                 'previous_cards', 'current_cards', 'observed_time_utc', 'session_elapsed_seconds', 'reason'],
                [1, '1' * 32, 1, 'fake-run', 'Normal', 'A', 'fake-observation', 'fake-hold',
                 'HELD_CARD_ADDED_OBSERVED', 11, 'P991', 'A01', '', 'A01', '2026-01-01T00:00:13Z', 5, ''],
            ]))
    with ZipFile(stream) as archive:
        return {name: list(csv.reader(io.StringIO(archive.read(name).decode()))) if name.endswith('.csv')
                else archive.read(name).decode() for name in archive.namelist()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('gas', type=Path)
    args = parser.parse_args()
    files = fixture()
    # GAS receives strings. JSON transports CSV rows so Python's CSV reader substitutes for Utilities.parseCsv.
    inputs = [{name: json.dumps(value) if isinstance(value, list) else value for name, value in data.items()}
              for data in (zip_and_unzip(files, False), zip_and_unzip(files, True))]
    node = """
const {readFileSync} = require('fs');
const assert = require('assert/strict');
const vm = require('vm');
const context = vm.createContext({});
const source = readFileSync(process.argv[1], 'utf8');
const input = JSON.parse(readFileSync(0, 'utf8'));
const result = vm.runInContext(source + '\\n;parsePair', context);
const [before, after] = input.map(files => result(files, JSON.parse));
assert.deepEqual(before, after);
assert.equal(before.trials.length, 2);
for (const trial of before.trials) assert.equal(trial.metrics[3], 1);
console.log('PASS: two sessions, identical selection, metrics and warnings with the additional CSV');
"""
    subprocess.run(['node', '-e', node, str(args.gas)], input=json.dumps(inputs), text=True, check=True)


if __name__ == '__main__':
    main()

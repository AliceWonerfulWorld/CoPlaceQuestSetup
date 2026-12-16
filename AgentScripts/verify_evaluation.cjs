const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const input = JSON.parse(fs.readFileSync(0, 'utf8'));
const context = vm.createContext({});
const evaluation = vm.runInContext(input.source + `
  ;({parsePair, scanPair, selectPair, storePair, summarizeCodes, evaluationSnapshot, evaluationCsv,
    postScore, readEvaluationForms, downloadEvaluationData, CP_POST_TITLES, CP_POST_NA, CP_EVALUATION_HEADERS, CP, prepareEvaluationColumns})
`, context);
const json = value => JSON.parse(JSON.stringify(value));

if (input.pilot) {
  try {
    const scan = evaluation.scanPair(input.files, JSON.parse);
    assert.equal(scan.identity.type, 'Pilot');
    assert.equal(scan.identity.pair, '017');
    assert.equal(scan.identity.group, 'G1');
    const first = scan.valid.filter(trial => trial.order === 1);
    const second = scan.valid.filter(trial => trial.order === 2);
    if (first.length !== 1 || second.length !== 1) {
      console.log(JSON.stringify({valid: scan.valid.map(t => ({order: t.order, mode: t.mode, set: t.set})),
        rejected: scan.rejected.map(t => ({order: t.order, reason: t.reason.split(':')[0]}))}));
      console.log('Pair_017 requires local trial selection or a review of invalid logs.');
      process.exitCode = 1;
    } else {
      const pair = evaluation.selectPair(scan, first[0].sid, second[0].sid);
      console.log(JSON.stringify({category: pair.type, group: pair.group,
        rejectedCount: scan.rejected.length, trials: pair.trials.map(t => ({order: t.order, mode: t.mode, set: t.set,
          technicalOnly: t.technicalOnly, metrics: t.metrics, participation: t.participation}))}, null, 2));
    }
  } catch (_) {
    console.log('Pair_017 could not be validated. Inspect the local logs without sharing identifiers.');
    process.exitCode = 1;
  }
  return;
}

const { files } = input;
const parse = (data = files) => evaluation.parsePair(data, JSON.parse);
const mutate = (path, change, source = files) => {
  const data = {...source};
  data[path] = JSON.stringify(change(JSON.parse(source[path])));
  return data;
};
const alterOperations = change => mutate('2/card_operations.csv', change);

const parsed = parse();
assert.deepEqual(json(parsed), json(parse(input.hold)));
if (input.releaseFixtures) {
  const pilotFixture = parse(input.releaseFixtures.Pilot);
  const mainFixture = parse(input.releaseFixtures.Main);
  assert.equal(pilotFixture.type, 'Pilot');
  assert.equal(mainFixture.type, 'Main');
  assert.equal(new Set([pilotFixture.p1, pilotFixture.p2, mainFixture.p1, mainFixture.p2]).size, 4);
  assert.equal(new Set([...pilotFixture.trials, ...mainFixture.trials].map(trial => trial.sid)).size, 4);
  for (const trial of [...pilotFixture.trials, ...mainFixture.trials]) {
    assert.deepEqual(json(trial.participation), [1, 0, 100]);
  }
  console.log('PASS: generated Pilot/Main ZIPs with distinct synthetic IDs and expected counts');
}
assert.deepEqual(json(parsed.trials[0].metrics.slice(0, 5)), [10, 10, '', 1, 1]);
assert.deepEqual(json(parsed.trials[1].metrics.slice(0, 8)), [10, 7, 2, 1, 1, 8, 8, 8]);
assert.deepEqual(json(parsed.trials[0].participation), [1, 0, 100]);
assert.deepEqual(json(parse(alterOperations(rows => rows.slice(0, 1))).trials[1].participation), [0, 0, 'NA']);
const fields = Object.fromEntries(JSON.parse(files['2/card_operations.csv'])[0].map((key, index) => [key, index]));
const unequal = parse(alterOperations(rows => {
  const extra = [...rows[1]];
  extra[fields.operation_id] = 'second-op';
  extra[fields.participant_id] = 'P992';
  extra[fields.participant_client_id] = '12';
  rows.push(extra);
  return rows;
})).trials[1];
assert.deepEqual(json(unequal.participation), [1, 1, 0]);
for (const [column, value, count, tier, participation] of [
  ['from_tier', '', 1, '', [1, 0, 100]],
  ['participant_id', '', 1, 1, ['', '', '']],
  ['participant_client_id', '12', 1, 1, ['', '', '']],
  ['session_elapsed_seconds', '4', 0, 0, [0, 0, 'NA']],
  ['session_elapsed_seconds', '', '', '', ['', '', '']],
  ['observer_run_id', 'another-run', '', '', ['', '', '']]
]) {
  const trial = parse(alterOperations(rows => {
    rows[1][fields[column]] = value;
    return rows;
  })).trials[1];
  assert.equal(trial.metrics[3], count);
  assert.equal(trial.metrics[4], tier);
  assert.deepEqual(json(trial.participation), participation);
}
const interrupted = mutate('2/phase_events.csv', rows => {
  const event = [...rows.at(-1)];
  event[rows[0].indexOf('event_type')] = 'CARD_LOG_OBSERVATION_INTERRUPTED';
  rows.push(event);
  return rows;
});
assert.equal(parse(interrupted).trials[1].metrics[3], '');
const incomplete = {...files};
delete incomplete['2/card_operations.csv'];
assert.match(evaluation.scanPair(incomplete, JSON.parse).rejected[0].reason, /不足/);
assert.match(evaluation.scanPair(alterOperations(rows => [...rows, rows[1]]), JSON.parse).rejected[0].reason, /重複/);
const wrongOrder = mutate('2/session_metadata.json', m => ({...m, plan: {...m.plan, trialOrder: 1}}));
assert.match(evaluation.scanPair(wrongOrder, JSON.parse).rejected[0].reason, /割当/);
const wrongTime = mutate('2/session_metadata.json', m => ({...m, startedAtUtc: '2026-01-01T00:00:01Z'}));
assert.throws(() => parse(wrongTime), /時間順序/);
const mixed = mutate('2/session_metadata.json', m => ({...m, plan: {...m.plan, experimentType: 'Main'}}));
assert.throws(() => parse(mixed), /混在/);
const test = mutate('1/session_metadata.json', m => ({...m, plan: {...m.plan, experimentType: 'Test'}}));
assert.throws(() => parse(test), /区分/);
console.log('PASS: real parser path on synthetic logs, timing, scope, duplicates, gaps, NA and category/order validation');

function fakeSheet(records) {
  let width = 26;
  return {
    getMaxColumns: () => width, getMaxRows: () => 1000,
    insertColumnsAfter: (_, count) => { width += count; },
    getLastRow: () => records.length,
    getRange(start, col, height = 1, columns = 1) {
      const from = (row, column) => records[row - 1]?.[column - 1] ?? '';
      const matrix = getter => Array.from({length: height}, (_, i) =>
        Array.from({length: columns}, (_, j) => getter(start + i, col + j)));
      return {
        setNumberFormat() {},
        getValues: () => matrix(from),
        getFormulas: () => matrix(() => ''),
        getNotes: () => matrix(() => ''),
        setValues: values => values.forEach((row, i) => row.forEach((value, j) => {
          records[start + i - 1] ??= [];
          records[start + i - 1][col + j - 1] = value;
        }))
      };
    }
  };
}
const records = json(evaluation.CP.headers).map(header => [header]);
const sheets = records.map(fakeSheet);
context.SpreadsheetApp = {getActive: () => ({
  getSheetByName: name => sheets[evaluation.CP.sheets.indexOf(name)],
  toast() {}
})};
context.LockService = {getDocumentLock: () => ({waitLock() {}, releaseLock() {}})};
records[2][0][24] = '既存列';
assert.throws(evaluation.prepareEvaluationColumns, /既存データ/);
delete records[2][0][24];
const existingRow = Array(24).fill('');
existingRow[0] = 'Pilot';
existingRow[14] = '既存のログ注意';
existingRow[22] = '既存の判定状態';
records[2].push([...existingRow]);
evaluation.prepareEvaluationColumns();
evaluation.prepareEvaluationColumns();
assert.deepEqual(records[2][1].slice(0, 24), existingRow);
records[2].pop();
evaluation.storePair(parsed);
assert.equal(records[1].length, 17);
assert.equal(records[2].length, 3);
records[1][1][9] = '1';
records[0][1].splice(6, 4, true, true, true, false);
records[0][1].splice(13, 3, '採用', '採用', '架空メモ');
records[2][1][27] = '確認済';
evaluation.storePair(parsed);
assert.equal(records[1].length, 17);
assert.equal(records[2].length, 3);
assert.equal(records[1][1][9], '1');
assert.equal(records[2][1][27], '確認済');
assert.equal(records[2][1][20], '採用');
assert.equal(records[2][1][22], '未判定あり');
assert.equal(records[2][2][20], '同意・録音未確認');
assert.throws(() => evaluation.storePair({...parsed, trials: [{...parsed.trials[0], sid: 'other'}, parsed.trials[1]]}), /別Session/);
console.log('PASS: existing four-sheet storage with simulated Sheets, reimport, preserved coding/video, unchanged media/adoption gates');

const postTitles = ['参加者ID', '今回参加する実験の区分を選択してください。', '今回の分類作業は何回目ですか？',
  ...evaluation.CP_POST_TITLES];
const otherTitles = n => Array.from({length: n}, (_, i) => '架空設問' + (i + 1));
const response = (type, pid, n, scores = []) => [pid, type, n, ...scores];
const pilot = '予備実験（Pilot）';
const installForms = (pre, post, final) => {
  const forms = {};
  const make = (titles, rows) => {
    const items = titles.map((title, i) => ({getId: () => i + 1, getTitle: () => 'Q' + (i + 1) + '. ' + title}));
    return {
      getItems: () => items, getItemById: id => items[id - 1],
      getResponses: () => rows.map(row => ({
        getTimestamp: () => new Date('2026-01-01Z'),
        getItemResponses: () => row.flatMap((value, i) => value === undefined ? [] :
          [{getItem: () => items[i], getResponse: () => value}])
      }))
    };
  };
  const ids = vm.runInContext('Object.values(CP_FORMS).map(v => formId(v))', context);
  [forms[ids[0]], forms[ids[1]], forms[ids[2]]] =
    [make(otherTitles(7), pre), make(postTitles, post), make(otherTitles(8), final)];
  context.FormApp = {openById: id => forms[id]};
};
const pre = ['P991', 'P992'].map(p => [p, pilot, '架空']);
const scores = [4, evaluation.CP_POST_NA, '3：どちらともいえない', '予期しない値', 5];
const post = ['P991', 'P992'].flatMap(p => [1, 2].map(n => response(pilot, p, n + '回目', scores)));
installForms(pre, post, pre);
const registry = records[0].slice(1);
const results = records[2].slice(1);
const settled = evaluation.evaluationSnapshot('Pilot', registry, results, evaluation.readEvaluationForms('Pilot'));
assert.equal(settled.participants.length, 8);
assert.ok(settled.participants.every(row => row[9] === '回答あり'));
assert.deepEqual(json(settled.participants.filter(row => row[4] === 'post').map(row => row.slice(5, 9))), [
  [1, 'Normal', 'A', '1'.repeat(32)], [2, 'Proposed', 'B', '2'.repeat(32)],
  [1, 'Normal', 'A', '1'.repeat(32)], [2, 'Proposed', 'B', '2'.repeat(32)]
]);
assert.deepEqual(json(settled.participants[1].slice(26, 31)), [4, 'NA', 3, '', 5]);
assert.equal(settled.participants[1][12], 'Q7');
assert.equal(settled.trials[0][24], '採用');
assert.equal(settled.trials[1][24], '同意・録音未確認');
const csv = evaluation.downloadEvaluationData('Pilot');
assert.equal(csv.participants.split('\r\n').length, 10);
assert.equal(csv.trials.split('\r\n').length, 4);
assert.match(csv.participants, /"Q5得点"/);
assert.match(csv.participants, /"NA"/);
assert.match(csv.trials, /"操作参加偏り度（%）"/);
assert.match(csv.trials, /"100"/);
assert.throws(() => evaluation.downloadEvaluationData('Test'), /区分/);
const mainRow = ['Main', '999', 'P993', 'P994', 'G2'];
const dividedRegistry = [...registry, mainRow];
const onlyMain = evaluation.evaluationSnapshot('Main', dividedRegistry, results, evaluation.readEvaluationForms('Main'));
assert.equal(onlyMain.trials.length, 2);
assert.equal(onlyMain.trials[0][4], 'Proposed');
assert.ok(onlyMain.participants.every(row => row[0] === 'Main' && row[9] === '未回答'));
const onlyPilot = evaluation.evaluationSnapshot('Pilot', dividedRegistry, results, evaluation.readEvaluationForms('Pilot'));
assert.ok(onlyPilot.trials.every(row => row[0] === 'Pilot'));
const badRegistry = [...dividedRegistry];
badRegistry[1] = [...mainRow];
badRegistry[1][16] = registry[0][16];
assert.throws(() => evaluation.evaluationSnapshot('Main', badRegistry, results, {}), /Session IDが重複/);
installForms(pre.slice(0, 1), [post[0], post[0], post[1], response(pilot, 'P992', '3回目'),
  response('本実験（Main）', 'P992', '2回目', scores)], pre);
const exceptions = evaluation.evaluationSnapshot('Pilot', registry, [], evaluation.readEvaluationForms('Pilot'));
assert.equal(exceptions.participants[1][9], '重複要確認');
assert.equal(exceptions.participants[1][26], '');
assert.equal(exceptions.participants[4][9], '未回答');
assert.equal(exceptions.participants[6][9], '未回答');
assert.equal(exceptions.trials[0][21], '集計行なし');
assert.equal(evaluation.postScore(0, 4), '');
assert.match(evaluation.evaluationCsv(['header'], [['  =1+1']]), /'  =1\+1/);
console.log('PASS: 2/4/2 forms, per-session linkage, NA, malformed values, duplicates, wrong order and missing logs');

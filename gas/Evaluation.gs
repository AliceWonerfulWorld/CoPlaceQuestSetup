// Local candidate for CoPlace management v1.1.1.
// Result columns A:X and registry/coding layouts are preserved.
const CP_EVALUATION_HEADERS = ['P1観測配置回数', 'P2観測配置回数', '操作参加偏り度（%）', '録画確認'];
const CP_POST_TITLES = [
  '自分の意見を十分に伝えることができた。',
  '相手と異なる意見でも伝えやすかった。',
  '自分の意見について、相手に検討してもらえたと感じた。',
  '相手と異なる意見について、その理由を話し合うことができた。',
  '相手の意見を把握することができた。',
  '相手がその分類を選んだ理由を理解できた。',
  '共同分類に積極的に参加できた。',
  '最終的な分類結果に納得している。',
  '分類結果を決めるまでの過程に満足している。',
  'カードの分類操作は容易だった。',
  '分類作業に負担を感じた。',
  '今回の分類作業について、感じたことや困ったことがあれば自由に記入してください。'
];
const CP_POST_OPTIONS = ['全くそう思わない', 'あまりそう思わない', 'どちらともいえない', 'ややそう思う', '非常にそう思う'];
const CP_POST_NA = '該当する場面がなかった・判断できない';

function summarizeObservedOperations(operations, trial) {
  const {ids, ps, binds, phases, start, shared, end, clockOk} = trial;
  const initialized = phases.filter(event => event.event_type === 'CARD_LOG_INITIALIZED');
  const validNumber = value => String(value ?? '').trim() !== '' && Number.isFinite(Number(value));
  const sameClock = event => event.observer_run_id === start.observer_run_id && validNumber(event.session_elapsed_seconds);
  const completeWindow = clockOk && initialized.length === 1 && sameClock(initialized[0]) &&
    Number(initialized[0].session_elapsed_seconds) >= Number(start.session_elapsed_seconds) &&
    Number(initialized[0].session_elapsed_seconds) <= Number(end.session_elapsed_seconds) &&
    !phases.some(event => event.event_type === 'CARD_LOG_OBSERVATION_INTERRUPTED');
  const warnings = [];
  if (!completeWindow) warnings.push('操作ログ時刻不明・中断・未初期化：回数は未集計');
  const counts = [0, 0];
  let count = 0, changes = 0, unknownFrom = 0, unknownActor = 0, outside = 0, invalidTime = 0;
  const seen = new Set();
  const tier = value => /^(?:[A-E]|Unclassified)$/.test(value);
  for (const row of operations) {
    if (!row.operation_id || seen.has(row.operation_id) || !ids.includes(row.card_id) ||
        row.phase !== 'shared_classification' || row.event_type !== 'CARD_PLACEMENT_COMMITTED' ||
        !tier(row.to_tier) || (row.from_tier && !tier(row.from_tier))) {
      fail('操作ログの重複・形式不正');
    }
    seen.add(row.operation_id);
    if (!sameClock(row)) {
      invalidTime++;
      continue;
    }
    if (!clockOk) continue;
    const elapsed = Number(row.session_elapsed_seconds);
    if (elapsed < Number(shared.session_elapsed_seconds) || elapsed > Number(end.session_elapsed_seconds)) {
      outside++;
      continue;
    }
    count++;
    if (!row.from_tier) unknownFrom++;
    else if (row.from_tier !== row.to_tier) changes++;

    const player = ps.indexOf(row.participant_id);
    const clientIds = [...new Set(binds.filter(binding => binding.participant_client_id === row.participant_client_id)
      .map(binding => binding.participant_id))];
    if (player === -1 || clientIds.length !== 1 || clientIds[0] !== row.participant_id) unknownActor++;
    else counts[player]++;
  }
  if (invalidTime) warnings.push('操作ログ観測時刻・実行不明 ' + invalidTime + '件：回数は未集計');
  if (outside) warnings.push('共同分類区間外 ' + outside + '件（集計外）');
  if (unknownFrom) warnings.push('From不明 ' + unknownFrom + '件');
  if (unknownActor) warnings.push('操作者未解決 ' + unknownActor + '件');
  const available = completeWindow && !invalidTime;
  const sum = counts[0] + counts[1];
  return {
    count: available ? count : '',
    tierChanges: available && !unknownFrom ? changes : '',
    participation: available && !unknownActor ?
      [...counts, sum ? Math.abs(counts[0] - counts[1]) / sum * 100 : 'NA'] : ['', '', ''],
    warnings
  };
}

function evaluationHeaderState(result) {
  const start = 25;
  const width = Math.min(CP_EVALUATION_HEADERS.length, Math.max(0, result.getMaxColumns() - start + 1));
  if (!width) return 'empty';
  const range = result.getRange(1, start, 1, width);
  const header = range.getValues()[0];
  if (width === CP_EVALUATION_HEADERS.length &&
      header.every((label, i) => label === CP_EVALUATION_HEADERS[i]) &&
      !range.getFormulas()[0].some(Boolean)) return 'ready';
  const area = result.getRange(1, start, result.getMaxRows(), width);
  if (area.getValues().some(row => row.some(filled)) ||
      area.getFormulas().some(row => row.some(Boolean)) ||
      area.getNotes().some(row => row.some(Boolean))) fail('結果集計のY:AB列に既存データがあります。列を照合してください。');
  return 'empty';
}

function prepareEvaluationColumns() {
  locked(() => {
    const result = sheet(2);
    if (evaluationHeaderState(result) === 'ready') return;
    const columns = result.getMaxColumns();
    if (columns < 28) result.insertColumnsAfter(columns, 28 - columns);
    write(result, 1, 25, [CP_EVALUATION_HEADERS]);
    result.getRange(2, 27, result.getMaxRows() - 1, 1).setNumberFormat('0.00');
  });
  SpreadsheetApp.getActive().toast('評価用の追加列を確認しました。');
}

function assertEvaluationColumns() {
  if (evaluationHeaderState(sheet(2)) !== 'ready') fail('「評価用の追加列を準備する」を先に実行してください。');
}

function readEvaluationForms(type) {
  return Object.fromEntries(Object.entries({pre: [3, 7], post: [4, 15], final: [3, 8]}).map(([kind, bounds]) => {
    const config = CP_FORMS[kind].trim();
    if (!config) return [kind, null];
    const form = FormApp.openById(formId(config));
    const keyIds = Object.fromEntries(Object.entries(CP_QUESTIONS[kind]).map(([key, spec]) => [key, itemFor(form, spec)]));
    const itemIds = [];
    for (let q = bounds[0]; q <= bounds[1]; q++) {
      const id = itemFor(form, 'Q' + q);
      if (kind === 'post' && form.getItemById(id).getTitle().trim() !== 'Q' + q + '. ' + CP_POST_TITLES[q - 4]) {
        fail('作業後Q' + q + 'の設問が確認済みの版と異なります。対応表を確認してください。');
      }
      itemIds.push(id);
    }
    const bySlot = new Map();
    for (const response of form.getResponses()) {
      const values = new Map(response.getItemResponses().map(item => [item.getItem().getId(), item.getResponse()]));
      if (classifyType(values.get(keyIds.type)) !== type) continue;
      const participant = String(values.get(keyIds.id) ?? '').trim();
      const order = kind === 'post' ? classifyOrder(values.get(keyIds.order)) : 0;
      if (!pId(participant) || (kind === 'post' && !order)) continue;
      const key = participant + '|' + order;
      const responses = bySlot.get(key) || [];
      responses.push({timestamp: response.getTimestamp().toISOString(), answers: itemIds.map(id => values.get(id))});
      bySlot.set(key, responses);
    }
    return [kind, bySlot];
  }));
}

function postScore(value, question) {
  const label = String(value ?? '').trim();
  if (!label) return '';
  if ([5, 6, 7, 9].includes(question)) {
    if (label === CP_POST_NA) return 'NA';
    const index = CP_POST_OPTIONS.findIndex((option, i) => label === (i + 1) + '：' + option);
    return index === -1 ? '' : index + 1;
  }
  return /^[1-5]$/.test(label) ? Number(label) : '';
}

function evaluationSnapshot(type, registry, results, forms) {
  if (!['Main', 'Pilot'].includes(type)) fail('出力する区分を選んでください。');
  assertRegistry(registry);
  const registeredSessions = registry.flatMap(row => [row[16], row[17]]).filter(filled);
  if (new Set(registeredSessions).size !== registeredSessions.length) fail('台帳のSession IDが重複しています。');
  const participants = [], trials = [];
  for (const pair of registry.filter(row => row[0] === type)) {
    const [category, pairId, p1, p2, group] = pair;
    const pairKey = [category, normalizePair(pairId)];
    const people = [p1, p2];
    const sessions = [];
    for (const order of [1, 2]) {
      const [mode, set] = CP.groups[group].slice((order - 1) * 2);
      const normal = mode === 'Normal';
      const sid = pair[normal ? 16 : 17] || '';
      const matches = sid ? results.filter(row => row[3] === sid) : [];
      if (matches.length > 1 || matches.some(row => pairRow(row) !== pairRow(pair) ||
          row[2] !== mode || row[4] !== set || Number(row[5]) !== order)) fail('結果集計と登録表の試行情報が一致しません。');
      const result = matches[0];
      sessions.push({order, mode, set, sid});
      trials.push([...pairKey, group, order, mode, set, sid, ...people,
        ...(result ? result.slice(6, 15) : Array(9).fill('')),
        ...(result ? result.slice(24, 27) : Array(3).fill('')),
        result ? '取込済' : (sid ? '集計行なし' : '未取込'),
        pair[normal ? 8 : 9] === true ? '確認済' : '未確認',
        result?.[27] || '未確認', trialAdoption(pair, mode, sid || null), pair[15] || '']);
    }
    for (const participant of people) {
      for (const [stage, session] of [['pre', {}], ...sessions.map(trial => ['post', trial]), ['final', {}]]) {
        const {order = 0, mode = '', set = '', sid = ''} = session;
        const responses = forms[stage]?.get(participant + '|' + order) || [];
        const response = responses.length === 1 ? responses[0] : null;
        const status = !forms[stage] ? '未連携' : responses.length > 1 ? '重複要確認' : response ? '回答あり' : '未回答';
        const answers = Array(13).fill('');
        const scores = Array(11).fill('');
        const invalid = [];
        if (response) response.answers.forEach((answer, index) => {
          const question = index + (stage === 'post' ? 4 : 3);
          answers[question - 3] = Array.isArray(answer) ? JSON.stringify(answer) : (answer ?? '');
          if (stage !== 'post' || question === 15) return;
          scores[index] = postScore(answer, question);
          if (filled(answer) && scores[index] === '') invalid.push('Q' + question);
        });
        participants.push([...pairKey, group, participant, stage, order || '', mode, set, sid, status,
          stage === 'post' && !sid ? 'Session未確定' : '',
          response?.timestamp || '', invalid.join(', '), ...answers, ...scores]);
      }
    }
  }
  return {participants, trials};
}

function evaluationCsv(headers, records) {
  const cell = value => {
    let text = String(value ?? '');
    // Protect formula-like text in free answers and notes when opened in spreadsheets.
    if (typeof value === 'string' && /^(?:[\s\uFEFF]*[=+@-]|[\t\r\n])/.test(text)) text = "'" + text;
    return '"' + text.replace(/"/g, '""') + '"';
  };
  return '\uFEFF' + [headers, ...records].map(row => row.map(cell).join(',')).join('\r\n') + '\r\n';
}

function downloadEvaluationData(type) {
  if (!['Main', 'Pilot'].includes(type)) fail('出力する区分を選んでください。');
  const forms = readEvaluationForms(type);
  const data = locked(() => {
    assertEvaluationColumns();
    const result = sheet(2);
    const count = result.getLastRow() - 1;
    return evaluationSnapshot(type, rows(0), count ? result.getRange(2, 1, count, 28).getValues() : [], forms);
  });
  const questions = (first, count, suffix = '') => Array.from({length: count}, (_, i) => 'Q' + (first + i) + suffix);
  return {
    participants: evaluationCsv(['区分', 'Pair ID', '割当', 'Participant ID', '工程', '試行順', '方式',
      'セット', 'Session ID', '回答状況', '連結状況', '提出時刻（UTC）', '形式要確認',
      ...questions(3, 13), ...questions(4, 11, '得点')], data.participants),
    trials: evaluationCsv(['区分', 'Pair ID', '割当', '試行順', '方式', 'セット', 'Session ID', 'P1', 'P2',
      ...CP.headers[2].slice(6, 15), ...CP_EVALUATION_HEADERS.slice(0, 3),
      'ログ取込状況', '録音確認', '録画確認', '採否', '採否理由・メモ'], data.trials)
  };
}

function showEvaluationExport() {
  const dialog = HtmlService.createHtmlOutput(`
    <!doctype html><html lang="ja"><meta charset="utf-8">
    <p>許可された場所へCSVを保存してください。アンケートの自由記述を含みます。</p>
    <label>区分 <select id="type"><option value="">選択</option><option>Main</option><option>Pilot</option></select></label>
    <button id="prepare" type="button">CSVを作成する</button>
    <p id="message" role="status"></p><div id="links"></div>
    <script>
    const button = document.getElementById('prepare');
    const links = document.getElementById('links');
    const message = document.getElementById('message');
    const urls = [];
    button.onclick = () => {
      const type = document.getElementById('type').value;
      if (!type) { message.textContent = '区分を選んでください。'; return; }
      urls.splice(0).forEach(url => URL.revokeObjectURL(url));
      links.replaceChildren();
      button.disabled = true;
      message.textContent = '確認中…';
      google.script.run.withSuccessHandler(data => {
        for (const [name, label] of [['participants', '参加者別CSV'], ['trials', '試行別CSV']]) {
          const link = document.createElement('a');
          link.href = URL.createObjectURL(new Blob([data[name]], {type:'text/csv;charset=utf-8'}));
          urls.push(link.href);
          link.download = type + '_' + name + '.csv';
          link.target = '_blank';
          link.textContent = label;
          links.append(link, document.createElement('br'));
        }
        message.textContent = type + ' のCSVを作成しました。';
        button.disabled = false;
      }).withFailureHandler(error => { message.textContent = error.message; button.disabled = false; })
        .downloadEvaluationData(type);
    };
    addEventListener('unload', () => urls.forEach(url => URL.revokeObjectURL(url)));
    </script></html>`).setWidth(420).setHeight(250);
  SpreadsheetApp.getUi().showModalDialog(dialog, 'CoPlace 評価データ出力');
}

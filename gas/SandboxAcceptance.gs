// Add only to the new, empty "CoPlace QA - ..." spreadsheet.
// The test Code.gs reads CP_QA_* properties, so it has no production Form IDs.
function qaCreateFixtures() {
  const ss = SpreadsheetApp.getActive();
  if (!ss.getName().startsWith('CoPlace QA - ') || typeof CP_QA_ZIPS === 'undefined') {
    throw Error('CoPlace QA - … テスト専用表とテスト版Code.gsが必要です。');
  }
  const config = PropertiesService.getScriptProperties();
  if (CP.sheets.every(name => ss.getSheetByName(name))) assertSheets();
  else {
    try {
      setupCoPlace();
    } catch (error) {
      // A headless editor run can finish creating sheets before the menu call fails.
      if (!String(error.message).includes('getUi()') || !CP.sheets.every(name => ss.getSheetByName(name))) throw error;
      assertSheets();
    }
  }
  if ([0, 1, 2].some(i => rows(i).length)) throw Error('既存の試行があるため初期設定を停止しました。');
  prepareEvaluationColumns();
  const categories = ['予備実験（Pilot）', '本実験（Main）'];
  const ids = [['P99001', 'P99002'], ['P99003', 'P99004']];
  for (const [stage, limit] of Object.entries({pre: 7, post: 15, final: 8})) {
    const title = ss.getName() + ' - ' + stage;
    const savedId = config.getProperty('CP_QA_' + stage.toUpperCase());
    if (savedId && DriveApp.getFileById(savedId).getName() !== title) throw Error('異なるフォームには書き込みません。');
    const form = savedId ? FormApp.openById(savedId) : FormApp.create(title, false);
    if (form.getTitle() !== title) form.setTitle(title);
    const total = (stage === 'post' ? 8 : 4);
    const existing = form.getResponses().length;
    if (existing === total) { console.log(stage + ': 全テスト回答 ' + existing + '件（既存）'); continue; }
    if (existing !== 0) throw Error('一部だけ回答済みです。架空フォームの実行記録を確認してください。');
    const titles = ['Q1. 参加者ID', 'Q2. 実験の区分'];
    if (stage === 'post') titles.push('Q3. 試行順');
    for (let q = titles.length + 1; q <= limit; q++) {
      titles.push('Q' + q + '. ' + (stage === 'post' ? CP_POST_TITLES[q - 4] : '架空の受入設問'));
    }
    const formItems = form.getItems();
    const choices = (item, options) => (item ? item.asMultipleChoiceItem() :
      form.addMultipleChoiceItem().setChoiceValues(options).setRequired(true));
    if (formItems.some((item, i) => item.getTitle() !== titles[i])) throw Error('テストフォームの設問を確認してください。');
    const idItem = formItems[0]?.asTextItem() || form.addTextItem().setTitle(titles[0]).setRequired(true);
    const typeItem = choices(formItems[1], categories).setTitle(titles[1]);
    const orderItem = stage === 'post' ? choices(formItems[2], ['1回目', '2回目']).setTitle(titles[2]) : null;
    const items = [];
    for (let q = orderItem ? 4 : 3; q <= limit; q++) {
      const old = formItems[q - 1];
      const options = CP_POST_OPTIONS.map((label, i) => (i + 1) + '：' + label).concat(CP_POST_NA);
      const item = !orderItem || q === 15 ? (old?.asTextItem() || form.addTextItem()) :
        [5, 6, 7, 9].includes(q) ? choices(old, options) :
        (old?.asScaleItem() || form.addScaleItem().setBounds(1, 5).setRequired(true));
      items.push([q, item.setTitle(titles[q - 1])]);
    }
    config.setProperty('CP_QA_' + stage.toUpperCase(), form.getId());
    form.setCollectEmail(false);
    form.setPublishingSummary(false);
    const advanced = form.supportsAdvancedResponderPermissions();
    if (advanced) form.setPublished(true);
    else form.setAcceptingResponses(true);
    try {
      ids.forEach((pair, group) => pair.forEach(participant => {
        for (const order of (orderItem ? [1, 2] : [0])) {
          const response = form.createResponse().withItemResponse(idItem.createResponse(participant))
            .withItemResponse(typeItem.createResponse(categories[group]));
          if (orderItem) response.withItemResponse(orderItem.createResponse(order + '回目'));
          for (const [q, item] of items) {
            if (!orderItem || q === 15) response.withItemResponse(item.createResponse('架空回答'));
            else if ([5, 6, 7, 9].includes(q)) response.withItemResponse(item.createResponse(CP_POST_NA));
            else response.withItemResponse(item.createResponse(order === 1 ? 3 : 4));
          }
          response.submit();
        }
      }));
    } finally {
      if (advanced) form.setPublished(false);
      else form.setAcceptingResponses(false);
    }
    console.log(stage + ': 全テスト回答 ' + form.getResponses().length + '件');
  }
}

function qaImportFixtures() {
  const ss = SpreadsheetApp.getActive();
  if (!ss.getName().startsWith('CoPlace QA - ') || typeof CP_QA_ZIPS === 'undefined') {
    throw Error('テスト専用表とテスト版Code.gsが必要です。');
  }
  const fixtures = Object.entries(CP_QA_ZIPS).map(([type, encoded]) => {
    const blob = Utilities.newBlob(Utilities.base64Decode(encoded), 'application/zip');
    const files = Object.fromEntries(Utilities.unzip(blob).map(file => [file.getName(), file.getDataAsString('UTF-8')]));
    const pair = parsePair(files, Utilities.parseCsv);
    if (pair.type !== type || !['998', '999'].includes(pair.pair)) throw Error('架空ZIPを照合できません。');
    return pair;
  });
  locked(() => {
    const existing = rows(0);
    if (existing.some(row => registryUsed(row) && !fixtures.some(pair => pairRow(row) === key(pair.type, pair.pair)))) {
      throw Error('架空試行以外の登録があるため中止しました。');
    }
    fixtures.forEach(storePair);
    const coding = sheet(1);
    const result = sheet(2);
    coding.getRange('J2').setValue('1');
    coding.getRange('L2').setValue('架空根拠');
    result.getRange('AB2').setValue('確認済');
    fixtures.forEach(storePair);
    console.log('PASS: 架空Pilot/MainのZIPを2回取込');
  });
}

function qaVerifyExports() {
  const ss = SpreadsheetApp.getActive();
  if (!ss.getName().startsWith('CoPlace QA - ') || !Object.values(CP_FORMS).every(Boolean)) {
    throw Error('架空フォームを設定したテスト専用表が必要です。');
  }
  const result = sheet(2);
  const coding = sheet(1);
  const check = (condition, name) => { if (!condition) throw Error('FAIL: ' + name); };
  check(JSON.stringify(result.getRange(1, 25, 1, 4).getValues()[0]) ===
    JSON.stringify(CP_EVALUATION_HEADERS), '結果集計 Y:AB');
  check(rows(0).length === 2 && rows(1).length === 32 && rows(2).length === 4, '再取込後の台帳・判定・結果件数');
  check(coding.getRange('J2').getValue() === '1' && coding.getRange('L2').getValue() === '架空根拠' &&
    result.getRange('AB2').getValue() === '確認済', 'D/R・録画の手入力保持');
  for (const type of ['Pilot', 'Main']) {
    const data = downloadEvaluationData(type);
    const participant = Utilities.parseCsv(data.participants.replace(/^\uFEFF/, ''));
    const trials = Utilities.parseCsv(data.trials.replace(/^\uFEFF/, ''));
    const column = (csv, title) => csv[0].indexOf(title);
    check(participant.length === 9 && trials.length === 3, type + ' 2/4/2回答と2試行');
    check([...participant.slice(1), ...trials.slice(1)].every(row => row[0] === type), 'Pilot/Main分離');
    const working = participant.slice(1).filter(row => row[column(participant, '工程')] === 'post');
    check(working.length === 4 && working.every(row => row[column(participant, '回答状況')] === '回答あり' &&
      row[column(participant, 'Q5得点')] === 'NA' && trials.slice(1).some(trial =>
        row[column(participant, 'Session ID')] === trial[column(trials, 'Session ID')] &&
        row[column(participant, '方式')] === trial[column(trials, '方式')] &&
        row[column(participant, '試行順')] === trial[column(trials, '試行順')])), type + ' 回答、NA、Session照合');
    check(trials.slice(1).every(row => row[column(trials, '観測配置回数')] === '1' &&
      row[column(trials, 'P1観測配置回数')] === '1' && row[column(trials, 'P2観測配置回数')] === '0' &&
      row[column(trials, '操作参加偏り度（%）')] === '100'), type + ' Unityログ出力');
    console.log('PASS: ' + type + ' 回答8枠・2試行・CSV');
  }
}

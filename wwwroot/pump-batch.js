const key = 'cfl.pumpBatch';
const $ = selector => document.querySelector(selector);
const dutyKey = duty => JSON.stringify(Object.entries(duty ?? {})
  .filter(([, value]) => value != null && value !== '').sort(([a], [b]) => a.localeCompare(b)));
const hydraulicDutyKey = ({ secondaryFlow, ...duty } = {}) => dutyKey(duty);
const samePump = (pump, previous) => previous && ['family', 'size', 'curve', 'stages', 'rpm', 'diameter', 'group']
  .every(field => pump[field] === previous[field]);
const sameRating = (pump, previous) => ['efficiency', 'npshr']
  .every(field => (pump.ratingOverride?.[field] ?? null) === (previous.ratingOverride?.[field] ?? null));
const pumpName = pump => (pump.modelSeries ?? pump.series ?? pump.family) + ' ' + pump.size;
const flowNumber = new Intl.NumberFormat('zh-CN', { maximumFractionDigits: 2 });

export function flowWarning(review, flow) {
  if (!review) return '';
  const waterLimit = review.minimumBasis === 'MCSF (water)' || review.minimumBasis === 'Min. flow (water)';
  const label = review.minimumBasis === 'MCSF (water)' ? '手册水曲线最小连续稳定流量' :
    review.minimumBasis === 'Min. flow (water)' ? '手册水曲线最小连续流量' :
    review.minimumEstimated ? 'NPSHr 曲线起点（参考）' : '目录最小连续稳定流量';
  const minimum = review.minimumStableFlow == null ? '目录未注明最小连续稳定流量' : label + ' ' +
      flowNumber.format(review.minimumStableFlow) + ' m³/h';
  const duty = '工况流量 ' + flowNumber.format(flow) + ' m³/h';
  if (review.belowMinimum) return duty + ' 低于' + minimum + '，未列为选型结果。';
  if (review.minimumNeeded && waterLimit) return '超出自动选型范围；' + minimum + '。黏性介质需厂家确认适用下限。';
  if (review.minimumNeeded) return '超出自动选型范围，且' + minimum + '。请向厂家核实。';
  if (!review.outsidePreferred) return '';
  const range = flowNumber.format(review.preferredMin) + '–' + flowNumber.format(review.preferredMax) + ' m³/h';
  return duty + ' 超出首选流量范围（' + range + '）；' + minimum + '。请向厂家核实。';
}

export function mountBatch({ readItem, readSelection, openItem, search, isConnectionError, importFile, exportItems, transfer,
  supportsFirstStageSuction, hasRatingDraft }) {
  let items = [];
  try { items = JSON.parse(sessionStorage.getItem(key) || '[]'); } catch {}
  const suctionPolicy = key + '.firstStageSuction';
  if (supportsFirstStageSuction && !sessionStorage.getItem(suctionPolicy)) {
    // Old result indices can point to a different curve after double-suction results are filtered out.
    for (const item of items) {
      if (item.pump && supportsFirstStageSuction(item.duty))
        Object.assign(item, { pump: null, confirmed: false, error: '首级吸入规则已更新，请重新选型。' });
    }
    sessionStorage.setItem(suctionPolicy, '1');
  }
  const flowPolicy = key + '.exactModelFlow';
  if (!sessionStorage.getItem(flowPolicy)) {
    // Exact-model searches can gain candidates and change previously saved result indices.
    for (const item of items) {
      if (item.pump && item.duty?.family && item.duty?.size)
        Object.assign(item, { pump: null, confirmed: false, error: '型号流量规则已更新，请重新选型。' });
    }
    sessionStorage.setItem(flowPolicy, '1');
  }
  const bb3Policy = key + '.xdaSeries';
  if (!sessionStorage.getItem(bb3Policy)) {
    for (const item of items) {
      if (/^MSD(?:2|D|-D|-DD)?$/i.test(item.duty?.family ?? '')) item.duty.family = 'XDA';
      if (item.pump && (item.duty?.family === 'XDA' ||
          (item.pump.apiType === 'BB3' && item.pump.modelSeries !== 'XDA'))) {
        // Widening the XDA filter can shift indices. Keep the choice for matching, not for export.
        item.previousBb3 = item.pump;
        item.pump = null;
        item.error = 'BB3 已归入 XDA，请重新选型。';
      }
    }
    sessionStorage.setItem(bb3Policy, '1');
  }
  const headCurvePolicy = key + '.bb3418Pdf';
  if (!sessionStorage.getItem(headCurvePolicy)) {
    for (const item of items) {
      const previous = item.pump ?? item.previousBb3;
      const { family, size, apiType } = item.duty ?? {};
      if (!previous || (family && !/^(XDA|MSD)$/i.test(family)) ||
          (size && !/^3x6x11\.75A$/i.test(size)) ||
          (apiType && !/^(BB3|All \/ 全部)$/i.test(apiType))) continue;
      // The corrected curve can change ranking, and its old manual rating is not comparable.
      if (previous.curve === 'BB3_418') {
        delete item.previousBb3;
        item.confirmed = false;
      } else item.previousBb3 = previous;
      item.pump = null;
      item.error = 'BB3_418 曲线已修正，请重新选型。';
    }
    sessionStorage.setItem(headCurvePolicy, '1');
  }
  const loTrimPolicy = key + '.lo10070ViscosityStageLimits';
  if (!sessionStorage.getItem(loTrimPolicy)) {
    for (const item of items) {
      const { family, size, apiType } = item.duty ?? {};
      if (!item.pump || (family && !/^(XDA|SCSK)$/i.test(family.trim())) ||
          (size && size.trim() !== '100-70') ||
          (apiType && !/^(BB3|All \/ 全部)$/i.test(apiType.trim()))) continue;
      // Keep the previous curve as a preference, but refresh its result index before export.
      item.previousBb3 = item.pump;
      item.pump = null;
      item.error = '100-70 黏度修正与级数限制已更新，请重新选型。';
    }
    sessionStorage.setItem(loTrimPolicy, '1');
  }
  let active;
  let busy = false;
  const list = $('#batch-items');
  const status = $('#batch-status');
  const picker = $('#batch-file');
  const confirm = $('#confirm-pump');
  const exportConfirmed = $('#batch-export-confirmed');
  const activeItem = () => items.find(item => item.id === active);
  const isConfirmed = item => item.confirmed && item.pump;

  function refreshConfirmation() {
    const item = activeItem();
    const preview = item && !busy ? readSelection() : null;
    const matching = preview && samePump(preview.pump, item.pump) && dutyKey(preview.duty) === dutyKey(item.duty);
    const ratingChanged = matching && !sameRating(preview.pump, item.pump);
    const saved = matching && item.confirmed && !ratingChanged;
    const pending = !!item && (hasRatingDraft() || ratingChanged);
    $('#batch-export').disabled = busy || pending || !items.length || !items.every(item => item.pump);
    exportConfirmed.disabled = busy || pending || !items.some(isConfirmed);
    $('#batch-transfer').disabled = busy || pending || !items.some(item => item.pump);
    confirm.disabled = !preview || !!saved;
    confirm.classList.toggle('is-confirmed', !!saved);
    confirm.lastElementChild.textContent = saved ? '已确认选型' : '确认选型';
  }

  function updateItem(item, entry) {
    if (item.details.proposalNotes) entry.details.proposalNotes = item.details.proposalNotes;
    if (item.importIssues?.length) item.reviewedImportIssues = item.importIssues;
    if (entry.pump || dutyKey(item.duty) !== dutyKey(entry.duty)) delete item.previousBb3;
    Object.assign(item, entry, { error: null, importIssues: [] });
  }

  function refresh() {
    sessionStorage.setItem(key, JSON.stringify(items));
    $('#batch-search').disabled = busy || !items.length;
    $('#batch-add').disabled = busy || (!active && items.length >= 30);
    $('#batch-import').disabled = busy || items.length >= 30;
    $('#batch-add').textContent = active ? '更新设备项' : '添加设备项';
    $('#batch-new').hidden = !active;
    refreshConfirmation();
    const editing = activeItem();
    const source = editing?.sourceRow != null ? editing : null;
    $('#batch-source').hidden = !source;
    $('#batch-source-values').replaceChildren(...(source ? [
      'Excel 第 ' + source.sourceRow + ' 行', ...(source.importIssues ?? []),
      ...(source.reviewedImportIssues ?? []).map(issue => '原表复核项：' + issue), ...(source.details.proposalNotes ?? [])
    ].map(value => {
      const note = document.createElement('li');
      note.textContent = value;
      return note;
    }) : []));
    list.replaceChildren(...items.map((item, index) => {
      const row = document.createElement('tr');
      if (item.id === active) row.setAttribute('aria-selected', 'true');
      const label = [item.details.tag, item.details.service].filter(Boolean).join(' · ') ||
        (item.sourceRow ? 'Excel 第 ' + item.sourceRow + ' 行' : '设备 ' + (index + 1));
      const open = document.createElement('button');
      open.textContent = label;
      open.type = 'button'; open.disabled = busy;
      open.onclick = () => { active = item.id; refresh(); openItem(item); };
      row.insertCell().append(open);
      for (const value of [item.duty.flow, item.duty.head, item.pump ?
        pumpName(item.pump) + ' / ' + item.pump.rpm + ' rpm' +
          (item.pump.referenceSpeedFromRpm != null ? ' · 待核实转速' : '') +
          (item.pump.flowReview?.outsidePreferred ? ' · 超出首选范围' : '') :
        item.importIssues?.join(' ') || item.error || '待选型'])
        row.insertCell().textContent = value ?? '—';
      if (item.pump?.flowReview?.outsidePreferred) row.cells[3].title = flowWarning(item.pump.flowReview, item.duty.flow);
      const remove = document.createElement('button');
      remove.type = 'button'; remove.textContent = '移除'; remove.disabled = busy;
      remove.onclick = () => { if (active === item.id) active = undefined; items = items.filter(i => i !== item); refresh(); };
      row.insertCell().append(remove);
      return row;
    }));
  }

  async function work(action) {
    if (busy) return;
    busy = true; refresh(); status.textContent = '';
    try { await action(); }
    catch (error) { if (error.name !== 'AbortError') status.textContent = error.message; }
    finally { busy = false; refresh(); }
  }

  $('#batch-add').onclick = () => {
    const entry = readItem();
    if (!entry) return;
    const existing = activeItem();
    if (existing) {
      if (hydraulicDutyKey(existing.duty) !== hydraulicDutyKey(entry.duty)) {
        existing.pump = null;
        existing.confirmed = false;
      }
      updateItem(existing, entry);
    }
    else if (items.length < 30) items.push({ ...entry, id: Math.random().toString(36).slice(2) });
    active = undefined;
    refresh();
  };
  confirm.onclick = () => {
    const item = activeItem();
    const preview = readSelection();
    if (busy || !item || !preview) return;
    const entry = readItem();
    if (!entry || dutyKey(preview.duty) !== dutyKey(entry.duty)) return;
    updateItem(item, { ...entry, pump: preview.pump, confirmed: true });
    refresh();
    status.textContent = '已确认：' + [item.details.tag, pumpName(item.pump)].filter(Boolean).join(' · ');
  };
  $('#batch-import').onclick = () => picker.click();
  picker.onchange = () => {
    const file = picker.files[0];
    picker.value = '';
    if (!file) return;
    work(async () => {
      status.textContent = '正在读取 Excel…';
      const imported = await importFile(file);
      if (items.length + imported.length > 30) throw new Error('批量最多 30 个设备项，请先移除部分设备。');
      items.push(...imported.map(row => ({
        id: Math.random().toString(36).slice(2), sourceRow: row.sourceRow, details: row.details,
        duty: Object.fromEntries(Object.entries(row.duty).filter(([, value]) => value != null)),
        importIssues: row.issues, pump: null
      })));
      const missing = imported.filter(row => row.issues.length).length;
      status.textContent = '已导入 ' + imported.length + ' 项' + (missing ? '；' + missing + ' 项需补充或核对。' : '。');
    });
  };
  $('#batch-new').onclick = () => { active = undefined; refresh(); };
  $('#batch-search').onclick = () => work(async () => {
    for (const [index, item] of items.entries()) {
      status.textContent = '批量选型：' + (index + 1) + ' / ' + items.length;
      if (item.importIssues?.length) continue;
      try {
        const { results, rejection } = await search(item.duty);
        const previous = item.pump ?? item.previousBb3;
        const matched = results.find(pump => samePump(pump, previous));
        item.pump = matched && previous.ratingOverride ? { ...previous, index: matched.index,
          series: matched.series, modelSeries: matched.modelSeries, flowReview: matched.flowReview } :
          matched ?? (item.confirmed ? null : results[0] ?? null);
        delete item.previousBb3;
        const restrictions = [item.duty.size && '型号 ' + item.duty.size, item.duty.stages != null && item.duty.stages + ' 级', item.duty.clearance,
          item.duty.firstStageSuction === 'Double' && '首级双吸'].filter(Boolean).join(' / ');
        item.error = item.pump ? null : flowWarning(rejection, item.duty.flow) ||
          (item.confirmed ? '已确认泵型未匹配，请重新确认。' :
            restrictions ? '无匹配泵型（' + restrictions + '）' : '无匹配泵型');
      } catch (error) {
        if (isConnectionError(error)) throw error;
        item.pump = null;
        item.error = error.message;
      }
    }
    status.textContent = '已完成 ' + items.filter(item => item.pump).length + ' / ' + items.length + ' 项选型。';
  });
  $('#batch-export').onclick = () => work(async () => {
    status.textContent = await exportItems(items);
  });
  exportConfirmed.onclick = () => work(async () => {
    status.textContent = await exportItems(items.filter(isConfirmed), { chooseFolder: true });
  });
  $('#batch-transfer').onclick = () => {
    const selected = items.filter(item => item.pump);
    if (!selected.length || (selected.length !== items.length &&
        !window.confirm('仅将已完成选型的设备提交到 ZTools。继续？'))) return;
    transfer(selected);
  };
  refresh();
  return {
    count: () => items.length,
    preferred(duty) {
      const item = activeItem();
      return item && hydraulicDutyKey(item.duty) === hydraulicDutyKey(duty) ? item.pump ?? item.previousBb3 : null;
    },
    details: () => activeItem()?.details,
    needsReview: () => !!activeItem()?.importIssues?.length,
    refreshConfirmation
  };
}

export { samePump, dutyKey, hydraulicDutyKey };

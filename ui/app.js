/* CSV → JSON 转换器界面。
   界面只做两件事：把草稿（未保存的字段映射）交给本机服务换回结果，再把结果画出来。
   所有读写文件、解析、校验都在服务里；这里只镜像一份校验规则，用来即时标红。 */
(() => {
  'use strict';

  const TYPES = ['string', 'int', 'float', 'bool', 'string[]'];
  const NUMERIC_TYPES = ['int', 'float'];
  const ENCODINGS = [
    { value: 'auto', label: '自动识别' },
    { value: 'utf8', label: 'UTF-8' },
    { value: 'gb18030', label: 'GB18030 / GBK' },
  ];
  const SEPARATORS = ['|', ';', ','];
  const TABLE_MAX_CHARS = 4000000;
  const TABLE_MAX_ROWS = 1000;
  const MINIMUM_PATTERN = /^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/;

  const byId = (id) => document.getElementById(id);
  const els = {
    versionLabel: byId('versionLabel'),
    pathForm: byId('pathForm'),
    pathInput: byId('pathInput'),
    browseButton: byId('browseButton'),
    encodingSelect: byId('encodingSelect'),
    separatorSelect: byId('separatorSelect'),
    exportButton: byId('exportButton'),
    notice: byId('notice'),
    noticeText: byId('noticeText'),
    noticeDismiss: byId('noticeDismiss'),
    workbench: byId('workbench'),
    mapCount: byId('mapCount'),
    dirtyFlag: byId('dirtyFlag'),
    addFieldButton: byId('addFieldButton'),
    importFormatButton: byId('importFormatButton'),
    exportFormatButton: byId('exportFormatButton'),
    map: byId('map'),
    problems: byId('problems'),
    columns: byId('columns'),
    revertButton: byId('revertButton'),
    saveFormatButton: byId('saveFormatButton'),
    splitter: byId('splitter'),
    tabJson: byId('tabJson'),
    tabTable: byId('tabTable'),
    copyButton: byId('copyButton'),
    out: byId('out'),
    statusState: byId('statusState'),
    statusMark: byId('statusMark'),
    statusText: byId('statusText'),
    statusRows: byId('statusRows'),
    statusFields: byId('statusFields'),
    statusIgnored: byId('statusIgnored'),
    statusEncoding: byId('statusEncoding'),
    statusTemp: byId('statusTemp'),
    statusOutput: byId('statusOutput'),
    statusOutputText: byId('statusOutputText'),
    openOutputButton: byId('openOutputButton'),
    statusService: byId('statusService'),
    quitButton: byId('quitButton'),
    drop: byId('drop'),
    picker: byId('picker'),
    pickerTitle: byId('pickerTitle'),
    pickerClose: byId('pickerClose'),
    pickerUp: byId('pickerUp'),
    pickerPath: byId('pickerPath'),
    pickerAll: byId('pickerAll'),
    pickerPlaces: byId('pickerPlaces'),
    pickerList: byId('pickerList'),
    pickerNameField: byId('pickerName'),
    pickerHint: byId('pickerHint'),
    pickerCancel: byId('pickerCancel'),
    pickerOk: byId('pickerOk'),
  };

  const state = {
    token: '',
    version: '',
    configPath: '',
    saved: { fields: [] },
    draft: { fields: [] },
    formatError: null,
    notice: null,
    dismissed: false,
    csv: null,
    headers: [],
    encoding: 'auto',
    separator: '|',
    result: null,
    error: null,
    outputPath: null,
    suggest: { exportPath: null, formatPath: null },
    places: [],
    previewLimit: 160000,
    view: 'json',
    selectedRow: -1,
    live: false,
    offline: false,
    statusOverride: null,
    shownPath: null,
  };

  let convertTimer = 0;
  let convertSeq = 0;
  let statusTimer = 0;
  let probeTimer = 0;
  let dragIndex = -1;

  /* ---------- 小工具 ---------- */

  function el(tag, className, text) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  function formatCount(value) {
    return new Intl.NumberFormat('zh-CN').format(value);
  }

  function formatSize(bytes) {
    if (bytes < 1024) return bytes + ' B';
    if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(1) + ' KB';
    return (bytes / 1024 / 1024).toFixed(1) + ' MB';
  }

  function formatTime(milliseconds) {
    const date = new Date(milliseconds);
    const pad = (value) => String(value).padStart(2, '0');
    return (
      date.getFullYear() + '-' + pad(date.getMonth() + 1) + '-' + pad(date.getDate()) +
      ' ' + pad(date.getHours()) + ':' + pad(date.getMinutes())
    );
  }

  function firstLine(text) {
    const line = String(text || '').split('\n')[0];
    return line.length > 120 ? line.slice(0, 120) + '…' : line;
  }

  function splitPath(path) {
    const text = String(path || '');
    const match = /^(.*[\\/])([^\\/]*)$/.exec(text);
    return match ? { dir: match[1], base: match[2] } : { dir: '', base: text };
  }

  function dirName(path) {
    const parts = splitPath(path);
    return parts.dir || String(path || '');
  }

  function baseName(path) {
    return splitPath(path).base;
  }

  function joinPath(dir, name) {
    if (!dir) return name;
    if (/[\\/]$/.test(dir)) return dir + name;
    return dir + (dir.indexOf('\\') >= 0 ? '\\' : '/') + name;
  }

  function store(key, value) {
    try {
      window.localStorage.setItem(key, value);
    } catch (error) {
      // 无痕模式等场景下存不了，忽略。
    }
  }

  function restore(key) {
    try {
      return window.localStorage.getItem(key);
    } catch (error) {
      return null;
    }
  }

  /* ---------- 与本机服务通信 ---------- */

  function readToken() {
    const url = new URL(window.location.href);
    const fromUrl = url.searchParams.get('t');

    if (!fromUrl) {
      try {
        return window.sessionStorage.getItem('csv2json.token') || '';
      } catch (error) {
        return '';
      }
    }

    let stored = false;
    try {
      window.sessionStorage.setItem('csv2json.token', fromUrl);
      stored = true;
    } catch (error) {
      stored = false;
    }

    if (stored) {
      // 令牌只留在会话存储里，不留在地址栏。
      url.searchParams.delete('t');
      window.history.replaceState(null, '', url.pathname + url.search + url.hash);
    }

    return fromUrl;
  }

  async function request(method, path, options) {
    const settings = options || {};
    const headers = { 'X-Csv-Token': state.token };
    let body;

    if (settings.json !== undefined) {
      headers['Content-Type'] = 'application/json';
      body = JSON.stringify(settings.json);
    } else if (settings.body !== undefined) {
      body = settings.body;
    }

    let response;
    try {
      response = await fetch(path, { method, headers, body });
    } catch (error) {
      markOffline();
      throw new Error('连不上本机服务，程序可能已经退出。');
    }

    let data = null;
    try {
      data = await response.json();
    } catch (error) {
      data = null;
    }

    if (!response.ok) {
      throw new Error((data && data.error) || '请求失败（' + response.status + '）。');
    }

    if (data === null) {
      throw new Error('服务返回了无法解析的内容。');
    }

    if (data.ok === false) {
      throw new Error(data.error || '请求失败。');
    }

    return data;
  }

  function markOffline() {
    if (state.offline) return;
    state.offline = true;
    state.live = false;
    state.result = null;
    renderAll();
  }

  function connectLive() {
    let source;
    try {
      source = new EventSource('/api/live?t=' + encodeURIComponent(state.token));
    } catch (error) {
      return;
    }

    source.addEventListener('hello', () => {
      state.live = true;
      renderStatus();
    });

    source.addEventListener('error', () => {
      state.live = false;
      renderStatus();
      window.clearTimeout(probeTimer);
      probeTimer = window.setTimeout(() => {
        request('GET', '/api/state').catch(() => {});
      }, 900);
    });
  }

  /* ---------- 草稿模型 ---------- */

  function newField(source, target, type) {
    return {
      source: source || '',
      target: target || '',
      type: type || 'string',
      required: false,
      unique: false,
      minimumText: '',
    };
  }

  function fromWire(format) {
    const fields = (format && format.fields) || [];
    return fields.map((field) => ({
      source: field.source || '',
      target: field.target || '',
      type: TYPES.indexOf(field.type) >= 0 ? field.type : 'string',
      required: !!field.required,
      unique: !!field.unique,
      minimumText: field.hasMinimum ? String(field.minimum) : '',
    }));
  }

  function parseMinimum(text) {
    if (!MINIMUM_PATTERN.test(text)) return null;
    const value = Number(text);
    return Number.isFinite(value) ? value : null;
  }

  function toWire(fields) {
    return {
      version: 1,
      fields: fields.map((field) => {
        const text = (field.minimumText || '').trim();
        const hasMinimum = text.length > 0;
        const parsed = hasMinimum ? parseMinimum(text) : 0;
        return {
          source: field.source,
          target: field.target,
          type: field.type,
          required: !!field.required,
          unique: !!field.unique,
          hasMinimum: hasMinimum,
          minimum: parsed === null ? 0 : parsed,
        };
      }),
    };
  }

  function cloneFields(fields) {
    return fields.map((field) => Object.assign({}, field));
  }

  function signature(fields) {
    return JSON.stringify(fields.map((field) => [
      field.source, field.target, field.type, field.required, field.unique, field.minimumText,
    ]));
  }

  function isDirty() {
    return signature(state.draft.fields) !== signature(state.saved.fields);
  }

  function validateFields(fields) {
    const messages = [];
    const rowErrors = new Map();

    if (fields.length === 0) {
      messages.push('至少需要配置一个输出字段。');
      return { ok: false, messages, rowErrors };
    }

    const seen = new Map();

    fields.forEach((field, index) => {
      const number = index + 1;
      const errors = {};
      const source = field.source.trim();
      const target = field.target.trim();

      if (!source) {
        errors.source = true;
        errors.message = '第 ' + number + ' 个字段：CSV 列名不能为空。';
      }

      if (!target) {
        errors.target = true;
        errors.message = errors.message || '第 ' + number + ' 个字段：JSON 字段名不能为空。';
      } else if (/[\r\n\t]/.test(target)) {
        errors.target = true;
        errors.message = errors.message || '第 ' + number + ' 个字段：JSON 字段名不能包含换行或制表符。';
      } else {
        const key = target.toLowerCase();
        if (seen.has(key)) {
          errors.target = true;
          errors.message = errors.message || 'JSON 字段名重复：' + target;
        } else {
          seen.set(key, index);
        }
      }

      if (TYPES.indexOf(field.type) < 0) {
        errors.type = true;
        errors.message = errors.message || '第 ' + number + ' 个字段：未知类型。';
      }

      const minimumText = (field.minimumText || '').trim();
      if (minimumText) {
        if (NUMERIC_TYPES.indexOf(field.type) < 0) {
          errors.minimum = true;
          errors.message = errors.message || '第 ' + number + ' 个字段：只有 int 或 float 类型可以设置最小值。';
        } else if (parseMinimum(minimumText) === null) {
          errors.minimum = true;
          errors.message = errors.message || '第 ' + number + ' 个字段：最小值不是有效数字：“' + minimumText + '”。';
        }
      }

      if (errors.message) {
        rowErrors.set(index, errors);
        messages.push(errors.message);
      }
    });

    return { ok: messages.length === 0, messages, rowErrors };
  }

  function isMissingSource(field) {
    const source = field.source.trim().toLowerCase();
    if (!source || !state.csv || state.headers.length === 0) return false;
    return !state.headers.some((name) => name.trim().toLowerCase() === source);
  }

  function uniqueTarget(base) {
    const used = new Set(
      state.draft.fields.map((field) => field.target.trim().toLowerCase()).filter(Boolean)
    );

    if (!used.has(base.toLowerCase())) return base;

    for (let i = 2; i < 10000; i += 1) {
      const candidate = base + '_' + i;
      if (!used.has(candidate.toLowerCase())) return candidate;
    }

    return base + '_new';
  }

  /* ---------- 状态 ---------- */

  function applySnapshot(snapshot) {
    state.version = snapshot.version || state.version;
    state.configPath = snapshot.configPath || state.configPath;
    els.saveFormatButton.title = state.configPath ? '写入 ' + state.configPath : '';
    state.saved.fields = fromWire(snapshot.format);
    state.formatError = snapshot.formatError || null;
    state.notice = snapshot.notice || null;
    state.csv = snapshot.csv || null;
    state.encoding = snapshot.encoding || state.encoding;
    state.separator = snapshot.separator || state.separator;
    state.outputPath = snapshot.outputPath || null;
    state.places = snapshot.places || [];
    state.previewLimit = snapshot.previewLimit || state.previewLimit;
    state.suggest.exportPath = snapshot.exportPath || null;
    state.suggest.formatPath = snapshot.formatPath || null;
  }

  function setStatus(text, kind, sticky) {
    state.statusOverride = { text, kind: kind || 'idle' };
    window.clearTimeout(statusTimer);

    if (!sticky) {
      statusTimer = window.setTimeout(clearStatus, 3200);
    }

    renderStatus();
    flashStatus();
  }

  function clearStatus() {
    window.clearTimeout(statusTimer);
    if (!state.statusOverride) return;
    state.statusOverride = null;
    renderStatus();
  }

  function flashStatus() {
    els.statusState.classList.remove('is-flash');
    void els.statusState.offsetWidth;
    els.statusState.classList.add('is-flash');
  }

  function deriveStatus() {
    if (state.offline) return { text: '程序已退出，重新启动即可继续', kind: 'bad' };
    if (state.error) return { text: '转换失败：' + firstLine(state.error), kind: 'bad' };
    if (state.draft.fields.length === 0) return { text: '尚未配置输出格式', kind: 'idle' };
    if (!state.csv) return { text: '请选择一个 CSV 文件', kind: 'idle' };
    if (state.result) return { text: '转换成功，可以导出', kind: 'ok' };
    return { text: '正在转换…', kind: 'idle' };
  }

  /* ---------- 转换 ---------- */

  async function loadHeaders() {
    state.headers = [];
    if (!state.csv) return;

    try {
      const data = await request('POST', '/api/csv/headers', { json: { encoding: state.encoding } });
      state.headers = (data.headers || []).filter((name) => name && name.trim());
    } catch (error) {
      state.headers = [];
    }
  }

  function scheduleConvert(delay) {
    window.clearTimeout(convertTimer);
    convertTimer = window.setTimeout(runConvert, delay === undefined ? 140 : delay);
  }

  async function runConvert() {
    window.clearTimeout(convertTimer);
    const seq = ++convertSeq;
    const fields = state.draft.fields;

    if (!state.csv || fields.length === 0) {
      state.result = null;
      state.error = null;
      renderOut();
      renderStatus();
      renderMasthead();
      return;
    }

    const check = validateFields(fields);
    if (!check.ok) {
      state.result = null;
      state.error = '字段映射有误：' + check.messages[0];
      renderOut();
      renderStatus();
      renderMasthead();
      return;
    }

    try {
      const data = await request('POST', '/api/convert', {
        json: { format: toWire(fields), encoding: state.encoding, separator: state.separator },
      });
      if (seq !== convertSeq) return;
      state.result = data;
      state.error = null;
    } catch (error) {
      if (seq !== convertSeq) return;
      state.result = null;
      state.error = error.message;
    }

    renderOut();
    renderStatus();
    renderMasthead();
  }

  /* ---------- 画界面 ---------- */

  function renderAll() {
    renderMasthead();
    renderMap();
    renderOut();
    renderStatus();
    renderNotice();
  }

  function renderMasthead() {
    els.versionLabel.textContent = state.version ? 'v' + state.version : '';

    const path = state.csv ? state.csv.path : '';
    if (state.shownPath !== path) {
      state.shownPath = path;
      els.pathInput.value = path;
      els.pathInput.title = path;
    }

    els.encodingSelect.value = state.encoding;
    els.separatorSelect.value = state.separator;
    els.exportButton.disabled = !state.result || state.offline;
    els.copyButton.disabled = !state.result || state.offline;
    document.title = state.csv
      ? state.csv.name + ' · CSV → JSON 转换器'
      : 'CSV → JSON 转换器';
  }

  function renderMap() {
    const map = els.map;
    map.textContent = '';

    const fields = state.draft.fields;

    if (fields.length === 0) {
      const empty = el('div', 'map-empty');
      empty.appendChild(el('strong', '', '还没有字段'));
      empty.appendChild(document.createTextNode(
        '点右上角的“添加字段”手动添加；载入 CSV 之后，也可以直接点下方的列名。'
      ));
      map.appendChild(empty);
    } else {
      map.appendChild(buildMapHead());
      fields.forEach((field, index) => map.appendChild(buildMapRow(field, index)));
    }

    updateMapDecorations();
  }

  function buildMapHead() {
    const head = el('div', 'map-head');
    const labels = ['#', 'CSV 列', '', 'JSON 字段', '类型', '必填', '唯一', '最小值', ''];

    labels.forEach((label, index) => {
      head.appendChild(el('span', index === 5 || index === 6 ? 'is-center' : '', label));
    });

    return head;
  }

  function buildMapRow(field, index) {
    const row = el('div', 'map-row');
    row.dataset.index = String(index);

    const handle = el('span', 'map-index', String(index + 1));
    handle.title = '拖动调整顺序，或按 Alt+↑/↓';
    handle.draggable = true;
    handle.addEventListener('dragstart', (event) => {
      dragIndex = index;
      event.dataTransfer.effectAllowed = 'move';
      event.dataTransfer.setData('text/plain', String(index));
    });
    handle.addEventListener('dragend', () => {
      dragIndex = -1;
      clearDropMarks();
    });
    row.appendChild(handle);

    const source = el('input', 'field field-source');
    source.type = 'text';
    source.value = field.source;
    source.spellcheck = false;
    source.setAttribute('aria-label', '第 ' + (index + 1) + ' 个字段的 CSV 列名');
    source.addEventListener('input', () => {
      field.source = source.value;
      onDraftEdited();
    });
    row.appendChild(source);

    const wire = el('span', 'wire');
    wire.setAttribute('aria-hidden', 'true');
    wire.appendChild(el('i', 'wire-end'));
    wire.appendChild(el('i', 'wire-line'));
    wire.appendChild(el('i', 'wire-end'));
    row.appendChild(wire);

    const target = el('input', 'field field-target');
    target.type = 'text';
    target.value = field.target;
    target.spellcheck = false;
    target.setAttribute('aria-label', '第 ' + (index + 1) + ' 个字段的 JSON 字段名');
    target.addEventListener('input', () => {
      field.target = target.value;
      onDraftEdited();
    });
    row.appendChild(target);

    const type = el('select', 'field field-type');
    TYPES.forEach((name) => {
      const option = el('option', '', name);
      option.value = name;
      type.appendChild(option);
    });
    type.value = field.type;
    type.setAttribute('aria-label', '第 ' + (index + 1) + ' 个字段的类型');
    type.addEventListener('change', () => {
      field.type = type.value;
      onDraftEdited();
    });
    row.appendChild(type);

    row.appendChild(buildCheck('必填', field.required, index, (value) => {
      field.required = value;
      onDraftEdited();
    }));

    row.appendChild(buildCheck('唯一', field.unique, index, (value) => {
      field.unique = value;
      onDraftEdited();
    }));

    const minimum = el('input', 'field field-min');
    minimum.type = 'text';
    minimum.inputMode = 'decimal';
    minimum.value = field.minimumText;
    minimum.spellcheck = false;
    minimum.setAttribute('aria-label', '第 ' + (index + 1) + ' 个字段的最小值');
    minimum.addEventListener('input', () => {
      field.minimumText = minimum.value;
      onDraftEdited();
    });
    row.appendChild(minimum);

    const remove = el('button', 'row-delete', '×');
    remove.type = 'button';
    remove.title = '删除这个字段';
    remove.setAttribute('aria-label', '删除第 ' + (index + 1) + ' 个字段');
    remove.addEventListener('click', () => removeRow(index));
    row.appendChild(remove);

    row.addEventListener('dragover', (event) => {
      if (dragIndex < 0 || dragIndex === index) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'move';
      const box = row.getBoundingClientRect();
      const after = event.clientY > box.top + box.height / 2;
      row.classList.toggle('is-drop-before', !after);
      row.classList.toggle('is-drop-after', after);
    });
    row.addEventListener('dragleave', () => {
      row.classList.remove('is-drop-before', 'is-drop-after');
    });
    row.addEventListener('drop', (event) => {
      event.preventDefault();
      const box = row.getBoundingClientRect();
      const after = event.clientY > box.top + box.height / 2;
      const from = dragIndex;
      clearDropMarks();
      dragIndex = -1;
      if (from < 0) return;
      moveRowTo(from, after ? index + 1 : index);
    });

    return row;
  }

  function buildCheck(label, checked, index, onChange) {
    const cell = el('span', 'check-cell');
    const box = el('input', 'check');
    box.type = 'checkbox';
    box.checked = checked;
    box.setAttribute('aria-label', '第 ' + (index + 1) + ' 个字段' + label);
    box.addEventListener('change', () => onChange(box.checked));
    cell.appendChild(box);
    return cell;
  }

  function clearDropMarks() {
    els.map.querySelectorAll('.map-row').forEach((row) => {
      row.classList.remove('is-drop-before', 'is-drop-after');
    });
  }

  function updateMapDecorations() {
    const fields = state.draft.fields;
    const check = validateFields(fields);
    const rows = els.map.querySelectorAll('.map-row');

    rows.forEach((row, index) => {
      const field = fields[index];
      if (!field) return;

      const errors = check.rowErrors.get(index) || {};
      const missing = isMissingSource(field);

      row.classList.toggle('is-missing', missing);
      row.classList.toggle('is-selected', index === state.selectedRow);

      const source = row.querySelector('.field-source');
      source.classList.toggle('is-bad', !!errors.source);
      source.title = errors.message || (missing ? 'CSV 里没有这一列' : '');

      row.querySelector('.field-target').classList.toggle('is-bad', !!errors.target);
      row.querySelector('.field-type').classList.toggle('is-bad', !!errors.type);

      const minimum = row.querySelector('.field-min');
      minimum.classList.toggle('is-bad', !!errors.minimum);
      minimum.disabled = NUMERIC_TYPES.indexOf(field.type) < 0;
    });

    const showProblems = fields.length > 0 && !check.ok;
    els.problems.hidden = !showProblems;
    els.problems.textContent = showProblems
      ? check.messages[0] + (check.messages.length > 1 ? '（还有 ' + (check.messages.length - 1) + ' 处）' : '')
      : '';

    const dirty = isDirty();
    els.dirtyFlag.hidden = !dirty;
    els.revertButton.disabled = !dirty || state.offline;
    els.saveFormatButton.disabled = !dirty || !check.ok || state.offline;
    els.exportFormatButton.disabled = !check.ok || fields.length === 0 || state.offline;
    els.mapCount.textContent = fields.length ? fields.length + ' 个字段' : '';

    renderColumns();
  }

  function renderColumns() {
    const host = els.columns;
    host.textContent = '';

    if (!state.csv) {
      host.appendChild(el('span', 'columns-label', '载入 CSV 后，这里会列出可以直接添加的列。'));
      return;
    }

    if (state.headers.length === 0) {
      host.appendChild(el('span', 'columns-label', '没有读到 CSV 表头。'));
      return;
    }

    const used = new Set(
      state.draft.fields.map((field) => field.source.trim().toLowerCase()).filter(Boolean)
    );

    const unused = state.headers.filter((name) => !used.has(name.trim().toLowerCase()));
    const mapped = state.headers.length - unused.length;

    if (unused.length === 0) {
      host.appendChild(el('span', 'columns-label', 'CSV 的 ' + state.headers.length + ' 列都已经映射。'));
      return;
    }

    host.appendChild(el('span', 'columns-label', '还没用到的列'));

    unused.forEach((name) => {
      const chip = el('button', 'chip', name);
      chip.type = 'button';
      chip.title = '点击添加为字段';
      chip.addEventListener('click', () => addFieldFromColumn(name));
      host.appendChild(chip);
    });

    if (mapped > 0) {
      host.appendChild(el('span', 'columns-label', '已映射 ' + mapped + ' 列'));
    }
  }

  function renderOut() {
    const out = els.out;
    out.textContent = '';

    if (state.result && state.view === 'table') {
      renderTable(out);
      return;
    }

    if (state.result) {
      renderCode(out, state.result.json);
      return;
    }

    const box = el('div', 'empty');

    if (state.error) {
      box.classList.add('is-error');
      box.appendChild(el('p', 'empty-title', '转换失败'));
      box.appendChild(el('p', 'empty-text', state.error));
    } else if (state.draft.fields.length === 0) {
      box.appendChild(el('p', 'empty-title', '先配置输出格式'));
      box.appendChild(el('p', 'empty-text',
        '在“字段映射”里添加字段，或载入 CSV 后从下方的列名里点选。配置好之后，这里会实时显示转换结果。'));
    } else if (!state.csv) {
      box.appendChild(el('p', 'empty-title', '还没有选择 CSV'));
      box.appendChild(el('p', 'empty-text',
        '在上面的路径栏输入完整路径后回车，点“浏览…”，或者把文件拖进窗口。'));
    } else {
      box.appendChild(el('p', 'empty-title', '正在转换…'));
    }

    out.appendChild(box);
  }

  const TOKEN_PATTERN = /("(?:[^"\\]|\\.)*")(\s*:)?|(-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)|\b(true|false|null)\b|([{}\[\],:])/g;

  function escapeHtml(text) {
    return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  }

  function highlight(text) {
    let html = '';
    let last = 0;
    TOKEN_PATTERN.lastIndex = 0;

    let match = TOKEN_PATTERN.exec(text);
    while (match !== null) {
      if (match.index > last) html += escapeHtml(text.slice(last, match.index));

      if (match[1] !== undefined) {
        if (match[2] !== undefined) {
          html += '<span class="t-key">' + escapeHtml(match[1]) + '</span>' + escapeHtml(match[2]);
        } else {
          html += '<span class="t-str">' + escapeHtml(match[1]) + '</span>';
        }
      } else if (match[3] !== undefined) {
        html += '<span class="t-num">' + match[3] + '</span>';
      } else if (match[4] !== undefined) {
        html += '<span class="t-lit">' + match[4] + '</span>';
      } else if (match[5] !== undefined) {
        html += '<span class="t-pun">' + match[5] + '</span>';
      }

      last = match.index + match[0].length;
      match = TOKEN_PATTERN.exec(text);
    }

    if (last < text.length) html += escapeHtml(text.slice(last));
    return html;
  }

  function renderCode(out, json) {
    const limit = state.previewLimit;
    let text = json;
    let truncated = false;

    if (json.length > limit) {
      text = json.slice(0, limit);
      truncated = true;
    }

    if (text.endsWith('\n')) text = text.slice(0, -1);

    const lines = text.split('\n');
    const gutter = el('pre', 'code-gutter');
    gutter.setAttribute('aria-hidden', 'true');
    gutter.textContent = lines.map((unused, index) => index + 1).join('\n');

    const body = el('pre', 'code-body');
    const code = el('code');
    code.innerHTML = highlight(text);
    body.appendChild(code);

    const wrap = el('div', 'code');
    wrap.appendChild(gutter);
    wrap.appendChild(body);
    out.appendChild(wrap);

    if (truncated) {
      out.appendChild(el('p', 'truncate-note',
        '预览只显示前 ' + formatCount(limit) + ' 个字符，完整内容共 ' +
        formatCount(json.length) + ' 个字符。导出和复制不受影响。'));
    }
  }

  function tableColumns(records) {
    const fromDraft = state.draft.fields
      .map((field) => ({ name: field.target.trim(), type: field.type }))
      .filter((column) => column.name);

    if (fromDraft.length) return fromDraft;

    const names = [];
    records.slice(0, 20).forEach((record) => {
      if (!record || typeof record !== 'object') return;
      Object.keys(record).forEach((key) => {
        if (names.indexOf(key) < 0) names.push(key);
      });
    });

    return names.map((name) => ({ name, type: '' }));
  }

  function tableCell(value) {
    if (value === undefined || value === null) return el('td', 'is-empty');

    if (typeof value === 'number') return el('td', 'is-num', String(value));
    if (typeof value === 'boolean') return el('td', 'is-bool', value ? 'true' : 'false');

    if (Array.isArray(value)) {
      const cell = el('td');
      if (value.length === 0) cell.className = 'is-empty';
      value.forEach((item) => cell.appendChild(el('span', 'cell-chip', String(item))));
      return cell;
    }

    const text = String(value);
    return el('td', text === '' ? 'is-empty' : '', text);
  }

  function renderTable(out) {
    const json = state.result.json;

    if (json.length > TABLE_MAX_CHARS) {
      const box = el('div', 'empty');
      box.appendChild(el('p', 'empty-title', '表格视图打不开这么大的数据'));
      box.appendChild(el('p', 'empty-text', '这份输出超过 400 万字符。切回 JSON 视图，或导出后用别的工具查看。'));
      out.appendChild(box);
      return;
    }

    let records;
    try {
      records = JSON.parse(json);
    } catch (error) {
      const box = el('div', 'empty');
      box.appendChild(el('p', 'empty-title', '表格视图需要标准 JSON'));
      box.appendChild(el('p', 'empty-text', '当前输出无法解析，请切回 JSON 视图。'));
      out.appendChild(box);
      return;
    }

    if (!Array.isArray(records)) records = [records];

    const columns = tableColumns(records);
    const table = el('table', 'table');

    const head = el('thead');
    const headRow = el('tr');
    columns.forEach((column) => {
      const cell = el('th');
      cell.appendChild(document.createTextNode(column.name));
      if (column.type) cell.appendChild(el('small', '', column.type));
      headRow.appendChild(cell);
    });
    head.appendChild(headRow);
    table.appendChild(head);

    const body = el('tbody');
    const shown = records.slice(0, TABLE_MAX_ROWS);
    shown.forEach((record) => {
      const row = el('tr');
      columns.forEach((column) => {
        row.appendChild(tableCell(record && typeof record === 'object' ? record[column.name] : undefined));
      });
      body.appendChild(row);
    });
    table.appendChild(body);
    out.appendChild(table);

    if (records.length > shown.length) {
      out.appendChild(el('p', 'table-note',
        '只显示前 ' + formatCount(shown.length) + ' 行，共 ' + formatCount(records.length) + ' 行。'));
    }
  }

  function setCell(node, text) {
    node.hidden = !text;
    node.textContent = text;
  }

  function renderStatus() {
    const status = state.statusOverride || deriveStatus();
    els.statusText.textContent = status.text;
    els.statusMark.className = 'status-mark' + (status.kind === 'idle' ? '' : ' is-' + status.kind);

    const result = state.result;
    setCell(els.statusRows, result ? formatCount(result.rowCount) + ' 行' : '');
    setCell(els.statusFields, result ? result.columnCount + ' 个字段' : '');
    setCell(els.statusIgnored, result && result.ignoredColumnCount > 0 ? '忽略 ' + result.ignoredColumnCount + ' 列' : '');
    setCell(els.statusEncoding, result ? result.encodingName : '');

    els.statusTemp.hidden = !(state.csv && state.csv.temporary);
    els.statusOutput.hidden = !state.outputPath;
    els.statusOutputText.textContent = state.outputPath ? '已导出 ' + baseName(state.outputPath) : '';

    els.statusService.textContent = state.offline
      ? '服务已停止'
      : (state.live ? '本机服务' : '正在连接服务…');
    els.quitButton.disabled = state.offline;
  }

  function renderNotice() {
    const parts = [];

    if (state.offline) {
      parts.push('程序已经退出。重新双击桌面上的“CSV → JSON 转换器”就能继续。');
    } else if (!state.dismissed) {
      if (state.formatError) {
        parts.push('读取 format.json 失败，当前未配置输出格式。\n' + state.formatError);
      }
      if (state.notice) parts.push(state.notice);
    }

    els.notice.hidden = parts.length === 0;
    els.noticeText.textContent = parts.join('\n\n');
    els.noticeDismiss.hidden = state.offline;
  }

  /* ---------- 字段行操作 ---------- */

  function onDraftEdited() {
    clearStatus();
    updateMapDecorations();
    scheduleConvert();
  }

  function focusRow(index, selector) {
    const row = els.map.querySelector('.map-row[data-index="' + index + '"]');
    if (!row) return;
    const field = row.querySelector(selector || '.field-source');
    if (!field) return;
    field.focus();
    if (field.select) field.select();
  }

  function addField() {
    const fields = state.draft.fields;
    fields.push(newField());
    state.selectedRow = fields.length - 1;
    renderMap();
    onDraftEdited();
    focusRow(state.selectedRow);
  }

  function addFieldFromColumn(name) {
    const fields = state.draft.fields;
    const trimmed = name.trim();
    fields.push(newField(trimmed, uniqueTarget(trimmed), 'string'));
    state.selectedRow = fields.length - 1;
    renderMap();
    onDraftEdited();
    focusRow(state.selectedRow, '.field-target');
  }

  function removeRow(index) {
    state.draft.fields.splice(index, 1);
    state.selectedRow = Math.min(index, state.draft.fields.length - 1);
    renderMap();
    onDraftEdited();
  }

  function moveRow(from, delta) {
    const fields = state.draft.fields;
    const to = from + delta;
    if (from < 0 || from >= fields.length || to < 0 || to >= fields.length) return;

    const moved = fields.splice(from, 1)[0];
    fields.splice(to, 0, moved);
    state.selectedRow = to;
    renderMap();
    onDraftEdited();
    focusRow(to);
  }

  function moveRowTo(from, insertAt) {
    const fields = state.draft.fields;
    if (from < 0 || from >= fields.length) return;

    let to = insertAt > from ? insertAt - 1 : insertAt;
    to = Math.max(0, Math.min(fields.length - 1, to));
    if (to === from) return;

    const moved = fields.splice(from, 1)[0];
    fields.splice(to, 0, moved);
    state.selectedRow = to;
    renderMap();
    onDraftEdited();
    focusRow(to);
  }

  /* ---------- 动作 ---------- */

  async function openCsvPath(path) {
    if (!path || !path.trim()) {
      setStatus('请输入 CSV 文件的完整路径。', 'warn', true);
      els.pathInput.focus();
      return;
    }

    clearStatus();

    try {
      const snapshot = await request('POST', '/api/csv/open', { json: { path } });
      applySnapshot(snapshot);
      renderAll();
      await loadHeaders();
      updateMapDecorations();
      runConvert();
      setStatus('已载入 ' + state.csv.name, 'ok');
    } catch (error) {
      setStatus(error.message, 'bad', true);
    }
  }

  async function uploadCsv(file) {
    clearStatus();
    setStatus('正在载入 ' + file.name + '…', 'idle', true);

    try {
      const snapshot = await request(
        'POST',
        '/api/csv/upload?name=' + encodeURIComponent(file.name),
        { body: file }
      );
      applySnapshot(snapshot);
      renderAll();
      await loadHeaders();
      updateMapDecorations();
      runConvert();
      setStatus('已载入 ' + file.name, 'ok');
    } catch (error) {
      setStatus(error.message, 'bad', true);
    }
  }

  async function saveFormat() {
    const check = validateFields(state.draft.fields);
    if (!check.ok) {
      setStatus('字段映射有误：' + check.messages[0], 'bad', true);
      return;
    }

    clearStatus();

    try {
      const data = await request('POST', '/api/format/save', {
        json: { format: toWire(state.draft.fields) },
      });
      applySnapshot(data.state);
      state.draft.fields = cloneFields(state.saved.fields);
      state.selectedRow = -1;
      renderAll();
      runConvert();

      if (data.warning) setStatus(data.warning, 'bad', true);
      else setStatus('格式已保存到 format.json', 'ok');
    } catch (error) {
      setStatus(error.message, 'bad', true);
    }
  }

  function revertFormat() {
    state.draft.fields = cloneFields(state.saved.fields);
    state.selectedRow = -1;
    clearStatus();
    renderMap();
    renderOut();
    runConvert();
    setStatus('已放弃未保存的修改', 'warn');
  }

  function importFormat() {
    openPicker({
      mode: 'open',
      title: '导入格式',
      extensions: ['json'],
      confirmLabel: '导入',
      defaultPath: state.suggest.formatPath,
      onConfirm: async (path) => {
        clearStatus();
        try {
          const data = await request('POST', '/api/format/import', { json: { path } });
          state.draft.fields = fromWire(data.format);
          state.selectedRow = -1;
          renderMap();
          runConvert();
          setStatus('已导入 ' + baseName(path) + '，点“保存格式”才会写入 format.json', 'ok');
        } catch (error) {
          setStatus(error.message, 'bad', true);
        }
      },
    });
  }

  function exportFormat() {
    const check = validateFields(state.draft.fields);
    if (!check.ok) {
      setStatus('字段映射有误：' + check.messages[0], 'bad', true);
      return;
    }

    openPicker({
      mode: 'save',
      title: '导出格式',
      extensions: ['json'],
      confirmLabel: '保存',
      defaultPath: state.suggest.formatPath,
      onConfirm: async (path) => {
        clearStatus();
        try {
          const data = await request('POST', '/api/format/export', {
            json: { path, format: toWire(state.draft.fields) },
          });
          setStatus('格式已导出到 ' + baseName(data.path || path), 'ok');
        } catch (error) {
          setStatus(error.message, 'bad', true);
        }
      },
    });
  }

  function exportJson() {
    if (!state.result) return;

    openPicker({
      mode: 'save',
      title: '导出 JSON',
      extensions: ['json'],
      confirmLabel: '保存',
      defaultPath: state.suggest.exportPath,
      onConfirm: async (path) => {
        clearStatus();
        try {
          const data = await request('POST', '/api/export', {
            json: {
              path,
              format: toWire(state.draft.fields),
              encoding: state.encoding,
              separator: state.separator,
            },
          });
          state.outputPath = data.path || path;
          renderStatus();
          setStatus('已导出 ' + formatCount(data.rowCount) + ' 条记录', 'ok');
        } catch (error) {
          setStatus(error.message, 'bad', true);
        }
      },
    });
  }

  async function openOutput() {
    clearStatus();
    try {
      await request('POST', '/api/output/open', { json: {} });
    } catch (error) {
      try {
        applySnapshot(await request('GET', '/api/state'));
      } catch (ignored) {
        // 服务已经不在了。
      }
      renderStatus();
      setStatus(error.message, 'bad', true);
    }
  }

  async function copyJson() {
    if (!state.result) return;
    const text = state.result.json;
    const message = '已复制完整 JSON（' + formatCount(text.length) + ' 个字符）';

    try {
      await navigator.clipboard.writeText(text);
      setStatus(message, 'ok');
    } catch (error) {
      if (legacyCopy(text)) setStatus(message, 'ok');
      else setStatus('浏览器不允许写入剪贴板，请改用“导出 JSON”。', 'bad', true);
    }
  }

  function legacyCopy(text) {
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();

    let copied = false;
    try {
      copied = document.execCommand('copy');
    } catch (error) {
      copied = false;
    }

    area.remove();
    return copied;
  }

  function setView(view) {
    state.view = view;
    els.tabJson.setAttribute('aria-selected', String(view === 'json'));
    els.tabTable.setAttribute('aria-selected', String(view === 'table'));
    els.out.setAttribute('aria-labelledby', view === 'json' ? 'tabJson' : 'tabTable');
    renderOut();
  }

  /* ---------- 文件选择器 ---------- */

  const picker = {
    open: false,
    options: null,
    dir: '',
    parent: null,
    entries: [],
    selected: -1,
    showAll: false,
    overwriteArmed: false,
    returnFocus: null,
  };

  function openPicker(options) {
    picker.options = options;
    picker.open = true;
    picker.showAll = false;
    picker.selected = -1;
    picker.overwriteArmed = false;
    picker.returnFocus = document.activeElement;

    els.pickerTitle.textContent = options.title;
    els.pickerOk.textContent = options.confirmLabel || '打开';
    els.pickerNameField.hidden = options.mode !== 'save';
    els.pickerNameField.value = options.mode === 'save' ? baseName(options.defaultPath || '') : '';
    els.pickerAll.checked = false;
    setPickerHint('');
    els.picker.hidden = false;

    const start = dirName(options.defaultPath || '') ||
      (state.places[0] ? state.places[0].path : '');

    loadDirectory(start).then(() => {
      els.pickerPath.focus();
      els.pickerPath.select();

      if (options.mode === 'save') {
        const name = els.pickerNameField.value.trim();
        if (name) setPickerHint(joinPath(picker.dir, name));
      }
    });
  }

  function closePicker() {
    if (!picker.open) return;
    picker.open = false;
    els.picker.hidden = true;

    const focus = picker.returnFocus;
    picker.returnFocus = null;
    if (focus && focus.focus) focus.focus();
  }

  function setPickerHint(text, bad) {
    els.pickerHint.textContent = text || '';
    els.pickerHint.title = text || '';
    els.pickerHint.classList.toggle('is-bad', !!bad);
  }

  async function loadDirectory(path) {
    els.pickerList.textContent = '';
    els.pickerList.appendChild(el('div', 'picker-empty', '读取中…'));

    const extensions = (picker.options.extensions || []).join(',');
    const query = '/api/fs/list?path=' + encodeURIComponent(path) +
      '&all=' + (picker.showAll ? '1' : '0') +
      '&ext=' + encodeURIComponent(extensions);

    try {
      const data = await request('GET', query);
      picker.dir = data.path;
      picker.parent = data.parent || null;
      picker.entries = data.entries || [];
      picker.selected = -1;
      els.pickerPath.value = data.path;
      els.pickerUp.disabled = !data.parent;
      renderPickerList();
      renderPickerPlaces();
      setPickerHint(data.truncated ? '这个文件夹内容太多，只显示前 2000 项。' : '');
      return true;
    } catch (error) {
      picker.entries = [];
      picker.selected = -1;
      renderPickerList(error.message);
      return false;
    }
  }

  function renderPickerList(error) {
    const list = els.pickerList;
    list.textContent = '';

    if (error) {
      list.appendChild(el('div', 'picker-empty', error));
      return;
    }

    if (picker.entries.length === 0) {
      list.appendChild(el('div', 'picker-empty', picker.showAll
        ? '这个文件夹是空的。'
        : '这里没有可用的文件。勾选“所有文件”可以显示全部。'));
      return;
    }

    picker.entries.forEach((entry, index) => {
      const row = el('div', 'picker-row' + (entry.kind === 'dir' ? ' is-dir' : ''));
      row.setAttribute('role', 'option');
      row.setAttribute('aria-selected', 'false');
      row.appendChild(el('span', 'picker-mark'));
      row.appendChild(el('span', 'picker-name', entry.name));
      row.appendChild(el('span', 'picker-size', entry.kind === 'dir' ? '' : formatSize(entry.size)));
      row.appendChild(el('span', 'picker-date', formatTime(entry.modified)));
      row.addEventListener('click', () => {
        selectEntry(index);
        list.focus();
      });
      row.addEventListener('dblclick', () => activateEntry(index));
      list.appendChild(row);
    });
  }

  function renderPickerPlaces() {
    const host = els.pickerPlaces;
    host.textContent = '';

    state.places.forEach((place) => {
      const chip = el('button', 'chip', place.name);
      chip.type = 'button';
      chip.title = place.path;
      chip.addEventListener('click', () => loadDirectory(place.path));
      host.appendChild(chip);
    });
  }

  function selectEntry(index) {
    const rows = els.pickerList.querySelectorAll('.picker-row');
    if (index < 0 || index >= rows.length) return;

    picker.selected = index;
    picker.overwriteArmed = false;

    rows.forEach((row, i) => {
      row.classList.toggle('is-selected', i === index);
      row.setAttribute('aria-selected', String(i === index));
    });

    const entry = picker.entries[index];
    if (entry && entry.kind === 'file' && picker.options.mode === 'save') {
      els.pickerNameField.value = entry.name;
    }

    rows[index].scrollIntoView({ block: 'nearest' });
  }

  function activateEntry(index) {
    const entry = picker.entries[index];
    if (!entry) return;

    if (entry.kind === 'dir') {
      loadDirectory(joinPath(picker.dir, entry.name));
      return;
    }

    confirmPicker();
  }

  function targetPath() {
    if (picker.options.mode === 'save') {
      const name = els.pickerNameField.value.trim();
      return name ? joinPath(picker.dir, name) : '';
    }

    const entry = picker.entries[picker.selected];
    if (entry && entry.kind === 'file') return joinPath(picker.dir, entry.name);

    const typed = els.pickerPath.value.trim();
    return typed && typed !== picker.dir ? typed : '';
  }

  function confirmPicker() {
    const path = targetPath();

    if (!path) {
      setPickerHint(picker.options.mode === 'save' ? '请输入文件名。' : '先选一个文件。', true);
      return;
    }

    if (picker.options.mode === 'save' && !picker.overwriteArmed) {
      const name = baseName(path).toLowerCase();
      const exists = picker.entries.some((entry) =>
        entry.kind === 'file' && entry.name.toLowerCase() === name);

      if (exists) {
        picker.overwriteArmed = true;
        setPickerHint('这个文件已经存在，再点一次“' + els.pickerOk.textContent + '”覆盖它。', true);
        return;
      }
    }

    const options = picker.options;
    closePicker();
    options.onConfirm(path);
  }

  function handlePickerKey(event) {
    if (event.key === 'Escape') {
      event.preventDefault();
      closePicker();
      return;
    }

    if (event.key === 'Tab') {
      const focusables = Array.from(
        els.picker.querySelectorAll('button:not(:disabled), input:not(:disabled), [tabindex="0"]')
      ).filter((node) => node.offsetParent !== null);

      if (focusables.length === 0) return;

      const first = focusables[0];
      const last = focusables[focusables.length - 1];

      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
      return;
    }

    const target = event.target;

    if (target === els.pickerList) {
      const last = picker.entries.length - 1;
      if (event.key === 'ArrowDown') {
        event.preventDefault();
        selectEntry(Math.min(picker.selected + 1, last));
      } else if (event.key === 'ArrowUp') {
        event.preventDefault();
        selectEntry(Math.max(picker.selected - 1, 0));
      } else if (event.key === 'Home') {
        event.preventDefault();
        selectEntry(0);
      } else if (event.key === 'End') {
        event.preventDefault();
        selectEntry(last);
      } else if (event.key === 'Enter') {
        event.preventDefault();
        if (picker.selected >= 0) activateEntry(picker.selected);
      }
      return;
    }

    if (target === els.pickerPath && event.key === 'Enter') {
      event.preventDefault();
      const value = els.pickerPath.value.trim();
      loadDirectory(value).then((ok) => {
        if (ok || !value || picker.options.mode !== 'open') return;
        // 输入的是文件而不是文件夹：直接采用这个路径。
        const options = picker.options;
        closePicker();
        options.onConfirm(value);
      });
      return;
    }

    if (target === els.pickerNameField && event.key === 'Enter') {
      event.preventDefault();
      confirmPicker();
    }
  }

  /* ---------- 事件绑定 ---------- */

  function buildSelects() {
    ENCODINGS.forEach((item) => {
      const option = el('option', '', item.label);
      option.value = item.value;
      els.encodingSelect.appendChild(option);
    });

    SEPARATORS.forEach((value) => {
      const option = el('option', '', value);
      option.value = value;
      els.separatorSelect.appendChild(option);
    });
  }

  function browseForCsv() {
    openPicker({
      mode: 'open',
      title: '打开 CSV',
      extensions: ['csv', 'txt'],
      confirmLabel: '打开',
      defaultPath: state.suggest.exportPath || state.suggest.formatPath,
      onConfirm: (path) => openCsvPath(path),
    });
  }

  function bindEvents() {
    els.pathForm.addEventListener('submit', (event) => {
      event.preventDefault();
      openCsvPath(els.pathInput.value);
    });

    els.browseButton.addEventListener('click', browseForCsv);
    els.exportButton.addEventListener('click', exportJson);
    els.copyButton.addEventListener('click', copyJson);
    els.openOutputButton.addEventListener('click', openOutput);

    els.addFieldButton.addEventListener('click', addField);
    els.importFormatButton.addEventListener('click', importFormat);
    els.exportFormatButton.addEventListener('click', exportFormat);
    els.saveFormatButton.addEventListener('click', saveFormat);
    els.revertButton.addEventListener('click', revertFormat);

    els.encodingSelect.addEventListener('change', async () => {
      state.encoding = els.encodingSelect.value;
      clearStatus();
      await loadHeaders();
      updateMapDecorations();
      runConvert();
    });

    els.separatorSelect.addEventListener('change', () => {
      state.separator = els.separatorSelect.value;
      clearStatus();
      runConvert();
    });

    els.tabJson.addEventListener('click', () => setView('json'));
    els.tabTable.addEventListener('click', () => setView('table'));

    els.noticeDismiss.addEventListener('click', () => {
      state.dismissed = true;
      if (state.notice) {
        request('POST', '/api/notice/dismiss', { json: {} }).catch(() => {});
      }
      renderNotice();
    });

    els.quitButton.addEventListener('click', async () => {
      els.quitButton.disabled = true;
      try {
        await request('POST', '/api/quit', { json: {} });
      } catch (error) {
        // 服务已经不在了。
      }
      markOffline();
    });

    els.map.addEventListener('focusin', (event) => {
      const row = event.target.closest('.map-row');
      if (!row) return;
      const index = Number(row.dataset.index);
      if (index === state.selectedRow) return;
      state.selectedRow = index;
      els.map.querySelectorAll('.map-row').forEach((node, i) => {
        node.classList.toggle('is-selected', i === index);
      });
    });

    document.addEventListener('keydown', (event) => {
      if (picker.open) return;

      const control = event.ctrlKey || event.metaKey;
      const key = event.key.toLowerCase();

      if (control && key === 'o') {
        event.preventDefault();
        browseForCsv();
        return;
      }

      if (control && key === 's') {
        event.preventDefault();
        if (event.shiftKey) saveFormat();
        else if (!els.exportButton.disabled) exportJson();
        return;
      }

      if (event.altKey && state.selectedRow >= 0 &&
          (event.key === 'ArrowUp' || event.key === 'ArrowDown')) {
        event.preventDefault();
        moveRow(state.selectedRow, event.key === 'ArrowUp' ? -1 : 1);
      }
    });

    els.picker.addEventListener('keydown', handlePickerKey);
    els.picker.addEventListener('mousedown', (event) => {
      if (event.target === els.picker) closePicker();
    });
    els.pickerClose.addEventListener('click', closePicker);
    els.pickerCancel.addEventListener('click', closePicker);
    els.pickerOk.addEventListener('click', confirmPicker);
    els.pickerUp.addEventListener('click', () => {
      if (picker.parent) loadDirectory(picker.parent);
    });
    els.pickerAll.addEventListener('change', () => {
      picker.showAll = els.pickerAll.checked;
      loadDirectory(picker.dir);
    });
    els.pickerNameField.addEventListener('input', () => {
      picker.overwriteArmed = false;
      const name = els.pickerNameField.value.trim();
      setPickerHint(name ? joinPath(picker.dir, name) : '');
    });

    let depth = 0;
    const hasFiles = (event) => event.dataTransfer &&
      Array.prototype.indexOf.call(event.dataTransfer.types, 'Files') >= 0;

    window.addEventListener('dragenter', (event) => {
      if (!hasFiles(event)) return;
      event.preventDefault();
      depth += 1;
      els.drop.hidden = false;
    });

    window.addEventListener('dragover', (event) => {
      if (!hasFiles(event)) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'copy';
    });

    window.addEventListener('dragleave', (event) => {
      if (!hasFiles(event)) return;
      depth = Math.max(0, depth - 1);
      if (depth === 0) els.drop.hidden = true;
    });

    window.addEventListener('drop', (event) => {
      if (!hasFiles(event)) return;
      event.preventDefault();
      depth = 0;
      els.drop.hidden = true;
      const file = event.dataTransfer.files[0];
      if (file) uploadCsv(file);
    });

    initSplitter();
  }

  function initSplitter() {
    const stored = Number(restore('csv2json.mapWidth'));
    if (stored > 0) els.workbench.style.setProperty('--map-width', stored + 'px');

    let dragging = false;

    const apply = (width) => {
      const box = els.workbench.getBoundingClientRect();
      const max = box.width - 340;
      const next = Math.round(Math.min(Math.max(width, 520), max));
      if (next < 520 || next > max) return;
      els.workbench.style.setProperty('--map-width', next + 'px');
      store('csv2json.mapWidth', String(next));
    };

    els.splitter.addEventListener('pointerdown', (event) => {
      dragging = true;
      els.splitter.setPointerCapture(event.pointerId);
      els.splitter.classList.add('is-active');
      document.body.classList.add('is-resizing');
    });

    els.splitter.addEventListener('pointermove', (event) => {
      if (!dragging) return;
      apply(event.clientX - els.workbench.getBoundingClientRect().left);
    });

    const stop = () => {
      dragging = false;
      els.splitter.classList.remove('is-active');
      document.body.classList.remove('is-resizing');
    };

    els.splitter.addEventListener('pointerup', stop);
    els.splitter.addEventListener('pointercancel', stop);

    els.splitter.addEventListener('dblclick', () => {
      els.workbench.style.removeProperty('--map-width');
      store('csv2json.mapWidth', '');
    });

    els.splitter.addEventListener('keydown', (event) => {
      if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
      event.preventDefault();
      apply(els.map.getBoundingClientRect().width + (event.key === 'ArrowLeft' ? -16 : 16));
    });
  }

  /* ---------- 启动 ---------- */

  async function start() {
    state.token = readToken();

    if (new URLSearchParams(window.location.search).get('shell') === 'window') {
      document.body.classList.add('shell-window');
    }

    if (!state.token) {
      state.offline = true;
      renderAll();
      return;
    }

    buildSelects();
    bindEvents();

    try {
      applySnapshot(await request('GET', '/api/state'));
      state.draft.fields = cloneFields(state.saved.fields);
      renderAll();
      await loadHeaders();
      updateMapDecorations();
      runConvert();
      connectLive();
    } catch (error) {
      state.offline = true;
      renderAll();
      setStatus(error.message, 'bad', true);
    }
  }

  start();
})();

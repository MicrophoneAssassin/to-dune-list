/**
 * To-Dune List: Google Sheet backend.
 *
 * Paste this into the Sheet's Extensions > Apps Script editor, then
 * Deploy > New deployment > Web app, Execute as "Me", Who has access "Anyone".
 * The web app URL that Google gives you is the list link for To-Dune List.
 *
 * Anyone with that link can read and change this list (and only this list:
 * the script can't open any other file). Share it only with people you play with.
 *
 * @OnlyCurrentDoc
 */

var ITEMS = 'Items';
var NOTES = 'Notes';
var COLS = ['id', 'text', 'done', 'by', 'at', 'doneBy', 'doneAt'];
var MAX_ITEMS = 500;
var MAX_TEXT = 200;
var MAX_NOTES = 20000;

function doGet(e) {
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var r = read_();
    if (r.dirty) write_(r.tree); // gave ids to rows typed straight into the sheet
    return json_({ ok: true, tree: r.tree });
  } catch (err) {
    return json_({ ok: false, error: String(err) });
  } finally {
    lock.releaseLock();
  }
}

function doPost(e) {
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var body = JSON.parse((e && e.postData && e.postData.contents) || '{}');
    var tree = read_().tree;
    var ops = body.ops || [];
    for (var i = 0; i < ops.length; i++) apply_(tree, ops[i]);
    write_(tree);
    return json_({ ok: true, tree: read_().tree });
  } catch (err) {
    return json_({ ok: false, error: String(err) });
  } finally {
    lock.releaseLock();
  }
}

/** Run this once from the editor (optional): creates the two tabs so you can look at them before deploying. */
function setup() {
  sheets_();
}

// ---------------------------------------------------------------------------

function json_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj)).setMimeType(ContentService.MimeType.JSON);
}

function sheets_() {
  var ss = SpreadsheetApp.getActiveSpreadsheet();
  var items = ss.getSheetByName(ITEMS);
  if (!items) {
    items = ss.insertSheet(ITEMS);
    items.getRange(1, 1, 1, COLS.length).setValues([COLS]).setFontWeight('bold');
    items.setFrozenRows(1);
    items.setColumnWidth(2, 360);
    // Plain text, so an item like "=sell spice" isn't run as a formula.
    items.getRange('A:B').setNumberFormat('@');
    items.getRange('D:D').setNumberFormat('@');
    items.getRange('F:F').setNumberFormat('@');
  }
  var notes = ss.getSheetByName(NOTES);
  if (!notes) {
    notes = ss.insertSheet(NOTES);
    notes.getRange(1, 1, 1, 3).setValues([['Shared notes', 'by', 'at']]).setFontWeight('bold');
    notes.setFrozenRows(1);
    notes.setColumnWidth(1, 480);
    notes.getRange('A:B').setNumberFormat('@');
  }
  return { items: items, notes: notes };
}

function str_(v) { return v === null || v === undefined ? '' : String(v); }
function num_(v) { var n = Number(v); return isFinite(n) ? n : 0; }

function read_() {
  var sh = sheets_();
  var tree = { items: {} };
  var dirty = false;
  var last = sh.items.getLastRow();
  if (last >= 2) {
    var rows = sh.items.getRange(2, 1, last - 1, COLS.length).getValues();
    for (var i = 0; i < rows.length; i++) {
      var r = rows[i];
      var text = str_(r[1]).trim();
      if (!text) continue;
      var id = str_(r[0]).trim();
      if (!id) { id = 'sheet' + Utilities.getUuid().replace(/-/g, '').slice(0, 16); dirty = true; }
      var item = { text: text.slice(0, MAX_TEXT), done: r[2] === true || str_(r[2]).toUpperCase() === 'TRUE', by: str_(r[3]), at: num_(r[4]) || Date.now() + i };
      if (!r[4]) dirty = true;
      if (str_(r[5])) item.doneBy = str_(r[5]);
      if (r[6] !== '' && r[6] !== null) item.doneAt = num_(r[6]);
      tree.items[id] = item;
    }
  }
  if (sh.notes.getLastRow() >= 2) {
    var n = sh.notes.getRange(2, 1, 1, 3).getValues()[0];
    tree.notes = { text: str_(n[0]), by: str_(n[1]), at: num_(n[2]) };
  }
  return { tree: tree, dirty: dirty };
}

function apply_(tree, op) {
  var parts = str_(op.path).split('/').filter(function (p) { return p; });
  if (!parts.length || (parts[0] !== 'items' && parts[0] !== 'notes') || parts.length > 2)
    throw new Error('Unsupported path: ' + op.path);
  if (parts[0] === 'notes' && parts.length !== 1) throw new Error('Unsupported path: ' + op.path);
  if (parts[0] === 'items' && parts.length !== 2) throw new Error('Unsupported path: ' + op.path);

  var parent = parts.length === 1 ? tree : (tree.items = tree.items || {});
  var key = parts[parts.length - 1];
  if (op.op === 'delete') {
    delete parent[key];
  } else if (op.op === 'put') {
    if (op.value === null || typeof op.value !== 'object') delete parent[key];
    else parent[key] = op.value;
  } else if (op.op === 'patch') {
    var cur = parent[key] || {};
    var v = op.value || {};
    for (var k in v) {
      if (!v.hasOwnProperty(k)) continue;
      if (v[k] === null) delete cur[k]; else cur[k] = v[k];
    }
    parent[key] = cur;
  } else {
    throw new Error('Unsupported op: ' + op.op);
  }
}

function write_(tree) {
  var sh = sheets_();
  var ids = Object.keys(tree.items || {}).filter(function (id) {
    var it = tree.items[id];
    return it && typeof it.text === 'string' && it.text.trim();
  });
  if (ids.length > MAX_ITEMS) throw new Error('The list is full (' + MAX_ITEMS + ' items). Clear some done items.');
  ids.sort(function (a, b) { return num_(tree.items[a].at) - num_(tree.items[b].at); });
  var rows = ids.map(function (id) {
    var it = tree.items[id];
    return [id, it.text.slice(0, MAX_TEXT), it.done === true, str_(it.by), num_(it.at), str_(it.doneBy),
            it.doneAt === undefined || it.doneAt === null ? '' : num_(it.doneAt)];
  });

  var old = sh.items.getLastRow();
  if (old >= 2) {
    var clear = sh.items.getRange(2, 1, old - 1, COLS.length);
    clear.clearContent();
    clear.removeCheckboxes();
  }
  if (rows.length) {
    sh.items.getRange(2, 1, rows.length, COLS.length).setValues(rows);
    sh.items.getRange(2, 3, rows.length, 1).insertCheckboxes();
  }

  if (tree.notes && typeof tree.notes.text === 'string') {
    sh.notes.getRange(2, 1, 1, 3).setValues([[tree.notes.text.slice(0, MAX_NOTES), str_(tree.notes.by), num_(tree.notes.at)]]);
  }
}

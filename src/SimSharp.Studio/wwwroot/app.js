import { Canvas } from './canvas.js';
import { ModelDocument, createModel } from './document.js';
import { addCanvasGestures, createPalette } from './gestures.js';
import { Player, post, send } from './player.js';
import { showProperties } from './properties.js';
import { ResultsPanel } from './results.js';

const $ = id => document.getElementById(id);
const canvas = new Canvas($('canvas'));
let doc, selection = null, problems = [];
let run = null, player = null; // only while a run is displayed
let file = { name: null, canSave: false }; // whether the server can save it

function parseSpeed(text) {
  const [mode, value] = text.split(':');
  return { mode, value: Number(value) };
}
function showMessage(text) {
  $('message').textContent = text ?? '';
  $('message').hidden = !text;
}

// What the gestures and the properties need
const editor = {
  get document() { return doc; },
  get isEditable() { return !run; },
  select(value) {
    selection = value;
    render();
    renderProperties();
  },
  render,
  // an input only changes the model when it loses the focus
  commitInput() { document.activeElement?.blur?.(); }
};

const resultsPanel = new ResultsPanel($('results'), id => editor.select({ id }));
let areResultsVisible = true;
// Names, for example, do not affect the results
const getSettings = model => JSON.stringify(model, (key, x) => ['name', 'entityName', 'description', 'run', 'layout'].includes(key) ? undefined : x);
function showResults(results) {
  run.results = results;
  resultsPanel.update(results, doc, { warmUpEnd: run.warmUpEnd, isChanged: run.isChanged });
}

function render() {
  if (selection?.id && !doc.find(selection.id) || selection?.connection >= doc.model.connections.length) selection = null;
  canvas.render(doc.model, { selection, problems: new Set(problems.map(x => x.elementId)), editable: !run });
}
function renderProperties() {
  showProperties($('properties'), doc, selection, editor.select, run != null);
}

function update() {
  const { model } = doc;
  $('name').textContent = model.name || 'Unnamed model';
  document.title = (doc.isChanged ? '• ' : '') + (model.name || 'Unnamed model');
  $('file-name').textContent = (file.name ?? 'not saved yet') + (doc.isChanged && file.name ? ' (changed)' : '');
  for (const id of ['play', 'step', 'restart', 'edit', 'clock', 'progress', 'toggle-results']) $(id).hidden = !run;
  for (const id of ['run', 'palette']) $(id).hidden = run != null;
  $('results').hidden = !run || !areResultsVisible;
  $('toggle-results').textContent = areResultsVisible ? 'Hide results' : 'Show results';
  $('toggle-results').setAttribute('aria-expanded', areResultsVisible);
  $('new').disabled = $('open').disabled = run != null;
  $('undo').disabled = run != null || doc.undoStack.length === 0;
  $('redo').disabled = run != null || doc.redoStack.length === 0;
  $('save').textContent = file.canSave ? 'Save' : 'Download';
  for (const option of $('speed').options) {
    const { mode, value } = parseSpeed(option.value);
    option.textContent = (mode === 'time' ? value + ' ' + model.timeUnit : value === 1 ? '1 change' : value + ' changes') + ' per second';
  }
  if (run) updatePlayer();
}

function updatePlayer() {
  $('play').textContent = player.playing || player.forwarding ? 'Pause' : 'Play';
  $('play').disabled = player.closed || player.finished;
  $('step').disabled = $('forward').disabled = player.closed || player.finished || player.forwarding;
  $('canvas').classList.toggle('skipping', player.forwarding);
  const time = player.time.toLocaleString('en', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  const phase = player.forwarding ? ' (fast-forward)' : player.finished ? ' (finished)' : player.time < run.warmUpEnd ? ' (warm-up)' : '';
  $('clock').textContent = time + ' ' + doc.model.timeUnit + phase;
  $('progress').value = player.time / player.end;
}

// Problems
function showProblems(list) {
  problems = list;
  $('problems').replaceChildren(...problems.map(x => {
    const e = document.createElement('button');
    e.textContent = (x.elementId ? doc.nameOf(x.elementId) + ': ' : '') + x.message;
    e.onclick = () => editor.select(x.elementId && doc.find(x.elementId) ? { id: x.elementId } : null);
    return e;
  }));
  if (problems.length > 0) {
    const heading = document.createElement('h2');
    heading.textContent = run ? 'Not changed in the run yet' : 'Before it can run';
    $('problems').prepend(heading);
  }
}
let checkTimer;
function check() {
  clearTimeout(checkTimer);
  checkTimer = setTimeout(async () => {
    const { text } = doc;
    try {
      const result = await post('/api/check', text);
      if (text !== doc.text) return; // it was changed in the meantime
      showProblems(result.problems);
      showMessage(null);
      render();
    } catch (e) {
      showMessage(e.message);
    }
  }, 200);
}

// Changes the settings of the current run
async function changeRun() {
  const { text } = doc, current = player;
  const isCurrent = () => player === current && doc.text === text;
  try {
    await current.changeSettings(text);
    if (player !== current) return;
    const settings = getSettings(JSON.parse(text));
    if (settings !== run.settings && run.results.measuredTime > 0) run.isChanged = true;
    run.settings = settings;
    showResults(run.results);
    if (!isCurrent()) return;
    showProblems([]);
    showMessage(null);
    render();
  } catch (e) {
    if (!isCurrent()) return;
    if (e.status === 400) {
      showProblems(e.problems);
      render();
      showMessage('The run continues with the previous settings, see the list of problems.');
    } else showMessage(e.message);
  }
}

// Files
function show(model, newFile) {
  file = newFile;
  selection = null;
  showProblems([]);
  doc = new ModelDocument(model, () => {
    render();
    update();
    if (run) changeRun(); else check();
  });
  render();
  renderProperties();
  canvas.fit();
  update();
  check();
}
async function openText(text, newFile) {
  // reads incomplete models as well, and adds the default values
  const { model } = await post('/api/check', text);
  show(model, newFile);
  if (doc.wasCorrected) {
    clearTimeout(checkTimer);
    showProblems((await post('/api/check', doc.text)).problems);
    render();
    showMessage('The file contained duplicate ids or connections to missing elements. They were corrected or removed.');
  }
}
const canDiscard = () => !doc.isChanged || confirm('Discard the changes that were not saved?');

async function save() {
  editor.commitInput();
  const { text } = doc;
  try {
    if (file.canSave) await send('PUT', '/api/model', text);
    else {
      const name = file.name ?? (doc.model.name || 'Model').replace(/[^\p{L}\p{N} _-]+/gu, '_') + '.json';
      const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
      Object.assign(document.createElement('a'), { href: url, download: name }).click();
      setTimeout(() => URL.revokeObjectURL(url), 10000);
      file.name = name;
    }
    doc.saved = text;
    showMessage(null);
  } catch (e) {
    showMessage(e.message);
  }
  update();
}

// Runs
async function start(isFast = false) {
  editor.commitInput();
  showMessage(null);
  $('run').disabled = $('restart').disabled = $('forward').disabled = true;
  const { text } = doc;
  try {
    const next = await post('/api/runs', text);
    if (text !== doc.text) return; // it was changed in the meantime
    const wasEditing = !run;
    player?.close();
    canvas.clear();
    run = { ...next, settings: getSettings(doc.model), isChanged: false };
    resultsPanel.start(run.results, editor.document.model);
    showResults(run.results);
    player = new Player(run, {
      onChange: states => { canvas.update(states); updatePlayer(); },
      onSkipped: states => { canvas.skipTo(states); updatePlayer(); },
      onResults: showResults,
      onError: e => { showMessage(e.message); updatePlayer(); }
    });
    player.speed = parseSpeed($('speed').value);
    if (isFast) areResultsVisible = true;
    showProblems([]);
    canvas.update(run.states);
    render();
    renderProperties();
    update();
    if (wasEditing) canvas.fit(); // there is less space because of the results
    if (isFast) player.fastForward(); else player.play();
  } catch (e) {
    if (e.problems?.some(x => x.elementId) || problems.length > 0) {
      showProblems(e.problems);
      render();
      showMessage('The model cannot run yet, see the list of problems.');
    } else showMessage(e.message);
  } finally {
    $('run').disabled = $('restart').disabled = $('forward').disabled = false;
    if (run) updatePlayer();
  }
}
function stop() {
  player.close();
  run = player = null;
  canvas.clear();
  $('canvas').classList.remove('skipping');
  $('forward').disabled = false;
  showMessage(null);
  render();
  renderProperties();
  update();
  check(); // the last changes may not have been valid
}

function changeHistory(action) {
  if (run) return;
  editor.commitInput();
  selection = selection?.id ? selection : null; // the index of a connection may be a different one
  doc[action]();
  renderProperties();
}

for (const [mode, label, values] of [
  ['time', 'Steady time', [0.1, 0.5, 1, 2, 5, 10, 20, 50, 100, 500, 1000, 5000]],
  ['changes', 'From change to change', [1, 2, 5, 10, 25, 50, 100, 500]]
]) {
  const group = document.createElement('optgroup');
  group.label = label;
  group.append(...values.map(x => new Option(x, mode + ':' + x)));
  $('speed').append(group);
}
$('speed').value = 'time:5';
$('speed').onchange = e => { if (player) player.speed = parseSpeed(e.target.value); };
$('run').onclick = $('restart').onclick = () => start();
$('forward').onclick = () => {
  if (!run) return start(true);
  areResultsVisible = true;
  player.fastForward();
  update();
};
$('play').onclick = () => player.playing || player.forwarding ? player.pause() : player.play();
$('step').onclick = () => player.step();
$('edit').onclick = stop;
$('toggle-results').onclick = () => { areResultsVisible = !areResultsVisible; update(); canvas.fit(); };
$('fit').onclick = () => canvas.fit();
$('undo').onclick = () => changeHistory('undo');
$('redo').onclick = () => changeHistory('redo');
$('save').onclick = save;
$('new').onclick = () => { if (canDiscard()) { showMessage(null); show(createModel(), { name: null, canSave: false }); } };
$('open').onclick = () => { if (canDiscard()) $('file').click(); };
$('file').onchange = async e => {
  const [selected] = e.target.files;
  if (selected) {
    try {
      showMessage(null);
      await openText(await selected.text(), { name: selected.name, canSave: false });
    } catch (error) {
      showMessage(error.message);
    }
  }
  e.target.value = ''; // the same file can be opened again after it was changed
};
addEventListener('beforeunload', e => { if (doc?.isChanged) e.preventDefault(); });
addEventListener('keydown', e => {
  if (!doc) return;
  const key = e.key.toLowerCase(), isInput = e.target.closest?.('input, select, textarea');
  if ((e.ctrlKey || e.metaKey) && !e.altKey) {
    if (key === 's') save();
    else if (isInput) return; // it has its own history
    else if (key === 'y' || key === 'z' && e.shiftKey) changeHistory('redo');
    else if (key === 'z') changeHistory('undo');
    else return;
    e.preventDefault();
  } else if ((key === 'delete' || key === 'backspace') && !isInput && !run && selection) {
    const { id, connection } = selection;
    editor.select(null);
    if (id) doc.remove(id); else doc.removeConnection(connection);
    e.preventDefault();
  } else if (key === 'escape' && !isInput) editor.select(null);
});

addCanvasGestures($('canvas'), canvas, editor);
createPalette($('palette'), $('canvas'), canvas, editor);
show(createModel(), { name: null, canSave: false });
try {
  const response = await fetch('/api/model');
  if (!response.ok) throw new Error('The model cannot be read.');
  const { fileName, canSave, text } = await response.json();
  await openText(text, { name: fileName, canSave });
} catch (e) {
  showMessage(e.message);
}

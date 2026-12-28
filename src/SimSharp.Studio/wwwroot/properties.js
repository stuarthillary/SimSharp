// The panel with the settings of what is selected, or of the model.
import { TYPES, DURATIONS, createDuration, createBreakdown } from './document.js';

const create = (name, properties = {}, ...children) => {
  const e = Object.assign(document.createElement(name), properties);
  e.append(...children);
  return e;
};

// During a run, only settings can be changed that it can continue with
export function showProperties(root, doc, selection, select, isRunning) {
  const { model } = doc;
  // replacing the panel must not take the focus from an input
  const focused = root.contains(document.activeElement) ? document.activeElement.dataset.key : null;
  root.replaceChildren();
  let key = 0;

  const rebuild = () => showProperties(root, doc, selection, select, isRunning);
  const heading = text => root.append(create('h2', { textContent: text }));
  const field = (label, input, parent = root) => {
    input.dataset.key = key++;
    parent.append(create('label', { className: 'field' }, create('span', { textContent: label }), input));
    return input;
  };
  const text = (label, item, property) => field(label, create('input', {
    value: item[property] ?? '',
    onchange: e => doc.edit(() => { if (e.target.value.trim()) item[property] = e.target.value.trim(); else delete item[property]; })
  }));
  const number = (label, item, property, { min = 0, integer = false, optional = false, fallback = '', parent } = {}) => field(label, create('input', {
    type: 'number', step: integer ? 1 : 'any', min, value: item[property] ?? fallback, placeholder: optional ? 'no limit' : '',
    onchange: e => {
      const value = e.target.valueAsNumber;
      const isValid = Number.isFinite(value) && value >= min && (!integer || Number.isInteger(value) && Math.abs(value) < 2 ** 31);
      if (isValid) doc.edit(() => { item[property] = value; });
      else if (optional && e.target.value === '' && !e.target.validity.badInput) doc.edit(() => { delete item[property]; });
      else e.target.value = item[property] ?? fallback; // the file cannot contain it
    }
  }), parent);
  const choice = (label, options, value, set, parent) => {
    const input = create('select', { onchange: e => { set(e.target.value); rebuild(); } });
    for (const [option, name] of Object.entries(options)) input.append(new Option(name, option));
    if (!(value in options)) input.append(new Option(value + ' (missing)', value));
    input.value = value;
    return field(label, input, parent);
  };
  const duration = (label, item, property) => {
    const group = create('fieldset', {}, create('legend', { textContent: `${label} (${model.timeUnit})` }));
    root.append(group);
    const current = item[property];
    const types = Object.fromEntries(Object.entries(DURATIONS).map(([type, x]) => [type, x.label]));
    choice('Distribution', current ? types : { '': 'Choose…', ...types }, current?.type ?? '', type => {
      if (type) doc.edit(() => { item[property] = createDuration(type, current ? Number(DURATIONS[current.type].mean(current).toPrecision(6)) : 10); });
    }, group);
    if (current) for (const [name, title] of Object.entries(DURATIONS[current.type].fields)) number(title, current, name, { parent: group });
  };
  const check = (label, isChecked, set, parent) => field(label, create('input', {
    type: 'checkbox', checked: isChecked, onchange: e => { doc.edit(() => set(e.target.checked)); rebuild(); }
  }), parent).parentElement.classList.add('check');
  const resource = item => {
    choice('Resource', { ...(!item.resource && { '': 'Choose…' }), ...Object.fromEntries(model.resources.map(x => [x.id, x.name || x.id])) },
      item.resource ?? '', id => doc.edit(() => { if (id) item.resource = id; else delete item.resource; })).disabled = isRunning;
  };
  const patience = item => {
    check('Leaves after waiting too long', item.patience != null, isChecked => {
      if (isChecked) item.patience = createDuration('constant', 10); else delete item.patience;
    });
    if (item.patience) duration('Patience', item, 'patience');
  };
  const whenInterrupted = item => choice('Interrupted work', { resume: 'Continues afterwards', restart: 'Starts again' }, item.whenInterrupted,
    value => doc.edit(() => { item.whenInterrupted = value; }));
  const button = (label, onclick) => isRunning || root.append(create('button', { textContent: label, className: 'remove', onclick }));

  const item = selection?.id && doc.find(selection.id), connection = model.connections[selection?.connection];
  if (item) {
    const type = doc.typeOf(item);
    heading(TYPES[type].label);
    text('Name', item, 'name');
    switch (type) {
      case 'source':
        duration('Time between entities', item, 'interarrival');
        text('Name of the entities', item, 'entityName');
        number('Maximum number', item, 'maxCount', { min: 1, integer: true, optional: true });
        number('Priority (smaller is more important)', item, 'priority', { min: -1e9 });
        break;
      case 'machine': {
        number('Capacity', item, 'capacity', { min: 1, integer: true });
        duration('Processing time', item, 'processing');
        patience(item);
        check('Breaks down', item.breakdown != null, isChecked => { if (isChecked) item.breakdown = createBreakdown(); else delete item.breakdown; });
        if (item.breakdown) {
          duration('Time to failure', item.breakdown, 'timeToFailure');
          duration('Repair time', item.breakdown, 'repairTime');
          choice('Repaired by', { '': 'Nobody, it recovers on its own', ...Object.fromEntries(model.resources.map(x => [x.id, x.name || x.id])) },
            item.breakdown.repairedBy ?? '', id => doc.edit(() => { if (id) item.breakdown.repairedBy = id; else delete item.breakdown.repairedBy; }));
          if (item.breakdown.repairedBy) check('Interrupts entities that hold it', item.breakdown.interruptsOthers, isChecked => { item.breakdown.interruptsOthers = isChecked; });
          whenInterrupted(item.breakdown);
        }
        break;
      }
      case 'delay': duration('Duration', item, 'duration'); break;
      case 'seize':
        resource(item);
        patience(item);
        check('Interrupts less important entities', item.interruptsOthers, isChecked => { item.interruptsOthers = isChecked; });
        whenInterrupted(item);
        break;
      case 'release': resource(item); break;
      case 'branch':
        choice('Way', { weighted: 'Random', roundRobin: 'In turns', leastBusy: 'Least busy' }, item.routing, value => doc.setRouting(item, value));
        if (item.routing === 'weighted')
          for (const x of model.connections.filter(x => x.from === item.id)) number('Weight to ' + doc.nameOf(x.to), x, 'weight', { fallback: 1 });
        break;
      case 'resource': number('Capacity', item, 'capacity', { min: 1, integer: true });
    }
    button('Delete ' + TYPES[type].label.toLowerCase(), () => { select(null); doc.remove(item.id); });
  } else if (connection) {
    heading('Connection');
    root.append(create('p', { textContent: doc.nameOf(connection.from) + ' → ' + doc.nameOf(connection.to) }));
    if (doc.find(connection.from).routing === 'weighted') number('Weight', connection, 'weight', { fallback: 1 });
    button('Delete connection', () => { const index = selection.connection; select(null); doc.removeConnection(index); });
  } else {
    heading('Model');
    text('Name', model, 'name');
    field('Description', create('textarea', {
      rows: 3, value: model.description ?? '',
      onchange: e => doc.edit(() => { if (e.target.value.trim()) model.description = e.target.value.trim(); else delete model.description; })
    }));
    const timeUnit = choice('Time unit', { seconds: 'Seconds', minutes: 'Minutes', hours: 'Hours', days: 'Days' }, model.timeUnit, value => doc.edit(() => { model.timeUnit = value; }));
    heading('Run');
    number(`Duration (${model.timeUnit})`, model.run, 'duration');
    const warmUp = number(`Warm-up (${model.timeUnit})`, model.run, 'warmUp');
    const seed = number('Seed', model.run, 'seed', { min: -(2 ** 31) + 1, integer: true });
    for (const x of [timeUnit, warmUp, seed]) x.disabled = isRunning;
  }
  if (isRunning) root.append(create('p', { className: 'muted', textContent: 'Changes apply to the run immediately. Go back to editing to add, connect or delete elements.' }));
  if (focused != null) root.querySelector(`[data-key="${focused}"]`)?.focus();
}

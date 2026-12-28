// The statistics of a run in tables. The texts are replaced while it plays, but not the elements, so that they can be clicked.

const format = x => x >= 1000 ? Math.round(x).toLocaleString('en') : x.toLocaleString('en', { maximumSignificantDigits: 3 });
const percent = x => (x * 100).toFixed(1) + '%';
const mean = (get, toText = format) => x => get(x) ? toText(get(x).mean) : '–';
const max = get => x => get(x) ? format(get(x).max) : '–';
const count = get => x => get(x).toLocaleString('en');

const TOTALS = [
  ['Completed', count(x => x.completed)],
  ['Gave up', count(x => x.gaveUp)],
  ['In the model, mean', mean(x => x.wip)],
  ['In the model, max.', max(x => x.wip)],
  ['Time in the model, mean', mean(x => x.timeInSystem)],
  ['Time in the model, max.', max(x => x.timeInSystem)]
];
const QUEUE = [['Mean queue', mean(x => x.queue)], ['Max. queue', max(x => x.queue)], ['Mean wait', mean(x => x.waitingTime)], ['Max. wait', max(x => x.waitingTime)]];
const OBTAINED = [...QUEUE, ['Gave up', count(x => x.gaveUp)]];
// the last item of a column tells whether it is necessary
const TABLES = [
  { key: 'machines', label: 'Machine', columns: [
    ['Processed', count(x => x.processed)], ['Working', mean(x => x.utilization, percent)], ['Broken', mean(x => x.downtime, percent)], ...QUEUE,
    ['Gave up', count(x => x.gaveUp)], ['Mean outage', mean(x => x.outageTime)],
    ['Mean batch', mean(x => x.batchSize), model => model.nodes.some(x => x.batchSize)]
  ] },
  { key: 'resources', label: 'Resource', columns: [['In use', mean(x => x.utilization, percent)], ...QUEUE] },
  { key: 'storages', label: 'Storage', columns: [['Mean items', mean(x => x.level)], ['Max. items', max(x => x.level)], ['Mean storage time', mean(x => x.storageTime)], ['Max. storage time', max(x => x.storageTime)]] },
  { key: 'seizes', label: 'Seize', columns: [['Obtained', count(x => x.obtained)], ...OBTAINED] },
  { key: 'puts', label: 'Put', columns: [['Completed', count(x => x.obtained)], ...OBTAINED] },
  { key: 'takes', label: 'Take', columns: [['Completed', count(x => x.obtained)], ...OBTAINED] },
  { key: 'exits', label: 'Exit', columns: [['Completed', count(x => x.completed)], ['Mean time', mean(x => x.timeInSystem)], ['Max. time', max(x => x.timeInSystem)]] }
];

function create(tag, properties, ...children) {
  const e = Object.assign(document.createElement(tag), properties);
  e.append(...children);
  return e;
}

export class ResultsPanel {
  // select is called with the id of an element
  constructor(root, select) {
    this.root = root;
    this.select = select;
  }

  // Creates the tables for a new run
  start(results, model) {
    this.updates = [];
    const cell = (tag, getText) => {
      const e = create(tag);
      this.updates.push((...args) => {
        const text = getText(...args);
        if (e.textContent !== text) e.textContent = text;
      });
      return e;
    };
    this.note = create('p', { className: 'muted' });
    const totals = create('dl', {}, ...TOTALS.map(([label, getText]) => create('div', {}, create('dt', { textContent: label }), cell('dd', getText))));
    const tables = TABLES.filter(x => results[x.key].length > 0).map(({ key, label, columns: all }) => {
      const columns = all.filter(([, , isNecessary]) => !isNecessary || isNecessary(model));
      return create('table', {},
        create('thead', {}, create('tr', {}, ...[label, ...columns.map(x => x[0])].map(x => create('th', { scope: 'col', textContent: x })))),
        create('tbody', {}, ...results[key].map(({ id }, i) => {
          const name = cell('button', (_, doc) => doc.nameOf(id));
          name.onclick = () => this.select(id);
          return create('tr', {}, create('th', { scope: 'row' }, name), ...columns.map(([, getText]) => cell('td', x => getText(x[key][i]))));
      })));
    });
    this.root.replaceChildren(this.note, totals, create('div', { className: 'tables' }, ...tables));
  }

  update(results, doc, { warmUpEnd, isChanged }) {
    const { timeUnit } = doc.model;
    this.note.textContent = results.measuredTime === 0 && warmUpEnd > 0
      ? 'The results start after the warm-up of ' + format(warmUpEnd) + ' ' + timeUnit + '.'
      : 'Over ' + format(results.measuredTime) + ' ' + timeUnit + (warmUpEnd > 0 ? ' after the warm-up' : '') + ', all times are in ' + timeUnit + '.'
        + (isChanged ? ' Settings were changed during this period. Restart to see the results of the new ones only.' : '');
    for (const x of this.updates) x(results, doc);
  }
}

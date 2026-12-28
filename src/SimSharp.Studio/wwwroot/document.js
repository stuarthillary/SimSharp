// The model that is edited, in the format of the file. It does not know how it is displayed.

export const TYPES = {
  source: { label: 'Source', hint: 'Creates entities', create: () => ({ interarrival: createDuration('exponential', 10), priority: 1 }) },
  machine: { label: 'Machine', hint: 'Processes entities, others wait', create: () => ({ capacity: 1, processing: createDuration('constant', 5) }) },
  delay: { label: 'Delay', hint: 'Takes time, without a limit', create: () => ({ duration: createDuration('constant', 5) }) },
  seize: {
    label: 'Seize', hint: 'Entities wait for a resource and keep it',
    create: model => ({ ...(model.resources.length === 1 && { resource: model.resources[0].id }), interruptsOthers: false, whenInterrupted: 'resume' })
  },
  release: {
    label: 'Release', hint: 'Entities return a resource that they have seized',
    create: model => model.resources.length === 1 ? { resource: model.resources[0].id } : {}
  },
  branch: { label: 'Branch', hint: 'Chooses one of several ways', create: () => ({ routing: 'weighted' }) },
  exit: { label: 'Exit', hint: 'Entities leave', create: () => ({}) },
  resource: { label: 'Resource', hint: 'Repairs machines or is seized by entities, e.g., technicians', create: () => ({ capacity: 1 }) }
};

const round = x => Number(x.toPrecision(3));
export const DURATIONS = {
  constant: { label: 'Constant', fields: { value: 'Value' }, create: mean => ({ value: mean }), mean: x => x.value },
  uniform: { label: 'Uniform', fields: { min: 'Minimum', max: 'Maximum' }, create: mean => ({ min: round(mean / 2), max: round(mean * 1.5) }), mean: x => (x.min + x.max) / 2 },
  triangular: {
    label: 'Triangular', fields: { min: 'Minimum', mode: 'Most likely', max: 'Maximum' },
    create: mean => ({ min: round(mean / 2), mode: mean, max: round(mean * 1.5) }), mean: x => (x.min + x.mode + x.max) / 3
  },
  exponential: { label: 'Exponential', fields: { mean: 'Mean' }, create: mean => ({ mean }), mean: x => x.mean },
  normal: {
    label: 'Normal', fields: { mean: 'Mean', standardDeviation: 'Standard deviation' },
    create: mean => ({ mean, standardDeviation: round(mean / 5) }), mean: x => x.mean
  },
  logNormal: {
    label: 'Log-normal', fields: { mean: 'Mean', standardDeviation: 'Standard deviation' },
    create: mean => ({ mean, standardDeviation: round(mean / 2) }), mean: x => x.mean
  }
};
export const createDuration = (type, mean) => ({ type, ...DURATIONS[type].create(mean) });
export const createBreakdown = repairedBy => ({
  timeToFailure: createDuration('exponential', 500), repairTime: createDuration('exponential', 30), ...(repairedBy && { repairedBy }), interruptsOthers: false, whenInterrupted: 'resume'
});

export function createModel() {
  return {
    version: 1, name: 'New model', timeUnit: 'minutes', run: { seed: 1, duration: 1000, warmUp: 0 },
    resources: [], nodes: [], connections: [], layout: {}
  };
}

const snap = x => Math.round(x / 10) * 10;

export class ModelDocument {
  // onChange is called after every change of the model
  constructor(model, onChange) {
    this.onChange = onChange;
    this.undoStack = [];
    this.redoStack = [];
    this.model = model;
    this.wasCorrected = this.correct();
    this.saved = this.wasCorrected ? null : this.text;
  }

  get text() { return JSON.stringify(this.model, null, 2); }
  get isChanged() { return this.text !== this.saved; }

  find(id) { return this.model.nodes.find(x => x.id === id) ?? this.model.resources.find(x => x.id === id); }
  typeOf(item) { return item.type ?? 'resource'; }
  nameOf(id) { return this.find(id)?.name || id; }

  // A file may contain errors that cannot be displayed. Returns whether there were any.
  correct() {
    const { model } = this;
    model.run ??= createModel().run;
    model.layout ??= {};
    let corrected = false;
    for (const list of ['resources', 'nodes', 'connections']) {
      const items = (model[list] ?? []).filter(x => x);
      corrected ||= items.length !== model[list]?.length;
      model[list] = items;
    }
    const ids = new Set();
    for (const x of [...model.nodes, ...model.resources]) {
      if (!x.id?.trim() || ids.has(x.id)) {
        x.id = this.createId(this.typeOf(x));
        corrected = true;
      }
      ids.add(x.id);
    }
    const nodes = new Set(model.nodes.map(x => x.id));
    const connections = model.connections.filter(x => nodes.has(x.from) && nodes.has(x.to));
    corrected ||= connections.length !== model.connections.length;
    model.connections = connections;

    // elements without a position are placed in rows
    const place = (items, y) => items.forEach((x, i) => { model.layout[x.id] ??= { x: 80 + 160 * i, y }; });
    place(model.nodes, 120);
    place(model.resources, 300);
    return corrected;
  }

  // Every change of the model is made here, so that it can be undone
  edit(change) {
    const before = this.text;
    change(this.model);
    this.commit(before);
  }
  // For changes that were made step by step since the given text
  commit(before) {
    if (this.text === before) return;
    this.undoStack.push(before);
    this.redoStack = [];
    this.onChange();
  }
  undo() { this.restore(this.undoStack, this.redoStack); }
  redo() { this.restore(this.redoStack, this.undoStack); }
  restore(from, to) {
    if (from.length === 0) return;
    to.push(this.text);
    this.model = JSON.parse(from.pop());
    this.onChange();
  }

  createId(type) {
    const ids = new Set([...this.model.nodes, ...this.model.resources].map(x => x.id));
    let i = 1;
    while (ids.has(type + i)) i++;
    return type + i;
  }

  add(type, { x, y }) {
    const id = this.createId(type);
    const names = new Set([...this.model.nodes, ...this.model.resources].map(e => e.name));
    let i = 1;
    while (names.has(TYPES[type].label + ' ' + i)) i++;
    const name = TYPES[type].label + ' ' + i;
    this.edit(model => {
      if (type === 'resource') model.resources.push({ id, name, ...TYPES[type].create(model) });
      else model.nodes.push({ type, id, name, ...TYPES[type].create(model) });
      this.move(id, { x, y });
    });
    return id;
  }

  // This is not a change on its own, see commit
  move(id, { x, y }) { this.model.layout[id] = { x: snap(x), y: snap(y) }; }

  remove(id) {
    this.edit(model => {
      model.nodes = model.nodes.filter(x => x.id !== id);
      model.resources = model.resources.filter(x => x.id !== id);
      model.connections = model.connections.filter(x => x.from !== id && x.to !== id);
      for (const x of model.nodes) {
        if (x.breakdown?.repairedBy === id) delete x.breakdown.repairedBy;
        if (x.resource === id) delete x.resource;
      }
      delete model.layout[id];
    });
  }

  removeConnection(index) { this.edit(model => model.connections.splice(index, 1)); }

  canConnect(fromId, toId) {
    const from = this.find(fromId), to = this.find(toId);
    if (!from || !to || from === to) return false;
    if (this.typeOf(from) === 'resource') return ['machine', 'seize', 'release'].includes(to.type);
    return from.type !== 'exit' && this.typeOf(to) !== 'resource' && to.type !== 'source';
  }

  // Connects two nodes, or assigns a resource to a node
  connect(fromId, toId) {
    if (!this.canConnect(fromId, toId)) return;
    const from = this.find(fromId), to = this.find(toId);
    this.edit(model => {
      if (this.typeOf(from) === 'resource') {
        if (to.type !== 'machine') to.resource = fromId;
        else if (to.breakdown) to.breakdown.repairedBy = fromId; else to.breakdown = createBreakdown(fromId);
        return;
      }
      if (model.connections.some(x => x.from === fromId && x.to === toId)) return;
      // only a branch has several ways
      if (from.type !== 'branch') model.connections = model.connections.filter(x => x.from !== fromId);
      model.connections.push({ from: fromId, to: toId, ...(from.routing === 'weighted' && { weight: 1 }) });
    });
  }

  setRouting(node, routing) {
    this.edit(model => {
      node.routing = routing;
      for (const x of model.connections) {
        if (x.from !== node.id) continue;
        if (routing === 'weighted') x.weight ??= 1; else delete x.weight;
      }
    });
  }
}

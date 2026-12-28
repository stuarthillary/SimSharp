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
  put: { label: 'Put', hint: 'Entities add items to a storage', create: model => ({ ...useSingle(model.storages), count: 1, whenFull: 'wait' }) },
  take: { label: 'Take', hint: 'Entities wait for items from a storage', create: model => ({ ...useSingle(model.storages), count: 1 }) },
  branch: { label: 'Branch', hint: 'Chooses one of several ways', create: () => ({ routing: 'weighted' }) },
  repeat: { label: 'Repeat', hint: 'Sends entities back a certain number of times', create: () => ({ times: 2 }) },
  split: { label: 'Split', hint: 'Splits entities into parts that move at the same time', create: () => ({}) },
  join: { label: 'Join', hint: 'Entities continue when all of their parts are here', create: () => ({}) },
  exit: { label: 'Exit', hint: 'Entities leave', create: () => ({}) },
  resource: { label: 'Resource', hint: 'Repairs machines or is seized by entities, e.g., technicians', create: () => ({ capacity: 1 }) },
  storage: { label: 'Storage', hint: 'Contains items that entities put in and take out', create: () => ({ capacity: 10, initial: 0 }) }
};
// the lists of the model that do not contain nodes
const LISTS = { resource: 'resources', storage: 'storages' };
function useSingle(storages) { return storages.length === 1 ? { storage: storages[0].id } : {}; }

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
    resources: [], storages: [], nodes: [], connections: [], layout: {}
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

  get items() { return [...this.model.nodes, ...this.model.resources, ...this.model.storages]; }
  find(id) { return this.items.find(x => x.id === id); }
  typeOf(item) { return item.type ?? (this.model.storages.includes(item) ? 'storage' : 'resource'); }
  nameOf(id) { return this.find(id)?.name || id; }

  // A file may contain errors that cannot be displayed. Returns whether there were any.
  correct() {
    const { model } = this;
    model.run ??= createModel().run;
    model.layout ??= {};
    let corrected = false;
    for (const list of ['resources', 'storages', 'nodes', 'connections']) {
      const items = (model[list] ?? []).filter(x => x);
      corrected ||= items.length !== (model[list]?.length ?? (list === 'storages' ? 0 : -1)); // there were no storages in older files
      model[list] = items;
    }
    const ids = new Set();
    for (const x of this.items) {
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
    place(model.storages, 420);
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
    const ids = new Set(this.items.map(x => x.id));
    let i = 1;
    while (ids.has(type + i)) i++;
    return type + i;
  }

  add(type, { x, y }) {
    const id = this.createId(type);
    const names = new Set(this.items.map(x => x.name));
    let i = 1;
    while (names.has(TYPES[type].label + ' ' + i)) i++;
    const name = TYPES[type].label + ' ' + i;
    this.edit(model => {
      if (LISTS[type]) model[LISTS[type]].push({ id, name, ...TYPES[type].create(model) });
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
      model.storages = model.storages.filter(x => x.id !== id);
      model.connections = model.connections.filter(x => x.from !== id && x.to !== id);
      for (const x of model.nodes) {
        if (x.breakdown?.repairedBy === id) delete x.breakdown.repairedBy;
        if (x.resource === id) delete x.resource;
        if (x.storage === id) delete x.storage;
      }
      delete model.layout[id];
    });
  }

  removeConnection(index) { this.edit(model => model.connections.splice(index, 1)); }

  canConnect(fromId, toId) {
    const from = this.find(fromId), to = this.find(toId);
    if (!from || !to || from === to) return false;
    if (this.typeOf(from) === 'resource') return ['machine', 'seize', 'release'].includes(to.type);
    if (this.typeOf(from) === 'storage') return ['put', 'take'].includes(to.type);
    if (this.typeOf(to) === 'storage') return ['put', 'take'].includes(from.type);
    return from.type !== 'exit' && this.typeOf(to) !== 'resource' && to.type !== 'source';
  }

  // When entities can follow a connection from this node, or null if there can be any number of connections. The usual one is ''.
  getRoles(node) {
    if (node.type === 'branch' || node.type === 'split') return null;
    if (node.type === 'repeat') return ['', 'again'];
    return node.patience || node.whenFull === 'giveUp' ? ['', 'gaveUp'] : [''];
  }

  // Whether there is a way between two nodes
  canReach(fromId, toId) {
    const visited = new Set(), open = [fromId];
    while (open.length > 0) {
      const id = open.pop();
      if (id === toId) return true;
      if (visited.has(id)) continue;
      visited.add(id);
      open.push(...this.model.connections.filter(x => x.from === id).map(x => x.to));
    }
    return false;
  }

  // Connects two nodes, or assigns a resource or storage to a node
  connect(fromId, toId) {
    if (!this.canConnect(fromId, toId)) return;
    const from = this.find(fromId), to = this.find(toId);
    this.edit(model => {
      if (this.typeOf(from) === 'resource') {
        if (to.type !== 'machine') to.resource = fromId;
        else if (to.breakdown) to.breakdown.repairedBy = fromId; else to.breakdown = createBreakdown(fromId);
        return;
      }
      if (this.typeOf(from) === 'storage') { to.storage = fromId; return; }
      if (this.typeOf(to) === 'storage') { from.storage = toId; return; }
      if (model.connections.some(x => x.from === fromId && x.to === toId)) return;
      const roles = this.getRoles(from);
      let role = '';
      if (roles) {
        const isUsed = x => model.connections.some(c => c.from === fromId && (c.role ?? '') === x);
        // the way back leads to a node from which entities come
        const preferred = from.type === 'repeat' && this.canReach(toId, fromId) ? 'again' : '';
        role = !isUsed(preferred) ? preferred : roles.find(x => !isUsed(x)) ?? (from.type === 'repeat' ? preferred : roles.at(-1));
        model.connections = model.connections.filter(x => x.from !== fromId || (x.role ?? '') !== role);
      }
      model.connections.push({ from: fromId, to: toId, ...(from.routing === 'weighted' && { weight: 1 }), ...(role && { role }) });
    });
  }

  // If there already is another connection with this role, they are exchanged
  setRole(connection, role) {
    const set = (x, value) => { if (value) x.role = value; else delete x.role; };
    this.edit(model => {
      const other = model.connections.find(x => x !== connection && x.from === connection.from && (x.role ?? '') === role);
      if (other) set(other, connection.role);
      set(connection, role);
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

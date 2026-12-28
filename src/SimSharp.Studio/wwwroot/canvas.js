// Draws a model and the states of its elements during a run. It neither knows about time nor changes the model.
import { DURATIONS, TYPES } from './document.js';

const WIDTH = 120, HEIGHT = 64, GAP = 24, MOVE_MS = 300;
const MAX_ACTIVE = 4, PER_ROW = 5;
const UNITS = { seconds: 's', minutes: 'min', hours: 'h', days: 'd' };
const ROLES = { again: 'again', gaveUp: 'gives up' };
const PASSIVE = ['resource', 'storage']; // entities do not go there
const ROUTING = { weighted: 'random', roundRobin: 'in turns', leastBusy: 'least busy' };

const svg = (name, attributes = {}, text) => {
  const e = document.createElementNS('http://www.w3.org/2000/svg', name);
  for (const [key, value] of Object.entries(attributes)) if (value != null) e.setAttribute(key, value);
  if (text != null) e.textContent = text;
  return e;
};
const shorten = (text, length) => text.length > length ? text.slice(0, length - 1) + '…' : text;
const place = (e, { x, y }) => { e.style.transform = `translate(${x}px, ${y}px)`; };

export class Canvas {
  constructor(root) {
    this.root = root;
    this.view = { x: 0, y: 0, scale: 1 };
    this.entities = new Map(); // the displayed ones by their id
    this.elements = new Map();
    this.states = new Map(); // empty while the model is edited
    this.model = null;
    this.drawing = svg('g');
    this.layer = svg('g', { class: 'entities' });
    this.line = svg('line', { class: 'preview', visibility: 'hidden' });
    root.replaceChildren(this.createMarker(), this.drawing, this.layer, this.line);
    new ResizeObserver(() => this.applyView()).observe(root);
  }

  createMarker() {
    const defs = svg('defs'), marker = svg('marker', { id: 'arrow', viewBox: '0 0 8 8', refX: 8, refY: 4, markerWidth: 7, markerHeight: 7, orient: 'auto' });
    marker.append(svg('path', { d: 'M0,0 L8,4 L0,8 Z', class: 'arrow' }));
    defs.append(marker);
    return defs;
  }

  // The view does not depend on the elements, so that nothing moves away from the pointer
  applyView() {
    const { clientWidth: width, clientHeight: height } = this.root, { x, y, scale } = this.view;
    if (width > 0 && height > 0) this.root.setAttribute('viewBox', [x, y, width / scale, height / scale].join(' '));
  }
  setView(view) {
    this.view = view;
    this.applyView();
  }
  toModel(clientX, clientY) {
    const { left, top } = this.root.getBoundingClientRect(), { x, y, scale } = this.view;
    return { x: x + (clientX - left) / scale, y: y + (clientY - top) / scale };
  }
  zoom(factor, clientX, clientY) {
    const scale = Math.min(3, Math.max(.2, this.view.scale * factor));
    const { left, top } = this.root.getBoundingClientRect(), { x, y } = this.toModel(clientX, clientY);
    this.setView({ scale, x: x - (clientX - left) / scale, y: y - (clientY - top) / scale }); // the point below the pointer remains there
  }
  fit() {
    const { clientWidth: width, clientHeight: height } = this.root;
    const all = this.model ? this.items.map(x => this.model.layout[x.id]) : [];
    if (all.length === 0) return this.setView({ x: 0, y: 0, scale: 1 });
    const xs = all.map(p => p.x), ys = all.map(p => p.y);
    const left = Math.min(...xs) - 90, right = Math.max(...xs) + 90, top = Math.min(...ys) - 100, bottom = Math.max(...ys) + 110;
    const scale = Math.max(.2, Math.min(1.5, width / (right - left), height / (bottom - top)));
    this.setView({ scale, x: (left + right) / 2 - width / scale / 2, y: (top + bottom) / 2 - height / scale / 2 });
  }

  get items() { return [...this.model.nodes, ...this.model.resources, ...this.model.storages]; }

  // selection is { id } of an element, { connection } with its index, or null
  render(model, { selection = null, problems = new Set(), editable = true } = {}) {
    this.model = model;
    this.elements.clear();
    this.drawing.replaceChildren();
    for (const x of model.nodes) {
      const from = model.layout[x.resource ?? x.storage ?? x.breakdown?.repairedBy], to = model.layout[x.id];
      if (from) this.drawing.append(svg('line', { class: 'repair', x1: from.x, y1: from.y, x2: to.x, y2: to.y }));
    }
    model.connections.forEach((x, i) => this.drawConnection(x, i, selection?.connection === i));
    for (const x of this.items) this.drawElement(x, { isSelected: selection?.id === x.id, hasProblem: problems.has(x.id), editable });
    for (const [id, state] of this.states) this.showStatus(state, this.elements.get(id));
    this.root.classList.toggle('editable', editable);
  }

  drawConnection(connection, index, isSelected) {
    const { layout, nodes, connections } = this.model;
    const from = layout[connection.from], to = layout[connection.to];
    let d, label;
    if (to.x <= from.x && Math.abs(to.y - from.y) < HEIGHT) {
      // backwards, above the nodes
      const y = Math.min(from.y, to.y) - HEIGHT / 2 - 46;
      const start = from.x + 15, end = to.x - 15;
      d = `M${start},${from.y - HEIGHT / 2} C${start},${y} ${end},${y} ${end},${to.y - HEIGHT / 2}`;
      label = { x: (start + end) / 2, y: (from.y + to.y) / 2 - HEIGHT / 2 - 40 };
    } else {
      // between the borders of the nodes
      const dx = to.x - from.x, dy = to.y - from.y;
      const share = Math.min(WIDTH / 2 / Math.abs(dx || 1e-9), HEIGHT / 2 / Math.abs(dy || 1e-9), .5);
      const start = { x: from.x + dx * share, y: from.y + dy * share }, end = { x: to.x - dx * share, y: to.y - dy * share };
      if (Math.abs(dy) >= HEIGHT && connections.some(x => x.from === connection.to && x.to === connection.from)) {
        // next to the one in the opposite direction
        const length = Math.hypot(dx, dy), aside = { x: -dy / length * 9, y: dx / length * 9 };
        for (const p of [start, end]) { p.x += aside.x; p.y += aside.y; }
      }
      d = `M${start.x},${start.y} L${end.x},${end.y}`;
      label = { x: (start.x + end.x) / 2, y: (start.y + end.y) / 2 - 7 };
    }
    const g = svg('g', { class: isSelected ? 'way selected' : 'way', 'data-connection': index });
    g.append(svg('path', { d, class: 'hit' }), svg('path', { d, class: 'connection', 'marker-end': 'url(#arrow)' }));

    const node = nodes.find(x => x.id === connection.from);
    if (connection.role) g.append(svg('text', { ...label, class: 'muted label' }, node.type === 'put' ? 'if full' : ROLES[connection.role]));
    if (node.routing === 'weighted') {
      const total = connections.filter(x => x.from === node.id).reduce((sum, x) => sum + (x.weight ?? 1), 0);
      if (total > 0) g.append(svg('text', { ...label, class: 'muted label' }, Math.round((connection.weight ?? 1) / total * 1000) / 10 + '%'));
    }
    this.drawing.append(g);
  }

  drawElement(item, { isSelected, hasProblem, editable }) {
    const { x, y } = this.model.layout[item.id], name = item.name || item.id, type = item.type ?? (this.model.storages.includes(item) ? 'storage' : 'resource');
    const g = svg('g', { class: ['element', isSelected && 'selected', hasProblem && 'problem'].filter(Boolean).join(' '), 'data-id': item.id });
    const box = svg('rect', { class: 'box', x: x - WIDTH / 2, y: y - HEIGHT / 2, width: WIDTH, height: HEIGHT, rx: PASSIVE.includes(type) ? 0 : 8 });
    const status = svg('text', { x, y: y + 26, class: 'muted' }, this.describe(item, type));
    const more = svg('text', { x: x + WIDTH / 2 - 6, y: y + 4 });
    const waiting = svg('text', { x, y: y + HEIGHT / 2 + (PASSIVE.includes(type) ? 16 : 14 + 2 * GAP + 6), class: 'muted' });
    g.append(svg('title', {}, name), box, svg('text', { x, y: y - 16, class: 'title' }, shorten(name, 16)), status, more, waiting);
    if (this.states.size === 0) g.append(svg('text', { x, y: y + 5, class: 'muted kind' }, TYPES[type].label.toLowerCase()));
    if (hasProblem) g.append(svg('text', { x: x - WIDTH / 2 + 10, y: y - 16, class: 'warning' }, '⚠'));
    if (editable && type !== 'exit') g.append(svg('circle', { class: 'port', 'data-port': item.id, cx: x + WIDTH / 2, cy: y, r: 7 }));
    this.drawing.append(g);
    this.elements.set(item.id, { type, item, box, status, more, waiting });
  }

  // The settings that matter most, while there is no run
  describe(item, type) {
    const duration = x => x ? Number(DURATIONS[x.type].mean(x).toPrecision(3)) + ' ' + UNITS[this.model.timeUnit] : '?';
    const units = item.capacity > 1 ? ' × ' + item.capacity : '';
    const nameOf = (items, id, missing) => items.find(x => x.id === id)?.name || id || missing;
    switch (type) {
      case 'source': return 'every ' + duration(item.interarrival);
      case 'machine': return duration(item.processing) + (item.batchSize ? ' for ' + item.batchSize : '') + units;
      case 'delay': return duration(item.duration);
      case 'seize':
      case 'release': return shorten(nameOf(this.model.resources, item.resource, 'no resource'), 16);
      case 'put': return shorten('+' + item.count + ' ' + nameOf(this.model.storages, item.storage, 'no storage'), 18);
      case 'take': return shorten('−' + item.count + ' ' + nameOf(this.model.storages, item.storage, 'no storage'), 18);
      case 'repeat': return item.times + (item.maxTimes ? '–' + item.maxTimes : '') + ' times';
      case 'storage': return item.capacity ? 'space for ' + item.capacity : 'no limit';
      case 'branch': return ROUTING[item.routing];
      case 'split':
      case 'join':
      case 'exit': return '';
      default: return item.capacity + ' available';
    }
  }

  // Displays a line from an element to a position in the model, or hides it
  showLine(fromId, to, isValid) {
    this.line.setAttribute('visibility', fromId ? 'visible' : 'hidden');
    if (!fromId) return;
    const from = this.model.layout[fromId];
    for (const [key, value] of Object.entries({ x1: from.x + WIDTH / 2, y1: from.y, x2: to.x, y2: to.y })) this.line.setAttribute(key, value);
    this.line.classList.toggle('valid', isValid);
  }

  // Removes everything that belongs to a run
  clear() {
    this.states.clear();
    this.entities.clear();
    this.layer.replaceChildren();
  }

  // Displays the given states, the last one of each element is the current one
  update(states) {
    if (states.length === 0) return;
    const { layout } = this.model;
    const left = new Map(), created = new Set();
    for (const state of states) {
      const { type } = this.elements.get(state.id);
      if (type === 'exit') for (const x of state.activeItems) left.set(x.id, state.id);
      if (type === 'source') {
        for (let i = (this.states.get(state.id)?.total ?? 0) + 1; i <= state.total; i++) created.add(state.id + '/' + i);
      }
      this.states.set(state.id, state);
    }
    for (const id of new Set(states.map(x => x.id))) this.showStatus(this.states.get(id), this.elements.get(id));

    const targets = new Map();
    for (const state of this.states.values()) {
      const { type } = this.elements.get(state.id), { x, y } = layout[state.id];
      if (!['machine', 'delay', 'seize', 'put', 'take', 'split'].includes(type)) continue;
      const active = state.activeItems.slice(0, MAX_ACTIVE);
      active.forEach((item, i) => targets.set(item.id, { x: x + (i - (active.length - 1) / 2) * GAP, y, name: item.name }));
      state.waitingItems.forEach((item, i) => targets.set(item.id, {
        x: x + (i % PER_ROW - (PER_ROW - 1) / 2) * GAP, y: y + HEIGHT / 2 + 14 + Math.floor(i / PER_ROW) * GAP, name: item.name
      }));
    }
    for (const [id, target] of targets) {
      let e = this.entities.get(id);
      if (!e) {
        e = this.createEntity(id, target.name);
        // others were already there, but there was not enough space to display them. Parts come from the whole entity.
        const slash = id.lastIndexOf('/'), dot = id.lastIndexOf('.');
        place(e, created.has(id) ? layout[id.slice(0, slash)] : dot > slash && targets.get(id.slice(0, dot)) || target);
        e.getBoundingClientRect(); // otherwise, it would not move from there
      }
      place(e, target);
    }
    for (const [id, e] of this.entities) {
      if (targets.has(id)) continue;
      this.entities.delete(id);
      if (left.has(id)) {
        place(e, layout[left.get(id)]);
        e.style.opacity = 0;
        setTimeout(() => e.remove(), MOVE_MS);
      } else e.remove();
    }
  }

  // Displays the states after many changes that were not displayed, without any movements
  skipTo(states) {
    for (const x of states) this.states.set(x.id, x);
    this.entities.clear();
    this.layer.replaceChildren();
    this.update([...this.states.values()]);
  }

  createEntity(id, name) {
    const e = svg('g', { class: 'entity' });
    e.append(svg('title', {}, name), svg('circle', { r: 11 }), svg('text', { y: 3 }, id.slice(id.lastIndexOf('/') + 1)));
    this.entities.set(id, e);
    this.layer.append(e);
    return e;
  }

  showStatus(state, { type, item, box, status, more, waiting }) {
    const names = items => items.slice(0, 3).map(x => x.name).join(', ') + (items.length > 3 ? ', …' : '');
    const gaveUp = state.gaveUp > 0 && state.gaveUp + ' gave up';
    switch (type) {
      case 'source': status.textContent = state.total + ' created'; break;
      case 'exit': status.textContent = state.total + ' completed'; break;
      case 'delay': status.textContent = state.active + ' on the way'; break;
      case 'split': status.textContent = state.active + ' split up'; break;
      case 'storage': status.textContent = item.capacity ? `${state.active} of ${item.capacity}` : state.active + ' items'; break;
      case 'put':
      case 'take':
      case 'seize':
        status.textContent = state.waiting > 0 ? state.waiting + ' waiting' : 'nobody waits';
        waiting.textContent = gaveUp || '';
        break;
      case 'resource':
        status.textContent = `${state.active} of ${item.capacity} busy`;
        waiting.textContent = [state.active > 0 && 'for ' + names(state.activeItems), state.waiting > 0 && names(state.waitingItems) + ' waiting'].filter(Boolean).join('; ');
        break;
      case 'machine': {
        // there may be more than the capacity after that was reduced
        const isSingle = item.capacity === 1 && state.broken + state.active <= 1;
        const parts = [state.broken > 0 && (isSingle ? 'broken' : state.broken + ' broken'),
          state.active > 0 && (isSingle ? 'working' : state.active + ' working')].filter(Boolean);
        status.textContent = parts.join(', ') || 'idle';
        waiting.textContent = [state.waiting > state.waitingItems.length && state.waiting + ' waiting', gaveUp].filter(Boolean).join(', ');
      }
    }
    if (['machine', 'delay', 'split'].includes(type)) more.textContent = state.active > MAX_ACTIVE ? '…' : '';
    box.classList.toggle('broken', state.broken > 0);
    box.classList.toggle('working', !state.broken && state.active > 0 && (type === 'machine' || type === 'resource'));
  }
}

// Selecting, moving and connecting elements on the canvas, and dragging new ones from the palette.
import { TYPES } from './document.js';

const MIN_DRAG = 4; // pixels, less is a click

// editor: { document, isEditable, select(selection), render() }
export function addCanvasGestures(root, canvas, editor) {
  let gesture = null;

  const elementAt = e => document.elementFromPoint(e.clientX, e.clientY)?.closest('#canvas [data-id]')?.dataset.id;

  root.addEventListener('pointerdown', e => {
    if (gesture || e.button > 1) return;
    editor.commitInput();
    const start = { clientX: e.clientX, clientY: e.clientY, pointerId: e.pointerId, moved: false };
    const port = e.button === 0 && editor.isEditable && e.target.closest('[data-port]')?.dataset.port;
    const id = e.button === 0 && e.target.closest('[data-id]')?.dataset.id;
    const connection = e.button === 0 && e.target.closest('[data-connection]')?.dataset.connection;
    if (port) gesture = { ...start, type: 'connect', id: port };
    else if (id) {
      editor.select({ id });
      if (!editor.isEditable) return;
      gesture = { ...start, type: 'move', id, origin: editor.document.model.layout[id], before: editor.document.text };
    } else if (connection) return editor.select({ connection: Number(connection) });
    else gesture = { ...start, type: 'pan', view: canvas.view };
    root.setPointerCapture(e.pointerId);
    e.preventDefault(); // no selection of texts
  });

  root.addEventListener('pointermove', e => {
    if (e.pointerId !== gesture?.pointerId) return;
    const dx = e.clientX - gesture.clientX, dy = e.clientY - gesture.clientY;
    if (!gesture.moved && Math.hypot(dx, dy) < MIN_DRAG) return;
    gesture.moved = true;
    const { scale } = canvas.view;
    if (gesture.type === 'pan') canvas.setView({ scale, x: gesture.view.x - dx / scale, y: gesture.view.y - dy / scale });
    else if (gesture.type === 'move') {
      editor.document.move(gesture.id, { x: gesture.origin.x + dx / scale, y: gesture.origin.y + dy / scale });
      editor.render();
    } else canvas.showLine(gesture.id, canvas.toModel(e.clientX, e.clientY), editor.document.canConnect(gesture.id, elementAt(e)));
  });

  const end = e => {
    if (e.pointerId !== gesture?.pointerId) return;
    const { type, id, moved, before, origin } = gesture;
    gesture = null;
    const isCancelled = e.type === 'pointercancel';
    if (type === 'connect') {
      canvas.showLine(null);
      if (isCancelled) return;
      const target = elementAt(e);
      const isValid = moved && editor.document.canConnect(id, target);
      if (isValid) {
        editor.document.connect(id, target);
        // displays the settings that belong to the connection, those of a repair are at the machine
        editor.select({ id: editor.document.find(id).type ? id : target });
      } else if (!moved) editor.select({ id });
    } else if (type === 'move' && moved) {
      if (isCancelled) editor.document.model.layout[id] = origin;
      editor.render();
      editor.document.commit(before); // the whole movement is undone at once
    } else if (type === 'pan' && !moved) editor.select(null);
  };
  root.addEventListener('pointerup', end);
  root.addEventListener('pointercancel', end);

  root.addEventListener('wheel', e => {
    e.preventDefault();
    canvas.zoom(Math.exp(-e.deltaY / 500), e.clientX, e.clientY);
  }, { passive: false });
}

export function createPalette(root, canvasRoot, canvas, editor) {
  for (const [type, { label, hint }] of Object.entries(TYPES)) {
    const item = document.createElement('button');
    item.className = 'palette-item';
    item.dataset.type = type;
    item.title = hint;
    item.textContent = label;
    root.append(item);

    const add = (clientX, clientY) => {
      editor.commitInput();
      editor.select({ id: editor.document.add(type, canvas.toModel(clientX, clientY)) });
    };
    let ghost = null, start = null, wasDragged = false;
    item.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;
      start = e;
      wasDragged = false;
      item.setPointerCapture(e.pointerId);
    });
    item.addEventListener('pointermove', e => {
      if (!start || !ghost && Math.hypot(e.clientX - start.clientX, e.clientY - start.clientY) < MIN_DRAG) return;
      if (!ghost) {
        wasDragged = true;
        ghost = document.createElement('div');
        ghost.className = 'ghost';
        ghost.textContent = label;
        document.body.append(ghost);
      }
      ghost.style.transform = `translate(${e.clientX}px, ${e.clientY}px) translate(-50%, -50%)`;
    });
    const end = e => {
      ghost?.remove();
      const isOnCanvas = ghost && canvasRoot.contains(document.elementFromPoint(e.clientX, e.clientY));
      ghost = start = null;
      if (isOnCanvas && e.type === 'pointerup') add(e.clientX, e.clientY);
    };
    item.addEventListener('pointerup', end);
    item.addEventListener('pointercancel', end);
    // also for the keyboard, new elements do not cover each other
    item.addEventListener('click', () => {
      if (wasDragged) {
        wasDragged = false;
        return;
      }
      const { left, top, width, height } = canvasRoot.getBoundingClientRect();
      const { layout } = editor.document.model;
      const position = canvas.toModel(left + width / 2, top + height / 2);
      while (Object.values(layout).some(p => Math.abs(p.x - position.x) < 120 && Math.abs(p.y - position.y) < 64)) position.y += 80;
      editor.commitInput();
      editor.select({ id: editor.document.add(type, position) });
    });
  }
}

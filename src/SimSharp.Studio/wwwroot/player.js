// Requests a run in slices that are slightly ahead of what is displayed.
// How much is simulated in advance, in seconds of the display. It is short, because pausing and changing settings skip it
const AHEAD_S = .25;
const MAX_FRAME_S = 1; // playing does not catch up if the page was in the background

// Errors have a list of problems in the same format as those of a model
export async function send(method, url, body) {
  const fail = problems => { throw Object.assign(new Error(problems.map(x => x.message).join('\n')), { problems, status: response?.status }); };
  let response;
  try {
    response = await fetch(url, { method, headers: { 'Content-Type': 'application/json' }, body });
  } catch {
    fail([{ message: 'Sim# Studio cannot be reached. Is it still running?' }]);
  }
  const result = await response.json().catch(() => ({}));
  if (!response.ok) fail(result.problems ?? [{ message: 'The request has failed (' + response.status + ').' }]);
  return result;
}
export const post = (url, body) => send('POST', url, body);

export class Player {
  // onChange is called with the new states whenever something has changed, onResults with the results up to the displayed time, onError when the run cannot continue.
  // While it is fast-forwarded, the states are not displayed. Afterwards, onSkipped is called with the last ones
  constructor(run, { onChange, onSkipped, onResults, onError }) {
    this.url = '/api/runs/' + run.id;
    this.end = run.end;
    this.onChange = onChange;
    this.onSkipped = onSkipped;
    this.onResults = onResults;
    this.onError = onError;
    this.time = 0; // what is displayed
    this.now = 0; // what is simulated
    this.isSimulated = false;
    this.states = []; // those that are not displayed yet
    this.results = [];
    // either the time units ('time') or the changes ('changes') per second
    this.speed = { mode: 'time', value: 1 };
    this.playing = this.stepping = this.forwarding = this.closed = false;
    this.forward = null; // completed when it is not fast-forwarded anymore
    this.skipped = new Map(); // the last state of each element
    this.queue = Promise.resolve(); // there is only one request at a time
    this.pending = 0;
  }

  get finished() { return this.isSimulated && this.time >= this.end; }

  request(action, body) {
    this.pending++;
    const request = this.queue.then(async () => {
      if (this.closed) return;
      const result = await post(this.url + action, body);
      this.now = result.now;
      this.end = result.end;
      this.isSimulated = result.isFinished;
      this.states.push(...result.states);
      this.results.push(result.results);
    }).finally(() => this.pending--);
    this.queue = request.catch(() => {});
    return request;
  }

  load(action) {
    return this.request(action).catch(e => {
      const wasClosed = this.closed;
      this.close();
      if (!wasClosed) this.onError(e);
    });
  }

  show(time) {
    this.time = time;
    let count = 0;
    while (count < this.states.length && this.states[count].time <= time) count++;
    if (this.closed) return;
    const states = this.states.splice(0, count);
    if (this.forwarding) for (const x of states) this.skipped.set(x.id, x);
    this.onChange(this.forwarding ? [] : states);
    const results = this.results.splice(0, this.results.filter(x => x.time <= time).length).at(-1);
    if (results) this.onResults(results);
  }

  play() {
    if (this.playing || this.stepping || this.forwarding || this.closed || this.finished) return;
    this.playing = true;
    let last = performance.now();
    let budget = 1; // the number of changes to display, the first one immediately
    const tick = now => {
      if (!this.playing) return;
      const elapsed = Math.min(Math.max(0, now - last) / 1000, MAX_FRAME_S);
      last = now;
      const { mode, value } = this.speed;
      const ahead = value * Math.max(AHEAD_S, 2 * elapsed); // more if there are only a few frames per second
      const canLoad = this.pending === 0 && !this.isSimulated;
      let time;
      if (mode === 'time') {
        time = Math.min(this.time + elapsed * value, this.now);
        if (canLoad && this.now - time <= ahead / 2) this.load('/advance?until=' + (time + ahead));
      } else {
        // the time without any changes is skipped, everything that changes at the same time counts once
        const changes = [...new Set(this.states.map(x => x.time))];
        budget += elapsed * value;
        const count = Math.min(Math.floor(budget), changes.length);
        budget = Math.min(budget - count, 1); // it does not catch up if the simulation is too slow
        time = count > 0 ? changes[count - 1] : this.time;
        if (this.isSimulated && count === changes.length) time = this.end;
        const required = Math.floor(budget + ahead);
        if (canLoad && required > 0 && changes.length - count <= required / 2) this.load('/step?count=' + required);
      }
      if (this.isSimulated && time >= this.end) this.playing = false;
      this.show(time);
      if (this.playing) requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
    this.onChange([]);
  }

  // Afterwards, everything that was simulated is displayed, i.e., changes of the settings apply to what is visible
  async pause() {
    if (this.forwarding) {
      this.stopRequested = true;
      return this.forward;
    }
    this.playing = false;
    this.onChange([]);
    await this.queue;
    if (!this.playing && !this.closed) this.show(this.now);
  }

  // Continues until the next change
  async step() {
    if (this.stepping || this.forwarding || this.closed || this.finished) return;
    this.stepping = true;
    await this.pause();
    do await this.load('/step'); while (this.states.length === 0 && !this.isSimulated && !this.closed);
    this.stepping = false;
    if (!this.closed) this.show(this.now);
  }

  // Simulates as fast as possible until the end or until it is paused
  fastForward() {
    if (this.stepping || this.forwarding || this.closed || this.finished) return;
    this.playing = false;
    this.forwarding = true;
    this.stopRequested = false;
    this.forward = this.runForward();
  }
  async runForward() {
    this.onChange([]);
    await this.queue;
    this.show(this.now);
    while (!this.stopRequested && !this.isSimulated && !this.closed) {
      await this.load('/fast-forward');
      this.show(this.now);
    }
    this.forwarding = false;
    if (this.closed) return;
    this.onSkipped([...this.skipped.values()]);
    this.skipped.clear();
  }

  // Throws if the settings cannot be used, the run can continue with the previous ones
  async changeSettings(model) {
    await this.request('/settings', model);
    if (!this.closed) this.show(this.now);
  }

  close() { this.playing = this.forwarding = false; this.closed = true; }
}

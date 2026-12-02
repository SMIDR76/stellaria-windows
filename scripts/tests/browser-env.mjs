class MemoryStorage {
  #items = new Map();

  get length() {
    return this.#items.size;
  }

  key(index) {
    return [...this.#items.keys()][index] ?? null;
  }

  getItem(key) {
    return this.#items.has(key) ? this.#items.get(key) : null;
  }

  setItem(key, value) {
    this.#items.set(String(key), String(value));
  }

  removeItem(key) {
    this.#items.delete(key);
  }

  clear() {
    this.#items.clear();
  }
}

const timer =
  schedule =>
  (...args) => {
    const handle = schedule(...args);
    handle?.unref?.();
    return handle;
  };

export function installBrowserEnvironment({ languages = ['en-US'] } = {}) {
  const events = new EventTarget();
  Object.assign(globalThis, {
    localStorage: new MemoryStorage(),
    sessionStorage: new MemoryStorage(),
    window: globalThis,
    addEventListener: events.addEventListener.bind(events),
    removeEventListener: events.removeEventListener.bind(events),
    dispatchEvent: events.dispatchEvent.bind(events),
    location: { reload() {} },
    setInterval: timer(globalThis.setInterval),
    setTimeout: timer(globalThis.setTimeout),
  });
  Object.defineProperty(globalThis, 'navigator', {
    configurable: true,
    value: { language: languages[0], languages },
  });
}

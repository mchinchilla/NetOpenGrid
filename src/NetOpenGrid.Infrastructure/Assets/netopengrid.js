/* NetOpenGrid client runtime: Alpine.js component + HTMX wiring. ES2020, async/await only. */
(() => {
  'use strict';

  const THEME_KEY = 'netgrid:theme';
  const MAX_SEARCH = 200;
  // Prefix of the data endpoints, per grid: a grid mounted under a route with parameters (/c/{tenant}/grids) gets its
  // own, already filled in for the page that rendered it (/c/acme/grids). Without an id, the last one published.
  const PREFIX = (id) => (id !== undefined && window.__NETGRID__?.prefixes?.[id]) || window.__NETGRID__?.prefix || '/netgrid';
  const RANGE = '..';

  const isEmptyOp = (op) => op === 'is-empty' || op === 'is-not-empty';

  // Each grid ships its first-paint state as JSON in <template data-netgrid-state="{id}">: inert data, so a host with a strict
  // Content-Security-Policy (script-src 'self', no nonce) needs nothing special, and not a <script>, which htmx drops from
  // swapped content under allowScriptTags: false. 1.6.0–1.6.1 used <script type="application/json">; both are read. It is
  // filed under window.__NETGRID__ by grid id, the shape the rest of the runtime reads. Without an id, every block on the page.
  const readState = (id) => {
    const ng = (window.__NETGRID__ = window.__NETGRID__ || {});
    for (const block of document.querySelectorAll('template[data-netgrid-state], script[type="application/json"][data-netgrid-state]')) {
      if (id !== undefined && block.dataset.netgridState !== id) continue;
      let state;
      try {
        state = JSON.parse(block.content ? block.content.textContent : block.textContent);
      } catch {
        continue;
      }

      for (const key of ['initial', 'columns', 'filterHeaders', 'virtual', 'views']) {
        ng[key] = ng[key] || {};
        if (key in state) ng[key][state.id] = state[key];
      }

      // Told only when it is not the default, so a block without the key must clear what an earlier render of the
      // same id left (the same grid alone on the next page, after an htmx swap).
      for (const key of ['url', 'detached', 'deferred']) {
        ng[key] = ng[key] || {};
        ng[key][state.id] = state[key];
      }

      ng.locale = state.locale;
      ng.prefix = state.prefix;
      ng.prefixes = ng.prefixes || {};
      if (state.prefix) ng.prefixes[state.id] = state.prefix;
    }
  };

  const splitFilterTokens = (raw) => {
    if (!raw.includes('[')) return raw.split(',');
    const tokens = [];
    let depth = 0;
    let start = 0;
    for (let i = 0; i < raw.length; i++) {
      const c = raw[i];
      if (c === '[') depth++;
      else if (c === ']') depth--;
      else if (c === ',' && depth === 0) {
        tokens.push(raw.slice(start, i).trim());
        start = i + 1;
      }
    }
    tokens.push(raw.slice(start).trim());
    return tokens.filter((t) => t.length > 0);
  };

  const FALLBACK = {
    'records.one': '1 record',
    'records.many': '{n} records',
    'range.empty': 'No records',
    'range.format': '{from}-{to} of {total}',
    'records.manyCapped': 'more than {n} records',
    'range.formatCapped': '{from}-{to} of more than {total}',
    'range.keysetPage': '{n} on this page',
    'filter.values.more': 'Showing the first {shown} values. Type to search for more.',
    'chips.between': 'between {from} and {to}',
    'chips.from': 'from {from}',
    'chips.to': 'up to {to}',
    'ops.between': 'between',
    'select.selected.one': '1 selected',
    'select.selected.many': '{n} selected',
    'bulk.unavailable': 'Not available for some of the selected rows',
    'bulk.confirm.one': '{action}: apply to the selected row?',
    'bulk.confirm.many': '{action}: apply to the {n} selected rows?',
    'chips.remove': 'Remove filter',
    'chips.invalid': 'This value is not valid for the column, so the filter matches nothing. Click to remove it.',
    'chips.anyOf': 'any of {values}',
    'chips.anyOfMore': 'any of {values} +{n}',
    'filter.values.truncated': 'Showing {shown} of {total} values',
    'ops.equals': 'equals',
    'ops.not-equals': 'not equals',
    'ops.contains': 'contains',
    'ops.starts-with': 'starts with',
    'ops.ends-with': 'ends with',
    'ops.gt': 'greater than',
    'ops.gte': 'greater or equal',
    'ops.lt': 'less than',
    'ops.lte': 'less or equal',
    'ops.is-empty': 'is empty',
    'ops.is-not-empty': 'is not empty',
    'detail.loading': 'Loading...',
    'detail.error': 'Could not load the detail.',
    'detail.retry': 'Retry'
  };

  const L = (key, vars) => {
    let out = window.__NETGRID__?.locale?.[key] || FALLBACK[key] || key;
    if (vars) {
      for (const [k, v] of Object.entries(vars)) {
        out = out.replaceAll(`{${k}}`, String(v));
      }
    }
    return out;
  };

  const parseInValues = (json) => {
    try {
      const parsed = JSON.parse(json);
      return Array.isArray(parsed) ? parsed.map(String) : [];
    } catch {
      return [];
    }
  };

  // Every query-string parameter a grid keeps in the address. Anything else there belongs to the host page — a
  // filter form it renders above the grid, an ?embed=1 flag, a deep link of its own — or to another grid of the
  // page, and is carried through by otherParams below.
  // MUST list every key toParams can emit. A missing one is treated as the host's and gets
  // re-appended on each address-bar write, so the query string grows without bound and the
  // server receives two contradictory values. HostParamPreservationTests reads the keys back
  // out of toParams and fails if this set does not cover them.
  const GRID_PARAMS = new Set([
    'page', 'pageSize', 'sort', 'filter', 'q', 'groupby', 'expand', 'cols', 'hide', 'cursor',
  ]);

  // Where a grid keeps its state in the address (the `url` of its state block; GridUrlState on the server):
  //   root      the plain parameters, as a single grid always has: page, sort, filter…
  //   prefixed  parameters of its own: tops.page, tops.sort… (state.urlPrefix is 'tops')
  //   none      nowhere: it neither reads the address nor writes it.
  // The prefix exists in the address only. toParams never has it: the /rows and /values requests, the export URL,
  // a saved view and the `query` of netgrid:state are the same whatever page the grid is on.
  //
  // Which grid has which part of the address, by key ('' for root, the prefix otherwise): two live grids with one
  // key would overwrite each other's parameters, and that is reported when the second one starts.
  const urlOwners = new Map();
  const urlKeyOf = (state) => (state.urlMode === 'none' ? null : state.urlPrefix);

  // A master grid (WithRowDetail(url, target)) keeps one more thing in the address, the row whose detail is in the
  // panel. It is the address's only: toParams never has it, so no request, export, saved view or event carries it.
  const DETAIL_PARAM = 'detail';

  // The fragment a master put in its panel, by panel element: a master that is replaced on its own (an htmx swap of
  // the grid, not of the panel) finds its detail still there and takes it back as it is.
  const panelHolds = new WeakMap();

  // The selection a grid had last told the page about when it went away, by grid id. The grid that starts in its
  // place has nothing selected, and says so: a page that showed "2 selected" hears of the 0.
  const bequeathed = new Map();
  const addressName = (state, name) => GRID_PARAMS.has(name) || (name === DETAIL_PARAM && Boolean(state.detailTarget));

  // Whether a parameter of the address is this grid's.
  //   root      a name of GRID_PARAMS; 'cursor' only when this grid pages by keyset (anywhere else it is the host's).
  //             Asked of the grid, not of the document: next to a keyset grid that has a prefix, a root grid that
  //             pages by number still leaves the host's cursor alone.
  //   prefixed  exactly prefix + '.' + a name of GRID_PARAMS: 'tops.tab' is the host's, and so is 'topsy.sort'.
  //   none      nothing.
  // 'detail' counts as a name only for a grid whose rows open their detail in a panel; anywhere else it is the host's.
  const ownsParam = (state, key) => {
    if (state.urlMode === 'none') return false;
    if (state.urlMode === 'prefixed') {
      const lead = state.urlPrefix + '.';
      return key.startsWith(lead) && addressName(state, key.slice(lead.length));
    }
    return addressName(state, key) && (key !== 'cursor' || state.isKeyset?.() === true);
  };

  // What the address has for this grid, under the plain names seedFromParams reads.
  const readAddress = (state) => {
    const address = new URLSearchParams(window.location.search);
    if (state.urlMode === 'root') return address;

    const params = new URLSearchParams();
    if (state.urlMode === 'prefixed') {
      const lead = state.urlPrefix + '.';
      for (const [key, value] of address) {
        if (ownsParam(state, key)) params.append(key.slice(lead.length), value);
      }
    }
    return params;
  };

  // What this grid writes in the address: its own query (and the active row of a master), under its prefix when
  // it has one.
  const ownAddress = (state) => {
    const own = toParams(state);
    const active = state.addressDetail?.();
    if (active) own.set(DETAIL_PARAM, active);
    if (state.urlMode === 'root') return own;

    const params = new URLSearchParams();
    for (const [key, value] of own) params.append(`${state.urlPrefix}.${key}`, value);
    return params;
  };

  // What the address has that is not this grid's: the host page's parameters and the other grids'.
  //
  // toParams() builds the query from grid state alone, which silently drops whatever else is in
  // the URL: a filter bar above the grid loses its values the moment the user pages or
  // sorts, an embedded grid loses ?embed=1 (reloading that iframe brings the standalone
  // chrome back inside the host's page), and the grid next to this one loses its sort.
  //
  // Deliberately NOT merged inside toParams. That function also builds the /values
  // fetches, the export URL and the query stored in a saved view, so merging there would
  // bake whatever happened to be in the URL into persisted state. Only the address bar carries them.
  const otherParams = (state) => {
    const params = new URLSearchParams();
    for (const [key, value] of new URLSearchParams(window.location.search)) {
      if (!ownsParam(state, key)) params.append(key, value);
    }
    return params;
  };

  // Whether a parameter of the address that is not this grid's is the state of another grid of the page, as far as
  // this grid can tell: a plain grid parameter seen from a grid that does not use the plain ones, or a parameter of
  // a grid that is alive.
  const isGridState = (state, key) => {
    if (GRID_PARAMS.has(key) && state.urlMode !== 'root') return true;
    for (const owner of urlOwners.values()) {
      if (owner.state && ownsParam(owner.state, key)) return true;
    }
    return false;
  };

  function toParams(state, excludeField) {
    const params = new URLSearchParams();
    if (state.page > 1) params.set('page', String(state.page));
    // Keyset paging: the position is the cursor, never a page number.
    if (state.cursor) params.set('cursor', state.cursor);
    if (!state.pageSizeLocked) params.set('pageSize', String(state.pageSize));
    for (const sort of state.sorts) {
      params.append('sort', `${sort.field}:${sort.dir}`);
    }
    for (const [field, filter] of Object.entries(state.filters)) {
      if (!filter || field === excludeField) continue;
      if (isEmptyOp(filter.op)) {
        params.append('filter', `${field}:${filter.op}`);
      } else {
        params.append('filter', `${field}:${filter.op}:${filter.value}`);
      }
    }
    if (state.q) params.set('q', state.q.slice(0, MAX_SEARCH));
    if (state.groupBy.length) params.set('groupby', state.groupBy.join(','));
    if (state.expanded.length) params.set('expand', state.expanded.join(','));
    // Pinning moves columns to the edges, so the order sent is the effective one; it is only sent
    // when it differs from the server's default (or the user reordered columns).
    const order = state.effectiveColumnOrder?.() ?? state.columnOrder ?? [];
    if (order.length && (state.columnOrder?.length || order.join(',') !== (state.defaultColumnOrder ?? []).join(','))) {
      params.set('cols', order.join(','));
    }
    if (state.hiddenColumns?.length) params.set('hide', state.hiddenColumns.join(','));
    return params;
  }

  // One record per live grid, keyed by grid id (the id of its root element): everything the runtime keeps about a grid
  // outside Alpine's reactive state (large strings, Maps, timers and controllers neither need nor should pay for it).
  // A grid holds its own record (own()) and never looks it up by id: when an htmx swap puts a new grid with the same
  // id in the document before Alpine destroys the old one, each keeps working on its own record, and the old one's
  // late clean-up, or the answer to a request it left in flight, cannot touch the grid that now has the id.
  //   inflight   the /rows request in flight. One per grid: cancelling a fetch is silent, where every htmx abort was
  //              logged as an error (htmx:sendAbort), and without a `source` all the grids of a page shared the queue
  //              of <body>, so the pending request of one discarded another's.
  //   life       aborted when the grid goes away: its listeners outside its own markup and its value-list requests.
  //   listTimer  debounce of the value list's server search.
  //   virtual    virtual-scroll bookkeeping: the blocks in memory, their heights, the fetches of the current query.
  //   detail     row detail: which rows are open (by detail URL, so they stay open across a sort, a refresh or a
  //              virtual block coming back), the fragments already fetched (a small LRU, so expanding again costs
  //              no request) and the fetches in flight (one per URL, aborted when the row collapses). `wanted` is
  //              the active row the address names, until the master settles it (restorePanel); `restored` is the
  //              one it opened from the address and not because the user asked.
  //   selection  the last selection announced to the host (netgrid:selection fires on real changes only), the query
  //              on screen, the keys that were on screen after the last swap, whether the host asked for the rows
  //              being loaded, and the bulk actions each selected row admits (kept for rows no longer in the DOM:
  //              another page, or a block a virtual scroll has dropped).
  //   announced  the grid's own query (no host parameters) as the host page was last told of it: netgrid:state fires
  //              when it really changed. Undefined while the grid is still starting.
  //   observers  what must be disconnected with the grid (the filter popover's ResizeObserver, `visible`).
  //   visible    the IntersectionObserver of a grid that waits to be seen before it loads; null once it loaded.
  //   urlKey     the part of the address this grid has (see urlOwners); null when it has none.
  //   state      the component itself, for the functions that work on another grid of the page (its part of the
  //              address, when its panel is replaced).
  const DETAIL_CACHE = 50;
  const instances = new Map();
  const newInstance = (id) => ({
    id,
    alive: true,
    root: null,
    inflight: null,
    life: new AbortController(),
    listTimer: null,
    virtual: null,
    detail: { open: new Set(), cache: new Map(), inflight: new Map(), wanted: null, restored: null },
    selection: { announced: '[]', query: null, visible: new Set(), hostRefresh: false, bulk: new Map() },
    announced: undefined,
    observers: [],
    visible: null,
    urlKey: null,
    state: null,
    firstWrites: false
  });

  // The end of a grid: everything it left running is cancelled and nothing of it stays behind. With `own` (the
  // record of the grid that is going away) only that grid is ended, whoever has the id now; without it, the grid
  // that has the id. Ending a grid twice is the same as once.
  const teardownInstance = (id, own) => {
    const record = own ?? instances.get(id);
    if (!record) return;
    if (instances.get(id) === record) instances.delete(id);
    if (record.urlKey !== null && urlOwners.get(record.urlKey) === record) {
      urlOwners.delete(record.urlKey);
      // Another grid was on the same parameters (an error of the page, already said): they are that grid's now.
      for (const twin of instances.values()) {
        if (twin !== record && twin.alive && twin.urlKey === record.urlKey) {
          urlOwners.set(record.urlKey, twin);
          break;
        }
      }
    }
    if (!record.alive) return;
    if (record.selection.announced !== '[]') bequeathed.set(id, record.selection.announced);

    record.alive = false;
    record.life.abort();
    record.inflight?.abort();
    record.inflight = null;
    record.virtual?.controller.abort();
    record.virtual = null;
    for (const controller of record.detail.inflight.values()) controller.abort();
    record.detail.inflight.clear();
    record.detail.cache.clear();
    record.detail.open.clear();
    clearTimeout(record.listTimer);
    record.listTimer = null;
    for (const observer of record.observers) observer.disconnect();
    record.observers.length = 0;
    record.announced = undefined;
    record.state = null;
  };

  // A timer or a frame a grid asked for may come due after the grid is gone: then it does nothing.
  const whileAlive = (record, fn) => (...args) => {
    if (record.alive) fn(...args);
  };

  const cacheDetail = (ds, url, html) => {
    ds.cache.delete(url);
    ds.cache.set(url, html);
    if (ds.cache.size > DETAIL_CACHE) ds.cache.delete(ds.cache.keys().next().value);
  };

  // What decides which rows are on screen: page, page size, sort, filters, search, grouping.
  // A page-scoped selection (WithSelectionScope(Page)) is emptied when this changes.
  const selectionQuery = (state) => JSON.stringify([
    state.isVirtual?.() ? 1 : state.page, state.pageSize, state.sorts, state.filters, state.q, state.groupBy, state.cursor || ''
  ]);

  // Keyset paging. What a cursor belongs to: page size, sort, filters and search. When any of them changes the cursor
  // is dropped and the grid starts over at the first page (the server refuses such a cursor too).
  const keysetQuery = (state) => JSON.stringify([state.pageSize, state.sorts, state.filters, state.q]);

  // The one place the address bar is written (putAddress): the parameters a grid has there now go first and everything
  // else in the address after them, untouched. A grid that stays out of the address (none) writes nothing. Returns
  // what was left alone. `drop` names the parameters to take away with this write: what the address kept for the
  // detail grid of another row (see dropFragmentState).
  //
  // writeAddress is the address after a change of the grid's state, so it is also where the host page learns of it
  // (a grid out of the address still announces its change). `quiet` is the first load of a grid that waited to be
  // seen: the address already says what it is asked with, so it is left as it is. Returns the query of the /rows
  // request that follows: the grid's own state, never prefixed, and the host page's
  // parameters, which have always gone with it. The state of the other grids of the page stays out of it.
  const putAddress = (state, address, write = true, drop = null) => {
    const others = otherParams(state);

    if (write && state.urlMode !== 'none') {
      for (const [key, value] of others) {
        if (!drop?.(key)) address.append(key, value);
      }
      const query = address.toString();
      window.history.replaceState(null, '', `${window.location.pathname}${query ? '?' + query : ''}`);
    }

    return others;
  };

  const writeAddress = (state, quiet = false) => {
    const own = toParams(state);
    const others = putAddress(state, ownAddress(state), !quiet);

    state.announceState(own.toString());

    for (const [key, value] of others) {
      if (!isGridState(state, key)) own.append(key, value);
    }
    return own.toString();
  };

  // The grids inside an element that is about to be emptied or filled again (the panel of a master grid): each one
  // leaves the address and is ended here, not whenever Alpine notices its tree is gone. The detail of the next row
  // starts with nothing of the previous one's: no parameters, no request in flight, no claim on the id.
  const releaseGrids = (container) => {
    for (const root of container.querySelectorAll('[data-netgrid]')) {
      const inner = instances.get(root.id);
      if (!inner) continue;
      if (inner.state) putAddress(inner.state, new URLSearchParams());
      teardownInstance(root.id, inner);
    }
  };

  // Messages the host page may send, as a DOM event on this document or (from a same-origin
  // parent, when the grid lives in an iframe) through postMessage.
  const HOST_EVENTS = ['netgrid:refresh', 'netgrid:clear-selection', 'netgrid:busy', 'netgrid:activate'];

  // requestAnimationFrame never fires in a hidden tab (a grid opened in the background, a test
  // runner): run on the next frame or after 50 ms, whichever comes first, and only once.
  const nextFrame = (fn) => {
    let done = false;
    const run = () => {
      if (done) return;
      done = true;
      fn();
    };
    requestAnimationFrame(run);
    setTimeout(run, 50);
  };

  // Puts server HTML into the grid and lets htmx wire any hx-* in it. Plain innerHTML + process works the
  // same with htmx 2 (swap(target, html, spec)) and htmx 4 (swap(ctx)), whose swap APIs differ; Alpine's
  // own mutation observer initializes any x-data in the new nodes.
  // Sizes the server sends as data-ng-* (a host's min height, the virtual-scroll height, spacer rows): applied through
  // CSSOM, which a strict Content-Security-Policy allows, where a style attribute in the markup would be dropped.
  const applySizes = (root) => {
    if (!root) return;
    const targets = root.matches?.('[data-ng-height], [data-ng-min-height]') ? [root] : [];
    targets.push(...root.querySelectorAll('[data-ng-height], [data-ng-min-height]'));
    for (const el of targets) {
      if (el.dataset.ngHeight) el.style.height = el.dataset.ngHeight;
      if (el.dataset.ngMinHeight) el.style.minHeight = el.dataset.ngMinHeight;
    }
  };

  // The brand colour arrives as <meta name="netgrid-brand"> (an inline <style> would break a strict CSP).
  const applyBrand = () => {
    const brand = document.querySelector('meta[name="netgrid-brand"]')?.content;
    if (brand) document.documentElement.style.setProperty('--ng-brand', brand);
  };

  const swapHtml = (target, html) => {
    target.innerHTML = html;
    applySizes(target);
    if (typeof htmx !== 'undefined' && typeof htmx.process === 'function') htmx.process(target);
  };

  async function fetchRows(state, quiet = false) {
    if (typeof htmx === 'undefined') {
      throw new Error('NetOpenGrid: htmx is not loaded.');
    }

    const own = state.own();
    if (!own.alive) return;
    state.exportError = '';                  // the view changes: an export refusal said for the last one is old

    // The rows are asked for: whatever did it (the grid was seen, or its toolbar was used first), it stops watching.
    // It still waits until they are here: a first load that fails leaves it as it was, and netgrid:activate (or its
    // toolbar) asks again.
    const first = state.pending;
    if (first) {
      own.visible?.disconnect();
      own.visible = null;
    }

    if (state.isVirtual?.()) {
      // Virtual scroll: every query change starts over from block 0 at the top.
      state.page = 1;
      state.pageSize = state.virtualCfg.blockSize;
    }

    if (state.isKeyset?.()) {
      state.page = 1;
      const signature = keysetQuery(state);
      if (state.keysetSignature !== null && state.keysetSignature !== signature) state.cursor = '';
      state.keysetSignature = signature;
    }

    // The address bar is where everything that is not this grid's is carried through —
    // see otherParams for why this does not belong inside toParams.
    const query = writeAddress(state, quiet);

    const body = document.getElementById(`${state.id}-body`);
    if (!body) return;

    own.inflight?.abort();
    const controller = new AbortController();
    own.inflight = controller;

    state.loading = true;
    try {
      const response = await fetch(`${PREFIX(state.id)}/${state.id}/rows${query ? '?' + query : ''}`, {
        headers: { 'HX-Request': 'true' },
        signal: controller.signal
      });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const html = await response.text();
      if (controller.signal.aborted) return;
      if (first) state.pending = false;

      // The swap replaces every cell, focused one included: note it first so the keyboard
      // user lands back on the same row/column of the new rows.
      const refocus = body.contains(document.activeElement);
      swapHtml(body, html);
      state.applyRowsMeta(response.headers);
      // The server answered with the first page (a cursor it refused, or one whose rows are gone):
      // the address must not keep a cursor that no longer says where the grid is.
      if (state.isKeyset?.() && state.cursor && !state.meta.keyset.hasPrev) {
        state.cursor = '';
        writeAddress(state);
      }
      if (state.isVirtual?.()) state.virtualReset(body);
      else state.restoreDetails(true);
      state.syncRoving(refocus);
      state.afterRowsSwap();
    } catch (error) {
      if (error?.name !== 'AbortError') console.error('[netgrid] row fetch failed:', error);
    } finally {
      if (own.inflight === controller) {
        own.inflight = null;
        state.loading = false;
      }
    }
  }

  // Registered whether this script runs before Alpine starts (alpine:init) or after (a host that loads it later).
  const register = () => {
    const component = (id, record) => ({
      id,
      // Where this grid keeps its state in the address: see ownsParam.
      urlMode: 'root',
      urlPrefix: '',
      // The server painted no rows (WithDeferredLoad): they are asked for when the grid is first seen. See activate().
      pending: false,
      // Master and detail (WithRowDetail(url, target)): the selector of the element of the page that shows the detail
      // of the active row. Empty: the detail expands in a row underneath.
      detailTarget: '',
      q: '',
      page: 1,
      pageSize: 25,
      pageSizeLocked: true,
      sorts: [],
      filters: {},
      selected: [],
      filterValueLabels: {},
      invalidFilters: [],
      selectionScope: 'all',
      bulkBusy: false,
      bulkAllowed: null,
      meta: { total: 0, page: 1, pageSize: 25, pages: 1 },
      loading: false,
      cursorRow: 0,
      cursorCol: 0,
      columnWidths: {},
      resizing: false,
      hiddenColumns: [],
      columnsMenu: false,
      exportMenu: false,
      exportError: '',
      viewsMenu: false,
      groupDropActive: false,
      pinnedRightFields: [],
      virtualCfg: null,
      cursorAbs: null,
      pendingFocusRow: null,
      dragGroupField: null,
      serverViews: [],
      userViews: [],
      viewName: '',
      defaultColumnOrder: [],
      editing: null,
      editingOp: 'equals',
      editingValue: '',
      editingFrom: '',
      editingTo: '',
      cursor: '',
      keysetSignature: null,
      listRequested: {},
      listItems: {},
      listMeta: {},
      listSearch: '',
      columnOrder: null,
      pinnedFields: [],
      dragField: null,
      groupBy: [],
      expanded: [],

      get totalPages() {
        return Math.max(1, this.meta.pages);
      },

      isKeyset() {
        return Boolean(this.meta.keyset);
      },

      get hasPrevPage() {
        return this.isKeyset() ? Boolean(this.meta.keyset.hasPrev && this.meta.keyset.prev) : this.page > 1;
      },

      get hasNextPage() {
        return this.isKeyset() ? Boolean(this.meta.keyset.hasNext && this.meta.keyset.next) : this.page < this.totalPages;
      },

      // Keyset paging counts nothing, or counts up to a cap: the label says what is known and no more.
      keysetLabel(unknown) {
        if (this.meta.total === 0) return L('range.empty');
        if (this.meta.keyset.count === 'unknown') return unknown;
        if (this.meta.capped) return L('records.manyCapped', { n: this.cappedTotal() });
        return this.meta.total === 1 ? L('records.one') : L('records.many', { n: this.meta.total });
      },

      get rangeLabel() {
        if (this.pending) return '';
        if (this.isKeyset()) return this.keysetLabel(L('range.keysetPage', { n: this.meta.total }));
        if (this.meta.total === 0) return L('range.empty');
        const from = (this.page - 1) * this.pageSize + 1;
        const to = Math.min(this.page * this.pageSize, this.meta.total);
        if (this.meta.capped) {
          return L('range.formatCapped', { from, to, total: this.cappedTotal() });
        }
        return L('range.format', { from, to, total: this.meta.total });
      },

      // A capped count reports cap + 1; the label shows the cap itself ("more than 10,000").
      cappedTotal() {
        return Math.max(0, this.meta.total - 1);
      },

      get recordsLabel() {
        if (this.pending) return '';
        if (this.isKeyset()) return this.keysetLabel('');
        if (this.meta.capped) return L('records.manyCapped', { n: this.cappedTotal() });
        return this.meta.total === 1
          ? L('records.one')
          : L('records.many', { n: this.meta.total });
      },

      get selectedLabel() {
        return this.selected.length === 1
          ? L('select.selected.one')
          : L('select.selected.many', { n: this.selected.length });
      },

      get activeFilters() {
        return Object.entries(this.filters)
          .filter(([, f]) => f)
          .map(([field, f]) => ({
            field,
            label: `${this.columnHeader(field)} ${this.filterLabel(f, field)}`,
            invalid: this.invalidFilters.includes(field)
          }));
      },

      // The text of a filter chip after the column name. A value the server resolved a label for
      // (FilterValueLabels: an id shown as its number) reads as that label; any other value, such as
      // the id of a record that no longer exists, stays raw.
      filterLabel(f, field) {
        const labels = (field && this.filterValueLabels[field]) || {};
        const text = (value) => labels[value] ?? value;

        if (f.op === 'in') {
          const values = parseInValues(f.value).map(text);
          const shown = values.slice(0, 2).join(', ');
          return values.length > 2
            ? L('chips.anyOfMore', { values: shown, n: values.length - 2 })
            : L('chips.anyOf', { values: shown });
        }

        if (f.op === 'between') {
          const [from, to] = this.splitRange(f.value);
          if (from && to) return L('chips.between', { from, to });
          return from ? L('chips.from', { from }) : L('chips.to', { to });
        }

        const opText = L(`ops.${f.op}`);
        return `${opText}${isEmptyOp(f.op) ? '' : ` ${text(f.value)}`}`;
      },

      // A filter whose value does not fit its column ("abc" on a number, a broken id from an old
      // link) matches nothing: the server answers with no rows and names the field. The chip is
      // marked, so the user sees which filter emptied the grid and can remove it. The list is
      // replaced with every /rows response.
      filterChipTitle(entry) {
        return L(entry.invalid ? 'chips.invalid' : 'chips.remove');
      },

      applyInvalidFilters(json) {
        let fields = [];
        try {
          const parsed = json ? JSON.parse(json) : [];
          if (Array.isArray(parsed)) fields = parsed.map(String);
        } catch {
          /* malformed header: no chip is marked */
        }
        this.invalidFilters = fields;
      },

      // Labels arrive with the first paint (__NETGRID__.initial) and with every /rows response, so
      // they follow the filters wherever those come from: the popover, a saved view, a link.
      // Until the response lands a new value shows raw. A missing or broken header keeps what was
      // there: labels are keyed by value, so a stale entry can only name a value it belongs to.
      applyFilterLabels(json) {
        if (!json) return;
        try {
          const parsed = JSON.parse(json);
          if (parsed && typeof parsed === 'object') this.filterValueLabels = { ...this.filterValueLabels, ...parsed };
        } catch {
          /* malformed header: the chips keep showing what they have */
        }
      },

      get allPageSelected() {
        const ids = this.currentPageIds();
        return ids.length > 0 && ids.every((key) => this.selected.includes(key));
      },

      get editingLabel() {
        return this.editing === null ? '' : this.columnHeader(this.editing);
      },

      // How a field is named to the user: the header of its visible column, else the header of a
      // hidden column that can only be filtered (__NETGRID__.filterHeaders), else the field.
      columnHeader(field) {
        return this.columnInfo(field)?.header || window.__NETGRID__?.filterHeaders?.[id]?.[field] || field;
      },

      columnInfo(field) {
        const columns = window.__NETGRID__?.columns?.[id] || [];
        return columns.find((c) => c.field === field);
      },

      // This grid's bookkeeping (see instances). A method, never a property: Alpine must not make it reactive.
      own() {
        return record;
      },

      init() {
        // Two live grids with one id would read each other's state block and write each other's rows.
        const other = instances.get(id);
        if (other && other !== record && other.alive && other.root !== this.$el && other.root?.isConnected) {
          console.error(`[netgrid] Two grids with the id "${id}" are on this page. An id names one grid of a document: ` +
            'register the second one under another id.');
        }
        record.root = this.$el;
        record.state = this;
        instances.set(id, record);
        // What the grid this one replaces had told the page it had selected (see bequeathed). It may still be alive
        // (an htmx swap starts the new one first): then it is taken from it.
        const left = other && other !== record && other.alive ? other.selection.announced : bequeathed.get(id);
        if (other && other !== record) other.selection.announced = '[]';
        bequeathed.delete(id);
        if (left) record.selection.announced = left;
        this.detailTarget = this.$el.dataset.detailTarget || '';

        // Nothing is announced while the grid starts (record.announced is undefined): the first render is not a
        // change of state.
        readState(id);

        const url = window.__NETGRID__?.url?.[id];
        this.urlMode = url === 'none' ? 'none' : url?.prefix ? 'prefixed' : 'root';
        this.urlPrefix = this.urlMode === 'prefixed' ? String(url.prefix) : '';
        this.claimAddress(other);
        this.pending = window.__NETGRID__?.deferred?.[id] === true;
        applySizes(this.$el);
        const initial = window.__NETGRID__?.initial?.[id];
        if (initial) {
          const { filterLabels, invalidFilters, ...meta } = initial;
          this.meta = meta;
          this.filterValueLabels = filterLabels ?? {};
          this.invalidFilters = invalidFilters ?? [];
          this.page = initial.page ?? 1;
          this.pageSize = initial.pageSize ?? 25;
        }

        this.pageSizeLocked = false;
        this.virtualCfg = window.__NETGRID__?.virtual?.[id] ?? null;
        this.serverViews = window.__NETGRID__?.views?.[id] ?? [];
        this.defaultColumnOrder = (window.__NETGRID__?.columns?.[id] ?? []).map((c) => c.field);
        this.loadColumnOrder();
        this.loadUserViews();
        this.loadHiddenColumns();
        this.seedFromUrl();
        // The active row the address names is read before anything writes the address: see restorePanel.
        if (this.detailTarget) record.detail.wanted = readAddress(this).get(DETAIL_PARAM) || null;
        if (this.isKeyset()) {
          this.page = 1;
          // A cursor the server did not follow on this first paint (refused, or its rows are gone) leaves the address.
          // A detached grid was painted without the address, and one that waits to be seen without its rows: their
          // cursor has not been tried yet.
          if (this.cursor && !this.meta.keyset.hasPrev && !this.isDetached() && !this.pending) {
            this.cursor = '';
            writeAddress(this);
          }
          this.keysetSignature = keysetQuery(this);
        } else {
          this.cursor = '';
        }
        this.selectionScope = this.$el.dataset.selectionScope === 'page' ? 'page' : 'all';
        record.selection.query = selectionQuery(this);
        record.selection.visible = new Set(this.currentPageIds());
        this.$watch('selected', () => this.syncSelection());
        this.applyHeaderVisibility();
        this.loadPinnedState();
        this.applyPinStateAll();
        this.syncRoving(false);
        this.loadColumnWidths();

        // Every listener outside the grid's own markup goes away with the component (destroy): a host that swaps pages
        // with htmx starts a new grid on each visit, and the old one must not keep answering window/document events.
        const { signal } = record.life;
        window.addEventListener('resize', () => this.applyPinnedOffsets(), { signal });

        // The filter popover is position:fixed (see positionPopover), so it must follow its
        // header when the page, the card or any ancestor scrolls, and when the viewport resizes.
        const followPopover = () => {
          if (this.editing !== null) this.positionPopover(this.editing);
        };
        window.addEventListener('resize', followPopover, { signal });
        window.addEventListener('scroll', followPopover, { capture: true, passive: true, signal });

        if (this.isVirtual() && !this.pending) {
          // The server's first render is block 0 only when it used the block size on page 1
          // (a link or saved view may carry another pageSize): otherwise ask for block 0.
          const body = document.getElementById(`${this.id}-body`);
          if (this.page === 1 && this.meta.pageSize === this.virtualCfg.blockSize) {
            if (body) nextFrame(whileAlive(record, () => this.virtualReset(body)));
          } else {
            this.refresh();
          }
        }

        // The host page asks for fresh rows (e.g. after handling a row action):
        // document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'id' } })),
        // or from a same-origin parent: frame.contentWindow.postMessage({ type: 'netgrid:refresh', grid: 'id' }, origin).
        // A drag that ends outside any drop target must not leave a stale source behind.
        document.addEventListener('dragend', () => {
          this.dragField = null;
          this.dragGroupField = null;
          this.groupDropActive = false;
        }, { signal });

        // What the host page may ask for (see HOST_EVENTS). A message without `grid` goes to every
        // grid in this document.
        //   netgrid:refresh          fresh rows. The selection stays, minus the keys that were on screen
        //                            and are no longer in the rows; { keepSelection: false } empties it
        //                            instead. An explicit refresh means the data changed: cached details
        //                            are dropped too.
        //   netgrid:clear-selection  empties the selection.
        //   netgrid:busy             { busy: true|false } disables the selection bar while the host
        //                            works; the selection itself is left alone.
        //   netgrid:activate         loads a grid that waits to be seen (WithDeferredLoad) now: the host
        //                            showed its tab. Nothing for a grid that already has its rows.
        const onHostMessage = (type, data) => {
          if (data?.grid && data.grid !== this.id) return;
          if (type === 'netgrid:activate') {
            this.activate();
          } else if (type === 'netgrid:refresh') {
            // A grid still waiting to be seen has nothing to refresh: it loads fresh rows when it is.
            if (this.pending) return;
            if (data?.keepSelection === false) this.clearSelection();
            record.detail.cache.clear();
            const sel = record.selection;
            sel.hostRefresh = true;
            this.refresh().finally(() => {
              sel.hostRefresh = false;
            });
          } else if (type === 'netgrid:clear-selection') {
            this.clearSelection();
          } else if (type === 'netgrid:busy') {
            this.bulkBusy = data?.busy === true;
          }
        };
        for (const type of HOST_EVENTS) {
          document.addEventListener(type, (e) => onHostMessage(type, e.detail), { signal });
        }
        // Only a same-origin window is listened to: anything else is dropped unread.
        window.addEventListener('message', (e) => {
          if (e.origin !== window.location.origin) return;
          if (HOST_EVENTS.includes(e.data?.type)) onHostMessage(e.data.type, e.data);
        }, { signal });
        nextFrame(whileAlive(record, () => this.applyPinnedOffsets()));

        // The shell server-renders flat rows in the default column order. A saved/linked column
        // order or a groupby= deep link needs one refresh to show the requested view.
        if (this.columnOrder?.length || this.groupBy.length || this.hiddenColumns.length ||
            this.effectiveColumnOrder().join(',') !== this.defaultColumnOrder.join(',')) {
          this.applyHeaderOrder();
          // A grid that waits to be seen sends all of this with its one first request.
          if (!this.pending) this.refresh();
          else record.firstWrites = true;
        } else if (this.isDetached() && !this.pending && this.hasAddressState()) {
          // The server painted this grid without the address of the page (it is the detail of a row, fetched on
          // its own): what the address has for it is applied now.
          this.refresh();
        }

        // From here on a rewrite of the address with another query is a change of state (netgrid:state). A refresh that
        // init itself started above has already written the address, so it is part of this baseline.
        record.announced = toParams(this).toString();

        if (this.pending) this.awaitVisible();
        if (this.detailTarget) this.restorePanel();
        if (record.selection.announced !== '[]') this.syncSelection();
      },

      isDetached() {
        return window.__NETGRID__?.detached?.[id] === true;
      },

      // Whether the address has anything for this grid.
      hasAddressState() {
        for (const key of new URLSearchParams(window.location.search).keys()) {
          if (ownsParam(this, key)) return true;
        }
        return false;
      },

      // A grid that waits to be seen loads the first time its root is on screen: a hidden tab, a closed <details>
      // and a display:none container do not intersect, and neither does a grid far down the page. Where the browser
      // cannot tell, it loads at once.
      awaitVisible() {
        if (typeof IntersectionObserver === 'undefined') {
          this.activate();
          return;
        }

        const observer = new IntersectionObserver((entries) => {
          if (entries.some((entry) => entry.isIntersecting)) this.activate();
        });
        observer.observe(this.$el);
        record.visible = observer;
        record.observers.push(observer);
      },

      // Loads a grid that was waiting, once: one request with its whole state (what the address says for it, the
      // saved column order and the hidden columns). It is the first load, not a change: nothing is announced.
      // Like a grid painted with the page, it leaves the address alone, unless that grid would have written it (a
      // saved column order, hidden columns, a groupby= link).
      activate() {
        if (!this.pending || !record.alive || record.inflight) return;
        return fetchRows(this, !record.firstWrites);
      },

      // The one rule for a column order, the same as the server's (GridRuntime.ResolveColumnOrder):
      // keep the known visible fields without repeats, then add the visible columns the list
      // leaves out, in their default order. An order saved before the grid gained a column, or a
      // cols= link written by hand, would otherwise sort the header and the cells differently.
      // Null when nothing usable is listed (the default order applies).
      normalizeColumnOrder(order) {
        const known = this.defaultColumnOrder;
        const listed = Array.isArray(order)
          ? [...new Set(order.map(String))].filter((f) => known.includes(f))
          : [];
        if (listed.length === 0) return null;
        return [...listed, ...known.filter((f) => !listed.includes(f))];
      },

      // Needs defaultColumnOrder. A stale saved order is written back normalized, so it heals itself.
      loadColumnOrder() {
        let raw = null;
        try {
          raw = localStorage.getItem(`netgrid:cols:${id}`);
          this.columnOrder = this.normalizeColumnOrder(raw ? JSON.parse(raw) : null);
        } catch {
          this.columnOrder = null;
        }
        if (raw !== null && raw !== JSON.stringify(this.columnOrder)) this.saveColumnOrder();
      },

      saveColumnOrder() {
        try {
          if (this.columnOrder?.length) localStorage.setItem(`netgrid:cols:${id}`, JSON.stringify(this.columnOrder));
          else localStorage.removeItem(`netgrid:cols:${id}`);
        } catch {
          /* storage unavailable; the order stays session-only */
        }
      },

      // ---- Pinning: left, right or none ------------------------------------------------------
      // Stored explicitly as { left, right } so a column the server pins can be unpinned too.
      // The older format (a plain array of left pins) is still read.

      loadPinnedState() {
        const columns = window.__NETGRID__?.columns?.[id] || [];
        const serverLeft = columns.filter((c) => c.pin === true || c.pin === 'left').map((c) => c.field);
        const serverRight = columns.filter((c) => c.pin === 'right').map((c) => c.field);
        const known = new Set(columns.map((c) => c.field));

        let saved = null;
        try {
          saved = JSON.parse(localStorage.getItem(`netgrid:pins:${id}`) || 'null');
        } catch {
          saved = null;
        }

        if (Array.isArray(saved)) {
          this.pinnedFields = [...new Set([...serverLeft, ...saved])];
          this.pinnedRightFields = serverRight.filter((f) => !this.pinnedFields.includes(f));
        } else if (saved && typeof saved === 'object') {
          this.pinnedFields = (saved.left || []).filter((f) => known.has(f));
          this.pinnedRightFields = (saved.right || []).filter((f) => known.has(f) && !this.pinnedFields.includes(f));
        } else {
          this.pinnedFields = serverLeft;
          this.pinnedRightFields = serverRight;
        }
      },

      savePins() {
        try {
          localStorage.setItem(`netgrid:pins:${this.id}`, JSON.stringify({ left: this.pinnedFields, right: this.pinnedRightFields }));
        } catch {
          /* storage unavailable; pins stay session-only */
        }
      },

      pinSide(field) {
        if (this.pinnedFields.includes(field)) return 'left';
        if (this.pinnedRightFields.includes(field)) return 'right';
        return '';
      },

      isPinned(field) {
        return this.pinSide(field) !== '';
      },

      pinButtonClass(field) {
        const side = this.pinSide(field);
        if (side === 'left') return 'text-brand-600 dark:text-brand-400';
        if (side === 'right') return 'text-brand-600 dark:text-brand-400 -scale-x-100';
        return 'text-neutral-300 hover:text-neutral-500 dark:text-neutral-600 dark:hover:text-neutral-400';
      },

      pinLabel(field) {
        const side = this.pinSide(field);
        const key = side === '' ? 'pin.left.aria' : side === 'left' ? 'pin.right.aria' : 'pin.none.aria';
        return L(key, { field: this.columnHeader(field) });
      },

      // Left-pinned first, then the rest, then right-pinned: sticky needs pins at their edge.
      effectiveColumnOrder() {
        const base = this.normalizeColumnOrder(this.columnOrder) ?? this.defaultColumnOrder;
        const left = base.filter((f) => this.pinnedFields.includes(f));
        const right = base.filter((f) => this.pinnedRightFields.includes(f));
        const middle = base.filter((f) => !left.includes(f) && !right.includes(f));
        return [...left, ...middle, ...right];
      },

      // Never this.$el: inside a method called from an event handler, Alpine's $el is the element
      // the listener sits on (a <th>, a pin button, the <tbody>), not the grid's root.
      root() {
        return document.getElementById(this.id) ?? document.createElement('div');
      },

      // The rows endpoint only swaps the <tbody>, so a new column order must be applied to the
      // header cells here (after a drop, and on load when the order comes from localStorage).
      applyHeaderOrder() {
        const headerRow = this.root().querySelector('thead tr');
        const order = this.effectiveColumnOrder();
        if (!headerRow || !order?.length) return;
        for (const field of order) {
          const th = headerRow.querySelector(`th[data-field="${CSS.escape(field)}"]`);
          if (th) headerRow.appendChild(th);
        }

        // The actions column has no field: keep it last, after the reordered data columns.
        const actions = headerRow.querySelector('th[data-actions]');
        if (actions) headerRow.appendChild(actions);
      },

      // ---- Saved views --------------------------------------------------------------------
      // A view is the grid's own query string. Applying one resets every piece of view state
      // first, so nothing from the previous view (a filter, a hidden column) leaks into it.
      // Page and page size never decide which view is active.

      loadUserViews() {
        try {
          const saved = JSON.parse(localStorage.getItem(`netgrid:views:${this.id}`) || '[]');
          this.userViews = Array.isArray(saved)
            ? saved.filter((v) => v && typeof v.name === 'string' && typeof v.query === 'string')
            : [];
        } catch {
          this.userViews = [];
        }
      },

      saveUserViews() {
        try {
          localStorage.setItem(`netgrid:views:${this.id}`, JSON.stringify(this.userViews));
        } catch {
          /* storage unavailable; views last for this page only */
        }
      },

      normalizeQuery(query) {
        const params = new URLSearchParams(query);
        params.delete('page');
        params.delete('pageSize');
        params.sort();
        return params.toString();
      },

      currentQuery() {
        return this.normalizeQuery(toParams(this, null).toString());
      },

      isActiveView(query) {
        return this.normalizeQuery(query) === this.currentQuery();
      },

      activeViewName() {
        const current = this.currentQuery();
        if (current === '') return '';
        const match = [...this.userViews, ...this.serverViews].find((v) => this.normalizeQuery(v.query) === current);
        return match ? match.name : '';
      },

      async applyView(query) {
        this.sorts = [];
        this.filters = {};
        this.q = '';
        this.groupBy = [];
        this.expanded = [];
        this.columnOrder = null;
        this.hiddenColumns = [];

        this.seedFromParams(new URLSearchParams(query));
        this.page = 1;
        this.viewsMenu = false;

        this.applyHeaderOrder();
        this.applyHeaderVisibility();
        this.saveHiddenColumns();
        this.saveColumnOrder();

        await this.refresh();
      },

      saveCurrentView() {
        const name = this.viewName.trim().slice(0, 60);
        if (!name) return;

        const params = toParams(this, null);
        params.delete('page');
        params.delete('cursor');
        const view = { name, query: params.toString() };
        const same = (v) => v.name.toLocaleLowerCase() === name.toLocaleLowerCase();
        this.userViews = this.userViews.some(same)
          ? this.userViews.map((v) => (same(v) ? view : v))
          : [...this.userViews, view];

        this.saveUserViews();
        this.viewName = '';
      },

      deleteView(name) {
        this.userViews = this.userViews.filter((v) => v.name !== name);
        this.saveUserViews();
      },

      deleteViewLabel(name) {
        return L('views.delete.aria', { name });
      },

      // ---- Show/hide columns ---------------------------------------------------------------
      // The server leaves hidden columns out of the rows (hide=...), so colspans, totals and the
      // CSV export stay consistent; the header keeps every <th> and only toggles its hidden flag.

      loadHiddenColumns() {
        try {
          const saved = JSON.parse(localStorage.getItem(`netgrid:hidden:${this.id}`) || '[]');
          if (Array.isArray(saved)) this.hiddenColumns = saved.map(String);
        } catch {
          this.hiddenColumns = [];
        }
      },

      saveHiddenColumns() {
        try {
          localStorage.setItem(`netgrid:hidden:${this.id}`, JSON.stringify(this.hiddenColumns));
        } catch {
          /* storage unavailable; the choice stays in the URL only */
        }
      },

      allColumnFields() {
        return Array.from(this.root().querySelectorAll('thead th[data-field]'), (th) => th.dataset.field);
      },

      isHidden(field) {
        return this.hiddenColumns.includes(field);
      },

      canToggleColumn(field) {
        if (this.isHidden(field)) return true;
        return this.allColumnFields().filter((f) => !this.isHidden(f)).length > 1;
      },

      applyHeaderVisibility() {
        this.root().querySelectorAll('thead th[data-field]').forEach((th) => {
          th.hidden = this.isHidden(th.dataset.field);
        });
      },

      async toggleColumn(field) {
        if (!this.canToggleColumn(field)) return;
        this.hiddenColumns = this.isHidden(field)
          ? this.hiddenColumns.filter((f) => f !== field)
          : [...this.hiddenColumns, field];
        this.saveHiddenColumns();
        this.applyHeaderVisibility();
        await this.refresh();
      },

      async showAllColumns() {
        if (this.hiddenColumns.length === 0) return;
        this.hiddenColumns = [];
        this.saveHiddenColumns();
        this.applyHeaderVisibility();
        await this.refresh();
      },

      async togglePin(field) {
        const side = this.pinSide(field);
        const before = this.effectiveColumnOrder().join(',');

        this.pinnedFields = this.pinnedFields.filter((f) => f !== field);
        this.pinnedRightFields = this.pinnedRightFields.filter((f) => f !== field);
        if (side === '') this.pinnedFields.push(field);
        else if (side === 'left') this.pinnedRightFields.push(field);

        this.savePins();
        this.applyHeaderOrder();
        this.applyPinStateAll();

        // The column moved to (or away from) an edge: the rows must follow the header.
        if (this.effectiveColumnOrder().join(',') !== before) await this.refresh();
        else this.applyPinnedOffsets();
      },

      applyPinStateAll() {
        const fields = new Set(Array.from(this.root().querySelectorAll('thead th[data-field]'), (th) => th.dataset.field));
        for (const field of fields) {
          this.applyPinState(field, this.pinSide(field));
        }
      },

      applyPinState(field, side) {
        const bg = 'dark:bg-[color:color-mix(in_oklab,var(--color-neutral-800)_60%,var(--color-neutral-900))]';
        const th = ['sticky', 'z-30', 'border-neutral-200', 'bg-neutral-50', 'dark:border-neutral-800', bg];
        const td = ['sticky', 'z-10', 'border-neutral-100', 'bg-white', 'hover:bg-brand-50/40', 'dark:border-neutral-800/60', 'dark:bg-neutral-900', 'dark:hover:bg-white/[0.04]'];

        this.root().querySelectorAll(`th[data-field="${CSS.escape(field)}"], td[data-field="${CSS.escape(field)}"]`).forEach((el) => {
          const classes = el.tagName === 'TH' ? th : td;
          el.classList.remove(...classes, 'border-r', 'border-l');
          el.removeAttribute('data-pin');
          el.removeAttribute('data-pin-right');
          el.style.left = '';
          el.style.right = '';

          if (side === 'left') {
            el.classList.add(...classes, 'border-r');
            el.setAttribute('data-pin', field);
          } else if (side === 'right') {
            el.classList.add(...classes, 'border-l');
            el.setAttribute('data-pin-right', field);
          }
        });
      },

      // Offsets are the summed widths of the pinned cells before (left) or after (right) each one
      // in its row. Never offsetLeft: on a sticky cell it already includes the stuck shift, so a
      // table scrolled (or overflowing, for right pins) would get offsets off by the scroll amount.
      applyPinnedOffsets() {
        this.root().querySelectorAll('table tr').forEach((row) => {
          const cells = Array.from(row.cells).filter((cell) => cell.getClientRects().length > 0);

          let left = 0;
          for (const cell of cells) {
            if (!cell.hasAttribute('data-pin')) continue;
            cell.style.left = `${left}px`;
            left += cell.offsetWidth;
          }

          let right = 0;
          for (const cell of cells.reverse()) {
            if (!cell.hasAttribute('data-pin-right')) continue;
            cell.style.right = `${right}px`;
            right += cell.offsetWidth;
          }
        });

        // Every path that changes the table's width (window resize, column resize, a new set of
        // rows) ends here, so open detail rows are re-fitted here too.
        this.sizeDetailRows();
      },

      // ---- Column resizing --------------------------------------------------------------------
      // First resize freezes every column at its current width and switches the table to
      // table-layout:fixed, so nothing jumps; from then on each column has an exact width and
      // overflowing cells end in an ellipsis. Widths persist per grid in localStorage.

      loadColumnWidths() {
        try {
          const saved = JSON.parse(localStorage.getItem(`netgrid:widths:${this.id}`) || '{}');
          if (saved && typeof saved === 'object') this.columnWidths = saved;
        } catch {
          this.columnWidths = {};
        }

        if (Object.keys(this.columnWidths).length) this.applyColumnWidths();
      },

      saveColumnWidths() {
        try {
          localStorage.setItem(`netgrid:widths:${this.id}`, JSON.stringify(this.columnWidths));
        } catch {
          /* storage unavailable; widths stay session-only */
        }
      },

      headerCells() {
        return Array.from(this.root().querySelectorAll('thead tr > th')).filter((th) => th.getClientRects().length > 0);
      },

      applyColumnWidths() {
        const table = this.root().querySelector('table');
        if (!table) return;

        // Measure before switching layouts: columns without a stored width keep their natural one.
        const cells = this.headerCells();
        const widths = cells.map((th) => {
          const field = th.dataset.field;
          if (field && !(field in this.columnWidths)) this.columnWidths[field] = th.offsetWidth;
          return field ? this.columnWidths[field] : th.offsetWidth;
        });

        cells.forEach((th, i) => { th.style.width = `${widths[i]}px`; });
        table.style.tableLayout = 'fixed';
        table.style.width = `${widths.reduce((sum, w) => sum + w, 0)}px`;
        table.style.minWidth = '0';
        table.classList.add('is-resized');
        this.applyPinnedOffsets();
      },

      minColumnWidth(field) {
        const th = this.root().querySelector(`thead th[data-field="${CSS.escape(field)}"]`);
        const controls = th?.querySelector(':scope > div');
        return Math.max(48, (controls?.scrollWidth ?? 0) + 32);   // px-4 on both sides
      },

      setColumnWidth(field, width, save = true) {
        this.columnWidths[field] = Math.max(this.minColumnWidth(field), Math.round(width));
        this.applyColumnWidths();
        if (save) this.saveColumnWidths();
      },

      startResize(field, event) {
        if (event.button !== 0) return;
        event.preventDefault();

        const handle = event.currentTarget;
        const th = handle.closest('th');
        const startX = event.clientX;
        const startWidth = this.columnWidths[field] ?? th.offsetWidth;
        this.resizing = true;
        handle.setPointerCapture?.(event.pointerId);

        const move = (e) => this.setColumnWidth(field, startWidth + e.clientX - startX, false);
        const end = () => {
          handle.removeEventListener('pointermove', move);
          handle.removeEventListener('pointerup', end);
          handle.removeEventListener('pointercancel', end);
          this.resizing = false;
          this.saveColumnWidths();
        };

        handle.addEventListener('pointermove', move);
        handle.addEventListener('pointerup', end);
        handle.addEventListener('pointercancel', end);
      },

      // Double-click on the handle: fit the widest cell of the current page (and the header).
      autoFitColumn(field) {
        const table = this.root().querySelector('table');
        if (!table) return;
        if (!table.classList.contains('is-resized')) this.applyColumnWidths();

        let widest = 0;
        table.querySelectorAll(`tbody td[data-field="${CSS.escape(field)}"]`).forEach((td) => {
          if (td.getClientRects().length) widest = Math.max(widest, td.scrollWidth);
        });

        this.setColumnWidth(field, widest + 2);
      },

      onColumnDragStart(field, event) {
        if (this.resizing) {
          event.preventDefault();
          return;
        }

        this.dragField = field;
        this.dragGroupField = null;
        event.dataTransfer?.setData('text/plain', field);
        event.dataTransfer && (event.dataTransfer.effectAllowed = 'move');
      },

      async onColumnDrop(field, event) {
        // A group chip dropped on a header is not a column move.
        if (this.dragGroupField || event.dataTransfer?.getData('text/plain')?.startsWith('netgrid-group:')) {
          this.dragGroupField = null;
          return;
        }

        const dragged = this.dragField || event.dataTransfer?.getData('text/plain');
        this.dragField = null;
        if (!dragged || dragged === field) return;

        const order = Array.from(
          this.root().querySelectorAll('th[data-field]'),
          (th) => th.dataset.field
        );
        const from = order.indexOf(dragged);
        const to = order.indexOf(field);
        if (from === -1 || to === -1) return;

        order.splice(to, 0, order.splice(from, 1)[0]);
        this.columnOrder = this.normalizeColumnOrder(order);
        this.applyHeaderOrder();
        this.saveColumnOrder();

        await this.refresh();
      },

      // Takes this grid's part of the address. Another live grid that already has it is an error of the page: both
      // would write the same parameters. A grid that is taking over its own id (an htmx swap, before the old one
      // is destroyed) takes over the key with it.
      claimAddress(previous) {
        const key = urlKeyOf(this);
        record.urlKey = key;
        if (key === null) return;

        const holder = urlOwners.get(key);
        const live = holder && holder !== record && holder.alive && holder.root?.isConnected;
        if (live && holder.id !== id) {
          const where = key === ''
            ? 'the plain parameters of the address (page, sort, filter...)'
            : `the address parameters under "${key}" (${key}.page, ${key}.sort, ${key}.filter...)`;
          console.error(`[netgrid] Grids "${holder.id}" and "${id}" both keep their state in ${where}: each overwrites the ` +
            'other\'s page, sort and filters. Give one of them a prefix of its own with ' +
            'WithUrlState(GridUrlState.Prefixed("...")), or keep it out of the address with GridUrlState.None.');
          return;
        }
        if (!live || holder === previous) urlOwners.set(key, record);
      },

      seedFromUrl() {
        this.seedFromParams(readAddress(this));
      },

      seedFromParams(params) {

        const page = parseInt(params.get('page'), 10);
        if (Number.isFinite(page) && page >= 1) this.page = page;
        this.cursor = params.get('cursor') || '';

        const pageSize = parseInt(params.get('pageSize'), 10);
        if (Number.isFinite(pageSize) && pageSize >= 1) this.pageSize = pageSize;

        this.sorts = params.getAll('sort')
          .flatMap((value) => value.split(','))
          .map((token) => {
            const i = token.lastIndexOf(':');
            const field = i < 0 ? token : token.slice(0, i);
            const dir = i >= 0 && token.slice(i + 1).toLowerCase() === 'desc' ? 'desc' : 'asc';
            return { field, dir };
          })
          .filter((sort) => sort.field);

        for (const raw of params.getAll('filter')) {
          for (const rawToken of splitFilterTokens(raw)) {
            const parts = rawToken.split(':');
            if (parts.length < 2) continue;
            const [field, op] = parts;
            const value = parts.length >= 3 ? parts.slice(2).join(':') : '';
            this.filters[field] = { op, value };
          }
        }

        const q = params.get('q');
        if (q) this.q = q;

        const cols = params.get('cols');
        if (cols) {
          const fields = cols.split(',').map((s) => s.trim()).filter(Boolean);
          if (fields.length > 0) this.columnOrder = this.normalizeColumnOrder(fields);
        }

        const hide = params.get('hide');
        if (hide !== null) {
          this.hiddenColumns = hide.split(',').map((s) => s.trim()).filter(Boolean);
        }

        this.groupBy = params.get('groupby')
          ? params.get('groupby').split(',').map((s) => s.trim()).filter(Boolean)
          : [];

        this.expanded = params.get('expand')
          ? params.get('expand').split(',').map((s) => s.trim()).filter(Boolean)
          : [];
      },

      toggleGroup(path) {
        const index = this.expanded.indexOf(path);
        if (index === -1) {
          this.expanded.push(path);
        } else {
          this.expanded.splice(index, 1);
        }

        return this.refresh();
      },

      // One method per handler: the Alpine CSP build evaluates a single expression (no "a(); b = c") and forbids assigning
      // DOM properties from markup, so the group select is reset here.
      pickGroupBy(event) {
        this.addGroupBy(event.target.value);
        event.target.value = '';
      },

      addGroupBy(field) {
        if (!field || this.groupBy.includes(field) || this.groupBy.length >= 3) return;
        this.groupBy.push(field);
        this.expanded = [];
        this.page = 1;
        return this.refresh();
      },

      // ---- Group panel: drag headers in, drag chips to reorder ------------------------------

      onGroupPanelDragOver(event) {
        if (!this.dragField && !this.dragGroupField) return;
        this.groupDropActive = true;
        if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
      },

      async onGroupPanelDrop(event) {
        this.groupDropActive = false;
        const chip = this.dragGroupField;
        const column = this.dragField || event.dataTransfer?.getData('text/plain');
        this.dragGroupField = null;
        this.dragField = null;

        if (chip) {
          await this.moveGroupLevel(chip, this.groupBy.length);   // dropped on the panel: last level
          return;
        }

        if (column && !column.startsWith('netgrid-group:') && this.columnInfo(column)) {
          await this.addGroupBy(column);
        }
      },

      onGroupChipDragStart(field, event) {
        this.dragGroupField = field;
        this.dragField = null;
        event.dataTransfer?.setData('text/plain', `netgrid-group:${field}`);
        event.dataTransfer && (event.dataTransfer.effectAllowed = 'move');
      },

      async onGroupChipDrop(target, event) {
        this.groupDropActive = false;
        const chip = this.dragGroupField;
        const column = this.dragField;
        this.dragGroupField = null;
        this.dragField = null;

        if (chip) {
          await this.moveGroupLevel(chip, this.groupBy.indexOf(target));
        } else if (column && this.columnInfo(column)) {
          await this.addGroupBy(column);
        }
      },

      async moveGroupLevel(field, to) {
        const from = this.groupBy.indexOf(field);
        if (from === -1 || from === to) return;

        const next = [...this.groupBy];
        next.splice(from, 1);
        next.splice(Math.min(to, next.length), 0, field);
        if (next.join(',') === this.groupBy.join(',')) return;

        this.groupBy = next;
        this.expanded = [];                     // group paths change with the level order
        this.page = 1;
        await this.refresh();
      },

      removeGroupLabel(field) {
        return L('group.remove.aria', { field: this.columnHeader(field) });
      },

      removeGroupBy(field) {
        this.groupBy = this.groupBy.filter((f) => f !== field);
        this.expanded = [];
        this.page = 1;
        return this.refresh();
      },

      applyRowsMeta(headers) {
        this.applyFilterLabels(headers.get('X-Grid-Filter-Labels'));
        this.applyInvalidFilters(headers.get('X-Grid-Invalid-Filters'));
        const total = headers.get('X-Grid-Total');
        if (total !== null) {
          this.meta = {
            total: parseInt(total, 10) || 0,
            page: parseInt(headers.get('X-Grid-Page'), 10) || this.page,
            pageSize: parseInt(headers.get('X-Grid-Page-Size'), 10) || this.pageSize,
            pages: Math.max(1, parseInt(headers.get('X-Grid-Page-Count'), 10) || 1),
            capped: headers.get('X-Grid-Total-Capped') === '1'
          };
          if (headers.get('X-Grid-Paging') === 'keyset') {
            this.meta.keyset = {
              hasPrev: headers.get('X-Grid-Has-Prev') === '1',
              hasNext: headers.get('X-Grid-Has-Next') === '1',
              prev: headers.get('X-Grid-Prev-Cursor') || '',
              next: headers.get('X-Grid-Next-Cursor') || '',
              count: headers.get('X-Grid-Count') || 'unknown'
            };
          }
          this.page = this.meta.page;
          this.pageSize = this.meta.pageSize;
        }

        this.applyPinStateAll();
        if (Object.keys(this.columnWidths).length) this.applyColumnWidths();
        nextFrame(whileAlive(record, () => this.applyPinnedOffsets()));
      },

      // Downloads the whole filtered set (every page) in the current view: sort, filters,
      // column order and hidden columns all travel in the query.
      exportFromMenu(format) {
        this.exportMenu = false;
        return this.exportAs(format);
      },

      // A grid with an export guard (data-export-check) asks the server first (check=1): a refused export (the grid's guard, the row limit) is said here, in the
      // grid, instead of replacing the page with the server's text. Served, the browser goes to the file, which
      // streams as before; nothing of it is held in memory.
      async exportAs(format) {
        const params = toParams(this, null);
        params.delete('page');
        params.delete('cursor');               // an export is the whole filtered set, never a page of it
        if (format && format !== 'csv') params.set('format', format);
        const url = `${PREFIX(this.id)}/${this.id}/export?${params.toString()}`;
        if (this.root().dataset.exportCheck !== '1') {   // no guard: as before 1.12
          window.location.href = url;
          return;
        }
        this.exportError = '';
        let answer = null;
        try {
          answer = await fetch(`${url}${url.endsWith('?') ? '' : '&'}check=1`, { headers: { Accept: 'text/plain' } });
        } catch (error) {
          // No answer: the export itself says what happened, as it did before there was a check.
        }
        if (answer && answer.status === 422) {
          const reason = await answer.text();
          if (reason) {
            this.exportError = reason;
            return;
          }
        }
        window.location.href = url;
      },

      exportCsv() {
        this.exportAs('csv');
      },

      async refresh() {
        await fetchRows(this);
      },

      async sortBy(field, event) {
        const index = this.sorts.findIndex((s) => s.field === field);
        if (index === -1) {
          if (event?.shiftKey) {
            this.sorts.push({ field, dir: 'asc' });
          } else {
            this.sorts = [{ field, dir: 'asc' }];
          }
        } else if (this.sorts[index].dir === 'asc') {
          this.sorts[index].dir = 'desc';
        } else if (event?.shiftKey) {
          this.sorts.splice(index, 1);
        } else {
          this.sorts = [{ field, dir: 'asc' }];
        }

        this.page = 1;
        await this.refresh();
      },

      sortDir(field) {
        const found = this.sorts.find((s) => s.field === field);
        return found ? found.dir : '';
      },

      ariaSort(field) {
        const index = this.sorts.findIndex((s) => s.field === field);
        if (index === -1) return 'none';
        if (index > 0) return 'other';
        return this.sorts[0].dir === 'desc' ? 'descending' : 'ascending';
      },

      // ---- Keyboard navigation: roving tabindex over the body cells ------------------------
      // The whole <tbody> is a single Tab stop; arrows move between cells, Enter activates the
      // cell's control, Space toggles the row selection, PageUp/PageDown change page.
      // Columns are counted visually (colspan-aware, hidden breakpoint cells skipped), so moving
      // up/down through a group header keeps the column the user was on.

      bodyRows() {
        return Array.from(document.getElementById(`${this.id}-body`)?.rows ?? [])
          .filter((row) => !row.hasAttribute('data-spacer') && !row.hasAttribute('data-detail-row'));
      },

      visibleCells(row) {
        return Array.from(row?.cells ?? []).filter((cell) => cell.getClientRects().length > 0);
      },

      cellColumn(cell) {
        let column = 0;
        for (const candidate of this.visibleCells(cell.parentElement)) {
          if (candidate === cell) return column;
          column += candidate.colSpan;
        }
        return column;
      },

      cellAt(row, column) {
        const cells = this.visibleCells(row);
        let start = 0;
        for (const cell of cells) {
          if (column < start + cell.colSpan) return cell;
          start += cell.colSpan;
        }
        return cells[cells.length - 1] ?? null;
      },

      syncRoving(refocus) {
        const rows = this.bodyRows();
        if (rows.length === 0) return;

        rows.forEach((row) => {
          Array.from(row.cells).forEach((cell) => { cell.tabIndex = -1; });
          row.querySelectorAll('a[href], button, input, select, textarea').forEach((control) => { control.tabIndex = -1; });
        });

        this.cursorRow = Math.min(this.cursorRow, rows.length - 1);
        const target = this.cellAt(rows[this.cursorRow], this.cursorCol) ?? rows[0].cells[0];
        if (!target) return;

        target.tabIndex = 0;
        if (refocus) target.focus();
      },

      focusCell(cell, keepColumn) {
        if (!cell) return;
        const rows = this.bodyRows();
        rows.forEach((row) => Array.from(row.cells).forEach((c) => { c.tabIndex = -1; }));

        cell.tabIndex = 0;
        this.cursorRow = rows.indexOf(cell.parentElement);
        this.cursorAbs = cell.parentElement.dataset.row ? Number(cell.parentElement.dataset.row) : null;
        if (!keepColumn) this.cursorCol = this.cellColumn(cell);
        cell.focus();
      },

      onBodyFocusIn(event) {
        const cell = event.target.closest?.('td');
        if (!cell || cell.tabIndex === 0) return;
        const rows = this.bodyRows();
        if (!rows.includes(cell.parentElement)) return;

        rows.forEach((row) => Array.from(row.cells).forEach((c) => { c.tabIndex = -1; }));
        cell.tabIndex = 0;
        this.cursorRow = rows.indexOf(cell.parentElement);
        this.cursorAbs = cell.parentElement.dataset.row ? Number(cell.parentElement.dataset.row) : null;
        this.cursorCol = this.cellColumn(cell);
      },

      async onBodyKeydown(event) {
        const cell = event.target.closest?.('td');
        if (!cell || event.altKey || event.metaKey) return;

        const rows = this.bodyRows();
        const row = cell.parentElement;
        const r = rows.indexOf(row);
        if (r === -1) return;

        // Focus sits on a control inside the cell (entered with Enter, or clicked): Enter/Space are
        // the control's own, Left/Right walk the cell's controls, Escape goes back to the cell.
        if (event.target !== cell) {
          const controls = Array.from(cell.querySelectorAll('a[href], button, input, select'));
          const k = controls.indexOf(event.target);
          if (event.key === 'Escape') {
            event.preventDefault();
            cell.focus();
            return;
          }
          if ((event.key === 'ArrowRight' || event.key === 'ArrowLeft') && controls.length > 1) {
            const next = controls[k + (event.key === 'ArrowRight' ? 1 : -1)];
            if (next) {
              event.preventDefault();
              next.focus();
              return;
            }
          }
          if (event.key === 'Enter' || event.key === ' ') return;
        }

        const cells = this.visibleCells(row);
        const i = cells.indexOf(cell);

        switch (event.key) {
          case 'ArrowRight':
            this.focusCell(cells[i + 1]);
            break;
          case 'ArrowLeft':
            this.focusCell(cells[i - 1]);
            break;
          case 'ArrowDown':
            if (this.isVirtual() && row.dataset.row && Number(row.dataset.row) + 1 < this.meta.total) {
              this.focusVirtualRow(Number(row.dataset.row) + 1);
            } else {
              this.focusCell(this.cellAt(rows[r + 1], this.cursorCol), true);
            }
            break;
          case 'ArrowUp':
            if (this.isVirtual() && row.dataset.row && Number(row.dataset.row) > 0) {
              this.focusVirtualRow(Number(row.dataset.row) - 1);
            } else if (r === 0) {
              this.focusHeader(this.cursorCol);
            } else {
              this.focusCell(this.cellAt(rows[r - 1], this.cursorCol), true);
            }
            break;
          case 'Home':
            if (event.ctrlKey && this.isVirtual()) {
              this.cursorCol = 0;
              this.focusVirtualRow(0);
              break;
            }
            this.focusCell(event.ctrlKey ? this.visibleCells(rows[0])[0] : cells[0]);
            break;
          case 'End': {
            if (event.ctrlKey && this.isVirtual()) {
              this.cursorCol = Number.MAX_SAFE_INTEGER;
              this.focusVirtualRow(this.meta.total - 1);
              break;
            }
            const lastRow = event.ctrlKey ? this.visibleCells(rows[rows.length - 1]) : cells;
            this.focusCell(lastRow[lastRow.length - 1]);
            break;
          }
          case 'PageDown':
          case 'PageUp': {
            const delta = event.key === 'PageDown' ? 1 : -1;
            event.preventDefault();
            if (this.isVirtual()) {
              const vs = record.virtual;
              const card = this.root().querySelector('[data-netgrid-card]');
              const step = Math.max(1, Math.floor((card?.clientHeight ?? 400) / (vs?.rowHeight || 40)) - 1);
              const from = row.dataset.row ? Number(row.dataset.row) : 0;
              this.focusVirtualRow(Math.min(Math.max(from + delta * step, 0), this.meta.total - 1));
              return;
            }
            if (delta > 0 ? !this.hasNextPage : !this.hasPrevPage) return;
            this.cursorRow = 0;
            await this.go(delta);
            return;
          }
          case 'Enter': {
            const controls = cell.querySelectorAll('a[href], button, input, select');
            if (controls.length > 1) {
              controls[0].focus();                 // several actions: step into the cell
              break;
            }
            // A linked row opens from any cell without a control of its own and an event row
            // raises its event; otherwise a group row (the subtotal cells have no control) or a
            // row with a detail toggles from any of its cells.
            const toggle = row.querySelector('[aria-expanded]');
            if (controls[0]) controls[0].click();
            else if (row.dataset.href) this.openRowLink(row, event.ctrlKey || event.metaKey);
            else if (row.dataset.rowEvent) this.rowAction(row.dataset.rowEvent, row.dataset.key);
            else if (toggle) toggle.click();
            else return;
            break;
          }
          case ' ': {
            const control = row.querySelector('input[type="checkbox"]') ?? row.querySelector('[aria-expanded]') ?? cell.querySelector('button');
            if (!control) return;
            control.click();
            break;
          }
          default:
            return;
        }

        event.preventDefault();
      },

      // ---- Row link and row actions ----------------------------------------------------------

      onRowClick(event) {
        if (event.defaultPrevented || !event.target.closest) return;

        // Inside an open detail everything belongs to the host's fragment, but for our retry button.
        if (event.target.closest('tr[data-detail-row]')) {
          const retry = event.target.closest('[data-detail-retry]');
          if (retry && event.type === 'click') this.loadDetail(retry.closest('tr').dataset.for);
          return;
        }

        if (event.type === 'click' && event.target.closest('[data-detail-toggle]')) {
          this.toggleDetail(event.target.closest('tr'));
          return;
        }

        const row = event.target.closest('tr[data-href], tr[data-row-event], tr[data-detail]');
        if (!row) return;
        if (event.target.closest('a, button, input, select, textarea, label, [data-actions]')) return;
        if (window.getSelection()?.toString()) return;              // selecting text is not a click

        // A row with a detail and neither a link nor an event expands from anywhere on it.
        if (!row.dataset.href && !row.dataset.rowEvent) {
          if (event.type === 'click' && event.button === 0) this.toggleDetail(row);
          return;
        }

        // An event row has no new tab to open: a plain click raises the event, anything else is ignored.
        if (row.dataset.rowEvent) {
          if (event.type === 'click' && event.button === 0) this.rowAction(row.dataset.rowEvent, row.dataset.key);
          return;
        }

        const newTab = event.button === 1 || event.ctrlKey || event.metaKey;
        if (event.button !== 0 && event.button !== 1) return;
        if (event.type === 'auxclick' && event.button !== 1) return;
        this.openRowLink(row, newTab);
      },

      openRowLink(row, newTab) {
        const href = row.dataset.href;
        if (!href) return;
        if (newTab) {
          window.open(href, '_blank', 'noopener');
          return;
        }

        const target = row.dataset.target;
        if (target && target !== '_self') window.open(href, target, target === '_blank' ? 'noopener' : undefined);
        else window.location.assign(href);
      },

      // Raises an event for the host page on the grid root (it bubbles up to document). Inside an
      // iframe the same payload goes to the parent window too, but only to a parent of the same
      // origin: the target origin is always this document's, never '*'.
      notifyHost(type, detail) {
        this.root().dispatchEvent(new CustomEvent(type, { bubbles: true, detail }));
        if (window.parent !== window) {
          try {
            window.parent.postMessage({ type, ...detail }, window.location.origin);
          } catch {
            /* cross-origin parent: nothing is sent */
          }
        }
      },

      rowAction(action, key) {
        this.notifyHost('netgrid:action', { grid: this.id, action, key });
      },

      // netgrid:state: the grid's state changed and the address bar was rewritten (a filter from a header, a chip
      // removed, a search, a sort, another page or page size, a saved view, a column moved or hidden). `query` is the
      // grid's own query as it now stands in the URL, without the host page's parameters. Raised once per change: a
      // refresh of the same view announces nothing, and neither does the first render. It goes out when the address
      // changes, before the new rows arrive, so the host can load what depends on the filters at the same time.
      announceState(query) {
        const last = record.announced;
        if (last === undefined || last === query) return;
        record.announced = query;
        this.notifyHost('netgrid:state', this.stateDetail(query));
      },

      // Plain copies, never the reactive state: postMessage cannot clone an Alpine proxy.
      stateDetail(query) {
        const filters = Object.entries(this.filters)
          .filter(([, f]) => f)
          .map(([field, f]) => {
            const filter = { field, op: f.op, value: isEmptyOp(f.op) ? '' : String(f.value ?? '') };
            if (f.op === 'in') filter.values = parseInValues(f.value);
            return filter;
          });
        return {
          grid: this.id,
          query,
          filters,
          q: this.q ? this.q.slice(0, MAX_SEARCH) : '',
          sort: this.sorts.map((s) => ({ field: s.field, dir: s.dir })),
          page: this.page,
          pageSize: this.pageSize,
          cursor: this.cursor || '',
          groupBy: [...this.groupBy],
          urlPrefix: this.urlPrefix || null
        };
      },

      // A bulk action only tells the host which keys are selected; the grid runs nothing.
      bulkAction(action, button) {
        if (this.bulkDisabled(action)) return;
        const keys = [...this.selected];
        if (button?.dataset.confirm !== undefined) {
          const text = L(keys.length === 1 ? 'bulk.confirm.one' : 'bulk.confirm.many', {
            action: button.dataset.label || action,
            n: keys.length
          });
          if (!window.confirm(text)) return;
        }
        this.notifyHost('netgrid:bulk-action', { grid: this.id, action, keys, count: keys.length });
      },

      // Disabled while the host is busy, and while a selected row does not admit the action
      // (rows list what they admit in data-bulk when some action is conditional).
      bulkDisabled(action) {
        return this.bulkBusy || this.selected.length === 0 || !this.bulkAdmits(action);
      },

      bulkAdmits(action) {
        return this.bulkAllowed === null || this.bulkAllowed.includes(action);
      },

      bulkHint(action) {
        return this.selected.length > 0 && !this.bulkAdmits(action) ? L('bulk.unavailable') : null;
      },

      // ---- Row detail ----------------------------------------------------------------------------
      // A row rendered with data-detail="<url>" expands into a full-width row underneath that holds
      // the HTML fragment at that URL. The server renders nothing but the URL and the toggle; the
      // fragment is fetched on the first expand only, cached per URL, and re-inserted from the cache
      // whenever the row is rendered again (sort, refresh, virtual block) while it is still open.

      toggleDetail(row) {
        const url = row?.dataset.detail;
        if (!url) return;
        if (this.detailTarget) {
          this.togglePanel(row, url);
          return;
        }

        const ds = record.detail;
        const next = row.nextElementSibling;
        if (next?.hasAttribute('data-detail-row')) {
          ds.open.delete(url);
          ds.inflight.get(url)?.abort();
          next.remove();
          this.setDetailExpanded(row, false);
          this.remeasureVirtual();
          return;
        }

        ds.open.add(url);
        this.openDetail(row, ds);
      },

      openDetail(row, ds) {
        const url = row.dataset.detail;
        const detailRow = document.createElement('tr');
        detailRow.className = 'ng-detail-row';
        detailRow.setAttribute('data-detail-row', '');
        detailRow.dataset.for = url;
        const panel = document.createElement('div');
        panel.className = 'ng-detail-panel';
        detailRow.insertCell().appendChild(panel);
        row.after(detailRow);
        this.setDetailExpanded(row, true);
        this.sizeDetailRows();

        if (ds.cache.has(url)) {
          const html = ds.cache.get(url);
          cacheDetail(ds, url, html);                                // most recently used
          this.fillDetail(panel, html);
        } else {
          this.loadDetail(url);
        }
      },

      async loadDetail(url) {
        if (!url) return;
        const ds = record.detail;
        this.detailPanels(url).forEach((panel) => this.detailStatus(panel, false));
        if (ds.inflight.has(url)) return;                            // its result fills every panel

        const controller = new AbortController();
        ds.inflight.set(url, controller);
        try {
          const response = await fetch(url, { headers: { 'X-NetGrid-Detail': 'true' }, signal: controller.signal });
          if (!response.ok) throw new Error(`HTTP ${response.status}`);
          const html = await response.text();
          if (!record.alive || controller.signal.aborted) return;
          cacheDetail(ds, url, html);
          this.detailPanels(url).forEach((panel) => this.fillDetail(panel, html));
        } catch (error) {
          if (error?.name === 'AbortError' || !record.alive) return;
          console.error('[netgrid] detail fetch failed:', error);
          this.detailPanels(url).forEach((panel) => this.detailStatus(panel, true));
        } finally {
          if (ds.inflight.get(url) === controller) ds.inflight.delete(url);
        }
      },

      detailPanels(url) {
        if (this.detailTarget) {
          const container = record.detail.open.has(url) ? this.panelElement(false) : null;
          return container ? [container] : [];
        }

        const body = document.getElementById(`${this.id}-body`);
        return Array.from(body?.querySelectorAll('tr[data-detail-row]') ?? [])
          .filter((row) => row.dataset.for === url)
          .map((row) => row.querySelector('.ng-detail-panel'));
      },

      // Loading or error line, built from text nodes: the localized strings are never parsed as HTML.
      detailStatus(panel, failed) {
        const status = document.createElement('div');
        status.className = 'ng-detail-status';
        status.setAttribute('role', failed ? 'alert' : 'status');
        status.append(L(failed ? 'detail.error' : 'detail.loading'));
        if (failed) {
          const retry = document.createElement('button');
          retry.type = 'button';
          retry.setAttribute('data-detail-retry', '');
          retry.textContent = L('detail.retry');
          // In a row the grid's own body hears the click (onRowClick); a panel is outside the grid.
          if (this.detailTarget) retry.addEventListener('click', () => this.loadDetail(this.activeDetail()));
          status.append(retry);
        }
        if (this.detailTarget) {
          releaseGrids(panel);
          panelHolds.delete(panel);
        }
        panel.replaceChildren(status);
        this.remeasureVirtual();
      },

      // The fragment is the host's own markup (same trust as a RawCellHtml cell); hx-* attributes in
      // it work, and Alpine picks up any x-data on its own.
      fillDetail(panel, html) {
        if (this.detailTarget) {
          const url = this.activeDetail();
          releaseGrids(panel);
          // A detail the user opened starts clean. One opened from the address (a reload, a link) is the other way
          // round: what the address has for the grids in it is theirs to apply.
          if (record.detail.restored !== url) this.dropFragmentState(html);
          panelHolds.set(panel, url);
        }
        panel.innerHTML = html;
        applySizes(panel);
        if (typeof htmx !== 'undefined') htmx.process(panel);
        this.remeasureVirtual();
      },

      setDetailExpanded(row, expanded) {
        row.querySelector('[data-detail-toggle]')?.setAttribute('aria-expanded', String(expanded));
      },

      // New rows replaced the open ones: re-open those still wanted (from the cache when possible).
      // A paged grid forgets rows that left the page; virtual scroll keeps them for when they return.
      restoreDetails(prune) {
        const ds = record.detail;
        if (this.detailTarget) {
          // The panel is not in the rows: new rows only need the active one marked again. A row that left the page
          // leaves the panel as it is.
          if (ds.wanted) this.restorePanel();
          else this.markActiveRow();
          return;
        }
        if (ds.open.size === 0) return;

        const body = document.getElementById(`${this.id}-body`);
        const present = new Set();
        body?.querySelectorAll('tr[data-detail]').forEach((row) => {
          const url = row.dataset.detail;
          if (!ds.open.has(url) || row.nextElementSibling?.hasAttribute('data-detail-row')) return;
          present.add(url);
          this.openDetail(row, ds);
        });

        if (!prune) return;
        for (const url of ds.open) {
          if (present.has(url)) continue;
          ds.open.delete(url);
          ds.inflight.get(url)?.abort();
        }
      },

      // ---- Master and detail: the detail in a panel of the page ------------------------------------------
      // With a target (WithRowDetail(url, target)) the fragment of a row goes to that element of the host page, not
      // under the row, and one row is active at a time: record.detail.open holds at most its URL. The loading and
      // error lines, the cache and the cancelling are the ones of the detail in a row (loadDetail, detailStatus,
      // fillDetail work on the panel through detailPanels).

      activeDetail() {
        if (!this.detailTarget) return '';
        const [url] = record.detail.open;
        return url ?? '';
      },

      // What this grid has under `detail` in the address: the active row, or the one the address named and the grid
      // has not settled yet (it has no rows, or it is starting and already asking for them again).
      addressDetail() {
        return this.activeDetail() || record.detail.wanted || '';
      },

      // The grids a fragment brings say which part of the address is theirs (their state block). What the address
      // still has there was written for the detail of another row by a grid that is no longer here to take it away
      // (the page was reloaded and that row is gone, or its fragment had not arrived): it goes before this fragment
      // is put in the panel, so a sort, a filter or a page chosen for one row is never applied to another. A prefix
      // a live grid of the page has is that grid's and stays.
      dropFragmentState(html) {
        const prefixes = [];
        const blocks = /<template data-netgrid-state[^>]*>([\s\S]*?)<\/template>/g;
        for (let block = blocks.exec(html); block; block = blocks.exec(html)) {
          const prefix = /"url":\{"prefix":"([A-Za-z][A-Za-z0-9_-]{0,31})"\}/.exec(block[1])?.[1];
          if (prefix && !urlOwners.get(prefix)?.alive) prefixes.push(prefix);
        }
        if (prefixes.length === 0) return;

        const stale = (key) => prefixes.some((prefix) => {
          if (!key.startsWith(prefix + '.')) return false;
          const name = key.slice(prefix.length + 1);
          return GRID_PARAMS.has(name) || name === DETAIL_PARAM;
        });
        if (!Array.from(new URLSearchParams(window.location.search).keys()).some(stale)) return;
        putAddress(this, ownAddress(this), true, stale);
      },

      // The element the detail goes to. Missing is an error of the page, said once per attempt to use it.
      panelElement(report) {
        let container = null;
        try {
          container = document.querySelector(this.detailTarget);
        } catch {
          container = null;                                          // not a selector
        }
        if (!container && report) {
          console.error(`[netgrid] Grid "${id}": the element for the detail of its rows, "${this.detailTarget}", is not on ` +
            'this page. WithRowDetail(url, target) needs an element the page renders outside the grid.');
        }
        return container;
      },

      togglePanel(row, url) {
        const container = this.panelElement(true);
        if (!container) return;

        const closing = record.detail.open.has(url);
        this.clearPanel(container);
        if (!closing) {
          record.detail.open.add(url);
          this.showPanel(container, url);
        }

        this.markActiveRow();
        putAddress(this, ownAddress(this));
        this.notifyHost('netgrid:detail', { grid: this.id, url, key: row.dataset.detailKey ?? null, open: !closing });
      },

      // Nothing active and nothing in the panel: what was being fetched for it is cancelled, and the grids it held
      // are ended.
      clearPanel(container) {
        const ds = record.detail;
        for (const url of ds.open) {
          ds.inflight.get(url)?.abort();
          ds.inflight.delete(url);                                  // asked for again at once, it is fetched again
        }
        ds.open.clear();
        ds.restored = null;
        releaseGrids(container);
        panelHolds.delete(container);
        container.replaceChildren();
      },

      showPanel(container, url) {
        const ds = record.detail;
        if (ds.cache.has(url)) {
          const html = ds.cache.get(url);
          cacheDetail(ds, url, html);                                // most recently used
          this.fillDetail(container, html);
        } else {
          this.loadDetail(url);
        }
      },

      // The row whose detail is in the panel says so (the themes highlight it; its expander reads as open).
      markActiveRow() {
        const active = this.activeDetail();
        const body = document.getElementById(`${this.id}-body`);
        body?.querySelectorAll('tr[data-detail]').forEach((row) => {
          const on = active !== '' && row.dataset.detail === active;
          if (on) row.setAttribute('data-detail-active', '');
          else row.removeAttribute('data-detail-active');
          this.setDetailExpanded(row, on);
        });
      },

      // The address names the active row (a reload, a link). It is opened again only when a row the server rendered
      // has exactly that URL: what is fetched and put in the page comes from the row, never from the address, so a
      // link made by hand cannot make the page load another URL. Anything else is dropped from the address.
      // The address is read once, as the grid starts (record.detail.wanted), and the grid keeps writing that value
      // until it is settled here: a grid that asks for its rows again while it starts (a saved column order) must
      // not lose it. A master that waits to be seen has no rows yet: it is settled when they arrive (restoreDetails).
      restorePanel() {
        const ds = record.detail;
        const wanted = ds.wanted;
        if (!wanted || this.pending) return;
        ds.wanted = null;

        const body = document.getElementById(`${this.id}-body`);
        const row = Array.from(body?.querySelectorAll('tr[data-detail]') ?? []).find((r) => r.dataset.detail === wanted);
        const container = row ? this.panelElement(true) : null;
        if (!container) {
          putAddress(this, ownAddress(this));                        // the parameter goes; nothing else changes
          return;
        }

        // The address already says it: it is not written again.
        ds.open.add(wanted);
        ds.restored = wanted;
        // A master that was replaced on its own finds its detail still in the panel: it is not fetched again, and
        // the grid in it keeps its state.
        if (panelHolds.get(container) !== wanted || !container.innerHTML) this.showPanel(container, wanted);
        this.markActiveRow();
      },

      // The detail cell spans every visible column, and its panel is as wide as the card's viewport
      // (sticky to its left edge) so it stays in view while a wide table scrolls sideways.
      sizeDetailRows() {
        const rows = this.root().querySelectorAll('tbody tr[data-detail-row]');
        if (rows.length === 0) return;

        const span = this.headerCells().length || 1;
        const card = this.root().querySelector('[data-netgrid-card]');
        const table = card?.querySelector('table');
        const width = Math.min(card?.clientWidth ?? 0, table?.offsetWidth ?? 0);
        rows.forEach((row) => {
          row.cells[0].colSpan = span;
          const panel = row.querySelector('.ng-detail-panel');
          if (panel && width > 0) panel.style.width = `${width}px`;
        });
      },

      // Virtual scroll places blocks by their measured heights: an opened, filled or closed detail
      // changes its block's height.
      remeasureVirtual() {
        if (!this.isVirtual()) return;
        const vs = record.virtual;
        const body = document.getElementById(`${this.id}-body`);
        if (vs && body) this.measureVirtualBlocks(vs, body);
      },

      // ---- Virtual scroll ------------------------------------------------------------------------
      // Rows arrive in blocks (page = block + 1, pageSize = blockSize). The DOM keeps the blocks
      // around the viewport; everything else is a spacer row whose height is the measured height of
      // the blocks it stands for (or an estimate from the average row height until measured).

      isVirtual() {
        return Boolean(this.virtualCfg) && this.groupBy.length === 0;
      },

      virtualReset(body) {
        record.virtual?.controller.abort();

        const rows = Array.from(body.querySelectorAll('tr[data-row]'));
        const rowHeight = rows.length
          ? rows.reduce((sum, row) => sum + row.offsetHeight, 0) / rows.length
          : 40;

        const vs = {
          blocks: new Map([[0, body.innerHTML]]),
          heights: new Map(),
          pending: new Set(),
          controller: new AbortController(),
          rowHeight,
          first: 0,
          last: 0,
          framed: false
        };
        record.virtual = vs;

        const card = this.root().querySelector('[data-netgrid-card]');
        if (card) card.scrollTop = 0;
        this.renderVirtual();
      },

      virtualBlockCount() {
        return Math.max(1, Math.ceil(this.meta.total / this.virtualCfg.blockSize));
      },

      virtualBlockHeight(vs, block) {
        if (vs.heights.has(block)) return vs.heights.get(block);
        const size = this.virtualCfg.blockSize;
        const rowsInBlock = Math.max(0, Math.min(size, this.meta.total - block * size));
        return rowsInBlock * vs.rowHeight;
      },

      onVirtualScroll() {
        if (!this.isVirtual()) return;
        const vs = record.virtual;
        if (!vs || vs.framed) return;
        vs.framed = true;
        nextFrame(whileAlive(record, () => {
          vs.framed = false;
          this.updateVirtualWindow();
        }));
      },

      updateVirtualWindow() {
        const vs = record.virtual;
        const card = this.root().querySelector('[data-netgrid-card]');
        if (!vs || !card) return;

        const head = this.root().querySelector('thead')?.offsetHeight ?? 0;
        const top = Math.max(0, card.scrollTop - head);
        const bottom = top + card.clientHeight;

        // Walk the blocks by their (measured or estimated) heights to find the visible ones.
        const count = this.virtualBlockCount();
        let offset = 0;
        let firstVisible = 0;
        let lastVisible = count - 1;
        for (let block = 0; block < count; block++) {
          const height = this.virtualBlockHeight(vs, block);
          if (offset + height <= top) firstVisible = block + 1;
          if (offset < bottom) lastVisible = block;
          offset += height;
        }

        const from = Math.max(0, Math.min(firstVisible, count - 1) - 1);
        const to = Math.min(count - 1, lastVisible + 1);

        const missing = [];
        for (let block = from; block <= to; block++) {
          if (!vs.blocks.has(block)) missing.push(block);
        }

        missing.forEach((block) => this.loadVirtualBlock(block));
        if (missing.length === 0 && (from !== vs.first || to !== vs.last)) {
          vs.first = from;
          vs.last = to;
          this.renderVirtual();
        }
      },

      async loadVirtualBlock(block) {
        const vs = record.virtual;
        if (!vs || vs.pending.has(block) || vs.blocks.has(block)) return;
        vs.pending.add(block);

        const params = toParams(this, null);
        params.set('page', String(block + 1));
        params.set('pageSize', String(this.virtualCfg.blockSize));
        params.set('labels', '0');   // same query as the first block: the chips already have their labels

        try {
          const response = await fetch(`${PREFIX(this.id)}/${this.id}/rows?${params.toString()}`, {
            headers: { 'HX-Request': 'true' },
            signal: vs.controller.signal
          });
          if (!response.ok) throw new Error(`HTTP ${response.status}`);
          const html = await response.text();
          if (record.virtual !== vs) return;   // the query changed meanwhile, or the grid is gone
          vs.blocks.set(block, html);
        } catch (error) {
          if (error?.name !== 'AbortError') console.error('[netgrid] block fetch failed:', error);
        } finally {
          vs.pending.delete(block);
        }

        this.updateVirtualWindow();
      },

      renderVirtual() {
        const vs = record.virtual;
        const body = document.getElementById(`${this.id}-body`);
        if (!vs || !body) return;

        // Blocks far from the viewport are dropped from memory too (they are cheap to refetch).
        for (const block of vs.blocks.keys()) {
          if (block < vs.first - 3 || block > vs.last + 3) vs.blocks.delete(block);
        }

        const focusedRow = body.contains(document.activeElement)
          ? document.activeElement.closest('tr')?.dataset.row
          : undefined;

        const span = this.headerCells().length || 1;
        const spacer = (height) => height > 0
          ? `<tr data-spacer aria-hidden="true"><td colspan="${span}" class="ng-spacer" data-ng-height="${Math.round(height)}px"></td></tr>`
          : '';

        let above = 0;
        for (let block = 0; block < vs.first; block++) above += this.virtualBlockHeight(vs, block);
        let below = 0;
        for (let block = vs.last + 1; block < this.virtualBlockCount(); block++) below += this.virtualBlockHeight(vs, block);

        let html = spacer(above);
        for (let block = vs.first; block <= vs.last; block++) html += vs.blocks.get(block) ?? '';
        html += spacer(below);

        swapHtml(body, html);
        this.restoreDetails(false);
        this.measureVirtualBlocks(vs, body);

        this.applyPinStateAll();
        if (Object.keys(this.columnWidths).length) this.applyColumnWidths();
        this.applyPinnedOffsets();

        // Keyboard focus: a row the keyboard asked for (focusVirtualRow) is focused and scrolled
        // into view; a row that simply stays rendered keeps focus without chasing the scroll.
        const fromKeyboard = this.pendingFocusRow !== null;
        const target = fromKeyboard ? this.pendingFocusRow : (focusedRow !== undefined ? Number(focusedRow) : null);
        const row = target !== null ? body.querySelector(`tr[data-row="${target}"]`) : null;
        this.syncRoving(false);
        if (row) {
          this.pendingFocusRow = null;
          const cell = this.cellAt(row, this.cursorCol);
          if (cell) {
            this.bodyRows().forEach((r) => Array.from(r.cells).forEach((c) => { c.tabIndex = -1; }));
            cell.tabIndex = 0;
            this.cursorAbs = target;
            cell.focus({ preventScroll: !fromKeyboard });
          }
        }
      },

      // Once a block is in the DOM, its real height replaces the estimate (totals rows included).
      measureVirtualBlocks(vs, body) {
        const size = this.virtualCfg.blockSize;
        const heights = new Map();
        let block = vs.first;
        for (const row of body.rows) {
          if (row.hasAttribute('data-spacer')) continue;
          if (row.dataset.row) block = Math.floor(Number(row.dataset.row) / size);
          heights.set(block, (heights.get(block) ?? 0) + row.offsetHeight);
        }
        for (const [key, value] of heights) vs.heights.set(key, value);
      },

      // Keyboard: move to an absolute row, scrolling (and loading) it into view when needed.
      focusVirtualRow(index) {
        const body = document.getElementById(`${this.id}-body`);
        const row = body?.querySelector(`tr[data-row="${index}"]`);
        if (row) {
          this.focusCell(this.cellAt(row, this.cursorCol), true);
          return;
        }

        const vs = record.virtual;
        const card = this.root().querySelector('[data-netgrid-card]');
        if (!vs || !card) return;

        const size = this.virtualCfg.blockSize;
        const block = Math.floor(index / size);
        let offset = this.root().querySelector('thead')?.offsetHeight ?? 0;
        for (let b = 0; b < block; b++) offset += this.virtualBlockHeight(vs, b);
        offset += (index - block * size) * vs.rowHeight;

        this.pendingFocusRow = index;
        card.scrollTop = Math.max(0, offset - card.clientHeight / 2);
        this.updateVirtualWindow();
      },

      focusHeader(column) {
        const headerRow = this.root().querySelector('thead tr');
        const th = this.cellAt(headerRow, column);
        (th?.querySelector('button, input') ?? th)?.focus();
      },

      onHeadKeydown(event) {
        if (event.target.closest('[data-popover]')) return;
        const th = event.target.closest('th');

        if (event.altKey && (event.key === 'ArrowLeft' || event.key === 'ArrowRight') && th?.dataset.field) {
          event.preventDefault();
          const field = th.dataset.field;
          if (!this.root().querySelector('table')?.classList.contains('is-resized')) this.applyColumnWidths();
          this.setColumnWidth(field, (this.columnWidths[field] ?? th.offsetWidth) + (event.key === 'ArrowRight' ? 16 : -16));
          return;
        }

        if (event.key !== 'ArrowDown' || event.altKey) return;
        const rows = this.bodyRows();
        if (!th || rows.length === 0) return;

        event.preventDefault();
        this.cursorCol = this.cellColumn(th);
        this.focusCell(this.cellAt(rows[0], this.cursorCol), true);
      },

      hasFilter(field) {
        return Boolean(this.filters[field]);
      },

      isEmptyOp(op) {
        return op === 'is-empty' || op === 'is-not-empty';
      },

      isRangeOp(op) {
        return op === 'between';
      },

      isSingleValueOp(op) {
        return !isEmptyOp(op) && op !== 'between';
      },

      // "from..to", either end optional.
      splitRange(value) {
        const raw = String(value ?? '');
        const cut = raw.indexOf(RANGE);
        return cut < 0 ? [raw.trim(), ''] : [raw.slice(0, cut).trim(), raw.slice(cut + RANGE.length).trim()];
      },

      openFilter(field, event) {
        if (this.editing === field) {
          this.cancelEditing();
          return;
        }

        this.editing = field;
        const existing = this.filters[field];
        this.editingOp = existing?.op || 'equals';
        const range = existing?.op === 'between' ? this.splitRange(existing.value) : ['', ''];
        this.editingValue = existing?.op === 'between' ? '' : existing?.value || '';
        this.editingFrom = range[0];
        this.editingTo = range[1];
        this.listSearch = '';
        clearTimeout(record.listTimer);

        if (this.columnInfo(field)?.mode === 'list') {
          this.listItems[field] = null;
          this.listMeta[field] = null;
          this.listRequested[field] = '';
          this.loadListValues(field);
        }

        requestAnimationFrame(whileAlive(record, () => this.positionPopover(field)));
      },

      // The list of one column's values. `search` is sent to the server, which looks for it among all the values, not
      // only the ones it returned: that is how a column with thousands of values is filtered by a list of a hundred.
      async loadListValues(field, search) {
        const params = toParams(this, field);
        params.delete('page');
        params.delete('cursor');
        if (search) params.set('search', search);
        const query = params.toString();
        try {
          // Cancelled with the grid, never before: an answer for what was typed earlier is told apart below.
          const response = await fetch(`${PREFIX(this.id)}/${this.id}/values?field=${encodeURIComponent(field)}${query ? '&' + query : ''}`, {
            signal: record.life.signal
          });
          if (!response.ok) throw new Error(`HTTP ${response.status}`);
          const data = await response.json();

          if (!record.alive || this.editing !== field) return;
          // A slower answer for what was typed before must not replace the list of what is typed now.
          if ((search || '') !== this.listServerSearch(field)) return;

          const selected = new Set(
            this.filters[field]?.op === 'in' ? parseInValues(this.filters[field].value) : []
          );

          // What the user ticked stays ticked while they search, also the values a search leaves out of the list:
          // those are kept at the end, so "apply" still sends them.
          const previous = this.listItems[field] || [];
          for (const item of previous) {
            if (item.checked) selected.add(item.value);
            else selected.delete(item.value);
          }

          // `value` is what the filter sends; `text` is what the list shows and its search looks at: the entry's label
          // when the server sent one (the name behind an id), else the value itself, as always.
          const hasCounts = data.hasCounts !== false;
          const items = (data.values || []).map((entry) => ({
            value: entry.value,
            text: typeof entry.label === 'string' && entry.label !== '' ? entry.label : entry.value,
            count: hasCounts ? entry.count : null,
            checked: selected.has(entry.value)
          }));

          if (search !== undefined) {
            const listed = new Set(items.map((item) => item.value));
            for (const item of previous) {
              if (item.checked && !listed.has(item.value)) items.push({ value: item.value, text: item.text, count: null, checked: true, kept: true });
            }
          } else {
            // A value of the active filter the list does not bring: named as its chip names it.
            const labels = this.filterValueLabels[field] || {};
            const listed = new Set(items.map((item) => item.value));
            for (const value of selected) {
              if (!listed.has(value)) items.push({ value, text: labels[value] ?? value, count: null, checked: true, kept: true });
            }
          }

          this.listItems[field] = items;
          this.listMeta[field] = {
            totalDistinct: data.totalDistinct || 0,
            hasMore: Boolean(data.hasMore),
            serverSearch: Boolean(data.serverSearch),
            // Once a list came back cut, every search of it goes to the server, also after a search narrows it down.
            remote: Boolean(data.serverSearch) && (Boolean(data.hasMore) || Boolean(this.listMeta[field]?.remote && search !== undefined)),
            search: search || ''
          };
        } catch (error) {
          if (error?.name === 'AbortError' || !record.alive) return;
          console.error('[netgrid] value list failed:', error);
          this.listItems[field] = [];
        }
      },

      // What the server was last asked to search for in this list ('' when nothing).
      listServerSearch(field) {
        return this.listRequested[field] || '';
      },

      // A value kept in the list only because it is ticked has no count; neither has a list that looked at a sample.
      hasCount(item) {
        return item.count !== null && item.count !== undefined;
      },

      // Typing in the list's search box. A whole list is filtered here; one the server cut is searched there, a moment
      // after the user stops typing.
      onListSearch(field) {
        if (!this.listMeta[field]?.remote) return;
        clearTimeout(record.listTimer);
        record.listTimer = setTimeout(() => {
          if (this.editing !== field) return;
          const search = this.listSearch.trim();
          this.listRequested[field] = search;
          this.loadListValues(field, search);
        }, 250);
      },

      visibleListItems(field) {
        const items = this.listItems[field] || [];
        const needle = this.listSearch.trim().toLowerCase();
        // A list searched on the server already holds the matches (plus the ticked values kept from before).
        if (!needle || this.listMeta[field]?.remote) return items;
        return items.filter((item) => item.text.toLowerCase().includes(needle));
      },

      listAllSelected(field) {
        const visible = this.visibleListItems(field);
        return visible.length > 0 && visible.every((item) => item.checked);
      },

      toggleListAll(field, checked) {
        for (const item of this.visibleListItems(field)) {
          item.checked = checked;
        }
      },

      listTruncated(field) {
        const meta = this.listMeta[field];
        if (!meta) return false;
        return meta.serverSearch ? meta.hasMore : (this.listItems[field] || []).filter((item) => !item.kept).length < meta.totalDistinct;
      },

      listTruncatedLabel(field) {
        const meta = this.listMeta[field];
        if (!meta) return '';
        const shown = (this.listItems[field] || []).filter((item) => !item.kept).length;
        // A list built in the database stops at its limit without counting what is left.
        return meta.serverSearch
          ? L('filter.values.more', { shown })
          : L('filter.values.truncated', { shown, total: meta.totalDistinct });
      },

      // The popover lives inside the card, whose overflow (horizontal scroll / virtual body)
      // clips any absolutely positioned child: with only a couple of rows the list was cut
      // off. position:fixed escapes that clip; it is placed against its header cell in
      // viewport coordinates, below it when it fits, above otherwise, clamped to the viewport.
      positionPopover(field) {
        if (this.editing !== field) return;
        const popover = this.root().querySelector(`[data-popover="${field}"]`);
        const th = popover?.closest('th');
        if (!popover || !th) return;

        // The popover changes size after it opens (value list arriving, list search): re-fit
        // on every resize. Re-fitting settles in one pass, so this does not loop.
        if (!popover.__ngResize && typeof ResizeObserver === 'function') {
          popover.__ngResize = new ResizeObserver(() => {
            if (this.editing === field) this.positionPopover(field);
          });
          popover.__ngResize.observe(popover);
          record.observers.push(popover.__ngResize);
        }

        const GAP = 8;
        const EDGE = 8;
        const s = popover.style;
        s.position = 'fixed';
        s.right = 'auto';
        s.bottom = 'auto';
        s.margin = '0';
        s.maxHeight = '';
        s.overflowY = '';

        const a = th.getBoundingClientRect();
        const vw = document.documentElement.clientWidth;
        const vh = document.documentElement.clientHeight;
        const w = popover.offsetWidth;
        const h = popover.offsetHeight;

        // Open inward: the first filterable column aligns to its header's left edge, the rest
        // to their right edge; switch sides if that runs off-screen, then clamp.
        const meta = this.columnInfo(field);
        let left = meta?.flipX === 'left' ? a.left : a.right - w;
        if (left < EDGE) left = a.left;
        else if (left + w > vw - EDGE) left = a.right - w;
        left = Math.max(EDGE, Math.min(left, vw - w - EDGE));

        const below = a.bottom + GAP;
        const above = a.top - GAP - h;
        let top = below;

        // Embedded (?embed=1): the iframe is the viewport, and a host that fits the frame to its
        // content ignores fixed elements. Ask for room instead: a min-height on <html> makes the
        // host grow the frame so the popover opens whole below its header. A fixed target, not
        // a padding re-derived from the viewport, so the resize it triggers does not loop.
        const html = document.documentElement;
        if (window.self !== window.top) {
          html.style.minHeight = `${Math.ceil(below + h + EDGE + window.scrollY)}px`;
        }

        if (below + h > vh - EDGE) {
          if (above >= EDGE) {
            top = above;
          } else {
            s.maxHeight = `${Math.max(120, vh - below - EDGE)}px`;
            s.overflowY = 'auto';
          }
        }

        s.left = `${Math.round(left)}px`;
        s.top = `${Math.round(top)}px`;
      },

      cancelEditing() {
        this.editing = null;
        document.documentElement.style.minHeight = '';
      },

      async applyFilter() {
        if (this.editing === null) return;
        const field = this.editing;

        if (this.columnInfo(field)?.mode === 'list') {
          const checked = (this.listItems[field] || []).filter((item) => item.checked);
          const selected = checked.map((item) => item.value);

          if (selected.length > 0) {
            this.filters[field] = { op: 'in', value: JSON.stringify(selected) };
          } else {
            delete this.filters[field];
          }

          // The chip reads like the list did, from the start: the labels of the ticked values go where the chips look.
          const labelled = checked.filter((item) => item.text !== item.value);
          if (labelled.length > 0) {
            const labels = { ...(this.filterValueLabels[field] || {}) };
            for (const item of labelled) labels[item.value] = item.text;
            this.filterValueLabels = { ...this.filterValueLabels, [field]: labels };
          }

          this.cancelEditing();
          this.page = 1;
          await this.refresh();
          return;
        }

        // A range needs at least one of its ends; "from..to" travels as one value.
        const from = this.editingFrom.trim();
        const to = this.editingTo.trim();
        const value = this.editingOp === 'between'
          ? (from || to ? `${from}${RANGE}${to}` : '')
          : this.editingValue.trim();

        if (isEmptyOp(this.editingOp) || value !== '') {
          this.filters[field] = { op: this.editingOp, value };
        } else {
          delete this.filters[field];
        }

        this.cancelEditing();
        this.page = 1;
        await this.refresh();
      },

      clearEditingFilter() {
        const field = this.editing;
        this.cancelEditing();
        return this.clearFilter(field);
      },

      async clearFilter(field) {
        if (field === null || field === undefined) return;
        delete this.filters[field];
        this.page = 1;
        await this.refresh();
      },

      onSearch() {
        this.page = 1;
        return this.refresh();
      },

      async go(delta) {
        if (this.isKeyset()) {
          // Keyset paging: the next and the previous page are reached with the cursors of the page on screen.
          const cursor = delta > 0 ? this.meta.keyset.next : this.meta.keyset.prev;
          if (!cursor || (delta > 0 ? !this.meta.keyset.hasNext : !this.meta.keyset.hasPrev)) return;
          this.cursor = cursor;
          await this.refresh();
          return;
        }

        const next = this.page + delta;
        if (next < 1 || next > this.totalPages) return;
        this.page = next;
        await this.refresh();
      },

      // Back to the first page. With keyset paging that is the only page reachable without walking.
      async goFirst() {
        this.cursor = '';
        this.page = 1;
        await this.refresh();
      },

      onPageSize() {
        this.page = 1;
        return this.refresh();
      },

      currentPageIds() {
        const body = document.getElementById(`${id}-body`);
        if (!body) return [];
        return Array.from(body.querySelectorAll('tr[data-id]'), (row) => row.dataset.id);
      },

      isSelected(key) {
        return this.selected.includes(key);
      },

      toggleSelection(key) {
        const index = this.selected.indexOf(key);
        if (index === -1) {
          this.selected.push(key);
        } else {
          this.selected.splice(index, 1);
        }
      },

      togglePageAll(checked) {
        const ids = this.currentPageIds();
        if (checked) {
          this.selected = Array.from(new Set([...this.selected, ...ids]));
        } else {
          this.selected = this.selected.filter((key) => !ids.includes(key));
        }
      },

      // Drops the selected keys for which gone(key) holds.
      pruneSelection(gone) {
        if (this.selected.some(gone)) this.selected = this.selected.filter((key) => !gone(key));
      },

      clearSelection() {
        if (this.selected.length > 0) this.selected = [];
      },

      // Runs after every /rows swap.
      //   scope 'all' (default): the selection survives paging, sorting, filtering and searching. Only
      //     a refresh the host asked for prunes it, and only the keys that were on screen and are no
      //     longer there (deleted, or no longer selectable); keys of other pages cannot be checked.
      //   scope 'page': the selection belongs to the rows on screen. Another page, page size, sort,
      //     filter, search or grouping empties it; the same query with fresh rows (a refresh, a column
      //     moved or hidden, a group collapsed) keeps it, minus the keys that are gone.
      // Virtual scroll loads the rows of one query in blocks, so there nothing is pruned.
      afterRowsSwap() {
        const sel = record.selection;
        const query = selectionQuery(this);
        const live = new Set(this.currentPageIds());
        const sameQuery = query === sel.query;
        sel.query = query;

        if (this.selectionScope === 'page') {
          if (!sameQuery) this.clearSelection();
          else if (!this.isVirtual()) this.pruneSelection((key) => !live.has(key));
        } else if (sameQuery && sel.hostRefresh && !this.isVirtual()) {
          const wasVisible = sel.visible;
          this.pruneSelection((key) => wasVisible.has(key) && !live.has(key));
        }

        sel.visible = live;
        this.syncSelection();
      },

      // Recomputes which bulk actions every selected row admits and, when the selection really
      // changed, raises netgrid:selection with { grid, keys, count }.
      syncSelection() {
        const sel = record.selection;
        const body = document.getElementById(`${this.id}-body`);
        const rows = new Map();
        for (const row of body?.querySelectorAll('tr[data-id]') ?? []) rows.set(row.dataset.id, row.dataset.bulk);

        const keys = [...this.selected];
        const bulk = new Map();
        let allowed = null;
        for (const key of keys) {
          const admitted = rows.has(key) ? rows.get(key) : sel.bulk.get(key);
          bulk.set(key, admitted);
          if (admitted === undefined) continue;
          const names = admitted.split(' ').filter(Boolean);
          allowed = allowed === null ? names : allowed.filter((name) => names.includes(name));
        }
        sel.bulk = bulk;
        this.bulkAllowed = allowed;

        const announced = JSON.stringify(keys);
        if (announced !== sel.announced) {
          sel.announced = announced;
          this.notifyHost('netgrid:selection', { grid: this.id, keys, count: keys.length });
        }
      },

      // Alpine calls it when the component's tree is removed (an htmx swap through alpine-compat, a page change).
      // Everything this grid left running ends here, and only this grid's: see teardownInstance.
      destroy() {
        teardownInstance(id, record);
      },

      toggleTheme() {
        const dark = document.documentElement.classList.toggle('dark');
        try {
          localStorage.setItem(THEME_KEY, dark ? 'dark' : 'light');
        } catch {
          /* storage unavailable; theme stays session-only */
        }
      }
    });

    Alpine.data('netgrid', (id) => component(id, newInstance(id)));
  };

  if (window.Alpine) {
    register();
  } else {
    document.addEventListener('alpine:init', register);
  }

  // Global state (prefix, locale) before any grid starts: PREFIX() is read outside the component too.
  readState();
  applyBrand();

  // What the runtime is keeping, for a test or a console: how many grids are alive.
  window.__NETGRID__.debug = () => ({ instances: instances.size, urlKeys: [...urlOwners.keys()] });
})();

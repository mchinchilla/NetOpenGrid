using System.Text;
using System.Text.Json;
using Jint;
using NetOpenGrid.Infrastructure.Assets;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// The shipped client runtime (<see cref="EmbeddedGridAssets.ClientRuntime"/>, the very bytes the
/// browser gets) running in a JavaScript engine, so a test can drive a grid the way a user does and
/// see what it does: which requests it sends, how it rewrites the address bar, which events it
/// raises for the host page.
/// <para>
/// What is real: the script, and the server. <c>fetch</c> goes to the test host through its
/// <see cref="HttpClient"/>, and the grid starts from the state block of a page that host rendered.
/// </para>
/// <para>
/// What is a stand-in: the browser. There is no DOM, no Alpine and no htmx: the component is the
/// plain object the script registers with <c>Alpine.data</c>, called method by method, and the
/// document is a handful of stubs. So this proves the runtime's logic (state, URLs, events, the
/// value list's items), not the markup's bindings nor Alpine's reactivity; the renderer's bindings
/// are asserted on the HTML, and the sample app is where both meet in a browser.
/// </para>
/// </summary>
internal sealed class ClientGrid : IDisposable
{
    private readonly Engine _engine;

    private ClientGrid(Engine engine, string id)
    {
        _engine = engine;
        Id = id;
    }

    public string Id { get; }

    /// <summary>
    /// Loads the page at <paramref name="pageUrl"/> from the host, hands its state blocks to the
    /// script and starts the grid (<c>init()</c>), as Alpine does on first render.
    /// </summary>
    public static async Task<ClientGrid> OpenAsync(HttpClient client, string pageUrl, string gridId, bool inIframe = false)
    {
        var html = await client.GetStringAsync(pageUrl);
        var state = GridState.Of(html, gridId).GetRawText();

        var path = pageUrl;
        var search = string.Empty;
        var cut = pageUrl.IndexOf('?', StringComparison.Ordinal);
        if (cut >= 0)
        {
            path = pageUrl[..cut];
            search = pageUrl[cut..];
        }

        var engine = new Engine(options => options.TimeoutInterval(TimeSpan.FromSeconds(20)));

        // fetch → the test host. Nothing here captures the test's synchronization context.
        engine.SetValue("__http", new Func<string, string>(url =>
        {
            using var response = Task.Run(() => client.GetAsync(url)).GetAwaiter().GetResult();
            var body = Task.Run(() => response.Content.ReadAsStringAsync()).GetAwaiter().GetResult();
            var headers = response.Headers
                .Concat(response.Content.Headers)
                .ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
            return JsonSerializer.Serialize(new { status = (int)response.StatusCode, body, headers });
        }));

        engine.SetValue("__boot", JsonSerializer.Serialize(new
        {
            id = gridId,
            path,
            search,
            state,
            inIframe,
            keyset = html.Contains("data-netgrid-pager=\"keyset\"", StringComparison.Ordinal)
        }));

        engine.Execute(Browser);
        engine.Execute(Encoding.UTF8.GetString(EmbeddedGridAssets.ClientRuntime.Bytes));
        engine.Execute("__start();");

        return new ClientGrid(engine, gridId);
    }

    /// <summary>
    /// Runs a script with <c>grid</c> (the component) in scope, waits for what it started (a promise
    /// it returns, and every request and continuation behind it) and returns its result as JSON.
    /// </summary>
    public JsonElement Run(string script)
    {
        _engine.SetValue("__out", string.Empty);
        _engine.Evaluate("(async () => { const r = await (async () => { " + script + " })(); await __settle(); __out = JSON.stringify(r === undefined ? null : r); })()")
            .UnwrapIfPromise();
        using var document = JsonDocument.Parse(_engine.GetValue("__out").AsString());
        return document.RootElement.Clone();
    }

    /// <summary>Runs the timers the script left pending (a debounce, a next frame) and what they start.</summary>
    public void RunTimers() => Run("__runTimers();");

    /// <summary>The <c>detail</c> of every event of this type raised on the grid's root so far.</summary>
    public List<JsonElement> Events(string type) =>
        Run($"return __events.filter((e) => e.type === {JsonSerializer.Serialize(type)}).map((e) => e.detail);").EnumerateArray().ToList();

    /// <summary>What the grid posted to its parent window (only inside an iframe).</summary>
    public List<JsonElement> Posted() => Run("return __posted;").EnumerateArray().ToList();

    /// <summary>Every URL the grid has asked the server for.</summary>
    public List<string> Requests() => Run("return __requests;").EnumerateArray().Select(static u => u.GetString()!).ToList();

    /// <summary>The query string in the address bar, with its leading "?" (empty when there is none).</summary>
    public string Address() => Run("return window.location.search;").GetString()!;

    public List<string> ConsoleErrors() => Run("return __errors;").EnumerateArray().Select(static e => e.GetString()!).ToList();

    public void Dispose() => _engine.Dispose();

    // The least of a browser the runtime needs to start a grid and run its methods.
    private const string Browser = """
        var window = globalThis;
        var __cfg = JSON.parse(__boot);
        var __events = [], __posted = [], __requests = [], __errors = [], __timers = [], __docListeners = [];
        var grid = null;

        const __dec = (s) => decodeURIComponent(String(s).replace(/\+/g, ' '));
        const __enc = (s) => encodeURIComponent(String(s)).replace(/%20/g, '+')
          .replace(/[!'()~]/g, (c) => '%' + c.charCodeAt(0).toString(16).toUpperCase());

        class URLSearchParams {
          constructor(init) {
            this._p = [];
            if (init instanceof URLSearchParams) {
              this._p = init._p.map((p) => [p[0], p[1]]);
            } else if (typeof init === 'string') {
              const raw = init.startsWith('?') ? init.slice(1) : init;
              for (const part of raw.split('&')) {
                if (!part) continue;
                const i = part.indexOf('=');
                this._p.push(i < 0 ? [__dec(part), ''] : [__dec(part.slice(0, i)), __dec(part.slice(i + 1))]);
              }
            }
          }
          append(k, v) { this._p.push([String(k), String(v)]); }
          delete(k) { this._p = this._p.filter((p) => p[0] !== k); }
          get(k) { const f = this._p.find((p) => p[0] === k); return f ? f[1] : null; }
          getAll(k) { return this._p.filter((p) => p[0] === k).map((p) => p[1]); }
          has(k) { return this._p.some((p) => p[0] === k); }
          set(k, v) {
            const i = this._p.findIndex((p) => p[0] === k);
            if (i < 0) { this._p.push([String(k), String(v)]); return; }
            this._p[i][1] = String(v);
            this._p = this._p.filter((p, j) => j <= i || p[0] !== k);
          }
          sort() { this._p = this._p.map((p, i) => [p, i]).sort((a, b) => (a[0][0] < b[0][0] ? -1 : a[0][0] > b[0][0] ? 1 : a[1] - b[1])).map((x) => x[0]); }
          toString() { return this._p.map((p) => __enc(p[0]) + '=' + __enc(p[1])).join('&'); }
          entries() { return this._p.map((p) => [p[0], p[1]])[Symbol.iterator](); }
          [Symbol.iterator]() { return this.entries(); }
        }

        class CustomEvent {
          constructor(type, init) { this.type = type; this.detail = init ? init.detail : undefined; this.bubbles = Boolean(init && init.bubbles); }
        }

        class AbortController {
          constructor() { this.signal = { aborted: false }; }
          abort() { this.signal.aborted = true; }
        }

        const __element = (id) => ({
          id, dataset: {}, style: { setProperty() {} }, hidden: false, innerHTML: '', tagName: 'DIV',
          offsetWidth: 0, offsetHeight: 0, clientWidth: 1200, clientHeight: 800, scrollTop: 0,
          classList: { add() {}, remove() {}, toggle() { return false; }, contains() { return false; } },
          querySelector() { return null; },
          querySelectorAll() { return []; },
          matches() { return false; },
          closest() { return null; },
          contains() { return false; },
          appendChild() {}, setAttribute() {}, removeAttribute() {}, getAttribute() { return null; },
          addEventListener() {}, removeEventListener() {}, focus() {},
          getBoundingClientRect() { return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 }; },
          // The grid raises its events here; they bubble, so a host listening on document gets them.
          dispatchEvent(e) {
            __events.push({ type: e.type, detail: JSON.parse(JSON.stringify(e.detail)), bubbles: e.bubbles });
            return true;
          }
        });

        const __root = __element(__cfg.id);
        const __body = __element(__cfg.id + '-body');
        const __stateBlock = { dataset: { netgridState: __cfg.id }, content: { textContent: __cfg.state } };

        var document = {
          documentElement: __element('html'),
          activeElement: null,
          getElementById(id) { return id === __cfg.id ? __root : id === __cfg.id + '-body' ? __body : null; },
          querySelector(selector) { return selector === '[data-netgrid-pager="keyset"]' && __cfg.keyset ? __element('pager') : null; },
          querySelectorAll(selector) { return selector.startsWith('template[data-netgrid-state]') ? [__stateBlock] : []; },
          createElement() { return __element(''); },
          addEventListener(type, handler) { __docListeners.push({ type, handler }); },
          removeEventListener() {},
          dispatchEvent(e) { for (const l of __docListeners) if (l.type === e.type) l.handler(e); return true; }
        };

        var location = { pathname: __cfg.path, search: __cfg.search, origin: 'https://host.test', href: '' };
        var history = {
          replaceState(state, title, url) {
            const cut = url.indexOf('?');
            location.pathname = cut < 0 ? url : url.slice(0, cut);
            location.search = cut < 0 ? '' : url.slice(cut);
          }
        };

        // Inside an iframe the parent is another window: what the grid posts to it is kept as the parent would get it.
        var parent = __cfg.inIframe
          ? { postMessage(data, origin) { __posted.push({ data: JSON.parse(JSON.stringify(data)), origin }); } }
          : globalThis;
        var self = globalThis, top = __cfg.inIframe ? parent : globalThis;
        var scrollY = 0;
        var addEventListener = () => {}, removeEventListener = () => {};

        var __store = {};
        var localStorage = {
          getItem(k) { return k in __store ? __store[k] : null; },
          setItem(k, v) { __store[k] = String(v); },
          removeItem(k) { delete __store[k]; }
        };

        var console = {
          error(...args) { __errors.push(args.map((a) => (a && a.stack) || String(a)).join(' ')); },
          warn() {}, log() {}
        };

        var setTimeout = (fn) => { __timers.push(fn); return __timers.length; };
        var clearTimeout = (id) => { if (id) __timers[id - 1] = null; };
        var requestAnimationFrame = (fn) => setTimeout(fn);
        var __runTimers = () => { const due = __timers; __timers = []; for (const fn of due) if (fn) fn(); };

        var CSS = { escape: (s) => String(s) };
        var htmx = { process() {} };

        var fetch = (url) => {
          __requests.push(String(url));
          const r = JSON.parse(__http(String(url)));
          return Promise.resolve({
            ok: r.status >= 200 && r.status < 300,
            status: r.status,
            headers: { get: (name) => (name.toLowerCase() in r.headers ? r.headers[name.toLowerCase()] : null) },
            text: () => Promise.resolve(r.body),
            json: () => Promise.resolve(JSON.parse(r.body))
          });
        };

        // Lets what a method started without returning it (a list loading, a refresh) run to its end: every request
        // here answers at once, so a few turns of the microtask queue are all it takes.
        var __settle = async () => { for (let i = 0; i < 200; i++) await null; };

        var __factory = null;
        var Alpine = { data(name, factory) { __factory = factory; } };

        // What Alpine does with x-data="netgrid('id')": build the component and call init().
        var __start = () => {
          grid = __factory(__cfg.id);
          grid.$el = __root;
          grid.$watch = () => {};
          grid.$nextTick = (fn) => fn();
          grid.$refs = {};
          grid.init();
        };
        """;
}

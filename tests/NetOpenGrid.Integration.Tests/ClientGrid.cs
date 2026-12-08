using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jint;
using Xunit;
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
    private readonly ClientPage _page;
    private readonly int _mount;
    private readonly bool _ownsPage;

    internal ClientGrid(ClientPage page, string id, int mount, bool ownsPage = false)
    {
        _page = page;
        _mount = mount;
        _ownsPage = ownsPage;
        Id = id;
    }

    public string Id { get; }

    /// <summary>
    /// Loads the page at <paramref name="pageUrl"/> from the host, hands its state blocks to the
    /// script and starts the grid (<c>init()</c>), as Alpine does on first render.
    /// </summary>
    public static async Task<ClientGrid> OpenAsync(HttpClient client, string pageUrl, string gridId, bool inIframe = false)
    {
        var page = await ClientPage.OpenAsync(client, pageUrl, [gridId], new ClientPageOptions { InIframe = inIframe });
        return new ClientGrid(page, gridId, 0, ownsPage: true);
    }

    /// <summary>
    /// Runs a script with <c>grid</c> (the component), <c>__root</c> and <c>__body</c> (its elements) in scope,
    /// waits for what it started (a promise it returns, and every request and continuation behind it) and
    /// returns its result as JSON.
    /// </summary>
    public JsonElement Run(string script) => _page.Run(
        $"const __m = __mounts[{_mount}]; const grid = __m.grid, __root = __m.root, __body = __m.body; {script}");

    /// <summary>Runs the timers the script left pending (a debounce, a next frame) and what they start.</summary>
    public void RunTimers() => _page.RunTimers();

    /// <summary>The <c>detail</c> of every event of this type raised on the grid's root so far.</summary>
    public List<JsonElement> Events(string type) =>
        _page.Run($"return __events.filter((e) => e.type === {JsonSerializer.Serialize(type)} && e.mount === {_mount}).map((e) => e.detail);")
            .EnumerateArray().ToList();

    /// <summary>What the grid posted to its parent window (only inside an iframe).</summary>
    public List<JsonElement> Posted() => _page.Run("return __posted;").EnumerateArray().ToList();

    /// <summary>Every URL the page has asked the server for.</summary>
    public List<string> Requests() => _page.Requests();

    /// <summary>The query string in the address bar, with its leading "?" (empty when there is none).</summary>
    public string Address() => _page.Address();

    public List<string> ConsoleErrors() => _page.ConsoleErrors();

    /// <summary>
    /// What Alpine does when the grid's tree leaves the document (an htmx swap, a page change): the root is
    /// gone and the component's <c>destroy()</c> runs.
    /// </summary>
    public void Destroy() => Run("__root.isConnected = false; grid.destroy();");

    public void Dispose()
    {
        if (_ownsPage)
        {
            _page.Dispose();
        }
    }
}

internal sealed class ClientPageOptions
{
    public bool InIframe { get; init; }

    /// <summary>False runs the page in a browser without <c>IntersectionObserver</c>.</summary>
    public bool IntersectionObserver { get; init; } = true;

    /// <summary>The <c>localStorage</c> the page starts with, as JSON (what a reload keeps).</summary>
    public string Storage { get; init; } = "{}";
}

/// <summary>
/// One document with one address bar and any number of grids in it, in the same JavaScript engine: what a page
/// with several grids is. See <see cref="ClientGrid"/> for what is real here and what is a stand-in.
/// </summary>
internal sealed partial class ClientPage : IDisposable
{
    private readonly Engine _engine;
    private readonly HttpClient _client;
    private readonly ClientPageOptions _options;
    private readonly string[] _gridIds;

    private ClientPage(Engine engine, HttpClient client, ClientPageOptions options, string[] gridIds)
    {
        _engine = engine;
        _client = client;
        _options = options;
        _gridIds = gridIds;
    }

    /// <summary>
    /// Loads the page from the host and starts the grids named, in that order, as Alpine does with the
    /// <c>x-data</c> of a document it has just received.
    /// </summary>
    public static async Task<ClientPage> OpenAsync(HttpClient client, string pageUrl, string[] gridIds, ClientPageOptions? options = null)
    {
        options ??= new ClientPageOptions();
        var html = await client.GetStringAsync(pageUrl);

        var path = pageUrl;
        var search = string.Empty;
        var cut = pageUrl.IndexOf('?', StringComparison.Ordinal);
        if (cut >= 0)
        {
            path = pageUrl[..cut];
            search = pageUrl[cut..];
        }

        var engine = new Engine(o => o.TimeoutInterval(TimeSpan.FromSeconds(20)));

        // fetch → the test host. Nothing here captures the test's synchronization context.
        engine.SetValue("__http", new Func<string, string, string>((url, headersJson) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            foreach (var header in JsonSerializer.Deserialize<Dictionary<string, string>>(headersJson) ?? [])
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = Task.Run(() => client.SendAsync(request)).GetAwaiter().GetResult();
            var body = Task.Run(() => response.Content.ReadAsStringAsync()).GetAwaiter().GetResult();
            var headers = response.Headers
                .Concat(response.Content.Headers)
                .ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
            return JsonSerializer.Serialize(new { status = (int)response.StatusCode, body, headers });
        }));

        engine.SetValue("__boot", JsonSerializer.Serialize(new
        {
            path,
            search,
            inIframe = options.InIframe,
            intersectionObserver = options.IntersectionObserver,
            storage = options.Storage
        }));

        engine.Execute(Browser);
        engine.Execute(Encoding.UTF8.GetString(EmbeddedGridAssets.ClientRuntime.Bytes));

        var page = new ClientPage(engine, client, options, gridIds);
        foreach (var id in gridIds)
        {
            page.Mount(html, id);
        }

        return page;
    }

    /// <summary>The grid with this id that is in the document now.</summary>
    public ClientGrid Grid(string id)
    {
        var mount = Run($"return __mounts.map((m, i) => (m.id === {JsonSerializer.Serialize(id)} ? i : -1)).filter((i) => i >= 0).pop() ?? -1;").GetInt32();
        Assert.True(mount >= 0, $"no grid '{id}' was started on this page");
        return new ClientGrid(this, id, mount);
    }

    /// <summary>
    /// Starts the grid <paramref name="id"/> of some HTML the page received after it loaded (a fragment an
    /// htmx swap or a row detail put in the document). <paramref name="replace"/> says the grid that had this
    /// id left the document with that swap; false leaves it there, which is two live grids with one id.
    /// </summary>
    public ClientGrid Mount(string html, string id, bool replace = true)
    {
        var state = GridState.Of(html, id).GetRawText();
        var root = Regex.Match(html, $"<div id=\"{Regex.Escape(id)}\" x-data=\"netgrid\\('[^']*'\\)\"(?<attrs>[^>]*)>");
        Assert.True(root.Success, $"no root element for grid '{id}'");

        var dataset = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match attribute in DataAttribute().Matches(root.Groups["attrs"].Value))
        {
            var name = Regex.Replace(attribute.Groups["name"].Value, "-([a-z])", static m => m.Groups[1].Value.ToUpperInvariant());
            dataset[name] = System.Net.WebUtility.HtmlDecode(attribute.Groups["value"].Value);
        }

        var body = Regex.Match(html, $"<tbody id=\"{Regex.Escape(id)}-body\"[^>]*>(?<rows>.*?)</tbody>", RegexOptions.Singleline);

        // The element a master grid fills with its detail (WithRowDetail(url, "#target")), when the page has it.
        var containers = dataset.TryGetValue("detailTarget", out var target) &&
                         target.StartsWith('#') &&
                         html.Contains($"id=\"{target[1..]}\"", StringComparison.Ordinal)
            ? new[] { target[1..] }
            : [];

        var mount = Run("return __mount(" + JsonSerializer.Serialize(JsonSerializer.Serialize(new
        {
            id,
            state,
            body = body.Groups["rows"].Value,
            dataset,
            keyset = html.Contains("data-netgrid-pager=\"keyset\"", StringComparison.Ordinal),
            containers,
            replace
        })) + ");").GetInt32();

        return new ClientGrid(this, id, mount);
    }

    /// <summary>Starts the grids of the HTML that now sits in an element of the page (a detail panel that was filled).</summary>
    public List<ClientGrid> MountInserted(string elementId)
    {
        var html = Run($"return __els[{JsonSerializer.Serialize(elementId)}].innerHTML;").GetString()!;
        return Regex.Matches(html, "<div id=\"(?<id>[^\"]+)\" x-data=\"netgrid\\(")
            .Select(m => Mount(html, m.Groups["id"].Value))
            .ToList();
    }

    /// <summary>
    /// Runs a script, waits for what it started (a promise it returns, and every request and continuation
    /// behind it) and returns its result as JSON.
    /// </summary>
    public JsonElement Run(string script)
    {
        _engine.SetValue("__out", string.Empty);
        _engine.Evaluate("(async () => { const r = await (async () => { " + script + " })(); await __settle(); __out = JSON.stringify(r === undefined ? null : r); })()")
            .UnwrapIfPromise();
        using var document = JsonDocument.Parse(_engine.GetValue("__out").AsString());
        return document.RootElement.Clone();
    }

    public void RunTimers() => Run("__runTimers();");

    /// <summary>Every URL the page has asked the server for.</summary>
    public List<string> Requests() => Run("return __requests;").EnumerateArray().Select(static u => u.GetString()!).ToList();

    /// <summary>The value of a header in every request made to a URL, in order (null where it was not sent).</summary>
    public List<string?> RequestHeader(string url, string header) => Run(
            $"return __requestLog.filter((r) => r.url === {JsonSerializer.Serialize(url)}).map((r) => (r.headers[{JsonSerializer.Serialize(header)}] ?? null));")
        .EnumerateArray().Select(static h => h.GetString()).ToList();

    /// <summary>What an element of the page (not a grid: a container the host put there) holds as HTML.</summary>
    public string ElementHtml(string elementId) => Run($"return __els[{JsonSerializer.Serialize(elementId)}].innerHTML;").GetString()!;

    /// <summary>The text of what the runtime built inside an element with DOM calls (a status line, a button).</summary>
    public string ElementText(string elementId) => Run($"return __els[{JsonSerializer.Serialize(elementId)}].__text();").GetString()!;

    /// <summary>The requests whose answer never arrived because the page cancelled them.</summary>
    public List<string> Cancelled() => Run("return __cancelled;").EnumerateArray().Select(static u => u.GetString()!).ToList();

    /// <summary>The query string in the address bar, with its leading "?" (empty when there is none).</summary>
    public string Address() => Run("return window.location.search;").GetString()!;

    public List<string> ConsoleErrors() => Run("return __errors;").EnumerateArray().Select(static e => e.GetString()!).ToList();

    /// <summary>From here on a request stays in flight until <see cref="ReleaseRequests"/>.</summary>
    public void HoldRequests() => Run("__hold = true;");

    /// <summary>The server answers every request in flight, in the order they were sent; the cancelled ones are gone.</summary>
    public void ReleaseRequests() => Run("__release();");

    /// <summary>The grid's root scrolls into view (or its tab is shown): what an <c>IntersectionObserver</c> reports.</summary>
    public void Show(string id) => Run($"__show({JsonSerializer.Serialize(id)});");

    /// <summary>What the runtime says it is keeping (<c>window.__NETGRID__.debug()</c>).</summary>
    public JsonElement Debug() => Run("return window.__NETGRID__.debug();");

    /// <summary>The user reloads: a new document at the address the page is at now, with the same <c>localStorage</c>.</summary>
    public async Task<ClientPage> ReloadAsync()
    {
        var url = Run("return window.location.pathname + window.location.search;").GetString()!;
        var storage = Run("return JSON.stringify(__store);").GetString()!;
        Dispose();
        return await OpenAsync(_client, url, _gridIds, new ClientPageOptions
        {
            InIframe = _options.InIframe,
            IntersectionObserver = _options.IntersectionObserver,
            Storage = storage
        });
    }

    public void Dispose() => _engine.Dispose();

    [GeneratedRegex("data-(?<name>[a-z-]+)(?:=\"(?<value>[^\"]*)\")?")]
    private static partial Regex DataAttribute();

    // The least of a browser the runtime needs to start grids and run their methods.
    private const string Browser = """
        var window = globalThis;
        var __cfg = JSON.parse(__boot);
        var __events = [], __posted = [], __requests = [], __requestLog = [], __cancelled = [], __errors = [], __timers = [];
        var __docListeners = [], __winListeners = [], __mounts = [], __els = {}, __observers = [];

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
          keys() { return this._p.map((p) => p[0])[Symbol.iterator](); }
          entries() { return this._p.map((p) => [p[0], p[1]])[Symbol.iterator](); }
          [Symbol.iterator]() { return this.entries(); }
        }

        class CustomEvent {
          constructor(type, init) { this.type = type; this.detail = init ? init.detail : undefined; this.bubbles = Boolean(init && init.bubbles); }
        }

        // abort() tells whoever listens on the signal, as in a browser: that is how a fetch in flight is cancelled.
        class AbortController {
          constructor() {
            const listeners = [];
            this.signal = { aborted: false, __listeners: listeners, addEventListener(type, fn) { listeners.push(fn); }, removeEventListener() {} };
          }
          abort() {
            if (this.signal.aborted) return;
            this.signal.aborted = true;
            for (const fn of this.signal.__listeners) fn();
          }
        }

        const __unescape = (s) => String(s).replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&');

        // A row of a <tbody>, read from the HTML the server sent: its attributes, and the one control a detail needs.
        const __row = (attributes) => {
          const row = {
            tagName: 'TR', dataset: {}, __attrs: {}, nextElementSibling: null,
            __toggle: { __attrs: {}, setAttribute(n, v) { this.__attrs[n] = String(v); }, getAttribute(n) { return n in this.__attrs ? this.__attrs[n] : null; } },
            hasAttribute(n) { return n in row.__attrs; },
            getAttribute(n) { return n in row.__attrs ? row.__attrs[n] : null; },
            setAttribute(n, v) { row.__attrs[n] = String(v); },
            removeAttribute(n) { delete row.__attrs[n]; },
            querySelector(selector) { return selector.includes('data-detail-toggle') ? row.__toggle : null; },
            querySelectorAll() { return []; },
            closest(selector) { return selector.startsWith('tr') ? row : null; },
            after(node) { row.nextElementSibling = node; node.remove = () => { row.nextElementSibling = null; }; },
            cells: []
          };
          const re = /([^\s=]+)(?:="([^"]*)")?/g;
          let m;
          while ((m = re.exec(attributes))) {
            const value = __unescape(m[2] === undefined ? '' : m[2]);
            row.__attrs[m[1]] = value;
            if (m[1].startsWith('data-')) row.dataset[m[1].slice(5).replace(/-([a-z])/g, (x, c) => c.toUpperCase())] = value;
          }
          return row;
        };

        const __element = (id) => {
          const el = {
            id, dataset: {}, style: { setProperty() {} }, hidden: false, tagName: 'DIV', isConnected: true,
            __html: '', __kids: [], __attrs: {}, __listeners: [], __rows: null,
            offsetWidth: 0, offsetHeight: 0, clientWidth: 1200, clientHeight: 800, scrollTop: 0,
            classList: { add() {}, remove() {}, toggle() { return false; }, contains() { return false; } },
            querySelector(selector) {
              if (selector[0] !== '.') return null;
              const cls = selector.slice(1);
              const find = (node) => {
                for (const kid of node.__kids || []) {
                  if (typeof kid === 'string') continue;
                  if (kid.className === cls) return kid;
                  const inner = find(kid);
                  if (inner) return inner;
                }
                return null;
              };
              return find(el);
            },
            querySelectorAll(selector) {
              if (selector === 'tr[data-detail]') return el.__rowEls().filter((r) => 'detail' in r.dataset);
              if (selector === 'tr[data-detail-row]') {
                return el.__rowEls().map((r) => r.nextElementSibling).filter((n) => n && n.hasAttribute('data-detail-row'));
              }
              if (selector === '[data-netgrid]') {
                const found = [];
                const re = /<div id="([^"]+)" x-data="netgrid\(/g;
                let m;
                while ((m = re.exec(el.__html))) found.push({ id: m[1] });
                return found;
              }
              return [];
            },
            matches() { return false; },
            closest() { return null; },
            contains() { return false; },
            appendChild(node) { el.__kids.push(node); return node; },
            append(...nodes) { el.__kids.push(...nodes); },
            replaceChildren(...nodes) { el.__html = ''; el.__rows = null; el.__kids = nodes; },
            insertCell() { const cell = __element(''); el.__kids.push(cell); return cell; },
            remove() { el.isConnected = false; },
            setAttribute(n, v) { el.__attrs[n] = String(v); },
            removeAttribute(n) { delete el.__attrs[n]; },
            getAttribute(n) { return n in el.__attrs ? el.__attrs[n] : null; },
            hasAttribute(n) { return n in el.__attrs; },
            addEventListener(type, handler, options) { el.__listeners.push({ type, handler, signal: options && options.signal }); },
            removeEventListener() {}, focus() {},
            getBoundingClientRect() { return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 }; },
            dispatchEvent() { return true; },
            // What a test needs to see of it: its listeners fired, its rows, its text.
            __fire(type, event) { for (const l of el.__listeners) if (l.type === type && !(l.signal && l.signal.aborted)) l.handler(event); },
            __rowEls() {
              if (!el.__rows) {
                el.__rows = [];
                const re = /<tr\b([^>]*)>/g;
                let m;
                while ((m = re.exec(el.__html))) el.__rows.push(__row(m[1]));
              }
              return el.__rows;
            },
            __text() { return (el.textContent || '') + el.__kids.map((k) => (typeof k === 'string' ? k : k.__text())).join(''); }
          };
          Object.defineProperty(el, 'innerHTML', {
            get() { return el.__html; },
            set(value) { el.__html = String(value); el.__kids = []; el.__rows = null; }
          });
          return el;
        };

        var document = {
          documentElement: __element('html'),
          activeElement: null,
          getElementById(id) { const el = __els[id]; return el && el.isConnected ? el : null; },
          querySelector(selector) {
            if (selector === '[data-netgrid-pager="keyset"]') return __mounts.some((m) => m.keyset && m.root.isConnected) ? __element('pager') : null;
            if (selector[0] === '#') return document.getElementById(selector.slice(1));
            return null;
          },
          querySelectorAll(selector) {
            return selector.startsWith('template[data-netgrid-state]') ? __mounts.filter((m) => m.root.isConnected).map((m) => m.block) : [];
          },
          createElement(tag) { const el = __element(''); el.tagName = String(tag || 'div').toUpperCase(); el.isConnected = false; return el; },
          addEventListener(type, handler, options) { __docListeners.push({ type, handler, signal: options && options.signal }); },
          removeEventListener() {},
          dispatchEvent(e) { for (const l of __docListeners) if (l.type === e.type && !(l.signal && l.signal.aborted)) l.handler(e); return true; }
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
        var addEventListener = (type, handler, options) => { __winListeners.push({ type, handler, signal: options && options.signal }); };
        var removeEventListener = () => {};
        // A message another window posts to this one (window.postMessage from a parent or a sibling frame).
        var __postMessage = (data, origin) => {
          for (const l of __winListeners) {
            if (l.type === 'message' && !(l.signal && l.signal.aborted)) l.handler({ data, origin: origin === undefined ? location.origin : origin });
          }
        };

        var __store = JSON.parse(__cfg.storage || '{}');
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

        // Nothing is on screen until a test says so (__show): a grid in a hidden tab, or below the fold.
        if (__cfg.intersectionObserver !== false) {
          globalThis.IntersectionObserver = class {
            constructor(callback) { this.callback = callback; this.targets = []; __observers.push(this); }
            observe(el) { this.targets.push(el); }
            unobserve(el) { this.targets = this.targets.filter((t) => t !== el); }
            disconnect() { this.targets = []; }
          };
        }
        var __show = (id) => {
          for (const o of __observers) {
            for (const target of [...o.targets]) {
              if (target.id === id) o.callback([{ target, isIntersecting: true }], o);
            }
          }
        };

        const __abortError = () => { const e = new Error('The operation was aborted.'); e.name = 'AbortError'; return e; };
        const __respond = (url, headers) => {
          const r = JSON.parse(__http(url, JSON.stringify(headers)));
          return {
            ok: r.status >= 200 && r.status < 300,
            status: r.status,
            headers: { get: (name) => (name.toLowerCase() in r.headers ? r.headers[name.toLowerCase()] : null) },
            text: () => Promise.resolve(r.body),
            json: () => Promise.resolve(JSON.parse(r.body))
          };
        };

        // A request answers at once, or stays in flight while __hold is on: then it ends when the test releases it
        // (the server answers) or when the page aborts it (the promise rejects with AbortError, as fetch does).
        var __hold = false, __pending = [];
        var fetch = (url, init) => {
          url = String(url);
          const headers = Object.assign({}, init && init.headers);
          const signal = init && init.signal;
          __requests.push(url);
          __requestLog.push({ url, headers });
          if (signal && signal.aborted) { __cancelled.push(url); return Promise.reject(__abortError()); }
          if (!__hold) return Promise.resolve(__respond(url, headers));
          return new Promise((resolve, reject) => {
            const entry = { done: false };
            entry.finish = () => { if (!entry.done) { entry.done = true; resolve(__respond(url, headers)); } };
            if (signal) signal.addEventListener('abort', () => { if (!entry.done) { entry.done = true; __cancelled.push(url); reject(__abortError()); } });
            __pending.push(entry);
          });
        };
        var __release = () => { __hold = false; const due = __pending; __pending = []; for (const entry of due) entry.finish(); };

        // Lets what a method started without returning it (a list loading, a refresh) run to its end: every request
        // here answers at once, so a few turns of the microtask queue are all it takes.
        var __settle = async () => { for (let i = 0; i < 200; i++) await null; };

        var __factory = null;
        var Alpine = { data(name, factory) { __factory = factory; } };

        // What Alpine does with x-data="netgrid('id')": build the component and call init().
        var __mount = (json) => {
          const cfg = JSON.parse(json);
          if (cfg.replace) for (const m of __mounts) if (m.id === cfg.id) { m.root.isConnected = false; m.body.isConnected = false; }
          const n = __mounts.length;
          const root = __element(cfg.id);
          Object.assign(root.dataset, cfg.dataset);
          // The grid raises its events here; they bubble, so a host listening on document gets them.
          root.dispatchEvent = (e) => {
            __events.push({ type: e.type, detail: JSON.parse(JSON.stringify(e.detail)), bubbles: e.bubbles, mount: n });
            return true;
          };
          const body = __element(cfg.id + '-body');
          body.innerHTML = cfg.body;
          for (const container of cfg.containers) if (!__els[container]) __els[container] = __element(container);
          __els[cfg.id] = root;
          __els[cfg.id + '-body'] = body;
          const grid = __factory(cfg.id);
          grid.$el = root;
          grid.$watch = () => {};
          grid.$nextTick = (fn) => fn();
          grid.$refs = {};
          __mounts.push({ id: cfg.id, grid, root, body, keyset: cfg.keyset, block: { dataset: { netgridState: cfg.id }, content: { textContent: cfg.state } } });
          grid.init();
          return n;
        };
        """;
}

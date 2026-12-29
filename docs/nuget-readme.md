# NetOpenGrid

**Server-rendered HTML data grid for ASP.NET Core (.NET 10): HTMX + Alpine.js on the client, precompiled delegates on the server.**

[![NuGet](https://img.shields.io/nuget/v/NetOpenGrid?style=flat-square&logo=nuget&label=NuGet)](https://www.nuget.org/packages/NetOpenGrid)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-MIT-22c55e?style=flat-square)](https://github.com/mchinchilla/NetOpenGrid/blob/main/LICENSE)

![NetOpenGrid: product catalog with row selection and the Excel-style Category filter open](https://raw.githubusercontent.com/mchinchilla/NetOpenGrid/main/docs/images/products-grid.png)

No virtual DOM. No reflection on the hot path. No per-request expression compilation. The server renders
only the current page's `<tbody>`; filtering, sorting, searching, paging and grouping run on delegates
compiled exactly once when the grid is configured.

Full documentation (English and Spanish), architecture diagrams, the configuration reference and a runnable
sample live on GitHub: <https://github.com/mchinchilla/NetOpenGrid>

## Install

```bash
dotnet add package NetOpenGrid                      # meta-package: Infrastructure + Application + Domain
dotnet add package NetOpenGrid.Persistence.EFCore   # optional: EF Core data source (SQL push-down)
```

Or reference only the pieces you need. All packages share the same version number.

| Package | Contents |
|---|---|
| `NetOpenGrid` | Meta-package with no assembly of its own. References the three packages below. |
| `NetOpenGrid.Infrastructure` | `AddNetOpenGrid()`, `MapNetOpenGrid()`, HTML renderer, endpoints, embedded JS/HTMX/Alpine assets, CSV export, i18n |
| `NetOpenGrid.Application` | `GridOptionsBuilder<T>`, request parser, in-memory pipeline (filter, search, sort, page, group), JSON mode. No ASP.NET Core dependency |
| `NetOpenGrid.Domain` | Contracts and descriptors: columns, filters, sorting, paging, grouping, `IGridDataSource<T>`. Dependency-free |
| `NetOpenGrid.Persistence.EFCore` | `EFCoreGridDataSource<T>`: translates filters, sorting, paging and value counts into `IQueryable` expressions |

## Quick start

**1. Register the grid.** Options are validated and compiled once, at startup:

```csharp
using NetOpenGrid.Infrastructure;

builder.Services.AddNetOpenGrid(o =>        // optional: asset/css routes
{
    o.AssetPrefix = "/_netgrid";            // js + htmx + alpine served by the component
    o.CssPath = "/css";                     // where YOUR compiled theme css lives
})
.AddGrid<Employee>("employees",
    options => options
        .WithTitle("Employees")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .EnableRowSelection(e => e.Id.ToString("D"))
        .AddColumn("fullName", e => e.FullName, c => c.Header("Full name").Searchable())
        .AddColumn("salary", e => e.Salary, c => c
            .Header("Salary")
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C0", CultureInfo.GetCultureInfo("en-US"))))
        .AddColumn("hiredOn", e => e.HiredOn, c => c.Format(d => d.ToString("yyyy-MM-dd"))),
    (_, opts) => new InMemoryGridDataSource<Employee>(opts, EmployeeData.All));
```

**2. Map the endpoints.** Shell, row fragment and component assets:

```csharp
app.UseStaticFiles();     // only for your theme css
app.MapNetOpenGrid();     // GET /netgrid/:id · /rows · /values · /export · /_netgrid/*
```

**3. Open `http://localhost:PORT/netgrid/employees`.** The component serves its own JS (Alpine + HTMX
embedded in the assembly); there is nothing to copy into `wwwroot` except the theme CSS. Copy the precompiled
`netopengrid-grid.css` or `netopengrid-midnight.css` from
[`samples/NetOpenGrid.Example/wwwroot/css`](https://github.com/mchinchilla/NetOpenGrid/tree/main/samples/NetOpenGrid.Example/wwwroot/css)
into `wwwroot/css/`, or compile the `themes/` sources with the Tailwind v4 CLI.

## Embedding in a Razor view

Each grid is its own HTML document at `/netgrid/{id}`. Put it in any Razor view with an iframe and `?embed=1`,
which drops the standalone chrome and makes the grid background transparent:

```cshtml
@page
@{
    // Forward this page's query string: grid state lives in the URL, so /products?sort=price:desc is a deep link.
    var gridSrc = "/netgrid/products?embed=1"
        + (Request.QueryString.HasValue ? "&" + Request.QueryString.Value![1..] : "");
}

<h1>Products</h1>
<iframe class="grid-frame" data-netgrid src="@gridSrc" title="Product catalog"></iframe>
```

```css
.grid-frame { display: block; width: 100%; height: 640px; border: 0; color-scheme: normal; }
```

The frame is same-origin, so a few lines in your layout can size it to its content:

```html
<script>
    const fitted = new WeakSet();
    const fitGrid = (frame) => {
        const doc = frame.contentDocument;
        if (!doc?.body || doc.URL === "about:blank" || fitted.has(doc)) return;
        fitted.add(doc);
        // Measure <html>, not <body>: the grid's last margin collapses out of <body>.
        const fit = () => { frame.style.height = `${Math.ceil(doc.documentElement.getBoundingClientRect().height)}px`; };
        new ResizeObserver(fit).observe(doc.documentElement);
        fit();
    };
    for (const frame of document.querySelectorAll("iframe[data-netgrid]")) {
        frame.addEventListener("load", () => fitGrid(frame));
        if (frame.contentDocument?.readyState === "complete") fitGrid(frame);
    }
</script>
```

- Call `.WithMinHeight("")` on embedded grids; the default minimum height is meant for standalone pages.
- `color-scheme: normal` keeps the frame transparent when your page is in dark mode.
- Row-action links rendered with `target="_top"` navigate the whole page.
- Build the URL in code and write `src="@gridSrc"`. Razor does not evaluate `src="/x?embed=1@query"`, because it reads `1@query` as an e-mail address.

The complete, runnable Razor Pages walkthrough is in the repository README, and
[`samples/NetOpenGrid.Example`](https://github.com/mchinchilla/NetOpenGrid/tree/main/samples/NetOpenGrid.Example)
embeds an in-memory grid, an EF Core grid and a JSON grid.

## EF Core (SQL push-down)

`EFCoreGridDataSource<T>` composes `Where` / `OrderBy` / `Skip` / `Take` on your `IQueryable<T>` using the
same columns, operators and parsing rules as the in-memory grid.

```csharp
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(cs));

builder.Services.AddNetOpenGrid().AddGrid<Employee>("employees",
    options => options
        .AddColumn(e => e.FullName, c => c.Searchable())   // use the Expression overloads
        .AddColumn(e => e.Salary)
        .AddColumn(e => e.HiredOn),
    (sp, opts) => new EFCoreGridDataSource<Employee>(
        opts,
        sp,
        scoped => scoped.GetRequiredService<AppDb>().Set<Employee>().AsNoTracking().OrderBy(e => e.Id)));
```

- Define columns with the `AddColumn(e => e.Prop, ...)` expression overloads. A sortable, filterable or
  searchable column that only has a `Func` fails at construction with the offending fields listed.
- String operators and the quick search translate to `lower(column) LIKE @pattern ESCAPE '\'` (`EF.Functions.Like`, escaped wildcards): case-insensitive on every provider, PostgreSQL included. `.UseILike()` on the data source uses `column ILIKE @pattern` instead (Npgsql provider).
- Filter literals are parsed once with the same invariant parser as the in-memory pipeline and reach SQL
  as parameters, never as text of the statement.
- The data source opens an `IServiceScope` per request, so a scoped `DbContext` works as-is.
- SQL does not guarantee stable ties: add a sort on a unique column for deterministic paging.


![Orders grid over EF Core, grouped by country](https://raw.githubusercontent.com/mchinchilla/NetOpenGrid/main/docs/images/orders-grouped.png)

## JSON mode

Same pipeline over `JsonElement` rows. Selectors are property names; no reflection.

```csharp
var options = new JsonGridOptionsBuilder()
    .WithId("orders")
    .AddColumn("customer", c => c.Searchable())
    .AddColumn("amount", c => c.AllowedOps(FilterOpSet.Numeric))
    .Build();

builder.Services.AddNetOpenGrid().AddGrid(options, (_, o) => new JsonGridDataSource(o, json));
// also: new JsonGridDataSource(o, streamLoader) · JsonGridDataSource.FromFileAsync(...)
```

Missing properties behave like `null` (sort lowest, match `is-empty`).

## Keyset paging (large tables)

Opt-in per grid: declare a total order ending in a unique key and the EF Core source pages without `OFFSET`
and without counting the table. The pager becomes first / previous / next.

```csharp
.WithKeysetPaging(k => k
    .Descending(c => c.StartedAt)
    .Descending(c => c.Id)             // unique key last (required)
    .WithCountCap(10_000))             // optional: "1,234 records" or "more than 10,000"
```

```sql
WHERE … AND c."StartedAt" <= @p0 AND (c."StartedAt" < @p0 OR (c."StartedAt" = @p0 AND c."Id" < @p1))
ORDER BY c."StartedAt" DESC, c."Id" DESC LIMIT @p2
```

- The user may sort by any sortable column: it goes first and the declared keys break the ties.
- NULLs are placed on purpose: last by default (`ORDER BY col IS NULL, col`), or as the database sorts them with
  `.NullsSortAs(GridKeysetNulls.Largest)` (PostgreSQL) / `Smallest`.
- The cursor is opaque and validated (order, filters, number and type of values). An invalid or tampered one is
  answered with the first page (`200`, `X-Grid-Cursor-Rejected: 1`), never an error, and it can only move the
  position inside the already filtered query.
- Changing a filter, the search, the sort or the page size goes back to the first page.
- Not combined with grouping or virtual scroll. Header and footer totals do work: they are computed over
  the whole filtered set, without the cursor.

## Context parameters and mounting under a route

```csharp
app.MapNetOpenGrid(o => o.Prefix = "/admin/grids");                       // unchanged
app.MapGroup("/c/{tenant}").MapNetOpenGrid(o => o.Prefix = "/grids")      // /c/{tenant}/grids/{gridId}/rows · /values · /export
   .RequireAuthorization("Portal");

builder.Services.AddNetOpenGrid().AddGrid<Call>("calls",
    options => options.WithContextParameters("tenant") /* … */,
    (_, opts) => EFCoreGridDataSource<Call>.ForRequest(opts, request =>
    {
        var tenant = request["tenant"];                                   // from the route, never the query string
        return request.Services.GetRequiredService<AppDb>().Calls.AsNoTracking().Where(c => c.Tenant == tenant);
    }));
```

A fragment rendered with `Request.ToGridRequestValues()` on `/c/acme/…` publishes `/c/acme/grids` as the
prefix of its data requests. Assets are mapped once, at the root; when the only mount is on a route group,
also call `app.MapNetOpenGridAssets()`.


## Features

- Pluggable data sources: in-memory, JSON (`JsonElement`) and EF Core with SQL push-down.
- 11 filter operators with a per-column-type whitelist (text, numeric, date, enum, bool). Compact
  symbols `=` `!=` `>` `>=` `<` `<=` `~` are accepted in the query string.
- Excel-style filters: distinct-value checklist with counts that ignore the column's own filter. The list is
  bounded (`WithFilterValuesLimit`) and, with EF Core, searched on the server; `FilterEditor(GridFilterEditor.Operators)`
  gives a text column contains / starts with / ends with instead.
- Range filter: `.WithRangeFilter()` adds `between` to a numeric or date column
  (`filter=startedAt:between:2026-01-01..2026-01-31`, both ends included, either one optional).
- Keyset paging for large tables (`WithKeysetPaging`) and per-grid context parameters taken from the route
  (`WithContextParameters`), see above.
- Several grids in one page: `WithUrlState(GridUrlState.Prefixed("orders"))` gives a grid its own part of the
  URL (`orders.sort=…`), `GridUrlState.None` keeps it out. Each grid ends its own requests, listeners and
  observers when it leaves the DOM. Two grids on the same parameters are reported in the log and the console.
- Master-detail: `WithRowDetail(url, "#panel")` loads the detail of the active row (usually another grid,
  mounted under the parent's route) into an element of your page, keeps the active row in the URL and raises
  `netgrid:detail`.
- Deferred load: `WithDeferredLoad()` renders the grid without querying and asks for the rows when it is seen
  (tabs, accordions), or when the page sends `netgrid:activate`.
- Aggregates: `SUM`, `AVG`, `MIN`, `MAX` and `COUNT` over the whole filtered set, pushed down to SQL, in
  header, footer and group rows; they work with keyset paging too.
- Global search with debounce, OR across `Searchable` columns.
- Stable multi-sort (shift-click) with deterministic ties and nulls first.
- Nested grouping up to 3 levels (`groupby=` + `expand=` in the URL). Groups are paged, not rows. Group
  headers show the column's `.Format(...)` of the value; the raw value stays in the URL. EF Core groups in
  SQL (`GROUP BY` per level, rows only for expanded groups, capped by `.WithMaxGroupRows(n)`).
- Server-side paging with meta headers: `X-Grid-Total`, `X-Grid-Page`, `X-Grid-Page-Size`, `X-Grid-Page-Count`.
- Row selection with a floating action bar. CSV and xlsx export of the selection or of the full
  filtered dataset, honouring the column formatters and the current column order; EF Core streams it as one
  query. `.ExportFormat(...)` gives a column a text for the file other than the screen's (masking).
- Bulk actions: `AddBulkAction(...)` puts your own buttons in the selection bar and `RowSelectable(...)`
  limits which rows can be picked; `RowSelectionWhen(...)` limits who gets the selection at all. A click only raises `netgrid:bulk-action` with the selected keys (also
  through a same-origin `postMessage` when embedded in an iframe); your page does the work.
- Readable filter chips: a hidden filter-only column shows its header, and `FilterValueLabels(...)` turns raw
  filter values into labels (an id into its name) with one batched call per column and request. The same labels
  show in the column's value checklist and its search box, while the filter keeps sending the raw value.
- `netgrid:state`: an event on the grid root (and a `postMessage` from an iframe) every time the grid changes
  state and rewrites the URL, with the grid's own query and its filters, search, sort and page split out.
- Pinned (sticky) columns and drag-and-drop reordering persisted in `localStorage`.
- i18n: English defaults, bundled Spanish preset, per-key overrides.
- Deep links: `page`, `pageSize`, `sort`, `filter`, `q`, `groupby`, `expand` and `cols` all live in the URL.
- Embedded assets (JS + HTMX + Alpine) served with immutable caching (`?v={sha}`).
- Tailwind v4 theming with `grid` and `midnight` presets and persisted dark mode.

## Client / server contract

| Param | Example | Notes |
|---|---|---|
| `page` / `pageSize` | `2` / `25` | 1-based; `pageSize` is clamped to `MaxPageSize` |
| `sort` | `salary:desc` (repeatable) | stable multi-sort |
| `filter` | `city:contains:li` · `amount:>=100` · `category:in:["Books","Toys"]` | per-column whitelist |
| `q` | `nico` | global search, OR across `Searchable` columns |
| `groupby` | `department,city` | nested grouping, max 3 levels |
| `expand` | `department=Design` | expanded group paths, levels joined with a pipe character |
| `cols` | `email,fullName` | column order; validated, missing fields appended |
| `cursor` | `eyJkIjoibiIs…` | keyset grids only: the opaque position the previous page returned (`X-Grid-Next-Cursor` / `X-Grid-Prev-Cursor`) |

Endpoints mapped by `MapNetOpenGrid()`: `GET /netgrid/:id` (shell), `/rows` (`<tbody>` fragment),
`/values?field=...` (distinct values with counts), `/export` (CSV of the current context) and
`/_netgrid/*` (assets).

## i18n

```csharp
builder.Services.AddNetOpenGrid(
    o => { o.AssetPrefix = "/_netgrid"; },
    loc => loc.UseCulture("es")                       // bundled preset
              .Set("filter.apply", "Filtrar"));       // fine-grained override
```

## Requirements and notes

- .NET 10 / ASP.NET Core. `NetOpenGrid.Persistence.EFCore` targets EF Core 10.
- Embedded client libraries: htmx 4.0.0 and Alpine.js 3.17.5. A host page that renders grids inline (`GridAssetTags.Head` + the fragment) supplies its own htmx (2.x or 4.x) and Alpine; the runtime only uses `htmx.process`.
- Themes are plain Tailwind v4 CSS that you compile and serve from `o.CssPath` as
  `netopengrid-{theme}.css`. Copy `themes/grid.css` from the repository as a starting point.
- To match your app without replacing the theme: `o.BrandColor = "#0d9488"` (or `.WithBrandColor(...)`
  per grid) re-accents every embedded theme from one value (`--ng-brand`), and
  `o.ExtraStylesheets.Add("/css/grid-overrides.css")` (or `.WithStylesheet(...)`) loads your overrides
  after the theme. `RawCellHtml` cells can rely on `badge` + `badge-success`, `badge-warning`,
  `badge-danger`, `badge-info`, `badge-neutral` and `badge-brand` in every theme, light and dark.
- `RawCellHtml` is the only place where trusted HTML is emitted; every other cell value is HTML-encoded.

## License

NetOpenGrid is released under the MIT license. HTMX and Alpine.js are embedded in the assembly and keep
their own licenses.

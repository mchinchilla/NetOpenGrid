<div align="center">

[![Docs: ES](https://img.shields.io/badge/docs-ES-9CA3AF?style=flat-square)](README.md)
[![Docs: EN](https://img.shields.io/badge/docs-EN-4F46E5?style=flat-square)](README.en.md)

# ⚡ NetOpenGrid

**The .NET 10 grid built on a different architecture: server-rendered HTML + precompiled delegates.**

No virtual DOM. No reflection on the hot path. No per-request expression compilation.

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)
[![C#](https://img.shields.io/badge/C%23-14-512BD4?style=for-the-badge&logo=csharp&logoColor=white)](https://learn.microsoft.com/dotnet/csharp/)
[![Tailwind CSS](https://img.shields.io/badge/Tailwind-v4-06B6D4?style=for-the-badge&logo=tailwindcss&logoColor=white)](https://tailwindcss.com)
[![HTMX](https://img.shields.io/badge/HTMX-2-3D72D7?style=for-the-badge)](https://htmx.org)
[![Alpine.js](https://img.shields.io/badge/Alpine.js-3-77C1CB?style=for-the-badge&logo=alpinedotjs&logoColor=white)](https://alpinejs.dev)
[![Tests](https://img.shields.io/badge/tests-116%20passing-16A34A?style=for-the-badge&logo=xunit&logoColor=white)](#-testing)
[![License](https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge)](LICENSE)
[![NuGet](https://img.shields.io/nuget/v/NetOpenGrid?style=for-the-badge&logo=nuget&logoColor=white&label=NuGet&color=004880)](https://www.nuget.org/packages/NetOpenGrid)
[![Publish](https://img.shields.io/github/actions/workflow/status/mchinchilla/NetOpenGrid/publish.yml?branch=main&style=for-the-badge&logo=githubactions&logoColor=white&label=publish)](https://github.com/mchinchilla/NetOpenGrid/actions/workflows/publish.yml)

</div>

![NetOpenGrid embedded in a Razor page: product catalog with row selection and the Excel-style Category filter open](docs/images/products-grid.png)

---

## 📖 Table of contents

- [Why it exists](#-why-it-exists)
- [✨ Features](#-features)
- [Stack](#-stack)
- [Architecture](#-architecture)
- [Installation](#-installation)
- [Quickstart](#-quickstart)
- [Razor view (embedded grid)](#-razor-view-embedded-grid)
- [Workflows](#-workflows)
- [EF Core (SQL push-down)](#-ef-core-sql-push-down)
- [Keyset paging (large tables)](#-keyset-paging-large-tables)
- [Context parameters and mounting under a route](#-context-parameters-and-mounting-under-a-route)
- [Several grids in one page](#-several-grids-in-one-page)
- [Deferred load](#-deferred-load)
- [Excel-style filters (per-value counts)](#-excel-style-filters-per-value-counts)
- [Filter chips: headers and value labels](#️-filter-chips-headers-of-filter-only-columns-and-value-labels)
- [Pinned, reorderable, resizable & hideable columns](#-pinned-reorderable-resizable--hideable-columns)
- [Clickable rows & row actions](#️-clickable-rows--row-actions)
- [Bulk actions](#️-bulk-actions)
- [Server-side export (CSV & Excel)](#-server-side-export-csv--excel)
- [i18n](#-i18n)
- [Column grouping (nested)](#-column-grouping-nested)
- [Aggregates (SUM · AVG · MIN · MAX)](#-aggregates-sum--avg--min--max)
- [Keyboard & accessibility](#️-keyboard--accessibility)
- [Saved views](#-saved-views)
- [Virtual scroll](#-virtual-scroll)
- [What does not combine](#-what-does-not-combine)
- [Configuration reference](#-configuration-reference)
- [Column types & operators](#-column-types--operators)
- [Client ↔ server contract](#-client--server-contract)
- [JSON mode](#-json-mode)
- [Themes (Tailwind v4)](#-themes-tailwind-v4)
- [Performance](#-performance)
- [Project layout](#-project-layout)
- [Testing](#-testing)
- [Roadmap](#-roadmap)
- [License](#-license)

---

## 🧭 Why it exists

Traditional commercial grid suites ship thousands of rows to the client and pay for it with massive
JS bundles and reflection. **NetOpenGrid flips the model**: the server renders only the current page's
`<tbody>`, and all the intelligence (filter, sort, search, paging) runs on
**delegates compiled exactly once** when the grid is configured.

```mermaid
flowchart LR
    A["Traditional commercial grids"] -->|"thousands of rows to the client"| B["heavy JS + reflection"]
    C["NetOpenGrid"] -->|"only the current page (tbody)"| D["HTML + precompiled delegates"]
    B --> E["🐌 slow hydration"]
    D --> F["🚀 first render = final render"]
```

> **Golden rule of the project:** zero reflection and zero `Expression.Compile` per request.
> Everything is compiled while building the options; the hot path only invokes delegates.

---

---

## ✨ Features

| Category | Feature | Detail |
|---|---|---|
| 📊 **Data** | Pluggable sources | `InMemoryGridDataSource<T>` · `JsonGridDataSource` (`JsonElement`) · `EFCoreGridDataSource<T>` (SQL push-down) |
| | Typed, reflection-free | Delegate or expression selectors; sort/filter/search strategies compiled once at startup |
| 🔍 **Filters** | By operator | 11 operators with per-column-type whitelist (text/num/date/enum/bool) |
| | Excel-style | Distinct-value checklist **with counts** (Excel context: ignores the column's own filter) |
| | Readable chips | Hidden filter-only columns show their header; `FilterValueLabels` shows an id as its name, in the chip and in the value list |
| | Events for the page | `netgrid:state` reports every change of filters, search, sort or page with the grid's query |
| | Global search | `q` with debounce, OR across `Searchable` columns |
| ↕️ **Sorting** | Stable multi-sort | Shift-click, deterministic ties (decorated array), nulls first |
| 🗂️ **Grouping** | Nested up to 3 levels | `groupby` + `expand` in the URL; chevron headers with counts; groups are paged |
| ➕ **Aggregates** | SUM · AVG · MIN · MAX · COUNT | Totals above/below and subtotals per group, over the whole filtered set (with keyset paging too); pushed down to SQL |
| 📄 **Paging** | Server-side | `pageSize` clamping, meta via headers, full deep-linking |
| ☑️ **Selection** | Rows + export | Floating bar, select-all, CSV of selection or the full filtered dataset |
| | Bulk actions | `AddBulkAction` + `RowSelectable`: your own buttons in the bar, which notify your page (`netgrid:bulk-action`) |
| 📌 **Columns** | Pin + reorder | Sticky with JS-computed offsets, drag & drop persisted in `localStorage` |
| 🌐 **i18n** | EN/ES presets | ~39 keys, per-key overrides, `__NETGRID__.locale` blob for the client |
| 🎨 **Theming** | Tailwind v4 | `grid`/`midnight` presets, persisted dark mode, class scanning inside C# |
| 🔌 **Self-contained** | Embedded assets | JS + HTMX + Alpine inside the assembly, served with immutable `?v={sha}` |
| 🖱️ **Rows** | Clickable + actions | `WithRowLink` and `WithRowActions` (links and `netgrid:action` events for your page) |
| | Expandable detail | `WithRowDetail`: the HTML fragment is fetched only on expand, once, then cached |
| | Master-detail | `WithRowDetail(url, "#panel")`: the active row loads its detail (another grid) into an element of your page |
| 🧮 **Several grids** | Per-grid state in the URL | `WithUrlState`: plain parameters, prefixed (`orders.sort=…`) or out of the URL; each grid ends its own work when it leaves the DOM |
| | Deferred load | `WithDeferredLoad`: no query at render time; the rows are requested when the grid is seen (tabs, accordions) |
| 🔖 **Views** | Predefined + per user | `AddView(...)` on the server; each user saves their own in the browser |
| 🔗 **Deep links** | State in URL | `page·pageSize·sort·filter·q·groupby·expand·cols·hide` — share the exact view |
| ♿ **A11y** | Localized aria-labels | Roles, `aria-sort`, `aria-expanded`, focus rings, `x-cloak` |
| ⌨️ **Keyboard** | Roving tabindex | Arrow keys across cells, PageUp/PageDown, Enter/Space; the body is a single Tab stop |

## 🧱 Stack

| Layer | Technology | Role |
|---|---|---|
| 🔩 Runtime | **.NET 10 / C# 14** (`net10.0`) | records, collection expressions, keyed DI, `ValueTask` |
| 🖥️ Server | **ASP.NET Core** Minimal APIs | shell + fragment + embedded-asset endpoints |
| ⚡ Reactivity | **HTMX 2** | `htmx.ajax` swaps only the `<tbody>` |
| 🪶 Local state | **Alpine.js 3** | paging, filters, selection, theme — no framework |
| 🎨 Styling | **Tailwind CSS v4** (standalone CLI) | themes compiled into the assembly, dark mode |
| 🗄️ Database | **EF Core 10** (optional) | filter/sort push-down to SQL |
| ✅ Testing | **xUnit** + `WebApplicationFactory` | unit + real HTTP integration tests |

---

## 🏛️ Architecture

Dependencies point inward (DDD). The client never sees the Domain.

```mermaid
flowchart TB
    subgraph Host["🖥️ NetOpenGrid.Host / your app"]
        P["Program.cs<br/>AddNetOpenGrid().AddGrid(...)<br/>MapNetOpenGrid()"]
    end

    subgraph Infra["🛠️ Infrastructure"]
        RT["GridRuntime&lt;T&gt;<br/>(keyed DI per gridId)"]
        R["GridHtmlRenderer&lt;T&gt;<br/>pooled builders + encoder"]
        EP["Endpoints<br/>GET /netgrid/:id · /rows · /_netgrid/*"]
        A["Embedded assets<br/>netopengrid.js · htmx · alpine"]
    end

    subgraph App["⚙️ Application"]
        OB["GridOptionsBuilder&lt;T&gt;<br/>validates once, compiles strategies"]
        ENG["GridQueryEngine&lt;T&gt;"]
        PIPE["InMemoryGridPipeline<br/>filter → search → stable sort → slice"]
        PARSER["GridRequestParser<br/>whitelist + clamping"]
        JSON["JsonGridDataSource<br/>JsonElement strategies"]
    end

    subgraph Dom["💎 Domain (pure)"]
        M["GridQuery · PageResult&lt;T&gt; · GridColumn&lt;T&gt;<br/>ISortStrategy · IFilterStrategy · IGridDataSource&lt;T&gt;"]
    end

    P --> EP --> RT --> R
    RT --> PARSER --> ENG --> PIPE
    RT --> JSON
    OB -. "precompiled strategies" .-> PIPE
    PIPE --> M
    ENG --> M
```

---

## 📦 Installation

Packages are published to [NuGet](https://www.nuget.org/packages?q=NetOpenGrid). Every commit to `main`
publishes a new version and creates the matching `vX.Y.Z` tag (see [`.github/workflows/publish.yml`](.github/workflows/publish.yml)).

| Package | What it is for |
|---|---|
| [`NetOpenGrid`](https://www.nuget.org/packages/NetOpenGrid) | **The one you install in your ASP.NET Core app.** Meta-package with no assembly of its own: it just references `Infrastructure`, `Application` and `Domain`. |
| [`NetOpenGrid.Infrastructure`](https://www.nuget.org/packages/NetOpenGrid.Infrastructure) | `AddNetOpenGrid()`, `MapNetOpenGrid()`, HTML renderer, embedded assets, CSV export, i18n. Pulls in `Application` and `Domain`. |
| [`NetOpenGrid.Persistence.EFCore`](https://www.nuget.org/packages/NetOpenGrid.Persistence.EFCore) | Data source over an EF Core `IQueryable`: filters, sorting, paging and value counts run in SQL. |
| [`NetOpenGrid.Persistence.Npgsql`](https://www.nuget.org/packages/NetOpenGrid.Persistence.Npgsql) | Data source over a raw Npgsql connection: the same work pushed down to PostgreSQL, for apps that do not use EF Core - RepoDb, Dapper or plain ADO.NET. You supply the SELECT. |
| [`NetOpenGrid.Application`](https://www.nuget.org/packages/NetOpenGrid.Application) | Builders, in-memory query engine, filter strategies and JSON mode. No ASP.NET Core dependency. |
| [`NetOpenGrid.Domain`](https://www.nuget.org/packages/NetOpenGrid.Domain) | Contracts and descriptors (columns, filters, sorting, paging, groups). Dependency-free. |

```bash
dotnet add package NetOpenGrid
# Optional, when your data source is EF Core:
dotnet add package NetOpenGrid.Persistence.EFCore
# ...or PostgreSQL without EF Core:
dotnet add package NetOpenGrid.Persistence.Npgsql
```

> Versioning: `MAJOR.MINOR` is controlled by `<VersionPrefix>` in [`Directory.Build.props`](Directory.Build.props);
> the workflow bumps `PATCH` automatically on every commit. Raise `MAJOR` or `MINOR` there on API changes.

---

## 🚀 Quickstart

> Reference project: [`samples/NetOpenGrid.Example`](samples/NetOpenGrid.Example)

**1. Register the grid** (options are validated and compiled **once**, at startup):

```csharp
using NetOpenGrid.Infrastructure;

builder.Services.AddNetOpenGrid()           // no config: JS + htmx + Alpine + theme, all embedded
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

**2. Map the endpoints** (shell + fragment + component assets, theme CSS included):

```csharp
app.MapNetOpenGrid();     // GET /netgrid/:id · /rows · /_netgrid/* (includes /css/netopengrid-{theme}.css)
```

**3. Open `http://localhost:PORT/netgrid/employees`.** That's it: the component serves its own
JS and CSS (Alpine + HTMX + the Tailwind theme embedded in the assembly) — no `wwwroot`, no
`UseStaticFiles()`. To host your own CSS instead of the embedded one, see
[Bringing your own CSS](#bringing-your-own-css) above.

---

## 🧩 Razor view (embedded grid)

Each grid is served as its own HTML document at `/netgrid/{id}`. To place it inside one of **your**
Razor views, point an `<iframe>` at it with `?embed=1`: the grid drops its standalone chrome (site header,
page background, max-width, padding) and renders transparent, so it blends into your layout.

| Why an iframe | |
|---|---|
| 🧱 Isolation | The grid's Tailwind theme (with its CSS reset) never touches your site's CSS, and yours never breaks the grid. |
| 🔗 Same origin | Your page can size the frame to its content, so the page scrolls instead of the frame. |
| 🔁 Deep links | Grid state lives in the query string; forward your page's query to the frame and `/products?sort=price:desc` just works. |
| ↗️ Row actions | Links rendered with `target="_top"` navigate the whole page, not the frame; `Event` actions reach your page through `postMessage` (same origin). |

Complete, runnable Razor Pages app (`dotnet new web` + these files). Open `http://localhost:PORT/products`.

**1. Packages**

```bash
dotnet add package NetOpenGrid
```

**2. Theme CSS.** The grid loads `{CssPath}/netopengrid-{theme}.css`. Copy the precompiled
`netopengrid-grid.css` (or `netopengrid-midnight.css`) from [`samples/NetOpenGrid.Example/wwwroot/css`](https://github.com/mchinchilla/NetOpenGrid/tree/main/samples/NetOpenGrid.Example/wwwroot/css)
into your `wwwroot/css/`, or compile `themes/*.css` with the Tailwind v4 CLI (see [Themes](#-themes-tailwind-v4)).

**3. `Program.cs`**: register Razor Pages and the grid, map both.

```csharp
using System.Globalization;
using System.Net;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

var usd = CultureInfo.GetCultureInfo("en-US");

builder.Services.AddNetOpenGrid()
    .AddGrid<Product>("products", grid => grid
        .WithTitle("Product catalog")
        .WithTheme("grid")                          // -> /css/netopengrid-grid.css
        .WithDefaultPageSize(10)
        .WithMinHeight("")                          // the iframe decides the height
        .EnableRowSelection(p => p.Sku)
        .AddColumn(p => p.Sku, c => c.Header("SKU").Pinned())
        .AddColumn(p => p.Name, c => c.Searchable())
        .AddColumn(p => p.Category)
        .AddColumn(p => p.Price, c => c.Align(ColumnAlign.End).Format(v => v.ToString("C2", usd)))
        .AddColumn(p => p.Stock, c => c.Align(ColumnAlign.End))
        .AddColumn(p => p.ReleasedOn, c => c.Format(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
        .AddColumn("status", p => p.Stock > 0, c => c.Header("Status").RawCellHtml(p => p.Stock > 0
            ? "<span class=\"badge badge-success\">In stock</span>"
            : "<span class=\"badge badge-muted\">Sold out</span>"))
        .AddColumn("open", p => p.Sku, c => c
            .Header("")                             // blank header: a row-action column
            .Sortable(false).Filterable(false).Searchable(false)
            .RawCellHtml(p => $"<a target=\"_top\" href=\"/products/{WebUtility.UrlEncode(p.Sku)}\">Open</a>")),
        (_, options) => new InMemoryGridDataSource<Product>(options, Catalog.Products));

var app = builder.Build();

app.UseStaticFiles();     // wwwroot/css: site.css + netopengrid-grid.css
app.MapNetOpenGrid();     // /netgrid/{id} (+ /rows, /values, /export) and /_netgrid/* assets
app.MapRazorPages();

app.Run();

public enum Category { Electronics, Home, Sports, Toys, Books }

public sealed record Product(string Sku, string Name, Category Category, decimal Price, int Stock, DateOnly ReleasedOn);

public static class Catalog
{
    public static readonly IReadOnlyList<Product> Products = [.. Enumerable.Range(1, 120).Select(i => new Product(
        Sku: $"SKU-{i:D4}",
        Name: $"Product {i}",
        Category: (Category)(i % 5),
        Price: 4.99m + i * 3.25m,
        Stock: i * 7 % 40,
        ReleasedOn: new DateOnly(2024, 1, 1).AddDays(i * 5)))];
}
```

**4. `Pages/_ViewImports.cshtml` and `Pages/_ViewStart.cshtml`**

```cshtml
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
```

```cshtml
@{ Layout = "_Layout"; }
```

**5. `Pages/Shared/_Layout.cshtml`**: your layout, plus the small script that fits every grid frame to its content.

```cshtml
<!doctype html>
<html lang="en">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <title>@ViewData["Title"]</title>
    <link rel="stylesheet" href="~/css/site.css" asp-append-version="true">
</head>
<body>
    <main class="container">@RenderBody()</main>

    <script>
        // Grid frames are same-origin: size each one to its content so the page scrolls, not the frame.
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
</body>
</html>
```

**6. `Pages/Products.cshtml`**: the view that hosts the grid.

```cshtml
@page
@{
    ViewData["Title"] = "Products";

    // ?embed=1 drops the standalone chrome. The grid keeps its state in the query string, so
    // forwarding this page's query makes /products?sort=price:desc&groupby=category a deep link.
    var gridSrc = "/netgrid/products?embed=1"
        + (Request.QueryString.HasValue ? "&" + Request.QueryString.Value![1..] : "");
}

<h1>Products</h1>
<p>Any Razor markup can go around the grid.</p>

<iframe class="grid-frame" data-netgrid src="@gridSrc" title="Product catalog"></iframe>
```

**7. `Pages/Product.cshtml`**: the target of the grid's row-action column.

```cshtml
@page "/products/{sku}"
@{
    var product = Catalog.Products.FirstOrDefault(p => p.Sku == (string?)RouteData.Values["sku"]);
    ViewData["Title"] = product?.Name ?? "Not found";
}

<p><a href="/products">← Products</a></p>
<h1>@(product?.Name ?? "Product not found")</h1>
@if (product is not null)
{
    <p>@product.Sku · @product.Category · @product.Price.ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("en-US"))</p>
}
```

**8. `wwwroot/css/site.css`**

```css
body { margin: 0; font-family: system-ui, sans-serif; }
@media (prefers-color-scheme: dark) { body { background: #0a0a0a; color: #f5f5f5; } }
.container { max-width: 80rem; margin: 0 auto; padding: 0 16px; }

.grid-frame {
  display: block;
  width: 100%;
  height: 640px;          /* first paint; the layout script then fits it to the grid */
  border: 0;
  color-scheme: normal;   /* must match the grid document, or dark pages get an opaque white frame */
}
```

Things to know:

- `color-scheme: normal` on the frame matters. When your page is in dark mode and the frame's color scheme
  differs from the grid document's, browsers paint the iframe opaque white.
- `WithMinHeight("")` turns off the grid's default ≈25-row minimum height, which is meant for standalone pages.
- The row-selection bar posts the selected keys to `POST /netgrid/{id}/export` (form field `ids`). That
  endpoint belongs to your app; the full sample shows one. The toolbar's download button uses the built-in
  `GET /netgrid/{id}/export`.
- In Razor, write `src="@gridSrc"` with the URL built in code. `src="/x?embed=1@query"` is **not** evaluated,
  because Razor reads `1@query` as an e-mail address.

The [full sample](samples/NetOpenGrid.Example) adds an EF Core grid over SQLite (opens grouped by country,
with deep links), a JSON-mode grid with the `midnight` theme, and i18n driven by `appsettings.json`.

---

## 🔄 Workflows

### Workflow 1 — Startup (build time, once)

```mermaid
sequenceDiagram
    participant App as Your app (Program.cs)
    participant OB as GridOptionsBuilder<T>
    participant DI as Keyed DI
    App->>OB: AddColumn(field, selector, configure)
    OB->>OB: validates (id, duplicates, paging)
    OB->>OB: compiles ISortStrategy / IFilterStrategy / formatter
    App->>DI: AddGrid(...) → GridRuntime<T> singleton
    Note over DI: from now on: zero reflection,<br/>zero per-request compilation
```

### Workflow 2 — User interaction (the hot path)

```mermaid
sequenceDiagram
    autonumber
    participant U as User
    participant AL as Alpine (netgrid)
    participant HX as HTMX
    participant EP as GET /netgrid/:id/rows
    participant RT as GridRuntime<T>
    participant DS as IGridDataSource<T>

    U->>AL: sort / filter / search / page
    AL->>AL: updates state + URL (replaceState → deep link)
    AL->>HX: htmx.ajax("GET", rows?query)
    HX->>EP: page · pageSize · sort · filter · q
    EP->>RT: RenderRowsAsync(values)
    RT->>RT: GridRequestParser (whitelist + clamp + warnings)
    RT->>DS: LoadAsync(GridQuery) ← the only async boundary
    DS-->>RT: PageResult<T> (filter+sort+slice)
    RT-->>HX: <tbody> + X-Grid-* headers
    HX->>AL: swap innerHTML + afterRequest
    AL->>AL: meta (total/pages) from headers
```

### Workflow 3 — Filter popover (Excel-style)

```mermaid
flowchart TD
    A["🖱️ funnel click"] --> B["popover inside the &lt;th&gt;"]
    B --> C{"fits inside the card?"}
    C -->|"yes"| D["opens inward:<br/>first column → right · rest → left"]
    C -->|"no (clipped)"| E["auto-flip:<br/>left↔right · bottom→top"]
    D --> F["operator + value (per column type)"]
    E --> F
    F -->|"Apply"| G["refresh() → Workflow 2"]
    F -->|"Clear"| G
```

### Workflow 4 — Themes (Tailwind v4)

```mermaid
flowchart LR
    T["themes/*.css<br/>@import tailwindcss · @source ../src"] --> CLI["tailwindcss -i -o --minify"]
    CLI --> OUT["src/NetOpenGrid.Infrastructure/Assets/css/<br/>netopengrid-{theme}.css → EmbeddedResource"]
    OUT --> SHELL["shell: link rel=stylesheet per options.Theme"]
    CLI -. "detects classes inside the renderer's C#" .- SRC["GridHtmlRenderer.cs"]
```

### Workflow 5 — Nested grouping

```mermaid
flowchart TD
    A["Picker: Group by department, city"] --> B["groupby=department,city"]
    B --> C["Server: filters + sorts + groups<br/>pages = groups (not rows)"]
    C --> D{"group in expand=?"}
    D -->|"no"| E["collapsed header<br/>value + count"]
    D -->|"yes"| F{"last level?"}
    F -->|"no"| G["next-level sub-headers"]
    F -->|"sí"| H["group rows"]
    E --> I["chevron click → toggle path in expand= → refresh"]
    G --> I
    H --> I
```

---

## 🗄️ EF Core (SQL push-down)

`EFCoreGridDataSource<T>` composes `Where` / `OrderBy` / `Skip` / `Take` on your `IQueryable<T>`
using **the same columns, operators and parsing rules** as the in-memory grid.

```csharp
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(cs));

services.AddNetOpenGrid().AddGrid<Employee>("employees",
    options => options
        .AddColumn(e => e.FullName, c => c.Searchable())   // ← use the Expression overloads
        .AddColumn(e => e.Salary)
        .AddColumn(e => e.HiredOn),
    (sp, opts) => new EFCoreGridDataSource<Employee>(
        opts,
        sp,
        scoped => scoped.GetRequiredService<AppDb>().Set<Employee>().AsNoTracking().OrderBy(e => e.Id)));
```

Important rules:

| Rule | Detail |
|---|---|
| 🧾 **Expression columns** | For push-down, define columns with the `AddColumn(e => e.Prop, …)` overloads. If a sortable/filterable/searchable column only has a `Func`, construction fails with an error listing the offending fields. |
| 🔤 **Strings via `LIKE`** | `contains/starts-with/ends-with/equals/in` and the quick search translate to `lower(column) LIKE @pattern ESCAPE '\'` with `EF.Functions.Like`: case-insensitive on every provider (PostgreSQL's plain `LIKE` is not), like the in-memory pipeline. The pattern travels as a parameter, and `%`, `_` and `\` in what the user types are escaped. |
| 🐘 **`ILIKE` on PostgreSQL** | `.UseILike()` on the data source switches that to `column ILIKE @pattern ESCAPE '\'` (no `lower(...)`, so a trigram index on the column is usable). Npgsql provider only: without it the call fails at configuration time, not on the first search. |
| 🔢 **Values as parameters** | The filter literal is parsed with the **same** invariant parser as the in-memory pipeline and reaches SQL as a **parameter** (`@p0`), never as text of the statement: the plan is reused across values and the values stay out of SQL logs. `in` is a single array parameter (`= ANY (@p0)` on PostgreSQL). |
| 🧵 **Scoped DbContext** | The data source creates an `IServiceScope` per request — your scoped `DbContext` works as is. `EFCoreGridDataSource<T>.ForRequest(...)` uses the services **of the request itself** instead and receives the [context parameters](#-context-parameters-and-mounting-under-a-route). |
| ↩️ **Stable ordering** | SQL does not guarantee stable ties: add a sort on a unique column for deterministic paging. |

---

## ⏩ Keyset paging (large tables)

With `Skip`/`Take` the database reads and throws away every row before the page, and the total needs a
`COUNT(*)` of everything filtered: on a table with millions of rows both cost more the further you page.
**Keyset** (or *seek*) paging continues from the last row of the previous page: every page is a short walk
of an index, whether it is page 1 or page 4000. It is **opt-in per grid**; grids that do not ask for it
keep `OFFSET` + count, unchanged.

```csharp
services.AddNetOpenGrid().AddGrid<Call>("calls",
    options => options
        .WithKeysetPaging(k => k
            .Descending(c => c.StartedAt)      // the grid's default order…
            .Descending(c => c.Id)             // …ending in a unique key (required)
            .WithCountCap(10_000))             // optional: "1,234 records" or "more than 10,000"
        .AddColumn(c => c.StartedAt, c => c.WithRangeFilter())
        .AddColumn(c => c.Destination, c => c.Searchable().FilterEditor(GridFilterEditor.Operators))
        .AddColumn(c => c.DurationSeconds),
    (sp, opts) => new EFCoreGridDataSource<Call>(opts, sp,
        scoped => scoped.GetRequiredService<AppDb>().Calls.AsNoTracking()));
```

The SQL of the next page (EF Core + Npgsql; every value is a parameter):

```sql
SELECT … FROM calls AS c
WHERE <your base IQueryable> AND <the grid's filters and search>
  AND c."StartedAt" <= @p0                                             -- the bound the index starts from
  AND (c."StartedAt" < @p0 OR (c."StartedAt" = @p0 AND c."Id" < @p1))  -- the exact position
ORDER BY c."StartedAt" DESC, c."Id" DESC
LIMIT @p2                                                              -- pageSize + 1: tells whether there is more
```

No `OFFSET` and no `COUNT`. The previous page is the same predicate turned around, read in reverse order.

| Topic | What the grid does |
|---|---|
| 🧭 **Pager** | *First*, *previous*, *next* and the page size. There is no "last" and no "go to page N": nothing counts the rows. `page` in the query is ignored. |
| 🔀 **User sorting** | The user may sort by any sortable column: that column goes first and **the declared keys break the ties**, so the order stays total and the cursor carries the value of each one. Sorting by a declared key does not repeat it. Sortable columns must be an `Expression` of a type a cursor can carry (number, date, `Guid`, text, `bool`, enum); mark the others `Sortable(false)` or the grid fails to build, listing them. Paging while sorted by a column is fast when an index starts with it; if you will not create one, `Sortable(false)`. |
| ∅ **NULLs** | A nullable key is ordered on purpose, the same way in the `ORDER BY` and in the predicate. By default (`GridKeysetNulls.Explicit`) NULLs **always come last** (`ORDER BY col IS NULL, col`), on any database. With `.NullsSortAs(GridKeysetNulls.Largest)` (PostgreSQL, Oracle) or `Smallest` (SQL Server, SQLite, MySQL) the order is the bare `ORDER BY col` the database gives, which a plain index on the column serves. A column the EF model declares non-nullable gets none of this. |
| 🔢 **Count** | None by default. `WithCountCap(n)` adds a bounded count per page (`SELECT count(*) FROM (… LIMIT n+1)`): the footer shows the exact total up to `n`, or "more than `n`". |
| 🎟️ **Cursor** | Opaque (base64url of a small JSON: direction, a signature of the order and of the filters, the value of each key). It goes in the `cursor` query parameter and comes back in `X-Grid-Next-Cursor` / `X-Grid-Prev-Cursor`. It is validated: signature, number of values and the type of each one. A cursor that is invalid, tampered with, or made for another order or other filters is **not an error**: the answer is `200` with the first page and `X-Grid-Cursor-Rejected: 1`. Never a `500`. The same when the signature is good and the database refuses a value (a non-UTC date for a `timestamptz`, a text holding `\0`): the page is read again without the cursor. |
| 🛡️ **What a forged cursor can do** | Only move the position **inside** the already filtered result: the cursor's predicate is added with `AND` after your base `IQueryable` and the filters, and its values travel as parameters. It cannot skip a filter or the tenant `Where`. |
| ♻️ **Changing a filter, the search, the sort or the page size** | Goes back to the first page: the client drops the cursor, and if an old one arrives anyway (a saved link) the server rejects it because the signature no longer matches. |
| ➕ **Totals** | The header and footer [aggregates](#-aggregates-sum--avg--min--max) are computed over **the whole filtered set**, the same on the first page as on any other: the aggregate query carries the filters and not the cursor. It gives an exact count and a sum without `WithCountCap`: `c.Aggregate(GridAggregate.Count)`. It is one more query per page over everything filtered; on a very large table, declare them only if you need them. |
| 🚫 **What does not combine** | Grouping (`groupby` is ignored and the selector is not shown: a group is a count over the whole table) and virtual scroll (a build-time error). The export does not page: see [Export](#-server-side-export-csv--excel). |

**Index.** For the declared order, the index is the fixed filter of your query followed by the keys, in
their directions: `CREATE INDEX ON calls (tenant, started_at DESC, id DESC)`. The bound on the first key
alone (`StartedAt <= @p0`) is redundant for the result and is there for the plan: a database does not use
an `OR` as an index range (it would walk the index from its start, which costs as much as the `OFFSET`);
with the bound the scan starts at the cursor. With `GridKeysetNulls.Explicit` and a nullable key the index
that serves it is an expression index, `((col IS NULL), col)`; on PostgreSQL declare `Largest` and a plain
index is enough. With `NpgsqlGridDataSource<T>` the order is written `col ASC NULLS LAST`, which a plain index
on the column serves (a `DESC` index is `NULLS FIRST`: the descending order with `Explicit` needs
`col DESC NULLS LAST`).

When the first key of the order is nullable (the user sorted by a column with NULLs), what follows the
cursor is **two stretches** of the index: the values past it and then the NULLs, or the NULLs past it and
then every value. As one query that is `col >= @p OR col IS NULL`, which no index uses as a range (on a
400,000-row table PostgreSQL filtered 120,000 rows to return 51). The grid reads it as two range queries,
`col >= @p AND (…)` and then `col IS NULL`, and the second only runs when the first did not fill the page.
A text column that is required in the EF model falls in the same case in `Explicit` mode: EF folds its
`IS NULL` to a constant (Npgsql writes it `ORDER BY (SELECT 1), col`, which PostgreSQL discards without
sorting). With `Largest` / `Smallest` as your database sorts, that constant does not show up. In any
mode, the page where the values of a text column run out runs the second query even when the column is
required (the grid does not see the EF model): it returns nothing and happens once per traversal. The
declared order over non-nullable keys (`StartedAt`, `Id`) is always one query per page.

**Your own sources.** Keyset paging is implemented by the data source: `IGridKeysetSource<T>.LoadKeysetAsync`
returns a `PageResult<T>` with `Keyset` (`GridKeysetPage`: `HasPrevious`, `HasNext`, the cursors, the kind
of count). `EFCoreGridDataSource<T>` and `NpgsqlGridDataSource<T>` implement it; a grid with `WithKeysetPaging`
over a source that does not fails at startup. `GridKeysetPlan<T>` (the total order, reading and writing the
cursor) is public for anyone implementing it over another engine.

**With Npgsql (1.9.0).** `NpgsqlGridDataSource<T>` writes the same `ORDER BY`, the same bounds and the same two
segments in SQL, over the expressions of your `GridSqlMap`. Each sortable column comes from `Columns`, and each
declared key from the column whose `OutputAlias` is the key's property (`Id` → `AS "Id"`), or from
`KeyColumns` when it is not a column of the grid:

```csharp
var map = new GridSqlMap(
    Projection: @"SELECT c.id AS ""Id"", c.started_at AS ""StartedAt"", … FROM calls c",
    BaseWhere: "TRUE",
    Columns: new Dictionary<string, GridSqlColumn>
    {
        ["startedAt"] = new("c.started_at", typeof(DateTime), "StartedAt"),
        ["destination"] = new("c.destination", typeof(string), "Destination", Searchable: true),
    },
    DefaultOrderBy: "c.id")
{
    KeyColumns = new Dictionary<string, string> { ["Id"] = "c.id" },   // a key that is not a grid column
};
```

The constructor checks that every sortable column and every key has SQL, and throws
`GridConfigurationException` naming the one that does not. On PostgreSQL the NULLs are spelled out in the order
(`NULLS FIRST` / `NULLS LAST`), so all three `GridKeysetNulls` modes give the order they name; with `Largest`
the order matches a plain index. The export of a keyset grid reads everything in one query
(`IGridStreamingSource<T>`). A cursor the database refuses is answered with the first page, inside the scope
below too: the read runs in a `SAVEPOINT`, because an error aborts the transaction.

---

## 🏢 Context parameters and mounting under a route

A multi-tenant portal has its screens under `/c/{tenant}/…`, and each request must see that tenant's data
only. Two pieces:

**1. Mount the endpoints under a route group with parameters.** `MapNetOpenGrid` works on a
`RouteGroupBuilder` and returns its own builder, for authorization and filters:

```csharp
app.MapNetOpenGrid(o => o.Prefix = "/admin/grids").RequireAuthorization("Admin");   // the one you had

app.MapGroup("/c/{tenant}")
   .MapNetOpenGrid(o => o.Prefix = "/grids")           // /c/{tenant}/grids/{gridId}/rows · /values · /export
   .RequireAuthorization("Portal")
   .AddEndpointFilter<TenantAccessFilter>();           // may this user see that tenant?
```

Both mounts live side by side. The assets (`/_netgrid/*`) are published **once**, at the root, with the
first mount made on the application; if your only mount is on a group, also call
`app.MapNetOpenGridAssets()`.

**2. Declare in the grid which route parameters it needs**, and build the query with them:

```csharp
services.AddNetOpenGrid().AddGrid<Call>("calls",
    options => options
        .WithContextParameters("tenant")               // read from the route, never from the query string
        .WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id))
        .AddColumn(c => c.StartedAt)
        /* … */,
    (_, opts) => EFCoreGridDataSource<Call>.ForRequest(opts, request =>
    {
        var tenant = request["tenant"];                // GridRequestContext: parameters + the request's services
        return request.Services.GetRequiredService<AppDb>().Calls.AsNoTracking().Where(c => c.Tenant == tenant);
    }));
```

In the view the fragment is rendered as always; `ToGridRequestValues()` copies the request's query, services,
path and **route values**:

```csharp
// Page /c/{tenant}/calls
var html = await runtime.RenderFragmentAsync(Request.ToGridRequestValues(), ct);
// → the fragment publishes prefix = "/c/acme/grids": its rows, values and export requests carry the tenant
```

| Rule | Detail |
|---|---|
| 🔒 **Where they come from** | From the request's route values (`{tenant}` in `/c/{tenant}/…`) or from what the host sets in code with `values.WithContext("planId", id)`. **Never** from the query string: `?tenant=other` changes nothing. |
| 📥 **How they reach the source** | `GridQuery.Context` (`GridRequestContext`): `Parameters`, the indexer `request["tenant"]`, `TryGetValue` and `Services` (the request's `IServiceProvider`). Only declared parameters travel. `ForRequest` uses the request's services as they are, without opening another scope. |
| 🚪 **A mount without the parameter** | A grid that declares `tenant` answers `404` through a mount whose route does not have it (`/admin/grids/calls/rows`): there is nowhere to take it from. |
| ❗ **A fragment without the parameter** | Rendering the grid with no value for a declared parameter throws `GridConfigurationException` naming the one that is missing. |
| 🧭 **Which mount the fragment publishes** | Among the mounts it can use (they have every parameter the grid declares, and the request has a value for each of theirs): the one **closest to the page** being rendered (most leading path segments in common), then the one with more parameters. A grid on a page under `/admin/…` keeps talking to `/admin/grids`; the same grid under `/c/acme/…` talks to `/c/acme/grids`. To decide it yourself: `values.WithRoutePrefix("/c/acme/grids")`. |
| 🛂 **Identifying is not authorizing** | The parameter says *which* tenant the URL asks for. Whether the user may see it is up to your authorization, on the builder `MapNetOpenGrid` returns and on your page. |

The repo's sample has it end to end: `samples/NetOpenGrid.Example` → `/c/acme/calls` (grid `calls` in `Program.cs`, page `Pages/Calls.cshtml`).

### 🔐 Row-level security with Npgsql (1.9.0)

When the database isolates tenants with RLS policies that read a transaction setting
(`current_setting('app.tenant_id')`), the Npgsql data source has to set it before each query. A **scope**
(`NpgsqlGridScope`) does it: with one, every call opens a transaction, runs the scope, then all of its
commands (count, page, values, groups, totals, keyset, export), and commits when it is done.

```csharp
(sp, opts) => new NpgsqlGridDataSource<Invoice>(dataSource, map, opts,
    static async (connection, transaction, query, ct) =>
    {
        // The user's tenant, from the request's services: never from the route or the query.
        var tenant = query.Context.Services.GetRequiredService<IHttpContextAccessor>()
            .HttpContext!.User.FindFirst("tenant_id")!.Value;
        await using var cmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', $1, true)", connection, transaction)
        {
            Parameters = { new() { Value = tenant } }
        };
        await cmd.ExecuteNonQueryAsync(ct);
    })
```

| Rule | Detail |
|---|---|
| ⏱️ **How long it lasts** | `set_config(…, true)` is a setting's `SET LOCAL`: it ends with the transaction. The connection goes back to the pool without the tenant, and the next request does not inherit it. |
| 💥 **If the scope fails** | The call fails without reading anything, and the connection goes back to the pool clean. |
| 🚫 **Without a scope** | Everything is as in 1.8: one connection per call, with no transaction. |
| 🧪 **Testing it for real** | A superuser, or a role with `BYPASSRLS`, skips the policies. Test with the application's role and `FORCE ROW LEVEL SECURITY` on the table. |

---

### 🗄️ One database per tenant with Npgsql (1.15.0)

When some tenants have a database of their own, pass a function (`NpgsqlGridDatabase`) instead of the `NpgsqlDataSource`. It is asked
on every call, and everything that call does (count, page, values, groups, totals, keyset, export) is read there, with the scope if any.

```csharp
(sp, opts) => new NpgsqlGridDataSource<Invoice>(
    (query, ct) => databases.ForAsync(CurrentTenant(query.Context.Services), ct), // ValueTask<NpgsqlDataSource>
    map, opts, scope)
```

Take the tenant from the request's services, never from the route or the query. The data sources it returns are yours: the grid does
not dispose them. When the function throws, the call fails without reading anything.

## 🧮 Several grids in one page

A page can hold as many grids as it needs: stacked, in tabs, or one as the detail of another. Each has its own
`id`, endpoints and state; the one thing they share is the address bar, and there each grid says which part is
its own.

| `GridUrlState` | What it reads and writes in the URL | For |
|---|---|---|
| `Root` (default) | The plain parameters: `page`, `pageSize`, `sort`, `filter`, `q`, `groupby`, `expand`, `cols`, `hide`, `cursor` | The main grid of the page. It is what there was before: a page with a single grid does not change at all |
| `Prefixed("orders")` | The same ones, under its prefix and a dot: `orders.sort=total:desc`, `orders.filter=…` | Every additional grid. It does not read the plain parameters |
| `None` | Nothing | A grid whose state need not be shared or kept on reload. It sorts, filters and pages the same, in memory |

Declared on the grid or for one render (the render wins):

```csharp
.AddGrid<Order>("orders", o => o.WithUrlState(GridUrlState.Prefixed("orders")) …)     // always
```

```cshtml
@{
    var values = Request.ToGridRequestValues();   // one for the whole page
    var products = await Runtime("products").RenderFragmentAsync(values);
    var orders   = await Runtime("orders").RenderFragmentAsync(values.WithUrlState(GridUrlState.Prefixed("orders")));
}
<section>@(new HtmlString(products))</section>   @* ?sort=price:asc *@
<section>@(new HtmlString(orders))</section>     @* ?orders.sort=total:desc&orders.filter=status:equals:pending *@
```

- **The prefix** starts with a letter and goes on with letters, digits, `_` or `-` (32 at most). The separator
  is always the dot. A parameter belongs to a grid only if it is exactly `prefix.name` with a name of the list:
  `orders.tab` is still your page's.
- **Your page's parameters are kept** (`?tab=2&orders.sort=…`): each grid rewrites only its own. A grid's
  `/rows`, `/values` and `/export` requests carry its parameters without the prefix. `/rows` carries your
  page's too, as always, without the state of the other grids there are on it.
- **`netgrid:state`** carries `urlPrefix` (`"orders"`; `null` if the grid has no prefix) and `query` is still
  the grid's query without the prefix, ready to ask for an export or a summary with the same filters.
- **Two grids with the same key** (two on `Root`, or two with the same prefix) overwrite each other's sort and
  filters. It is not an exception: the server says so with an error in the log when the page is rendered (when
  the grids are rendered with the same `Request.ToGridRequestValues()`) and the browser with a `console.error`,
  and both messages name the grids and the fix. A page that already had two inline grids will see them when it
  moves to 1.8.0: give one of them a prefix.
- **`localStorage`** (column order and widths, hidden columns, saved views) is per grid `id`, as always.
- **Each grid ends its own work.** When a grid leaves the DOM (an htmx swap, a tab that is replaced, the panel
  of a master), it cancels its requests, drops its listeners and observers and frees its part of the URL; a new
  one with the same `id` starts clean.

The `/multi` page of the [sample](samples/NetOpenGrid.Example) puts it all together: two stacked grids, three
in tabs with deferred load and a master with its detail, under a strict CSP.

---

## ⏳ Deferred load

A grid that is not on screen when the page opens (another tab, a closed accordion, the end of a long page) has
no reason to query anything yet:

```csharp
.AddGrid<CustomerTotal>("top-customers", o => o
    .WithUrlState(GridUrlState.Prefixed("customers"))
    .WithDeferredLoad() …)

// or for one render only:  runtime.RenderFragmentAsync(values.WithDeferredLoad())
```

- **On the server** the grid is rendered whole (toolbar, headers, pager) with a "Loading…" row in place of the
  data, and **the source is not called**: no rows, no count, no aggregates, no filter labels.
- **In the browser** an `IntersectionObserver` waits for the grid to be seen and then sends **one** `/rows`
  request with its whole state: what the URL says for it, the saved column order and the hidden columns.
  Without `IntersectionObserver`, it loads on start.
- **The first load is not a change**: it does not rewrite the URL or raise `netgrid:state`.
- **Your page can bring it forward** with the `netgrid:activate` message (`{ grid }`, or without `grid` for all
  of them): `document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'top-customers' } }))`.
  Using the grid's toolbar before it loads (a search, a filter) loads it too.
- While it waits, `netgrid:refresh` does nothing: there is nothing to refresh, and it will load fresh data when
  it is seen.
- If that first load fails, the grid keeps waiting with its "Loading…" row: `netgrid:activate`, or using its
  toolbar, asks for it again. It does not retry by itself.
- For tabs, showing and hiding your own panel (`hidden`) is enough: the grid finds out by itself.
- Localized text: `rows.loading`.

---

## 📋 Excel-style filters (per-value counts)

Text, enum and boolean columns show a **checklist of distinct values with counts** in the popover:

- Counts respect the current context (search + other filters) and **ignore the column's own filter** — classic Excel semantics.
- In-list search, *Select all* and a truncation notice (`FilterValuesLimit`, default 200).
- **Bounded list with server-side search:** the list never brings more than `FilterValuesLimit` values. With EF Core
  it is `GROUP BY` + `ORDER BY` + `LIMIT n+1` in SQL; when there are more, what the user types in the list's search
  box is searched **in the database** (`search=`), not among the values already loaded, and values already ticked
  are kept while searching.
- **`WithFilterValuesScanLimit(rows)`:** for tables where grouping everything filtered is still too expensive. The
  list only looks at the first `rows` filtered rows and shows the values found there, **without counts**.
  Since 1.11.0 `NpgsqlGridDataSource` honors it too (it used to ignore it and group everything filtered).
- **`FilterValues("1", "4", "7")`** on a column whose values are known (a status, a type): the list is those values,
  in that order and with their labels (`FilterValueLabels`), **without reading the data**: complete however many
  rows there are, and at no cost. Without counts. The column becomes a checklist.
- **`FilterEditor(GridFilterEditor.Operators)`** on a text column replaces the checklist with operator + value
  (`contains` / `starts-with` / `ends-with`): what a column with nearly as many values as rows needs (a phone
  number, a name). `GridFilterEditor.ValueList` forces the checklist; `Auto` is the usual behaviour.
- Applying generates an `in` filter:

```
filter=category:in:["Books","Toys"]
```

- Values endpoint (used by the popover, handy for your own UI too):

```
GET /netgrid/:id/values?field=category&<context>
→ {"field":"category","totalDistinct":5,"limit":200,"hasMore":false,"hasCounts":true,"serverSearch":true,
   "values":[{"value":"Books","count":28},…]}

GET /netgrid/:id/values?field=category&search=bo&<context>     ← only the values that contain "bo"
```

Implemented across all three engines: in-memory (snapshot grouping), JSON (`JsonElement`) and EF Core (`GROUP BY` translated to SQL). Numeric/date columns keep the operator popover.
When the list comes back truncated from EF Core, `totalDistinct` is the number of values returned and `hasMore` says there are more (counting them all would be the unbounded `DISTINCT` this avoids).

**A value and a label of its own.** A column that stores an id (a Guid, a code) can show the name in the list and
still filter by the id. Every entry carries its raw value and, when it has one, its label: the checklist, the
list's search box and the chip show the label; the filter (`equals`, `in`) sends the raw value, which is what
stays in the URL.

```csharp
.AddColumn(c => c.CallTypeId, c => c
    .Header("Type")
    .FilterEditor(GridFilterEditor.ValueList)                     // a Guid gets no checklist by default
    .RawCellHtml(c => WebUtility.HtmlEncode(c.CallType?.Name))    // the cell shows the name
    .ExportFormat(id => names[id])                                // and so does the file
    .FilterValueLabels(async (ctx, ct) =>                         // id → name: list and chips
    {
        var db = ctx.Services.GetRequiredService<AppDbContext>();
        var ids = ctx.Values.Select(Guid.Parse).ToArray();
        return await db.CallTypes
            .Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id.ToString(), t => t.Name, ct);
    }))
```

```
GET /c/acme/grids/calls/values?field=callTypeId
→ {…,"values":[{"value":"7d2f1c1a-0003-…","count":6244,"label":"International"},
               {"value":"7d2f1c1a-0001-…","count":6277,"label":"Mobile"},…]}

filter=callTypeId:in:["7d2f1c1a-0001-…"]          ← what the checklist sends when "Mobile" is ticked
```

- **Where the label comes from.** From the column's `FilterValueLabels`, the same resolver the
  [chips](#️-filter-chips-headers-of-filter-only-columns-and-value-labels) use: the runtime calls it **once per
  `/values` request** with every value of the list, after the source's query. It works with any source (EF Core,
  in-memory, JSON, Npgsql, your own). A source of your own may return it itself,
  `new GridValueCount(id, n) { Label = name }`: that one wins, and the value is not sent to the resolver.
- **No label, no change.** The entry goes without `"label"` and shows its value; a column without
  `FilterValueLabels` answers the same JSON as ever.
- **Order.** A list with labels comes sorted by label; without labels it keeps the source's order.
- **Text, never HTML.** The label travels in the JSON and is drawn with `x-text`.
- **The cell.** Use `RawCellHtml` (with the text encoded) or a separate column to show the name. `Format(...)`
  will not do: it also gives the value of the list and of the groups, so the filter would send the name.

**The list's search box looks at what is shown**: the label when there is one, the value when there is not
(typing a piece of a Guid finds nothing in a list of names). With the whole list in the browser it searches right
there. With a cut list it asks `/values?search=`, and then it depends on who knows the name:

| Column | What `/values?search=` does |
|---|---|
| No labels | What 1.7.0 did: the source looks in the value (`LIKE` in the database with EF Core) |
| With `FilterValueLabels` | The resolver goes from value to label and not back, so the database cannot search by name. The runtime asks the source for the first **1000** distinct values of the column under the current filters (`GridFilterLabels.ListSearchWindow`, or `FilterValuesLimit` when higher), with no text; labels them in **one** resolver call and returns the ones that contain the text, up to `FilterValuesLimit` |
| A source of your own that returns `Label` | It gets the text in `GridValueListRequest.Search` and looks for it in the label, in its database. If the column also has `FilterValueLabels` (for the chip of a filter that comes in a link), the source says so with `SearchesLabels(column) => true` and gets the text all the same |

The limit of the second row: a column with more than 1000 distinct values (under the current filters) is searched
only among the first 1000 in the source's order, and the answer says so with `hasMore: true`. For a catalog that
large, search by name belongs in a source of your own with its `JOIN`, or in a filter of your page.

**Range (`between`).** `.WithRangeFilter()` on a numeric or date column adds the `between` operator to the popover:
two inputs (a date picker on date columns), both ends **included** and either one optional.

```
filter=startedAt:between:2026-01-01..2026-01-31     ← from the 1st through the 31st
filter=duration:between:60..                        ← 60 or more
```

On a date-and-time column an upper end written as a plain date covers **that whole day** (`< next day`).
In memory, EF Core and Npgsql translate it to `col >= @from AND col <= @to` (with parameters in SQL). It is
opt-in: a column that does not ask for it keeps exactly the operators it had.

**Time zone of the days (`WithTimeZone`).** Without it, the days of a range are UTC days. When the values are UTC
instants (a `timestamptz`) and users think in another time, `.WithTimeZone(zone)` reads date-only ends in that zone:
with UTC-06, `2026-03-01..2026-03-31` runs from `2026-03-01T06:00Z` (included) to `2026-04-01T06:00Z` (excluded).
The filter is still `col >= @from AND col < @to` on the column itself, so it uses its indexes and partition pruning.
An end with a time of day is not changed. When midnight does not exist that day (a clock change at 24:00) the day
starts at the first valid time; when it happens twice, at the first one.

---

## 🏷️ Filter chips: headers of filter-only columns and value labels

A hidden column (`Visible(false)`) can still be filtered: it backs the filters your page sets (a date range, a
text) or an id that arrives in a link (`?filter=sessionId:equals:<guid>`). The chip of such a filter should read
like any other: `Session equals SES-2026-000010`, not `sessionId equals 01a1d207-…`.

```csharp
// Never rendered; only filtered by.
.AddColumn(m => m.SessionId, c => c
    .Header("Session")
    .Visible(false)
    .FilterValueLabels(async (ctx, ct) =>
    {
        var db = ctx.Services.GetRequiredService<AppDbContext>();   // the request's services
        var ids = ctx.Values.Select(Guid.Parse).ToArray();          // every value, in one batch
        return await db.Sessions
            .Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id.ToString(), s => s.Number, ct);
    }))
.AddColumn(m => m.Naturaleza, c => c.Header("Naturaleza").Visible(false))
```

**Header.** The chip of a filter on a hidden, filterable column shows its `Header` (through `TextLocalizer`, like
the visible ones). Those columns are published on their own, in `__NETGRID__.filterHeaders[id]`, and not in
`__NETGRID__.columns`: a hidden column never shows up in the column chooser and cannot be pinned, dragged or
grouped from the UI.

**Value labels.** `.FilterValueLabels(...)` (visible or hidden columns, JSON mode too) returns a
`raw value → label` dictionary:

- `ctx.Values`: the distinct values of the active `equals`, `not-equals` and `in` filters on the column (for `in`,
  every element), as they arrived. `ctx.Field` is the field and `ctx.Services` the request's services
  (`HttpContext.RequestServices`), so you can use your scoped `DbContext` or connection.
- It is called **once per column and per request**, with every value, and **only** when that column has one of
  those filters. No filter, no call.
- The same resolver labels the column's [value list](#-excel-style-filters-per-value-counts): in a `/values`
  request, `ctx.Values` are the values of the list (never the blank one, never an empty list), also in a single
  call.
- It runs **after** the rows and totals queries, and resolvers run one after another: there are never two commands
  at once, so one shared connection per request is fine (Npgsql does not allow concurrent commands).
- A value you leave out (the record is gone) keeps its raw text. A key that only differs in case (a Guid in a
  link) still matches.
- If the resolver throws or is cancelled on its own, a warning is logged (category `NetOpenGrid`) and the chip
  shows the raw value: it never breaks the page or the rows response. If the request is aborted, the cancellation
  propagates like in the rest of the pipeline.

**How they reach the browser.** On the first render they travel in `__NETGRID__.initial[id].filterLabels`; on
every `/rows` response (changing a filter, applying a saved view, opening a link) in the `X-Grid-Filter-Labels`
header as `{ field: { raw: label } }` JSON. An HTTP header cannot carry accented letters, so the JSON is plain
ASCII: every non-ASCII character goes out as `\uXXXX` and the client runs a regular `JSON.parse`. The header was
chosen over a `<script>` inside the fragment because the `/rows` body is nothing but `<tr>`: it is swapped as is
into the `<tbody>`, the virtual scroll caches it block by block and hosts get it as `GridRowsResponse.Html`. If
the JSON exceeds 3072 characters (proxies cap response headers) it is not sent, a warning is logged and the chips
show raw values. Virtual scroll blocks ask for `labels=0` so the resolution is not repeated.

**A value that does not fit the column.** A filter whose value does not parse to the column's type (`abc`
against a number, a broken Guid in an old link: `filter=registerId:equals:garbage`) **matches nothing**: the page
and `/rows` answer 200 with no rows, in all three engines, and that filter's chip is marked (⚠, `chip-invalid`
style) with a `title` that says why; a click removes it and the rest of the view comes back. Showing every row
would let the totals and an export of the whole set pass for the filtered ones. Before, with the Npgsql data
source, such a filter threw.

- Validation uses the column's own parser, for `equals`, `not-equals`, the comparisons and `in` (every non-empty
  element). Text columns and JSON-mode columns take any value.
- With an invalid filter the data source is not queried: the response is empty, the export has the header row
  only and the value counts of the other columns come back empty (the column's own list is still filled, to pick
  a valid value). No labels are resolved for that filter.
- `GridRequestParser.Parse(...)` returns them in `InvalidFilters`. They reach the browser in
  `__NETGRID__.initial[id].invalidFilters` and, on `/rows`, in the `X-Grid-Invalid-Filters` header (a JSON array
  of fields).

**Reusing the labels** (for instance, in the heading of your own Excel export):

```csharp
var runtime = HttpContext.RequestServices.GetRequiredKeyedService<IGridRuntime>("movements");
var labels = await runtime.ResolveFilterLabelsAsync(Request.ToGridRequestValues(), ct);
// labels["sessionId"]["01a1d207-…"] == "SES-2026-000010"
// also: ResolveFilterLabelsAsync(GridQuery query, IServiceProvider services, ct)
```

When you call the runtime with hand-built values, hand it the services with `values.WithServices(sp)`;
`Request.ToGridRequestValues()` already does. The library's own CSV/xlsx export does not describe the filters, so
it does not use the labels.

---

## 📌 Pinned, reorderable, resizable & hideable columns

```csharp
.AddColumn("sku", p => p.Sku, c => c.Header("SKU").Pinned())
```

- **Pinned** (left or right): `position: sticky` on `th`/`td`; the column stays visible during horizontal scroll
  (the selection column is always pinned). `.Pinned()` pins left, `.PinnedRight()` pins right, and
  `WithRowActions(a => a.Pinned()...)` pins the actions column to the right. Each header's pin button cycles
  **unpinned → left → right → unpinned** (the icon mirrors on the right and the label names the next step).
  Pinned columns gather at their edge: left + the rest + right. State persists in `localStorage`, including
  unpinning what the server pinned.
- **Reorderable**: drag a `th` to reorder. Order persists in `localStorage` per grid and travels to the server as `cols=field1,field2,…`; the renderer validates against the whitelist (unknown fields are ignored, unlisted ones are appended in default order).
- **Resizable**: drag a header's right edge; double-click fits it to the visible page's content, and `Alt+←` /
  `Alt+→` on a header button changes it by 16 px. The first resize freezes every column at its current width
  (`table-layout: fixed`, nothing jumps); what does not fit ends in "…". The minimum is what the header buttons
  need. Widths persist per grid in `localStorage`. `.WithColumnResize(false)` turns it off.
- **Show/hide**: the toolbar's columns button opens a list with one checkbox per column and "Show all" (the last
  visible column cannot be unchecked). The choice travels to the server as `hide=field1,field2,…`, so rows,
  totals, groups and the **CSV export** leave those columns out; it persists in `localStorage` and in the URL.
  `.WithColumnChooser(false)` turns it off.

## 🖱️ Clickable rows & row actions

```csharp
.EnableRowSelection(p => p.Sku)          // or .WithRowKey(p => p.Sku) if you do not want selection
.WithRowLink(p => $"/products/{p.Sku}", target: "_top")
.WithRowActions(a => a
    .Link("Details", p => $"/products/{p.Sku}", target: "_top")
    .Event("archive", "Archive", RowActionStyle.Danger, visible: p => p.Available))
```

- **Clickable row** (`WithRowLink`): a click anywhere on the row navigates. Clicks on the row's own controls
  (checkbox, links, buttons) and text selection are ignored; `Ctrl`/`⌘`+click and middle click open a new tab. From
  the keyboard, `Enter` on a cell without a control opens the link. `target: "_top"` leaves the iframe.
- **Event row** (`WithRowEvent(name)`): instead of navigating, the click (or `Enter`) raises `netgrid:action` with
  `{ grid, action: name, key }`, like an `Event` action: the page opens a panel or a dialog without leaving the
  grid. Needs `WithRowKey`; a row is a link or an event, not both.
- **Actions** (`WithRowActions`): a trailing column with each row's links and buttons.
  - `Link(label, href, target?)` → a plain `<a href>`.
  - `Event(name, label)` → a button that raises `netgrid:action` with `{ grid, action, key }` on the grid root
    (it bubbles up to `document`). When the grid lives in an iframe, the same payload is posted **only** to a
    same-origin parent. The component runs nothing on the server: your page decides (call your API, open a modal…).
  - `style: RowActionStyle.Danger` paints them red; `visible:` hides them per row; `.Header("…")` changes the title.
  - `Event` needs a row key (`WithRowKey` or `EnableRowSelection`); without one the grid fails at configuration.
- **Refresh** after an action: `document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'products' } }))`,
  or from the host page: `frame.contentWindow.postMessage({ type: 'netgrid:refresh', grid: 'products' }, location.origin)`.
- **Safe URLs:** only relative, `http(s)`, `mailto` and `tel` URLs are rendered; `javascript:`, `data:` and
  `vbscript:` are dropped (for the row link and the actions).
- When a cell holds several controls, `Enter` steps into it, `←`/`→` walk them and `Escape` returns to the cell.

```js
// Host page with the grid in an iframe (see samples/NetOpenGrid.Example/Pages/Index.cshtml)
window.addEventListener("message", (e) => {
    if (e.origin !== location.origin || e.data?.type !== "netgrid:action") return;
    // e.data.action === "archive", e.data.key === "SKU-0001"
});
```

### Expandable row detail

A button at the start of each row opens a full-width row underneath with the detail you render
(call legs, order lines, history...):

```csharp
.WithRowDetail(o => $"/orders/{o.Id}/detail")   // null = that row has no detail
```

```csharp
// Your endpoint returns an HTML fragment (or a Razor partial)
app.MapGet("/orders/{id:int}/detail", async (int id, ShopDb db) => Results.Content(
    await OrderDetailHtml(db, id), "text/html; charset=utf-8"));
```

Built for performance:

- **Nothing up front.** Each row carries only the URL and a few-byte button (the chevron is CSS, not a
  per-row SVG); the detail is neither queried nor rendered until someone expands the row.
- **One request per detail.** The fragment is fetched on the first click and kept in a client-side LRU cache
  (50 fragments per grid): collapsing and expanding again does not hit the server. Collapsing while it loads
  aborts the request (`AbortController`).
- **Survives re-renders.** Open rows stay open across sorting, filtering, refreshing or a virtual-scroll block
  coming back, re-inserted from the cache without flicker. In paged mode, rows that leave the page are forgotten.
- **No Alpine cost.** The button has no directives: one delegated listener on the `<tbody>` serves every row,
  and the runtime only flips `aria-expanded`.
- `netgrid:refresh` clears the cache (the data changed) and refetches the open details.

Behaviour:

- Click the button, or anywhere on a row without `WithRowLink`/`WithRowEvent`. From the keyboard, `Enter`
  on the row (when it has no link or event) or `Space` (when it has no selection).
- The button column is pinned left and the detail panel fits the card's visible width, so it shows in full
  even when the table scrolls sideways.
- The request carries an `X-NetGrid-Detail: true` header (handy to return a partial without a layout). If it
  fails, the row shows a message with "Retry". `hx-*` attributes in the fragment work.
- The fragment is trusted HTML, like `RawCellHtml`: encode anything that comes from users.
- Localized strings: `detail.header`, `detail.toggle.aria`, `detail.loading`, `detail.error`, `detail.retry`.

#### Master-detail: the detail in a panel of your page

With a second argument, the detail does not open under the row: it goes to an element of your page, and there
is **one active row** at a time. It is the "summary above, lines below" pattern, and what goes in the panel is
usually another grid.

```csharp
// Master: one row per country. The detail goes to #country-orders, an element of YOUR page.
.AddGrid<CountryTotal>("countries", o => o
    .WithUrlState(GridUrlState.Prefixed("countries"))
    .WithRowKey(c => c.Country)
    .AddColumn(c => c.Country, c => c.Aggregate(GridAggregate.Count))
    .AddColumn(c => c.Total, c => c.Aggregate(GridAggregate.Sum))
    .WithRowDetail(c => $"/countries/{Uri.EscapeDataString(c.Country)}/orders", "#country-orders"), …)

// Detail: a grid like any other. It takes "country" from the route it is mounted under.
.AddGrid<Order>("lines", o => o
    .WithMinHeight("")
    .WithContextParameters("country")
    .WithUrlState(GridUrlState.Prefixed("lines"))
    .WithKeysetPaging(k => k.Descending(x => x.PlacedOn).Descending(x => x.Id))
    .AddColumn(x => x.Number, c => c.Aggregate(GridAggregate.Count))
    .AddColumn(x => x.Total, c => c.Aggregate(GridAggregate.Sum)),
    (_, opts) => EFCoreGridDataSource<Order>.ForRequest(opts, request =>
    {
        var country = request["country"];
        return request.Services.GetRequiredService<ShopDb>().Orders.Where(x => x.Country == country);
    }))
```

```csharp
app.MapGroup("/countries/{country}").MapNetOpenGrid(o => o.Prefix = "/grids");   // /countries/{country}/grids/lines/rows · …

// The fragment the master asks for when a row is activated
app.MapGet("/countries/{country}/orders", async (HttpRequest request, IServiceProvider services) => Results.Content(
    await services.GetRequiredKeyedService<IGridRuntime>("lines").RenderFragmentAsync(request.ToGridRequestValues()),
    "text/html; charset=utf-8"));
```

```html
<section>@countries</section>
<section id="country-orders"></section>   <!-- the page renders it empty; the master fills it -->
```

- **The target** is a CSS selector of an element your page renders **outside** the grid. If it is not there,
  the browser says so with a `console.error` and the row is not activated.
- **Activating a row** (its button, a click on the row, the keyboard) fetches its fragment and puts it in the
  panel. Activating another replaces it; activating the same one empties it. The active row carries
  `data-detail-active` (the themes highlight it) and its button `aria-expanded="true"`. While it loads, the
  panel says so; if it fails, it offers "Retry".
- **Switching rows quickly** cancels the earlier requests: only the last one lands. Fragments already seen
  stay in the same cache of 50.
- **The detail grid is a normal grid**: it starts when it enters the panel and, when the panel is replaced or
  emptied, it ends its own work (requests cancelled, parameters out of the URL) before the next one arrives.
- **Route context.** The detail is mounted under a route with the parent's id
  ([context parameters](#-context-parameters-and-mounting-under-a-route)): its `/rows`, `/values` and `/export`
  come from there and the query cannot change its parent. Give it `WithMinHeight("")`.
- **The URL remembers the active row** in `detail` (under the master's prefix: `countries.detail=…`), and the
  state of the detail grid under its own (`lines.sort=…`): reloading or sharing the link opens the same thing.
  The fragment request carries `X-NetGrid-Detail: true`, and with that `ToGridRequestValues()` renders the
  detail grid without the page's URL; the grid applies what the URL has for it when it starts (one `/rows`
  request). A detail grid without `WithUrlState` stays out of the URL (`None`).
- **A URL that comes from the address is never fetched.** On load, `detail` is reopened only if a row the
  server rendered has exactly that URL in its `data-detail`; what is fetched is the row's URL. If none has it
  (another filter, a link made by hand), the parameter is removed and nothing is requested.
- **Sorting, filtering or paging the master** leaves the panel as it is and marks the active row again if it is
  still among the rows. The master's `netgrid:refresh` does not touch the panel either (it empties the fragment
  cache); without `grid`, the message reaches the detail grid too, which refreshes its rows and keeps its state.
- **`netgrid:detail`** is raised on the master's root (and by `postMessage` from an iframe) every time the user
  opens or closes the detail: `{ grid, url, key, open }`. `key` is the row key (`WithRowKey` or
  `EnableRowSelection`; `null` if the grid has none). Switching rows raises one event, the `open: true` of the
  new one. Reopening from the URL on load does not raise it.

Since a theme only compiles the classes the renderer emits, the themes ship **building blocks for the detail**
(light and dark, alongside the badges):

| Class | Purpose |
|---|---|
| `ng-detail` | Container: cards in columns that wrap to the available width |
| `ng-detail-card` · `ng-detail-wide` | A card; `wide` spans the full width |
| `ng-detail-title` | Card title (small caps) |
| `ng-detail-fields` | Key → value `<dl>` (value right-aligned, monospace) |
| `ng-detail-table` | Compact table |
| `ng-num` · `ng-mono` | Right-aligned numeric cell · monospace text |

```html
<div class="ng-detail">
  <section class="ng-detail-card">
    <h3 class="ng-detail-title">Routing</h3>
    <dl class="ng-detail-fields"><dt>Route</dt><dd>+12025550123</dd><dt>PDD</dt><dd>20 ms</dd></dl>
  </section>
  <section class="ng-detail-card">
    <h3 class="ng-detail-title">Legs (2)</h3>
    <table class="ng-detail-table">
      <thead><tr><th>Role</th><th>From → To</th><th class="ng-num">Bill</th></tr></thead>
      <tbody><tr><td><span class="badge badge-neutral">Customer</span></td><td class="ng-mono">50496160262 → 1100</td><td class="ng-num">0:06</td></tr></tbody>
    </table>
  </section>
</div>
```

---

## ☑️ Bulk actions

Your own buttons in the floating selection bar. The library **runs nothing**: each button only tells your page
which rows are selected, and your page decides what to do (confirm, call your API, show errors).

```csharp
.EnableRowSelection(e => e.Id.ToString("D"))
.RowSelectable(e => e.Status is "draft" or "posted")
.AddBulkAction("post", a => a
    .Label("Contabilizar seleccionados")
    .Icon("fas fa-check-double")
    .Tone(BulkActionTone.Primary)
    .When(e => e.Status == "draft"))
.AddBulkAction("approve", a => a
    .Label("Aprobar seleccionados")
    .Tone(BulkActionTone.Success)
    .When(e => e.Status == "posted"))
```

- **`AddBulkAction(name, a => ...)`**: one button in the bar, before the export, in declaration order.
  Needs `EnableRowSelection`. `name` takes letters, digits, `-` and `_`.
  - `.Label(text)`: button text; goes through `TextLocalizer`. Defaults to `name`.
  - `.Icon(cssClass)`: emitted as written, as `<i class="...">`. The icon font is your app's (`WithStylesheet`).
  - `.Tone(...)`: `Primary` (default) · `Success` · `Danger` · `Neutral`.
  - `.Confirm()`: the grid asks with the browser's `confirm` before raising the event. Off by default: normally
    your page confirms with its own dialog.
  - `.When(row => bool)`: rows the action applies to. Each `<tr>` carries `data-bulk="post approve"` with the ones
    it admits, and the button is enabled only while **every** selected row admits it (otherwise it is disabled,
    with a `title` that says why).
- **`RowSelectable(row => bool)`**: a row that fails it renders a disabled checkbox (with a `title`) and
  "select all" skips it. It carries no `data-id`, so it never shows up in the events.
- **`RowSelectionWhen(context => bool)`** (1.16): row selection for some users only. It gets the request's services and
  the context parameters; whoever fails it sees the grid as if it had no selection, also when paging. It only shapes the
  page: authorize the endpoints your actions call.

  ```csharp
  .RowSelectionWhen(c => c.Services.GetRequiredService<IHttpContextAccessor>().HttpContext!.User.IsInRole("Admin"))
  ```
- **`WithSelectionExport(false)`** (1.16): takes "Export CSV" out of the selection bar. That button makes a
  `POST …/export` your application serves; without one, take it out. The toolbar's export does not change.

### Events the grid raises

Raised on the grid root with `bubbles` (they reach `document`). Inside an iframe the same payload also goes to
the parent through `postMessage`, as `{ type, ...detail }`.

| Event | `detail` | When |
|---|---|---|
| `netgrid:bulk-action` | `{ grid, action, keys, count }` | A button of the bar is clicked |
| `netgrid:selection` | `{ grid, keys, count }` | Every time the selection changes: ticking or unticking a row, "select all", clear, and (with the `Page` scope) the emptying on a change of page, sort, filters or search |
| `netgrid:action` | `{ grid, action, key }` | A row's `Event` action (already existed) |
| `netgrid:state` | `{ grid, urlPrefix, query, filters, q, sort, page, pageSize, cursor, groupBy }` | Every time the grid changes state and rewrites the URL: a filter from a header, a chip removed, the search, the sort, another page or page size, grouping, hiding or reordering columns |

**`netgrid:state`** is for the page that hosts the grid and has things that depend on its filters (a filter bar of
its own, an export link, a total): instead of watching the URL, it listens to the event.

```js
document.addEventListener('netgrid:state', (e) => {
  const { grid, query, filters } = e.detail;
  if (grid !== 'calls') return;
  exportLink.href = `/c/acme/grids/calls/export${query ? '?' + query : ''}`;
  typeSelect.value = filters.find((f) => f.field === 'callTypeId')?.values?.[0] ?? '';
});
```

| Field | Content |
|---|---|
| `grid` | The grid's id |
| `urlPrefix` | The grid's prefix in the URL (`"orders"`), or `null` if it has none: it uses the plain parameters or does not use the URL ([several grids](#-several-grids-in-one-page)) |
| `query` | The grid's query as it stands in the URL, without the `?` and **without your page's own parameters** (`pageSize=25&sort=extension%3Aasc&filter=…`). It carries everything the grid writes to the URL, `cols`, `hide` and `expand` included, and nearly always `pageSize`: a grid with no filters, sort or search stands at `pageSize=25` |
| `filters` | `[{ field, op, value, values? }]`. `value` is the filter's text as it goes in the URL; `values`, only for `in`, its elements already split |
| `q` | The global search text (`''` when there is none) |
| `sort` | `[{ field, dir }]`, in priority order |
| `page` / `pageSize` | Page (grids with numbered pages) and page size |
| `cursor` | Keyset grids: the page's opaque position (`''` on the first one) |
| `groupBy` | The grouping fields |

Hiding or reordering columns and expanding a group raise the event too, but have no field of their own: those
changes show only in `query`.

- **Once per change.** The grid's query is compared with the last one reported: loading the same view again (the
  `netgrid:refresh` message, a retry) raises nothing.
- **Not on the first render**, nor when htmx inserts the grid again: the page already knows the URL then.
- **When.** Right as the URL is rewritten, before the `/rows` response arrives: `location.search` already matches
  `query`, the rows do not yet. If the server refuses a cursor (`X-Grid-Cursor-Rejected`), a second event follows
  with the corrected state.
- Inside an iframe it reaches the parent as `{ type: 'netgrid:state', grid, query, … }`.
- A master grid also announces the row whose detail is opened or closed with `netgrid:detail`
  (`{ grid, url, key, open }`): see [Master-detail](#master-detail-the-detail-in-a-panel-of-your-page).

### Messages the grid accepts

As a DOM event on the grid's `document` (`document.dispatchEvent(new CustomEvent(type, { detail }))`) or through
`postMessage` from the parent. Without `grid`, the message applies to every grid in the document.

| Message | Data | What happens to the selection |
|---|---|---|
| `netgrid:clear-selection` | `{ grid }` | Emptied (and `netgrid:selection` fires with `count: 0`) |
| `netgrid:busy` | `{ grid, busy: true \| false }` | Untouched. While `busy`, the whole bar is disabled (actions, export and clear) |
| `netgrid:refresh` | `{ grid, keepSelection? }` | Kept, minus the keys that were on screen and are no longer in the new rows (deleted, or no longer selectable). `keepSelection: false` empties it |
| `netgrid:activate` | `{ grid }` | Untouched. Loads now a grid with [deferred load](#-deferred-load) that has not been seen yet; on any other it does nothing |

The bar does **not** lock itself while your page works: send `busy: true` if you need that.

### Selection scope

```csharp
.EnableRowSelection(e => e.Id.ToString("D"))
.WithSelectionScope(GridSelectionScope.Page)   // default: GridSelectionScope.All
```

- **`All` (default)**: the selection survives a change of page, sort, filters or search, and the bar counts
  everything ticked. Events can carry keys of rows that are **not on screen**.
  - Buttons with `When` keep working: the grid remembers which actions each row admitted while it was on screen.
    If a row's state changes while it is out of view, that is updated when the row shows up again.
  - A `netgrid:refresh` can only drop keys of the visible page. A row deleted on another page stays selected
    until you send `netgrid:clear-selection`: your endpoint must tolerate keys that no longer exist.
- **`Page`**: the selection only covers the page on screen. Changing page, page size, sort, filters, search or
  grouping empties it, so an event **never mixes keys from several pages**. When the query stays the same (a
  refresh, moving or hiding a column, collapsing a group) it stays, and keys whose row is gone are dropped.
- With virtual scroll rows load in blocks and scrolling never prunes the selection; with `Page`, changing sort,
  filters or search still empties it.

### Security

- No `postMessage` is ever sent to `'*'`: the target is always the grid's own origin, so a parent from another
  origin receives nothing.
- Incoming messages from another origin are dropped unread.
- Keys travel as text, exactly as the `EnableRowSelection` selector returns them. The grid does not keep them
  outside the page and sends nothing to the server: your page runs the action.

### Example with the grid in an iframe

```html
<iframe data-netgrid src="/netgrid/entries?embed=1" title="Journal entries"></iframe>

<script>
    const frame = document.querySelector("iframe[data-netgrid]");
    const send = (type, grid, extra) =>
        frame.contentWindow.postMessage({ type, grid, ...extra }, location.origin);

    window.addEventListener("message", async (e) => {
        if (e.origin !== location.origin || e.data?.type !== "netgrid:bulk-action") return;
        const { grid, action, keys, count } = e.data;   // action: "post" | "approve"
        if (!confirm(`${action}: ${count}?`)) return;

        send("netgrid:busy", grid, { busy: true });
        try {
            await fetch(`/accounting/journal-entries/bulk-${action}`, {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ ids: keys }),
            });
        } finally {
            send("netgrid:busy", grid, { busy: false });
            send("netgrid:clear-selection", grid);
            send("netgrid:refresh", grid);
        }
    });
</script>
```

Full runnable example: `samples/NetOpenGrid.Example` (`Program.cs` and `Pages/Index.cshtml`).

---

## 📤 Server-side export (CSV & Excel)

`GET /netgrid/:id/export?<context>` downloads the **full dataset** (all pages) with the current
filter, search, sort, column order (`cols`) and hidden columns (`hide`). `format=csv` (default) or `format=xlsx`.

```csharp
// zero config: MapNetOpenGrid() already exposes the route
// GET /netgrid/employees/export?filter=department:equals:Design&sort=id              → employees.csv
// GET /netgrid/employees/export?format=xlsx&filter=department:equals:Design&sort=id  → employees.xlsx
.WithExportFormats(GridExportFormats.Csv | GridExportFormats.Xlsx)   // default: both; None removes the export
.AddColumn(p => p.Price, c => c.ExcelFormat("\"$\"#,##0.00"))         // Excel number format
```

- The toolbar ships a download button (a CSV / Excel menu when both formats are on) that exports the current view.
- **Streaming:** rows are written straight to the response; memory stays bounded whatever the export size. With
  `EFCoreGridDataSource<T>` it is **a single query** read with `AsAsyncEnumerable` (no `OFFSET`, no paging), in the
  grid's order; other sources iterate `MaxPageSize` pages. A source of your own does the same by implementing
  `IGridStreamingSource<T>`. The export ignores `cursor`, `page` and `pageSize`: it is always the whole filtered result.
- **Cap:** `.WithMaxExportRows(n)` (default `100_000`; xlsx is also capped at Excel's 1,048,575 rows). Larger results get a `422` before anything is written.
- **Export condition (1.12):** `.WithExportGuard(query => reason)` refuses an export the grid should not serve. It
  gets the parsed query (invalid filters left out) and returns the message, or `null` to serve it. It runs before the
  source is read, and the endpoint answers `422` with that message. Example: require a bounded period on a
  partitioned table.

  ```csharp
  .WithExportGuard(q => q.Filters.Any(f => f.Field == "date" && f.Operator == FilterOperator.Between)
      ? null
      : "Filter by a period to export.")
  ```

  On a guarded grid the button asks first (`…/export?…&check=1`, answering `204` or the `422`). If the export is
  refused (by the guard or the cap), the reason shows in the grid and the user stays on the page. If it is served,
  the browser goes to the file as before, streamed. A grid without a guard is unchanged: same HTML, same button.
- **Time zone in xlsx (1.12):** an Excel date has no zone. With `.WithTimeZone(zone)`, an instant (`DateTime` UTC or
  `DateTimeOffset`) is written as the time of day in that zone, the one the grid shows. A date-time with no `Kind` or
  a local one is left as it is. CSV uses the column's `Format`.
  With streaming the count that precedes it is bounded too (`LIMIT n+1`): it does not count the whole table to say it is too much.
- **A format other than the screen's:** `.ExportFormat(value => text)` per column. The file (CSV and xlsx) gets that
  text and nothing else of the value, for instance a masked number: `c.ExportFormat(n => n[..^4] + "****")`. In xlsx the
  cell is text, not the typed number or date.

**CSV** (RFC-4180)
- Cell values use the column formatters (`Format`); `RawCellHtml` is ignored for safety.
- **UTF-8 with BOM**, so Excel opens accented characters correctly.
- **Formula injection:** cells starting with `=` `+` `-` `@` (or tab/CR) get a leading `'`; numbers such as `-12.5` are left alone.

**Excel (.xlsx)** — no dependencies: the SpreadsheetML package is written directly, streaming.
- **Typed cells:** numbers as numbers, dates as Excel dates (`yyyy-mm-dd`, with the time when there is one), booleans as
  TRUE/FALSE; enums and text as text. Text goes out as *inline strings*, which Excel never evaluates as formulas.
- `.ExcelFormat("...")` per column for the number format (currency, percent…); without it, General.
- Bold, frozen header row, autofilter, widths estimated from the first page, sheet named after the grid title.
- Checked with the Open XML SDK validator (0 errors) and read back with openpyxl.

---

## 🌐 i18n

Every client-facing label (buttons, aria-labels, operators, counters, ranges) flows through
`NetOpenGridLocalizationOptions`: English defaults, a bundled **Spanish** preset, and per-key overrides.

```csharp
builder.Services.AddNetOpenGrid(
    o => { o.AssetPrefix = "/_netgrid"; },
    loc => loc.UseCulture("es")                       // bundled preset
              .Set("filter.apply", "Filtrar"));       // fine-grained override
```

- The shell injects `__NETGRID__.locale` with the effective dictionary: Alpine renders chips,
  counters and ranges with the exact same strings (EN fallbacks embedded in the JS).
- ~39 keys: `search.*`, `pager.*`, `records.*`, `range.*`, `filter.*`, `select.*`, `chips.*`, `ops.*`, `pin.aria`, `theme.aria`, `export.aria`.
  Two are used by the server only: `agg.count` (the label of the `Count` aggregate) and `rows.loading` (the row of a grid with deferred load).
- Several languages on one host: `loc.FollowCurrentUICulture = true` picks the preset from
  `CultureInfo.CurrentUICulture` on every render (the culture `UseRequestLocalization` sets), and
  `loc.TextLocalizer = t => localizer[t]` translates what you wrote yourself: column headers, title,
  subtitle, the CSV header row, the empty message (`WithEmptyMessage`), row action labels (`Link` and
  `Event`), the actions header when you set it with `Header(...)` (the built-in one still comes from
  the `actions.header` key), predefined view names (`AddView`) and `WithNavLinks` labels. The
  document's `lang` follows the same culture.
- It runs on **every render**, so you can configure resource keys
  (`.WithEmptyMessage("Grid.Empty")`, `a.Link("Grid.Open", …)`) and they come out in the request's
  culture. A `TextLocalizer` that returns its input unchanged produces exactly the same HTML as
  having none.

---

## 🗂️ Column grouping (nested)

![Orders grid over EF Core, grouped by country with United States expanded](docs/images/orders-grouped.png)

`groupby=field1,field2,…` (up to 3 levels) + `expand=` to open groups. **Groups are paged** (not rows); expanding a group reveals its sub-groups or rows (DevEx style — each level expands separately). State lives in the URL → deep links with groups open.

```
GET /netgrid/:id/rows?groupby=department,city&expand=department=Design|city=Lima
```

- **Group panel** above the table: drag a column header onto the panel to group by it; drag a chip onto
  another to reorder the levels; each chip's ✕ removes that level. `.WithGroupPanel(false)` removes it and
  leaves plain chips.
- The toolbar's "Group by..." picker stays as the keyboard path.
- Group headers with chevron, row counts and per-level indentation; null values → a "(Blanks)" bucket.
- A group header reads like the cells it groups: it shows the column's `.Format(...)` of the value (an enum
  as its display name, an amount or a date formatted), while the raw value keeps travelling in `expand=`.
  Without a format, or when the format yields nothing, the raw value is shown.
- Group order follows the grouped column's sort; remaining sorts order rows inside each group.
- Engines: in-memory and JSON group in memory; **EF Core** groups in SQL: one `GROUP BY` with a count per
  level, ordered and paged in the database, and rows only for the expanded groups. It never loads the whole
  filtered set: grouping millions of rows costs one aggregate scan, not loading them. A group column without
  an expression selector falls back to in-memory grouping.
- An expanded group renders up to `.WithMaxGroupRows(n)` rows (500 by default); the header keeps the full
  count and a note says how many are shown.

## ➕ Aggregates (SUM · AVG · MIN · MAX)

Each numeric column declares its functions and the grid decides which rows show them. They are computed
over **the whole filtered set** (every page), not just the visible page.

```csharp
.WithAggregateRows(GridAggregateRows.Footer | GridAggregateRows.GroupHeader | GridAggregateRows.GroupFooter)
.AddColumn(p => p.Price, c => c
    .Format(v => v.ToString("C2", usd))
    .Aggregate(GridAggregate.Avg | GridAggregate.Min | GridAggregate.Max))
.AddColumn(p => p.Stock, c => c.Aggregate(GridAggregate.Sum | GridAggregate.Avg))
```

| `GridAggregateRows` | Where |
|---|---|
| `Header` | "Total" row right below the column headers |
| `Footer` | "Total" row after the last row |
| `GroupHeader` | Inside each group's row, next to its name and count (visible while collapsed) |
| `GroupFooter` | "Subtotal …" row closing each expanded group |

- Default: `Footer | GroupHeader`. `GridAggregateRows.None` turns them off; `All` shows every one.
- Values line up under their column; the leading columns without aggregates merge into the label cell.
- **Formatting:** reuses the column's `.Format(...)` (`$1,234.50`). `AVG` over integers shows up to 2 decimals.
  `.AggregateFormat((fn, value) => ...)` replaces it.
- **Nulls:** skipped, as in SQL (`AVG` divides by the non-null values). An empty set shows no totals.
- **Engines:** in-memory and JSON compute in memory; **EF Core** and **Npgsql** push the totals down to a
  single `SELECT SUM(…), AVG(…), MIN(…), MAX(…)`. Group subtotals are computed while the group tree is built.
- Numeric columns only: `.Aggregate(...)` on any other type fails when the grid is configured. EF Core needs
  the expression selector for the column. `Count` is the exception: any column takes it.
- **`GridAggregate.Count`** is the number of rows of the filtered set (`COUNT(*)`, not the column's non-null
  values): `c.Aggregate(GridAggregate.Count)` on the column you want it under, alone or with the others
  (`Sum | Count`). It is shown as an integer with thousands separators; `.AggregateFormat(...)` changes that.
  EF Core and Npgsql compute it in the same `SELECT` as the rest. A source of your own returns it in
  `GridAggregateValues.Count`.
- **With keyset paging** the totals are those of the whole filtered set, on any page: see
  [Keyset paging](#-keyset-paging-large-tables).
- Localized labels: `agg.sum`, `agg.avg`, `agg.min`, `agg.max`, `agg.count`, `agg.total`, `agg.subtotal`.

## ⌨️ Keyboard & accessibility

The table body is **a single Tab stop** (roving tabindex): row links, checkboxes and chevrons leave the Tab
order and are activated from their cell.

| Key | Action |
|---|---|
| `←` `→` `↑` `↓` | Move between cells (colspan-aware, breakpoint-hidden columns skipped) |
| `Home` / `End` | First / last cell of the row |
| `Ctrl+Home` / `Ctrl+End` | First / last cell of the page |
| `PageUp` / `PageDown` | Previous / next page, keeping the column |
| `Alt+←` / `Alt+→` on a header | Narrows / widens the column by 16 px |
| `Enter` | Activates the cell's control (link, checkbox); on a group row, expands or collapses it; on a clickable row, opens its link; on a row with a detail, shows or hides it; with several controls, steps into the cell |
| `Space` | Selects the row; on a group row, expands or collapses it |
| `↑` on the first row | Moves up to that column's sort button; `Enter` sorts, `Shift+Enter` adds to the multi-sort |
| `↓` on a header | Moves down to the first row, same column |

- When new rows arrive (sort, page, group) focus returns to the same row and column.
- `aria-sort` on every sortable header: `ascending` / `descending` on the primary sort, `other` on the
  secondary ones of a multi-sort, `none` elsewhere. The ▲▼ arrow is `aria-hidden`.
- The table keeps its native semantics (no `role="grid"`): screen readers keep their own table navigation,
  and the header buttons (sort, filter, pin) stay reachable with `Tab`.

## 🔖 Saved views

A view is the grid state with a name: sort, filters, search, grouping, column order, hidden columns and page
size (the same state the URL already carries). The toolbar's views button has three sections:

- **Default view**: back to the grid as configured.
- **Predefined**: defined on the server, everyone sees them.
- **My views**: each user saves the current view under a name (field at the bottom of the menu); they live in
  their browser (`localStorage`), a repeated name replaces the old one, and ✕ deletes them.

```csharp
.AddView("Delivered, biggest first", "filter=status:equals:delivered&sort=total:desc")
.AddView("Pending by country", "filter=status:equals:pending&groupby=country")
.WithSavedViews(false)   // removes "My views"; predefined ones stay
```

- Applying a view resets all state first, so nothing from the previous one leaks in (a filter, a hidden column).
- The active view gets a ✓ and the button is highlighted. Page and page size do not decide which view is active.
- Predefined views are **validated when the grid is built**: names (1-60 characters, unique), allowed parameters
  (`sort · filter · q · groupby · expand · cols · hide · pageSize`) and every field being a column. A mistake
  throws `GridConfigurationException` at startup instead of silently showing something else.
- Widths and pins stay per browser, not per view.

## 📜 Virtual scroll

For long lists, instead of the pager: a fixed-height scroll area where rows arrive from the server in blocks as
you scroll down, and only the blocks near the viewport stay in the DOM.

```csharp
.WithVirtualScroll(blockSize: 100, height: "70vh")
```

- Each block is a page of the usual endpoint (`/rows?page=N&pageSize=blockSize`), so it works the same with
  in-memory, JSON, EF Core and Npgsql. The page size becomes the block size.
- The DOM keeps the visible block and one on each side; the rest are spacer rows with each block's measured
  height (estimated until measured), so the scrollbar reflects the total. Far blocks are dropped from memory too.
- The header stays on top. Top totals only open the first block and bottom totals only close the last one.
- Changing sort, filters or search goes back to the top and cancels blocks in flight.
- Keyboard: arrows cross blocks; `PageUp`/`PageDown` move one screen and `Ctrl+Home`/`Ctrl+End` go to the
  first/last row of the whole set, loading what is needed.
- Grouped views page again (expandable groups have no uniform heights).
- The container has `overflow-anchor: none`: without it Chrome "fixes" the scroll when blocks change and jumps to the end.

---

## 🚫 What does not combine

| Combination | What happens | What to do |
|---|---|---|
| Keyset paging with grouping | `groupby` is ignored and the selector is not shown: a group is a count over the whole table | A grid with numbered pages for the grouped views |
| Keyset paging with virtual scroll | A build-time error | One or the other |
| A grid inside the detail **row** of another grid (`WithRowDetail(url)`) | Not supported: several rows open at once would give several grids with the same `id` | [Master-detail](#master-detail-the-detail-in-a-panel-of-your-page): `WithRowDetail(url, target)` |
| Several details open at once in a master's panel | The panel shows one detail: activating another row replaces it | The detail in the row (`WithRowDetail(url)`) to compare several, with HTML of your own |
| `Sum`, `Avg`, `Min` or `Max` on a non-numeric column | An error when the grid is configured | `Count` does work on any column |

---

## 📚 Configuration reference

### `GridOptionsBuilder<T>`

| Method | Default | Description |
|---|---|---|
| `.WithId(id)` | — | **Required.** `^[A-Za-z][A-Za-z0-9_-]{0,63}$` |
| `.WithTitle / .WithSubtitle` | `"Data grid"` | Shell header |
| `.WithDefaultPageSize(n)` | `25` | Clamped to `[1, MaxPageSize]` |
| `.WithMaxPageSize(n)` | `500` | Hard server ceiling |
| `.WithMaxGroupRows(n)` | `500` | Rows an expanded group renders |
| `.WithPageSizeChoices([...])` | `[10,25,50,100]` | Sorted and deduplicated |
| `.WithDebounce(ms)` | `300` | Global search |
| `.WithTheme(name)` | `"grid"` | Compiles to `netopengrid-{name}.css` |
| `.WithBrandColor(color)` | global `BrandColor` | This grid's brand colour (600 step); [see Themes](#-themes-tailwind-v4) |
| `.WithStylesheet(url)` | — | Extra stylesheet after the theme and the global ones; relative or `http(s)`; repeatable |
| `.WithMinHeight(css)` | `"64rem"` | ≈25 rows; prevents collapse while filtering. `""` disables it |
| `.WithEmptyMessage(msg)` | `"No records found."` | Centered empty state |
| `.WithMaxExportRows(n)` | `100000` | Export cap (CSV and xlsx); above it the endpoint returns `422` |
| `.WithExportGuard(q => reason)` | — | Refuses an export (`422` with the reason); the grid shows it without leaving the page (1.12) |
| `.WithKeysetPaging(k => ...)` | off | [Keyset paging](#-keyset-paging-large-tables): `.Ascending(expr)` · `.Descending(expr)` (end in a unique key) · `.WithCountCap(n)` · `.NullsSortAs(GridKeysetNulls)` |
| `.WithContextParameters(names)` | `[]` | [Context parameters](#-context-parameters-and-mounting-under-a-route) the grid takes from the route; they reach the source in `GridQuery.Context` |
| `.WithFilterValuesLimit(n)` | `200` | Values a filter list shows (with EF Core the rest are found by searching on the server) |
| `.WithFilterValuesScanLimit(rows)` | — | The value list only looks at the first `rows` filtered rows, without counts |
| `.WithTimeZone(zone)` | UTC | Zone in which the date-only ends of a range on a date-and-time column are read |
| `.AddView(name, query)` | — | Predefined view (validated at build) |
| `.WithSavedViews(bool)` | `true` | Users save their own views |
| `.WithExportFormats(formats)` | `Csv \| Xlsx` | Formats offered by the export button and endpoint |
| `.WithColumnResize(bool)` | `true` | Column resize handles |
| `.WithColumnChooser(bool)` | `true` | Show/hide columns menu |
| `.WithSearch(bool)` | `true` | Global search box; without it, `q` is ignored |
| `.WithThemeToggle(bool)` | `true` | Light/dark button; turn it off when the host page owns the theme (the grid follows its `.dark`) |
| `.WithHeadingLevel(n)` | `1` | Heading level of the title (1–6); `2` when the host page already has its `<h1>` |
| `.WithVirtualScroll(blockSize, height)` | off | Block-based virtual scroll instead of the pager |
| `.WithGroupPanel(bool)` | `true` | Panel to group by dragging headers |
| `.WithAggregateRows(rows)` | `Footer \| GroupHeader` | Rows that show the aggregates |
| `.EnableRowSelection(keyFn)` | off | Floating bar + export; `keyFn` must be stable and unique |
| `.WithSelectionScope(scope)` | `All` | `All`: the selection survives paging, sorting and filtering · `Page`: visible rows only |
| `.RowSelectionWhen(fn)` | everyone | Requests that may select rows; the others see the grid without selection |
| `.WithSelectionExport(bool)` | `true` | "Export CSV" in the selection bar (its `POST …/export` is served by the application) |
| `.RowSelectable(fn)` | all | Rows that can be selected; the others get a disabled checkbox |
| `.AddBulkAction(name, a => ...)` | — | Button in the selection bar: `.Label` · `.Icon` · `.Tone` · `.Confirm` · `.When` |
| `.WithRowKey(keyFn)` | — | Row key without turning selection on (used by `Event` actions) |
| `.WithRowLink(hrefFn, target?)` | — | The whole row is clickable |
| `.WithRowEvent(name)` | — | Clicking the row raises `netgrid:action` (excludes `WithRowLink`) |
| `.WithRowDetail(urlFn)` | — | Expandable per-row detail, loaded on demand from `urlFn(row)` |
| `.WithRowDetail(urlFn, target)` | — | [Master-detail](#master-detail-the-detail-in-a-panel-of-your-page): the detail of the active row goes to the element of your page that `target` selects (`"#panel"`) |
| `.WithUrlState(GridUrlState)` | `Root` | Which part of the URL is the grid's: `Root` · `Prefixed("orders")` · `None` ([several grids](#-several-grids-in-one-page)). Per render: `values.WithUrlState(...)` |
| `.WithDeferredLoad()` | off | [Deferred load](#-deferred-load): no query at render time; the rows are requested when the grid is seen. Per render: `values.WithDeferredLoad()` |
| `.WithRowActions(a => ...)` | — | Actions column: `.Link(...)`, `.Event(...)`, `.Header(...)` |
| `.WithNavLinks(...)` | `[]` | Shell navigation |

### `GridColumnBuilder<T, TKey>`

| Method | Default | Description |
|---|---|---|
| `.Header(text)` | humanized name | `birthDate` → "Birth date" |
| `.Selector(Func)` / `.Selector(Expression)` | — | The expression is compiled **once** here (and kept for EF push-down) |
| `.Format(Func<TKey,string?>)` | `DefaultValueFormatter` | Invariant culture, no boxing |
| `.RawCellHtml(Func<T,string?>)` | — | ⚠️ Trusted HTML (badges); everything else is always encoded |
| `.Sortable / .Filterable / .Searchable` | `true/true/auto` | `auto`: search only on text columns |
| `.AllowedOps(FilterOpSet)` | `All` | **Intersected** with what the type supports |
| `.Comparer / .Parser / .SearchMatch` | built-ins | Reflection-free overrides |
| `.Align / .WidthCss / .Visible` | `Start/–/true` | Presentation. A hidden column can still be filtered and names its chip |
| `.FilterValueLabels(async (ctx, ct) => …)` | — | `raw → text` labels for the values of the active filters (chips) and for the checklist's value list; one call per column and request |
| `.Pinned() / .PinnedRight()` | — | Pins the column to the left / right edge |
| `.DataType(...)` | inferred | `Text · Numeric · Date · Boolean · Enum · Unknown` |
| `.ExcelFormat(numFmt)` | General | The column's number format in xlsx exports |
| `.ExportFormat(Func<TKey,string?>)` | the column's `Format` | The column's text in CSV and xlsx when it must differ from the screen (masking) |
| `.WithRangeFilter()` | off | Adds `between` (inclusive range) to a numeric or date column |
| `.FilterEditor(GridFilterEditor)` | `Auto` | `Operators`: operator + value on a text column · `ValueList`: checklist |
| `.Aggregate(GridAggregate)` | `None` | `Sum \| Avg \| Min \| Max`; numeric columns only |
| `.AggregateFormat(Func<GridAggregate,decimal,string?>)` | the column's `Format` | Custom display for the aggregates |

### Assets (served by the component, embedded in the assembly)

| Option | Default | Description |
|---|---|---|
| `o.AssetPrefix` | `/_netgrid` | Prefix for `netopengrid.js` + `vendor/*` + `css/netopengrid-{theme}.css` |
| `o.CssPath` | `null` | When set, serves **your** theme css from that path instead of the embedded theme |
| `o.CssFilePrefix` | `netopengrid-` | Naming for your own css; applies only when `CssPath` is set |
| `o.BrandColor` | `null` | Brand colour (600 step) every theme derives its `brand-*` scale from; `null` = the theme's palette |
| `o.ExtraStylesheets` | `[]` | Stylesheets linked **after** the theme in every grid document; relative or `http(s)` |

Caching: `Cache-Control: immutable` + `?v={sha256-12}` — zero copying into `wwwroot` with the default embedded theme.

---

## 🎛️ Column types & operators

Popover operators are **intersected** while building the options:
`what you ask for ∩ type preset ∩ actual strategy capability`. The UI can never
request an operator the engine cannot execute.

| Type (TKey) | Preset | Operators |
|---|---|---|
| `string` | Text | `equals` · `not-equals` · `contains` · `starts-with` · `ends-with` · `is-empty` · `is-not-empty` |
| numerics, `DateOnly`, `DateTime`, `DateTimeOffset` | Numeric | `equals` · `not-equals` · `gt` · `gte` · `lt` · `lte` · `between` (with `.WithRangeFilter()`) |
| `enum` | Equality | `equals` · `not-equals` |
| `bool` | Equality | `equals` · `not-equals` |
| others (classes) | Equality | `equals` · `not-equals` (textual comparison) |

Compact symbols accepted in the query: `=` `!=` `>` `>=` `<` `<=` `~` (contains).

---

## 📡 Client ↔ server contract

| Param | Example | Notes |
|---|---|---|
| `page` | `2` | 1-based |
| `pageSize` | `25` | clamped to `MaxPageSize` |
| `sort` | `salary:desc` (repeatable) | shift-click = stable multi-sort |
| `filter` | `city:contains:li` · `amount:>=100` · `status:is-empty` | per-column whitelist |
| `q` | `nico` | global search (OR across `Searchable` columns) |
| `groupby` | `department,city` | nested grouping (max 3 levels); groups are paged |
| `expand` | `department=Design\|city=Lima` | expanded group paths (URL-encoded values) |
| `cols` | `email,fullName` | column order (drag & drop; validated, missing ones appended) |
| `format` | `xlsx` | `/export` only: `csv` (default) or `xlsx` |
| `hide` | `email,city` | hidden columns (columns menu; validated, never hides them all) |
| `cursor` | `eyJkIjoibiIs…` | keyset grids only: the opaque position the previous page returned; invalid = first page |
| `search` | `bo` | `/values` only: filters the value list on the server (100 characters at most). Looks in the label when the value has one |
| `<prefix>.<param>` | `orders.sort=total:desc` | page URL only: the same parameters for a grid with `GridUrlState.Prefixed` ([several grids](#-several-grids-in-one-page)). They reach `/rows`, `/values` and `/export` without the prefix |
| `detail` | `/countries/Peru/orders` | page URL only, for a [master](#master-detail-the-detail-in-a-panel-of-your-page) grid: the active row. It never travels to the grid's endpoints |

**Response** (`<tbody>` fragment + headers):

| Header | Meaning |
|---|---|
| `X-Grid-Total` | Total after filtering (not paging) |
| `X-Grid-Page` / `X-Grid-Page-Size` | Served page (normalized) |
| `X-Grid-Page-Count` | Total pages |
| `X-Grid-Paging: keyset` | The grid pages by keyset; the next four only come then |
| `X-Grid-Has-Prev` / `X-Grid-Has-Next` | `1` or `0`: there is a previous / next page |
| `X-Grid-Prev-Cursor` / `X-Grid-Next-Cursor` | The cursor to ask for it (`cursor=`); absent when there is none |
| `X-Grid-Count` | `unknown` (nothing was counted: `X-Grid-Total` means nothing) · `exact` · `bounded` (with `X-Grid-Total-Capped: 1`, "more than N") |
| `X-Grid-Cursor-Rejected` | `1` when the cursor received was not valid and the first page was served |
| `X-Grid-Invalid-Filters` | Fields whose filter matches nothing because its value does not fit the column (JSON array); only when there are any |
| `X-Grid-Filter-Labels` | Labels of the filtered values, ASCII JSON `{ field: { raw: label } }`; only when there are any. `labels=0` in the query skips them |
| `Cache-Control: no-store` | Always fresh |

**State block** (the `<template data-netgrid-state>` of the shell and of the fragment).
Three new keys, written only when they apply: a grid on `Root`, without deferred load and that is not a detail
writes the same block as in 1.7.1.

| Key | Value | Meaning |
|---|---|---|
| `url` | `"none"` · `{ "prefix": "orders" }` | The grid's URL mode; absent = `Root` |
| `deferred` | `true` | The server painted no rows: the client asks for them when the grid is seen |
| `detached` | `true` | The grid was rendered without the page's URL (it is the detail of a row): on start it applies what the URL has for it |

🔗 **Free deep links**: state lives in the URL — share
`?sort=salary:desc&filter=department:equals:design` and the grid opens exactly like that
(the shell server-renders that view and Alpine seeds it).

---

## 🧊 JSON mode

Same pipeline, `JsonElement` rows. No reflection: "selectors" are property names.

```csharp
var options = new JsonGridOptionsBuilder()
    .WithId("orders")
    .AddColumn("customer", c => c.Searchable())
    .AddColumn("amount", c => c.AllowedOps(FilterOpSet.Numeric))
    .Build();

services.AddNetOpenGrid().AddGrid(options, (_, o) => new JsonGridDataSource(o, json));
// also: new JsonGridDataSource(o, streamLoader) · JsonGridDataSource.FromFileAsync(...)
```

Missing properties behave like `null` (sorts lowest, `is-empty` ✓).

---

## 🎨 Themes (Tailwind v4)

```bash
./tools/build-themes.sh              # compiles themes/*.css → Infrastructure/Assets/css
./tools/build-themes.sh --strict     # fails if the tailwindcss CLI is not on PATH
```

- The output is compiled **into the assembly** as an `EmbeddedResource` and served by
  `MapNetOpenGrid` at `{AssetPrefix}/css/netopengrid-{theme}.css`. Apps consuming the
  package need neither `wwwroot` nor Tailwind. `tools/pack.sh` always passes `--strict`,
  so a package without compiled CSS can never ship.
- Themes use `@source "../src"`: **Tailwind scans the renderer's C#** and detects the classes the
  server emits — no dead CSS, no manual safelist.
- `@custom-variant dark (&:where(.dark, .dark *))` + toggle persisted in `localStorage`
  (inline anti-FOUC script in the shell).
- Create your own by copying `themes/grid.css` and tweaking `@theme { --color-brand-*: … }`. To only
  change the colour you do not need to: `--ng-brand` is enough (below).

### Matching your app's visual identity

No copying or patching the compiled theme: one colour and, if needed, a small stylesheet that
loads **after** the theme.

```csharp
builder.Services.AddNetOpenGrid(assets =>
{
    assets.BrandColor = "#0d9488";                          // your app's brand-600
    assets.ExtraStylesheets.Add("/css/grid-overrides.css"); // after the theme: your rules win
})
.AddGrid<Trunk>("trunks", o => o
    .WithBrandColor("oklch(0.600 0.118 185)")               // per grid: beats the global one
    .WithStylesheet("/css/trunks-grid.css")                 // per grid: after the global ones
    /* ...columns... */, (_, opts) => /* ... */);
```

- **One value.** `--ng-brand` is the 600 step (primary button, links, focus rings). Every theme
  derives the other steps (`--color-brand-50…900`, the ones utilities read) with
  `color-mix(in oklch, …)` towards white or black, so light and dark mode keep working. Without
  `BrandColor` the theme keeps **its exact palette**, not an approximation. Plain CSS works too:
  `:root { --ng-brand: #0d9488; }`, and a single step can be tuned with `--ng-brand-700: …`.
- `BrandColor` / `WithBrandColor` accept `#rgb`, `#rrggbb`, `#rrggbbaa`, a named colour (`teal`) or
  one non-nested colour function (`rgb()`, `hsl()`, `hwb()`, `lab()`, `lch()`, `oklab()`, `oklch()`,
  `color()`). Anything else — `;`, braces, `<`, quotes, `url(`, `var()` — throws
  `GridConfigurationException` at configuration time: the value goes inside a `<style>`.
- Order in the grid document's `<head>`: the theme `<link>`, `<style>:root{--ng-brand:…}</style>`, the
  global `ExtraStylesheets`, then the grid's `WithStylesheet` ones. The same applies when the grid
  lives in an iframe (`/netgrid/{id}?embed=1`), which is its own document. `GridAssetTags.Head`
  carries the colour and the global stylesheets for a host page with embedded grids.
- Extra stylesheets are relative or `http(s)` URLs (the row-link rules, minus `mailto:` and `tel:`);
  anything else throws when added.

**Semantic badges.** Tailwind only keeps the classes the renderer emits, so a `RawCellHtml` cell
cannot rely on `bg-teal-100`. These classes are the contract, in **every** theme and with their
dark variant:

| Class | For |
|---|---|
| `badge` | the base (shape and size; each theme defines it) |
| `badge-success` | active, OK |
| `badge-warning` | pending, needs attention |
| `badge-danger` | failed, suspended |
| `badge-info` | informational |
| `badge-neutral` | disabled, inactive |
| `badge-brand` | in the brand colour (follows `--ng-brand`) |

```csharp
.AddColumn("status", t => t.Status, c => c.RawCellHtml(t => t.Status switch
{
    TrunkStatus.Active    => "<span class=\"badge badge-success\">Active</span>",
    TrunkStatus.Suspended => "<span class=\"badge badge-warning\">Suspended</span>",
    TrunkStatus.Failed    => "<span class=\"badge badge-danger\">Failed</span>",
    _                     => "<span class=\"badge badge-neutral\">Disabled</span>",
}))
```

The previous names remain as aliases: `badge-delivered` = success, `badge-pending` = warning,
`badge-cancelled` = danger, `badge-shipped` = info, `badge-muted` = neutral.

### Inside the host app's Tailwind (and strict CSP)

An app with its own Tailwind 4 and a single stylesheet can import the compiled theme instead of serving it
separately. Copy two files into its project: the theme (the bytes of `EmbeddedGridAssets.Themes["grid"]`) and its
utility list (`EmbeddedGridAssets.ThemeUtilities["grid"]`, since 1.9.1), both from the same package version:

```css
@layer theme, base, components, utilities;
@import "tailwindcss/theme.css" layer(theme);
@import "tailwindcss/preflight.css" layer(base);
@import "./netopengrid-grid.css";                 /* between the app's base and utilities */
@import "tailwindcss/utilities.css" layer(utilities);
@source "./netopengrid-grid.txt";                 /* the grid's utilities, emitted in the app's order */
@source not "./path/to/netopengrid.js";           /* its classes already ship in the theme */
```

- With a single `@import "tailwindcss"` the app's utilities land **before** the grid's and, for
  instance, a grid `.hidden` beats an app `lg:flex`. Split like this, the app comes later in every
  layer and wins.
- **The utility list is not optional** if the app uses Tailwind itself. A utility both use (`bg-neutral-50`,
  `border-neutral-200`, `text-neutral-600`…) is emitted again by the app's build, after the theme, in the same
  layer and with the same specificity, so it beats the grid's `dark:` variant of it: the grid's header and borders
  stay light in dark mode. Sourcing the list makes the app's build emit every grid utility, sorted with its own
  (base, then variants). Copy it again with the theme on every upgrade.
- The theme's component classes (`.btn-ghost`, `.badge`, `.chip`…) only apply inside a grid
  (`[data-netgrid]` on its root): the app's classes with the same names are untouched.
- Dark mode is `.dark` on `<html>`: if the app uses another mechanism, mirror it and turn the grid's
  button off with `.WithThemeToggle(false)`.
- With htmx and `allowScriptTags: false` (what a strict CSP asks for) htmx drops `<script>` from
  swapped content, so the grid's state travels in `<template data-netgrid-state>` (since 1.6.2) and
  the grid works when it arrives through `hx-boost`.

---

## 🏎️ Performance

| Decision | Why |
|---|---|
| Precompiled delegates per column | Zero reflection/`Compile` on the hot path |
| Closed-parser table (`int`, `decimal`, `DateOnly`, `Guid`…) | No `MakeGenericType`, no `Activator` |
| Stable multi-sort with decorated index array | 1 allocation, deterministic ties, no LINQ chains |
| Renderer: pooled `StringBuilder` + direct `HtmlEncoder` | Zero intermediate strings per cell |
| Fragment = `<tbody>` only | The smallest possible payload per interaction |
| `ValueTask` only at the data boundary | Async where it matters, CPU-bound work sync by design |
| Embedded assets with `?v=hash` | 1 request, immutable cache, no build steps |
| EF: literals parsed once, embedded as constants | SQL push-down with the same pipeline rules |

---

## 🗂️ Project layout

```
NetOpenGrid.slnx
├─ src/
│  ├─ NetOpenGrid.Domain/              💎 pure model (queries, columns, strategies, contracts)
│  ├─ NetOpenGrid.Application/         ⚙️ builders, parser, pipeline, engine, JSON mode
│  ├─ NetOpenGrid.Infrastructure/      🛠️ keyed-DI runtime, renderer, endpoints, embedded assets
│  ├─ NetOpenGrid.Persistence.EFCore/  🗄️ EFCoreGridDataSource<T> (SQL push-down)
│  └─ NetOpenGrid.Host/                🖥️ demo (employees <T> + orders JSON + CSV export)
├─ samples/NetOpenGrid.Example/        📦 Razor Pages app embedding 3 grids (in-memory, EF Core, JSON)
├─ themes/                             🎨 Tailwind v4 sources (grid, midnight)
├─ tests/                              ✅ Domain · Application · EFCore · Integration
├─ tools/                              🔧 build-themes.sh/.cmd · fetch-vendor.sh · check-js.sh
```

---

## ✅ Testing

```bash
dotnet test
```

**1044 tests**: Domain (20) · Application (261) · Integration (497) · EFCore (220) · Npgsql (46).

Three of the EFCore ones exercise the keyset pager against a real PostgreSQL and only run when given one (they
create and drop the table `nog_test_calls`); without the variable they are skipped:

```bash
NOG_TEST_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=…;Database=…" dotnet test
```

- **Domain**: paging, operators (incl. `In`), results.
- **Application**: builders (validation, pin), parser (whitelist/clamps/symbols/JSON `in`), pipeline
  (filter+sort+slice, stability, nulls-first), per-type strategies, `GridGrouper` (nested/expand/
  group-paging/blank bucket), full JSON mode.
- **EFCore**: SQL translation on in-memory SQLite (per-type filters incl. `In`, OR search, sort, paging,
  `GROUP BY` value-counts, grouping) and **result parity** against the in-memory pipeline.
- **Integration**: real HTTP over `WebApplicationFactory` — sorting, filters (operator + `in`), search,
  rendered grouping, meta headers, deep-links (shell + `cols`), 404s, CSV export, i18n (ES shell),
  embedded assets and JS-runtime health (anti-regression). The client tests (`Client*Tests`) run the shipped
  `netopengrid.js` inside a JavaScript engine (Jint) against the test server: which requests it sends, how it
  rewrites the URL and which events it raises. The DOM, Alpine and htmx are stand-ins.

---

## 🗺️ Roadmap

### ✅ Done

- [x] `EFCoreGridDataSource<T>`: filter/sort push-down to SQL reusing the same strategies
- [x] `NpgsqlGridDataSource<T>`: PostgreSQL push-down via `GridSqlMap` / `GridSqlBuilder`
  - [x] `GridSqlMap.CountCap`: capped count (`TotalCountIsCapped`, pager "more than N"); `GridSqlMap.SearchPredicateSql`: custom search predicate using `@q`, replacing the OR over `Searchable` columns. Virtual-scroll grids never use the cap (exact count). (1.4.0)
  - [x] Per-call scope (`NpgsqlGridScope`, one transaction for row-level security) and keyset paging with `GridSqlMap.KeyColumns`. (1.9.0)
  - [x] One database per tenant (`NpgsqlGridDatabase`). (1.15.0)
  - [x] Row selection for some users only (`RowSelectionWhen`) and a bar without its export (`WithSelectionExport`). (1.16.0)
  - [x] A toolbar without the search box (`WithSearch(false)`). (1.17.0)
- [x] Excel-style filters with per-value counts
- [x] Pinned and reorderable columns
- [x] Client label i18n
- [x] Column grouping (nested up to 3 levels, URL-driven expand/collapse)
- [x] Generic server-side export (CSV) as part of the component

### 🐞 Fixes & hardening

- [x] CSV export: neutralize formula injection (cells starting with `=` `+` `-` `@` tab/CR)
- [x] CSV export: UTF-8 BOM so Excel opens accented characters correctly
- [x] CSV export: stream to `Response.Body` + configurable row cap (`MaxExportRows`)
- [x] Client: each grid cancels its own in-flight request (`AbortController`); several grids on one page no longer clobber each other
- [x] Client: dragging columns did not reorder anything, and with a saved order the header did not follow the rows
- [x] Client: the pin button saved the state but did not stick the cells until the next rows reload
- [x] Dark theme: a pinned column's header was translucent and the columns underneath showed through
- [ ] Client: browser history (`pushState` + `popstate`) so "back" restores the view
- [x] A11y: `aria-sort` on sortable headers
- [x] A11y: keyboard navigation across cells and pages

### ✨ Features

- [x] Per-column aggregates (`SUM` · `AVG` · `MIN` · `MAX`), pushed down to SQL
  - [x] In the table header and the table footer
  - [x] In every group: group header and group footer
- [x] Column resizing (widths persisted in `localStorage`)
- [x] Show/hide columns menu
- [x] Row actions and clickable rows (`WithRowLink` · `WithRowActions`)
- [x] Streaming Excel (xlsx) export
- [x] Saved views (named URL state): predefined + per user
- [x] Drag columns into the group panel (and reorder levels by dragging chips)
- [x] Right-side pinning (columns and the actions column)
- [x] Row virtualization (block-based virtual scroll)
- [x] Visual identity without touching the theme: `BrandColor` / `WithBrandColor` (`--ng-brand`), extra stylesheets (`ExtraStylesheets` / `WithStylesheet`) and semantic badges in every theme (1.2.3)
- [x] i18n of grid texts: empty message, row actions, actions header, predefined views and nav links go through `TextLocalizer` (1.2.3)
- [x] Borderless group panel: a faint band at rest and the brand ring only while a column is dragged over it (1.2.5)
- [x] Rows that raise an event instead of navigating: `WithRowEvent` (1.2.6)
- [x] Expandable row detail, loaded on demand and cached: `WithRowDetail` + `ng-detail-*` blocks in the themes (1.2.7)
- [x] Bulk actions on the selection: `AddBulkAction` · `RowSelectable`, events `netgrid:bulk-action` and `netgrid:selection`, messages `netgrid:clear-selection` · `netgrid:busy` · `netgrid:refresh`. `WithSelectionScope(Page)` limits the selection to the visible rows (1.4.3)
- [x] Readable filter chips: header of hidden filter-only columns (`__NETGRID__.filterHeaders`) and value labels resolved on the server (`FilterValueLabels`, `IGridRuntime.ResolveFilterLabelsAsync`, `X-Grid-Filter-Labels` header) (1.5.0)
- [x] A filter whose value does not fit the column returns no rows in every engine (Npgsql used to fail) and its chip is marked as invalid (1.5.0)
- [x] Keyset paging in `EFCoreGridDataSource` (`WithKeysetPaging`): no `OFFSET`, no `COUNT`, a validated opaque cursor, an optional bounded count (1.7.0)
- [x] Mounting under a route group with parameters and per-grid context parameters (`WithContextParameters`, `EFCoreGridDataSource<T>.ForRequest`), several mounts at once (1.7.0)
- [x] Range filter (`WithRangeFilter`), `ILIKE` on PostgreSQL (`UseILike`), a bounded value list with server-side search, a per-column filter editor (`FilterEditor`), a format of its own for exports (`ExportFormat`) and the EF Core export as a single streamed query (1.7.0)
- [x] Value list with a value and a label of its own (`GridValueCount.Label`, `FilterValueLabels` in the checklist too, search by label) and the `netgrid:state` event on every change of state (1.7.1)
- [x] Several grids per page with a state of their own in the URL (`WithUrlState`: `Root` · `Prefixed` · `None`), master-detail in a panel (`WithRowDetail(url, target)`, `netgrid:detail`), deferred load (`WithDeferredLoad`, `netgrid:activate`), totals with keyset paging and `GridAggregate.Count` (1.8.0)

### 🧪 Quality

- [ ] End-to-end tests for the JS client with Playwright over `samples/NetOpenGrid.Example`
- [ ] BenchmarkDotNet benchmarks (hot path, rendering, in-memory pipeline)
- [ ] `NpgsqlGridDataSource` tests against real PostgreSQL (Testcontainers)

---

## 📄 License

[MIT](LICENSE) — use, modify and distribute freely; attribution lives in the file.

---

<div align="center">

**NetOpenGrid** — *server-first grids for .NET 10*

`dotnet run --project samples/NetOpenGrid.Example` → `http://localhost:5188`

[![Docs: ES](https://img.shields.io/badge/docs-ES-9CA3AF?style=flat-square)](README.md)
[![Docs: EN](https://img.shields.io/badge/docs-EN-4F46E5?style=flat-square)](README.en.md)

</div>

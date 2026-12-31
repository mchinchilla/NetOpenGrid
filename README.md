<div align="center">

[![Docs: ES](https://img.shields.io/badge/docs-ES-4F46E5?style=flat-square)](README.md)
[![Docs: EN](https://img.shields.io/badge/docs-EN-9CA3AF?style=flat-square)](README.en.md)

# ⚡ NetOpenGrid

**El grid para .NET 10 que apuesta por otra arquitectura: HTML del servidor + delegados precompilados.**

Sin virtual DOM. Sin reflexión en el hot path. Sin compilar expresiones por request.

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

![NetOpenGrid incrustado en una página Razor: catálogo de productos con selección de filas y el filtro tipo Excel de Category abierto](docs/images/products-grid.png)

---

## 📖 Tabla de contenidos

- [Por qué existe](#-por-qué-existe)
- [✨ Features](#-features)
- [Stack](#-stack)
- [Arquitectura](#-arquitectura)
- [Instalación](#-instalación)
- [Quickstart](#-quickstart)
- [Grid en una vista Razor](#-grid-en-una-vista-razor)
- [Workflows](#-workflows)
- [EF Core (push-down a SQL)](#-ef-core-push-down-a-sql)
- [Paginación keyset (tablas grandes)](#-paginación-keyset-tablas-grandes)
- [Parámetros de contexto y montaje por ruta](#-parámetros-de-contexto-y-montaje-por-ruta)
- [Varios grids en una página](#-varios-grids-en-una-página)
- [Carga diferida](#-carga-diferida)
- [Filtros tipo Excel (conteo por valor)](#-filtros-tipo-excel-conteo-por-valor)
- [Chips de filtro: encabezados y etiquetas de valor](#️-chips-de-filtro-encabezados-de-columnas-solo-filtro-y-etiquetas-de-valor)
- [Columnas fijadas, reordenables, redimensionables y ocultables](#-columnas-fijadas-reordenables-redimensionables-y-ocultables)
- [Fila clicable y acciones por fila](#️-fila-clicable-y-acciones-por-fila)
- [Acciones masivas](#️-acciones-masivas)
- [Export server-side (CSV y Excel)](#-export-server-side-csv-y-excel)
- [i18n](#-i18n)
- [Agrupamiento por columna (anidado)](#-agrupamiento-por-columna-anidado)
- [Agregados (SUM · AVG · MIN · MAX)](#-agregados-sum--avg--min--max)
- [Teclado y accesibilidad](#️-teclado-y-accesibilidad)
- [Vistas guardadas](#-vistas-guardadas)
- [Scroll virtual](#-scroll-virtual)
- [Lo que no se combina](#-lo-que-no-se-combina)
- [Referencia de configuración](#-referencia-de-configuración)
- [Tipos de columna y operadores](#-tipos-de-columna-y-operadores)
- [Contrato cliente ↔ servidor](#-contrato-cliente--servidor)
- [Modo JSON](#-modo-json)
- [Temas (Tailwind v4)](#-temas-tailwind-v4)
- [Rendimiento](#-rendimiento)
- [Estructura del proyecto](#-estructura-del-proyecto)
- [Testing](#-testing)
- [Roadmap](#-roadmap)
- [Licencia](#-licencia)

---

## 🧭 Por qué existe

Las suites de grid comerciales tradicionales muestran miles de filas en el cliente y pagan el precio en
JS masivo y reflexión. **NetOpenGrid invierte el modelo**: el servidor renderiza solo el `<tbody>` de la
página actual y toda la inteligencia (filtro, orden, búsqueda, paginado) se ejecuta sobre
**delegados compilados una sola vez** al configurar el grid.

```mermaid
flowchart LR
    A["Grids comerciales tradicionales"] -->|"miles de filas al cliente"| B["JS pesado + reflexión"]
    C["NetOpenGrid"] -->|"solo la página actual (tbody)"| D["HTML + delegados precompilados"]
    B --> E["🐌 hidratación lenta"]
    D --> F["🚀 primer render = render final"]
```

> **Regla de oro del proyecto:** cero reflexión y cero `Expression.Compile` por request.
> Todo se compila al construir las opciones; el hot path solo invoca delegados.

---

---

## ✨ Features

| Categoría | Feature | Detalle |
|---|---|---|
| 📊 **Datos** | Fuentes plugables | `InMemoryGridDataSource<T>` · `JsonGridDataSource` (`JsonElement`) · `EFCoreGridDataSource<T>` (push-down SQL) |
| | Tipado sin reflexión | Selectores delegado o expresión; estrategias sort/filter/search compiladas 1 vez al arrancar |
| 🔍 **Filtros** | Por operador | 11 operadores con whitelist por tipo de columna (texto/num/fecha/enum/bool) |
| | Estilo Excel | Checklist de valores distintos **con conteos** (contexto Excel: ignora el filtro propio) |
| | Chips legibles | Columnas ocultas solo-filtro con su encabezado; `FilterValueLabels` muestra un id como su nombre, en el chip y en la lista de valores |
| | Eventos para la página | `netgrid:state` avisa cada cambio de filtros, búsqueda, orden o página con la query del grid |
| | Búsqueda global | `q` con debounce, OR sobre columnas `Searchable` |
| ↕️ **Orden** | Multi-sort estable | Shift-click, ties deterministas (array decorado), nulls primero |
| 🗂️ **Agrupamiento** | Anidado hasta 3 niveles | `groupby` + `expand` en URL; headers con chevron y conteo; grupos se paginan |
| ➕ **Agregados** | SUM · AVG · MIN · MAX · COUNT | Totales arriba/abajo y subtotales por grupo, sobre todo el conjunto filtrado (también con keyset); push-down a SQL |
| 📄 **Paginación** | Server-side | Clamp de `pageSize`, meta por headers, deep-linking total |
| ☑️ **Selección** | Filas + export | Barra flotante, select-all, CSV de selección o del dataset filtrado completo |
| | Acciones masivas | `AddBulkAction` + `RowSelectable`: botones propios en la barra que avisan a tu página (`netgrid:bulk-action`) |
| 📌 **Columnas** | Pin + reorder | Sticky con offsets calculados, drag & drop persistido en `localStorage` |
| 🌐 **i18n** | Presets EN/ES | ~39 claves, override por clave, blob `__NETGRID__.locale` para el cliente |
| 🎨 **Temas** | Tailwind v4 | Presets `grid`/`midnight`, dark mode persistido, escaneo de clases en C# |
| 🔌 **Self-contained** | Assets embebidos | JS + HTMX + Alpine dentro del ensamblado, servidos con `?v={sha}` inmutable |
| 🖱️ **Filas** | Clicables + acciones | `WithRowLink` y `WithRowActions` (links y eventos `netgrid:action` para tu página) |
| | Detalle expandible | `WithRowDetail`: el fragmento HTML se pide solo al expandir, una vez, y queda en caché |
| | Maestro-detalle | `WithRowDetail(url, "#panel")`: la fila activa carga su detalle (otro grid) en un elemento de tu página |
| 🧮 **Varios grids** | Estado por grid en la URL | `WithUrlState`: parámetros planos, con prefijo (`orders.sort=…`) o fuera de la URL; cada grid termina lo suyo al salir del DOM |
| | Carga diferida | `WithDeferredLoad`: sin consulta al renderizar; las filas se piden cuando el grid se ve (pestañas, acordeones) |
| 🔖 **Vistas** | Predefinidas + del usuario | `AddView(...)` en el servidor; cada usuario guarda las suyas en su navegador |
| 🔗 **Deep links** | Estado en URL | `page·pageSize·sort·filter·q·groupby·expand·cols·hide` — comparte la vista exacta |
| ♿ **A11y** | aria-labels localizados | Roles, `aria-sort`, `aria-expanded`, focus rings, `x-cloak` |
| ⌨️ **Teclado** | Tabindex móvil | Flechas entre celdas, PageUp/PageDown, Enter/Espacio; el cuerpo es una sola parada de Tab |

## 🧱 Stack

| Capa | Tecnología | Rol |
|---|---|---|
| 🔩 Runtime | **.NET 10 / C# 14** (`net10.0`) | records, collection expressions, keyed DI, `ValueTask` |
| 🖥️ Server | **ASP.NET Core** Minimal APIs | endpoints de shell + fragmento + assets embebidos |
| ⚡ Reactividad | **HTMX 2** | `htmx.ajax` para intercambiar solo el `<tbody>` |
| 🪶 Estado local | **Alpine.js 3** | paginación, filtros, selección, tema — sin framework |
| 🎨 Estilos | **Tailwind CSS v4** (CLI standalone) | themes compilados al ensamblado, dark mode |
| 🗄️ Base de datos | **EF Core 10** (opcional) | push-down de filtros/orden a SQL |
| ✅ Testing | **xUnit** + `WebApplicationFactory` | unitarias + integración HTTP end-to-end |

---

## 🏛️ Arquitectura

Dependencias fluyen hacia adentro (DDD). El cliente nunca ve el Domain.

```mermaid
flowchart TB
    subgraph Host["🖥️ NetOpenGrid.Host / tu app"]
        P["Program.cs<br/>AddNetOpenGrid().AddGrid(...)<br/>MapNetOpenGrid()"]
    end

    subgraph Infra["🛠️ Infrastructure"]
        RT["GridRuntime&lt;T&gt;<br/>(keyed DI por gridId)"]
        R["GridHtmlRenderer&lt;T&gt;<br/>pool de builders + encoder"]
        EP["Endpoints<br/>GET /netgrid/:id · /rows · /_netgrid/*"]
        A["Assets embebidos<br/>netopengrid.js · htmx · alpine"]
    end

    subgraph App["⚙️ Application"]
        OB["GridOptionsBuilder&lt;T&gt;<br/>valida 1 vez, compila estrategias"]
        ENG["GridQueryEngine&lt;T&gt;"]
        PIPE["InMemoryGridPipeline<br/>filtro → search → stable sort → slice"]
        PARSER["GridRequestParser<br/>whitelist + clamping"]
        JSON["JsonGridDataSource<br/>JsonElement strategies"]
    end

    subgraph Dom["💎 Domain (puro)"]
        M["GridQuery · PageResult&lt;T&gt; · GridColumn&lt;T&gt;<br/>ISortStrategy · IFilterStrategy · IGridDataSource&lt;T&gt;"]
    end

    P --> EP --> RT --> R
    RT --> PARSER --> ENG --> PIPE
    RT --> JSON
    OB -. "estrategias precompiladas" .-> PIPE
    PIPE --> M
    ENG --> M
```

---

## 📦 Instalación

Los paquetes se publican en [NuGet](https://www.nuget.org/packages?q=NetOpenGrid). Cada commit a `main`
publica una versión nueva y crea el tag `vX.Y.Z` correspondiente (ver [`.github/workflows/publish.yml`](.github/workflows/publish.yml)).

| Paquete | Para qué sirve |
|---|---|
| [`NetOpenGrid`](https://www.nuget.org/packages/NetOpenGrid) | **El que instalas en tu app ASP.NET Core.** Meta-paquete sin assembly propio: solo referencia `Infrastructure`, `Application` y `Domain`. |
| [`NetOpenGrid.Infrastructure`](https://www.nuget.org/packages/NetOpenGrid.Infrastructure) | `AddNetOpenGrid()`, `MapNetOpenGrid()`, renderer HTML, assets embebidos, export CSV, i18n. Arrastra `Application` y `Domain`. |
| [`NetOpenGrid.Persistence.EFCore`](https://www.nuget.org/packages/NetOpenGrid.Persistence.EFCore) | Data source sobre `IQueryable` de EF Core: filtros, orden, paginación y conteos se ejecutan en SQL. |
| [`NetOpenGrid.Persistence.Npgsql`](https://www.nuget.org/packages/NetOpenGrid.Persistence.Npgsql) | Data source sobre una conexión Npgsql cruda: el mismo trabajo empujado a PostgreSQL, para apps que no usan EF Core - RepoDb, Dapper o ADO.NET a secas. Tú pones el SELECT. |
| [`NetOpenGrid.Application`](https://www.nuget.org/packages/NetOpenGrid.Application) | Builders, motor de consulta in-memory, estrategias de filtro y modo JSON. Sin dependencia de ASP.NET Core. |
| [`NetOpenGrid.Domain`](https://www.nuget.org/packages/NetOpenGrid.Domain) | Contratos y descriptores (columnas, filtros, orden, paginación, grupos). Sin dependencias. |

```bash
dotnet add package NetOpenGrid
# Opcional, si tu fuente de datos es EF Core:
dotnet add package NetOpenGrid.Persistence.EFCore
# ...o PostgreSQL sin EF Core:
dotnet add package NetOpenGrid.Persistence.Npgsql
```

> Versionado: `MAJOR.MINOR` se controla desde `<VersionPrefix>` en [`Directory.Build.props`](Directory.Build.props);
> el workflow incrementa `PATCH` automáticamente en cada commit. Sube `MAJOR` o `MINOR` ahí cuando haya cambios de API.

---

## 🚀 Quickstart

> Proyecto funcional de referencia: [`samples/NetOpenGrid.Example`](samples/NetOpenGrid.Example)

**1. Registra el grid** (las opciones se validan y compilan **una vez**, al arrancar):

```csharp
using NetOpenGrid.Infrastructure;

builder.Services.AddNetOpenGrid()           // sin config: JS + htmx + Alpine + tema, todo embebido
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

**2. Mapea los endpoints** (shell + fragmento + assets del componente, CSS del tema incluido):

```csharp
app.MapNetOpenGrid();     // GET /netgrid/:id · /rows · /_netgrid/* (incluye /css/netopengrid-{tema}.css)
```

**3. Abre `http://localhost:PORT/netgrid/employees`.** Eso es todo: el componente sirve su propio
JS y CSS (Alpine + HTMX + tema Tailwind embebidos en el ensamblado) — no hace falta `wwwroot` ni
`UseStaticFiles()`. Para alojar tu propio CSS en vez del embebido, ver
[CSS propio](#css-propio) más arriba.

---

## 🧩 Grid en una vista Razor

Cada grid se sirve como su propio documento HTML en `/netgrid/{id}`. Para ponerlo dentro de **tus**
vistas Razor, apunta un `<iframe>` a esa URL con `?embed=1`: el grid omite su cromo propio (header del sitio,
fondo de página, ancho máximo, padding) y se pinta transparente, así que se integra con tu layout.

| Por qué un iframe | |
|---|---|
| 🧱 Aislamiento | El tema Tailwind del grid (con su reset de CSS) no toca el CSS de tu sitio, y el tuyo no rompe el grid. |
| 🔗 Mismo origen | Tu página puede ajustar la altura del frame a su contenido: hace scroll la página, no el frame. |
| 🔁 Deep links | El estado del grid vive en el query string; reenvía el query de tu página al frame y `/products?sort=price:desc` funciona tal cual. |
| ↗️ Acciones por fila | Los enlaces con `target="_top"` navegan la página completa, no el frame; las acciones `Event` llegan a tu página por `postMessage` (mismo origen). |

App Razor Pages completa y ejecutable (`dotnet new web` + estos archivos). Abre `http://localhost:PORT/products`.

**1. Paquetes**

```bash
dotnet add package NetOpenGrid
```

**2. CSS del tema.** El grid carga `{CssPath}/netopengrid-{theme}.css`. Copia el
`netopengrid-grid.css` (o `netopengrid-midnight.css`) precompilado desde [`samples/NetOpenGrid.Example/wwwroot/css`](https://github.com/mchinchilla/NetOpenGrid/tree/main/samples/NetOpenGrid.Example/wwwroot/css)
a tu `wwwroot/css/`, o compila `themes/*.css` con el CLI de Tailwind v4 (ver [Temas](#-temas-tailwind-v4)).

**3. `Program.cs`**: registra Razor Pages y el grid, y mapea ambos.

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

**4. `Pages/_ViewImports.cshtml` y `Pages/_ViewStart.cshtml`**

```cshtml
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
```

```cshtml
@{ Layout = "_Layout"; }
```

**5. `Pages/Shared/_Layout.cshtml`**: tu layout, más el script corto que ajusta cada frame del grid a su contenido.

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

**6. `Pages/Products.cshtml`**: la vista que aloja el grid.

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

**7. `Pages/Product.cshtml`**: el destino de la columna de acción por fila.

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

A tener en cuenta:

- El `color-scheme: normal` del frame importa. Si tu página está en modo oscuro y el esquema de color del
  frame no coincide con el del documento del grid, el navegador pinta el iframe blanco y opaco.
- `WithMinHeight("")` desactiva la altura mínima por defecto del grid (≈25 filas), pensada para páginas standalone.
- La barra de selección envía las claves elegidas a `POST /netgrid/{id}/export` (campo `ids`). Ese endpoint
  es de tu app; el ejemplo completo trae uno. El botón de descarga del toolbar usa el `GET /netgrid/{id}/export` integrado.
- En Razor, escribe `src="@gridSrc"` con la URL armada en código. `src="/x?embed=1@query"` **no** se evalúa,
  porque Razor interpreta `1@query` como una dirección de correo.

El [ejemplo completo](samples/NetOpenGrid.Example) agrega un grid EF Core sobre SQLite (abre agrupado por país,
con deep links), un grid en modo JSON con el tema `midnight` e i18n configurable desde `appsettings.json`.

---

## 🔄 Workflows

### Workflow 1 — Arranque (build time, una sola vez)

```mermaid
sequenceDiagram
    participant App as Tu app (Program.cs)
    participant OB as GridOptionsBuilder<T>
    participant DI as Keyed DI
    App->>OB: AddColumn(field, selector, configure)
    OB->>OB: valida (id, duplicados, paging)
    OB->>OB: compila ISortStrategy / IFilterStrategy / formatter
    App->>DI: AddGrid(...) → GridRuntime<T> singleton
    Note over DI: a partir de aquí: cero reflexión,<br/>cero compilación por request
```

### Workflow 2 — Interacción del usuario (el hot path)

```mermaid
sequenceDiagram
    autonumber
    participant U as Usuario
    participant AL as Alpine (netgrid)
    participant HX as HTMX
    participant EP as GET /netgrid/:id/rows
    participant RT as GridRuntime<T>
    participant DS as IGridDataSource<T>

    U->>AL: click sort / filtra / busca / pagina
    AL->>AL: actualiza estado + URL (replaceState → deep link)
    AL->>HX: htmx.ajax("GET", rows?query)
    HX->>EP: page · pageSize · sort · filter · q
    EP->>RT: RenderRowsAsync(values)
    RT->>RT: GridRequestParser (whitelist + clamp + warnings)
    RT->>DS: LoadAsync(GridQuery) ← única frontera async
    DS-->>RT: PageResult<T> (filtro+sort+slice)
    RT-->>HX: <tbody> + headers X-Grid-*
    HX->>AL: swap innerHTML + afterRequest
    AL->>AL: meta (total/páginas) desde headers
```

### Workflow 3 — Popover de filtros (estilo Excel)

```mermaid
flowchart TD
    A["🖱️ click en el funnel"] --> B["popover dentro del &lt;th&gt;"]
    B --> C{"¿cabe en la tarjeta?"}
    C -->|"sí"| D["se abre hacia adentro:<br/>1ª columna → derecha · resto → izquierda"]
    C -->|"no (recorte)"| E["auto-flip:<br/>izq↔der · abajo→arriba"]
    D --> F["operador + valor (según tipo de columna)"]
    E --> F
    F -->|"Apply"| G["refresh() → Workflow 2"]
    F -->|"Clear"| G
```

### Workflow 4 — Temas (Tailwind v4)

```mermaid
flowchart LR
    T["themes/*.css<br/>@import tailwindcss · @source ../src"] --> CLI["tailwindcss -i -o --minify"]
    CLI --> OUT["src/NetOpenGrid.Infrastructure/Assets/css/<br/>netopengrid-{theme}.css → EmbeddedResource"]
    OUT --> SHELL["shell: link rel=stylesheet según options.Theme"]
    CLI -. "detecta clases dentro del C# del renderer" .- SRC["GridHtmlRenderer.cs"]
```

### Workflow 5 — Agrupamiento anidado

```mermaid
flowchart TD
    A["Selector: Agrupar por department, city"] --> B["groupby=department,city"]
    B --> C["Server: filtra + ordena + agrupa<br/>pages = grupos (no filas)"]
    C --> D{"¿grupo en expand=?"}
    D -->|"no"| E["header colapsado<br/>valor + conteo"]
    D -->|"sí"| F{"¿último nivel?"}
    F -->|"no"| G["sub-headers del siguiente nivel"]
    F -->|"sí"| H["filas del grupo"]
    E --> I["click chevron → toggle path en expand= → refresh"]
    G --> I
    H --> I
```

---

## 🗄️ EF Core (push-down a SQL)

`EFCoreGridDataSource<T>` compone `Where` / `OrderBy` / `Skip` / `Take` sobre tu `IQueryable<T>`
usando **las mismas columnas, operadores y reglas de parsing** que el grid in-memory.

```csharp
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(cs));

services.AddNetOpenGrid().AddGrid<Employee>("employees",
    options => options
        .AddColumn(e => e.FullName, c => c.Searchable())   // ← usa overloads de Expression
        .AddColumn(e => e.Salary)
        .AddColumn(e => e.HiredOn),
    (sp, opts) => new EFCoreGridDataSource<Employee>(
        opts,
        sp,
        scoped => scoped.GetRequiredService<AppDb>().Set<Employee>().AsNoTracking().OrderBy(e => e.Id)));
```

Reglas importantes:

| Regla | Detalle |
|---|---|
| 🧾 **Columnas con Expression** | Para push-down, define las columnas con los overloads `AddColumn(e => e.Prop, …)`. Si una columna ordenable/filtrable solo tiene `Func`, falla al construir con un error que lista los campos. |
| 🔤 **Strings vía `LIKE`** | `contains/starts-with/ends-with/equals/in` y la búsqueda rápida se traducen a `lower(columna) LIKE @patrón ESCAPE '\'` con `EF.Functions.Like`: insensibles a mayúsculas en cualquier proveedor (el `LIKE` simple de PostgreSQL no lo es), igual que el pipeline en memoria. El patrón viaja como parámetro y `%`, `_` y `\` de lo que escribe el usuario van escapados. |
| 🐘 **`ILIKE` en PostgreSQL** | `.UseILike()` sobre el data source cambia eso por `columna ILIKE @patrón ESCAPE '\'` (sin `lower(...)`, así un índice trigram sobre la columna sirve). Solo con el proveedor Npgsql: sin él falla al configurar, no en la primera búsqueda. |
| 🔢 **Valores como parámetros** | El literal del filtro se parsea con el **mismo** parser invariante del pipeline in-memory y llega a SQL como **parámetro** (`@p0`), nunca como texto de la sentencia: el plan se reutiliza entre valores y los valores no quedan en los logs de SQL. `in` es un solo parámetro de arreglo (`= ANY (@p0)` en PostgreSQL). |
| 🧵 **DbContext con scope** | El data source crea un `IServiceScope` por request — tu `DbContext` registrado como scoped funciona tal cual. Con `EFCoreGridDataSource<T>.ForRequest(...)` usa en cambio los servicios **del propio request** y recibe los [parámetros de contexto](#-parámetros-de-contexto-y-montaje-por-ruta). |
| ↩️ **Orden estable** | SQL no garantiza estabilidad en empates: agrega un sort por columna única para paginación determinista. |

---

## ⏩ Paginación keyset (tablas grandes)

Con `Skip`/`Take` la base lee y descarta todas las filas anteriores a la página, y el total exige un
`COUNT(*)` de todo lo filtrado: en una tabla de millones de filas las dos cosas cuestan más cuanto más
lejos se pagina. La paginación **keyset** (o *seek*) continúa desde la última fila de la página anterior:
cada página es un recorrido corto de un índice, sea la página 1 o la 4000. Es **opt-in por grid**; los
grids que no la piden siguen con `OFFSET` + conteo, sin cambios.

```csharp
services.AddNetOpenGrid().AddGrid<Call>("calls",
    options => options
        .WithKeysetPaging(k => k
            .Descending(c => c.StartedAt)      // orden por defecto del grid…
            .Descending(c => c.Id)             // …terminado en una clave única (obligatorio)
            .WithCountCap(10_000))             // opcional: "1 234 registros" o "más de 10 000"
        .AddColumn(c => c.StartedAt, c => c.WithRangeFilter())
        .AddColumn(c => c.Destination, c => c.Searchable().FilterEditor(GridFilterEditor.Operators))
        .AddColumn(c => c.DurationSeconds),
    (sp, opts) => new EFCoreGridDataSource<Call>(opts, sp,
        scoped => scoped.GetRequiredService<AppDb>().Calls.AsNoTracking()));
```

El SQL de la página siguiente (EF Core + Npgsql; todos los valores son parámetros):

```sql
SELECT … FROM calls AS c
WHERE <tu IQueryable base> AND <filtros y búsqueda del grid>
  AND c."StartedAt" <= @p0                                             -- cota que el índice usa para arrancar
  AND (c."StartedAt" < @p0 OR (c."StartedAt" = @p0 AND c."Id" < @p1))  -- posición exacta
ORDER BY c."StartedAt" DESC, c."Id" DESC
LIMIT @p2                                                              -- pageSize + 1: así se sabe si hay más
```

Sin `OFFSET` y sin `COUNT`. La página anterior es el mismo predicado al revés, leído en orden inverso.

| Tema | Qué hace el grid |
|---|---|
| 🧭 **Paginador** | *Primera*, *anterior*, *siguiente* y tamaño de página. No hay "última" ni "ir a la página N": nadie cuenta las filas. `page` en la query se ignora. |
| 🔀 **Orden del usuario** | El usuario puede ordenar por cualquier columna ordenable: esa columna va primero y **las claves declaradas desempatan**, así el orden sigue siendo total y el cursor lleva el valor de todas. Ordenar por una clave declarada no la repite. Las columnas ordenables deben ser `Expression` de un tipo que quepa en un cursor (número, fecha, `Guid`, texto, `bool`, enum); las demás se marcan `Sortable(false)` o el grid falla al construir, con la lista. Paginar ordenado por una columna es rápido si hay un índice que empiece por ella; si no lo vas a crear, `Sortable(false)`. |
| ∅ **NULLs** | Una clave anulable se ordena a propósito, igual en el `ORDER BY` y en el predicado. Por defecto (`GridKeysetNulls.Explicit`) los NULL van **siempre al final** (`ORDER BY col IS NULL, col`), en cualquier base. Con `.NullsSortAs(GridKeysetNulls.Largest)` (PostgreSQL, Oracle) o `Smallest` (SQL Server, SQLite, MySQL) el orden es el `ORDER BY col` a secas que da la base, y lo sirve un índice normal sobre la columna. Una columna que el modelo de EF declara no anulable no lleva nada de esto. |
| 🔢 **Conteo** | Ninguno por defecto. `WithCountCap(n)` añade por página un conteo acotado (`SELECT count(*) FROM (… LIMIT n+1)`): el pie dice el total exacto si no pasa de `n`, o "más de `n`". |
| 🎟️ **Cursor** | Opaco (base64url de un JSON pequeño: dirección, firma del orden y de los filtros, valor de cada clave). Va en `cursor` de la query y vuelve en `X-Grid-Next-Cursor` / `X-Grid-Prev-Cursor`. Se valida: firma, número de valores y tipo de cada uno. Un cursor inválido, manipulado o hecho para otro orden u otros filtros **no es un error**: responde `200` con la primera página y `X-Grid-Cursor-Rejected: 1`. Nunca `500`. Lo mismo si la firma es buena y la base rechaza un valor (una fecha no UTC para un `timestamptz`, un texto con `\0`): la página se relee sin cursor. |
| 🛡️ **Qué puede hacer un cursor falsificado** | Solo mover la posición **dentro** del resultado ya filtrado: el predicado del cursor se añade con `AND` detrás de tu `IQueryable` base y de los filtros, y sus valores viajan como parámetros. No salta filtros ni el `Where` de tenant. |
| ♻️ **Cambio de filtro, búsqueda, orden o tamaño** | Vuelve a la primera página: el cliente descarta el cursor y, si le llega uno viejo (un enlace guardado), el servidor lo rechaza porque la firma ya no coincide. |
| ➕ **Totales** | Los [agregados](#-agregados-sum--avg--min--max) del encabezado y del pie se calculan sobre **todo el conjunto filtrado**, igual en la primera página que en cualquier otra: la consulta de agregados lleva los filtros y no el cursor. Sirve para mostrar un conteo exacto y una suma sin `WithCountCap`: `c.Aggregate(GridAggregate.Count)`. Es una consulta más por página sobre todo lo filtrado; en una tabla muy grande, decláralos solo si los necesitas. |
| 🚫 **Lo que no se combina** | Agrupamiento (`groupby` se ignora y el selector no se muestra: un grupo es un conteo de toda la tabla) y scroll virtual (error al construir). El export no pagina: ver [Export](#-export-server-side-csv-y-excel). |

**Índice.** Para el orden declarado, el índice es el filtro fijo de tu consulta seguido de las claves, en
sus direcciones: `CREATE INDEX ON calls (tenant, started_at DESC, id DESC)`. La cota suelta de la primera
clave (`StartedAt <= @p0`) es redundante para el resultado y está ahí por el plan: una base no usa un `OR`
como rango de índice (lo recorrería desde el principio, que cuesta lo mismo que el `OFFSET`); con la cota
el recorrido arranca en el cursor. Con `GridKeysetNulls.Explicit` y una clave anulable el índice que sirve
es de expresión, `((col IS NULL), col)`; en PostgreSQL declara `Largest` y basta el índice normal. Con
`NpgsqlGridDataSource<T>` el orden se escribe `col ASC NULLS LAST`, que sirve un índice normal sobre la columna
(un índice `DESC` es `NULLS FIRST`: para el orden descendente con `Explicit` hace falta `col DESC NULLS LAST`).

Cuando la primera clave del orden es anulable (el usuario ordenó por una columna con NULLs), lo que sigue al
cursor son **dos tramos** del índice: los valores que siguen y después los NULL, o los NULL que siguen y
después todos los valores. Escrito en una sola consulta sería `col >= @p OR col IS NULL`, que ningún índice
usa como rango (en una tabla de 400 000 filas PostgreSQL filtró 120 000 para devolver 51). El grid lo lee
como dos consultas de rango, `col >= @p AND (…)` y luego `col IS NULL`, y la segunda solo se ejecuta si la
primera no llenó la página. Una columna de texto requerida en el modelo de EF cae en el mismo caso con el
modo `Explicit`: EF reduce su `IS NULL` a una constante (Npgsql la escribe `ORDER BY (SELECT 1), col`, que
PostgreSQL descarta sin ordenar). Con `Largest` / `Smallest` según tu base esa constante no aparece. En
cualquier modo, la página en que se acaban los valores de una columna de texto hace la segunda consulta
aunque la columna sea requerida (el grid no ve el modelo de EF): no devuelve nada y es una por recorrido.
El orden declarado sobre claves no anulables (`StartedAt`, `Id`) es siempre una sola consulta por página.

**Fuentes propias.** El paginador keyset lo implementa el data source: `IGridKeysetSource<T>.LoadKeysetAsync`
devuelve un `PageResult<T>` con `Keyset` (`GridKeysetPage`: `HasPrevious`, `HasNext`, cursores, tipo de
conteo). `EFCoreGridDataSource<T>` y `NpgsqlGridDataSource<T>` lo implementan; un grid con `WithKeysetPaging`
sobre una fuente que no lo hace falla al arrancar. `GridKeysetPlan<T>` (orden total, lectura y escritura del
cursor) es público para quien quiera implementarlo sobre otro motor.

**Con Npgsql (1.9.0).** `NpgsqlGridDataSource<T>` escribe el mismo `ORDER BY`, las mismas cotas y los mismos
dos tramos en SQL, sobre las expresiones de tu `GridSqlMap`. Cada columna ordenable sale de `Columns` y cada
clave declarada, de la columna cuyo `OutputAlias` es la propiedad de la clave (`Id` → `AS "Id"`) o de
`KeyColumns` si no es una columna del grid:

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
    KeyColumns = new Dictionary<string, string> { ["Id"] = "c.id" },   // clave que no es columna del grid
};
```

El constructor comprueba que cada columna ordenable y cada clave tengan SQL y, si falta alguna, lanza
`GridConfigurationException` con su nombre. En PostgreSQL los NULL se escriben explícitos en el orden
(`NULLS FIRST` / `NULLS LAST`), así que los tres modos de `GridKeysetNulls` dan el orden que dicen; con
`Largest` el orden coincide con el de un índice normal. El export de un grid keyset lee todo en una sola
consulta (`IGridStreamingSource<T>`). Un cursor que la base rechaza se responde con la primera página, también
dentro del ámbito de abajo: la consulta va en un `SAVEPOINT` porque un error aborta la transacción.

---

## 🏢 Parámetros de contexto y montaje por ruta

Un portal multi-tenant tiene sus pantallas bajo `/c/{tenant}/…` y cada request debe ver solo los datos de
ese tenant. Dos piezas:

**1. Montar los endpoints bajo un grupo de rutas con parámetros.** `MapNetOpenGrid` funciona sobre un
`RouteGroupBuilder` y devuelve su propio builder, para colgarle autorización y filtros:

```csharp
app.MapNetOpenGrid(o => o.Prefix = "/admin/grids").RequireAuthorization("Admin");   // el de siempre

app.MapGroup("/c/{tenant}")
   .MapNetOpenGrid(o => o.Prefix = "/grids")           // /c/{tenant}/grids/{gridId}/rows · /values · /export
   .RequireAuthorization("Portal")
   .AddEndpointFilter<TenantAccessFilter>();           // ¿este usuario puede ver ese tenant?
```

Los dos montajes conviven. Los assets (`/_netgrid/*`) se publican **una sola vez**, en la raíz, con el
primer montaje hecho sobre la aplicación; si tu único montaje está en un grupo, llama además a
`app.MapNetOpenGridAssets()`.

**2. Declarar en el grid qué parámetros de la ruta necesita**, y construir la consulta con ellos:

```csharp
services.AddNetOpenGrid().AddGrid<Call>("calls",
    options => options
        .WithContextParameters("tenant")               // se leen de la ruta, nunca de la query string
        .WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id))
        .AddColumn(c => c.StartedAt)
        /* … */,
    (_, opts) => EFCoreGridDataSource<Call>.ForRequest(opts, request =>
    {
        var tenant = request["tenant"];                // GridRequestContext: parámetros + servicios del request
        return request.Services.GetRequiredService<AppDb>().Calls.AsNoTracking().Where(c => c.Tenant == tenant);
    }));
```

En la vista, el fragmento se renderiza como siempre; `ToGridRequestValues()` copia la query, los servicios,
el path y **los valores de ruta** del request:

```csharp
// Página /c/{tenant}/calls
var html = await runtime.RenderFragmentAsync(Request.ToGridRequestValues(), ct);
// → el fragmento publica prefix = "/c/acme/grids": sus requests de filas, valores y export llevan el tenant
```

| Regla | Detalle |
|---|---|
| 🔒 **De dónde salen** | De los valores de ruta del request (`{tenant}` en `/c/{tenant}/…`) o de lo que el anfitrión pone a mano con `values.WithContext("planId", id)`. **Nunca** de la query string: `?tenant=otro` no cambia nada. |
| 📥 **Cómo llegan a la fuente** | `GridQuery.Context` (`GridRequestContext`): `Parameters`, el indexador `request["tenant"]`, `TryGetValue` y `Services` (el `IServiceProvider` del request). Solo viajan los parámetros declarados. `ForRequest` usa los servicios del request tal cual, sin abrir otro scope. |
| 🚪 **Montaje sin el parámetro** | Un grid que declara `tenant` responde `404` por un montaje cuya ruta no lo tiene (`/admin/grids/calls/rows`): no hay de dónde sacarlo. |
| ❗ **Fragmento sin el parámetro** | Renderizar el grid sin valor para un parámetro declarado lanza `GridConfigurationException` con el nombre que falta. |
| 🧭 **Qué montaje publica el fragmento** | Entre los montajes que le sirven (tienen todos los parámetros que el grid declara, y el request trae valor para los suyos): el **más cercano a la página** que se está renderizando (más segmentos iniciales en común con su path), después el que tiene más parámetros. Un grid en una página bajo `/admin/…` sigue hablando con `/admin/grids`; el mismo grid bajo `/c/acme/…` habla con `/c/acme/grids`. Para decidirlo tú: `values.WithRoutePrefix("/c/acme/grids")`. |
| 🛂 **Identificar no es autorizar** | El parámetro dice *qué* tenant pide la URL. Que el usuario pueda verlo lo decide tu autorización, en el builder que devuelve `MapNetOpenGrid` y en tu página. |

El ejemplo del repo lo tiene completo: `samples/NetOpenGrid.Example` → `/c/acme/calls` (grid `calls` en `Program.cs`, página `Pages/Calls.cshtml`).

### 🔐 Row-level security con Npgsql (1.9.0)

Si la base aísla a los tenants con políticas RLS que leen un parámetro de la transacción
(`current_setting('app.tenant_id')`), el data source de Npgsql necesita ponerlo antes de cada consulta. Un
**ámbito** (`NpgsqlGridScope`) lo hace: con él, cada llamada abre una transacción, corre el ámbito y después
todos sus comandos (conteo, página, valores, grupos, totales, keyset, export), y confirma al terminar.

```csharp
(sp, opts) => new NpgsqlGridDataSource<Factura>(dataSource, map, opts,
    static async (connection, transaction, query, ct) =>
    {
        // El tenant del usuario, de los servicios del request: nunca de la ruta ni de la query.
        var tenant = query.Context.Services.GetRequiredService<IHttpContextAccessor>()
            .HttpContext!.User.FindFirst("tenant_id")!.Value;
        await using var cmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', $1, true)", connection, transaction)
        {
            Parameters = { new() { Value = tenant } }
        };
        await cmd.ExecuteNonQueryAsync(ct);
    })
```

| Regla | Detalle |
|---|---|
| ⏱️ **Cuánto dura** | `set_config(…, true)` es el `SET LOCAL` de un parámetro: termina con la transacción. La conexión vuelve al pool sin el tenant, y el siguiente request no lo hereda. |
| 💥 **Si el ámbito falla** | La llamada falla sin leer nada y la conexión vuelve al pool limpia. |
| 🚫 **Sin ámbito** | Todo sigue como en 1.8: una conexión sin transacción por llamada. |
| 🧪 **Probarlo de verdad** | Un superusuario o un rol con `BYPASSRLS` se salta las políticas. Prueba con el rol de la aplicación y `FORCE ROW LEVEL SECURITY` en la tabla. |

---

### 🗄️ Una base por inquilino con Npgsql (1.15.0)

Si algún inquilino tiene su propia base, pase una función (`NpgsqlGridDatabase`) en vez del `NpgsqlDataSource`. Se le pregunta en
cada llamada, y todo lo de esa llamada (conteo, página, valores, grupos, totales, keyset, export) se lee ahí, con el ámbito si lo hay.

```csharp
(sp, opts) => new NpgsqlGridDataSource<Factura>(
    (query, ct) => databases.ForAsync(CurrentTenant(query.Context.Services), ct), // ValueTask<NpgsqlDataSource>
    map, opts, scope)
```

El inquilino sale de los servicios del request, nunca de la ruta ni de la query. Las fuentes que devuelve son suyas: el grid no las
libera. Si la función lanza, la llamada falla sin leer nada.

## 🧮 Varios grids en una página

Una página puede tener los grids que haga falta: apilados, en pestañas, o uno como detalle de otro. Cada uno
tiene su `id`, sus endpoints y su estado; lo único que comparten es la barra de direcciones, y ahí cada grid
dice qué parte es suya.

| `GridUrlState` | Qué lee y escribe en la URL | Para qué |
|---|---|---|
| `Root` (default) | Los parámetros planos: `page`, `pageSize`, `sort`, `filter`, `q`, `groupby`, `expand`, `cols`, `hide`, `cursor` | El grid principal de la página. Es lo que había antes: una página con un solo grid no cambia en nada |
| `Prefixed("orders")` | Los mismos, con su prefijo y un punto: `orders.sort=total:desc`, `orders.filter=…` | Cada grid adicional. Los parámetros planos no los lee |
| `None` | Nada | Un grid cuyo estado no hace falta compartir ni conservar al recargar. Ordena, filtra y pagina igual, en memoria |

Se declara en el grid o en un render concreto (el del render gana):

```csharp
.AddGrid<Order>("orders", o => o.WithUrlState(GridUrlState.Prefixed("orders")) …)     // siempre
```

```cshtml
@{
    var values = Request.ToGridRequestValues();   // uno para toda la página
    var products = await Runtime("products").RenderFragmentAsync(values);
    var orders   = await Runtime("orders").RenderFragmentAsync(values.WithUrlState(GridUrlState.Prefixed("orders")));
}
<section>@(new HtmlString(products))</section>   @* ?sort=price:asc *@
<section>@(new HtmlString(orders))</section>     @* ?orders.sort=total:desc&orders.filter=status:equals:pending *@
```

- **El prefijo** empieza por letra y sigue con letras, dígitos, `_` o `-` (32 como máximo). El separador es
  siempre el punto. Un parámetro es de un grid solo si es exactamente `prefijo.nombre` con un nombre de la
  lista: `orders.tab` sigue siendo de tu página.
- **Los parámetros de tu página se conservan** (`?tab=2&orders.sort=…`): cada grid reescribe solo lo suyo.
  Las peticiones `/rows`, `/values` y `/export` de un grid llevan sus parámetros sin prefijo. `/rows` lleva
  además los de tu página, como siempre, sin el estado de los otros grids que haya en ella.
- **`netgrid:state`** lleva `urlPrefix` (`"orders"`; `null` si el grid no tiene prefijo) y `query` sigue
  siendo la query del grid sin prefijo, lista para pedir un export o un resumen con los mismos filtros.
- **Dos grids con la misma clave** (dos en `Root`, o dos con el mismo prefijo) se pisan el orden y los filtros.
  No es una excepción: el servidor lo dice con un error en el log al renderizar la página (cuando los grids se
  renderizan con el mismo `Request.ToGridRequestValues()`) y el navegador con un `console.error`, y los dos
  mensajes nombran los grids y el arreglo. Una página que ya tenía dos grids en línea los verá al pasar a 1.8.0:
  dale un prefijo a uno.
- **`localStorage`** (orden y ancho de columnas, columnas ocultas, vistas guardadas) va por `id` de grid, como
  siempre.
- **Cada grid termina lo suyo.** Cuando un grid sale del DOM (un swap de htmx, una pestaña que se reemplaza, el
  panel de un maestro), cancela sus peticiones, suelta sus listeners y observers y deja libre su parte de la
  URL; uno nuevo con el mismo `id` empieza limpio.

La página `/multi` del [ejemplo](samples/NetOpenGrid.Example) junta todo: dos grids apilados, tres en pestañas
con carga diferida y un maestro con su detalle, bajo una CSP estricta.

---

## ⏳ Carga diferida

Un grid que no se ve al abrir la página (otra pestaña, un acordeón cerrado, el final de una página larga) no
tiene por qué consultar nada todavía:

```csharp
.AddGrid<CustomerTotal>("top-customers", o => o
    .WithUrlState(GridUrlState.Prefixed("customers"))
    .WithDeferredLoad() …)

// o solo en un render:  runtime.RenderFragmentAsync(values.WithDeferredLoad())
```

- **En el servidor** el grid se renderiza completo (barra, encabezados, paginador) con una fila «Cargando…»
  en vez de datos, y **no llama a la fuente**: ni filas, ni conteo, ni agregados, ni etiquetas de filtros.
- **En el navegador** un `IntersectionObserver` espera a que el grid se vea y entonces manda **una** petición
  `/rows` con todo su estado: lo que la URL dice para él, el orden de columnas guardado y las columnas
  ocultas. Sin `IntersectionObserver`, carga al iniciar.
- **La primera carga no es un cambio**: no reescribe la URL ni dispara `netgrid:state`.
- **Tu página puede adelantarla** con el mensaje `netgrid:activate` (`{ grid }`, o sin `grid` para todos):
  `document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'top-customers' } }))`.
  Usar la barra del grid antes de que cargue (buscar, filtrar) también lo carga.
- Mientras espera, `netgrid:refresh` no hace nada: no hay nada que refrescar, y cargará datos frescos al verse.
- Si esa primera carga falla, el grid sigue en espera con su fila «Cargando…»: `netgrid:activate`, o usar su
  barra, la vuelve a pedir. No reintenta solo.
- Para pestañas basta con mostrar y ocultar tu propio panel (`hidden`): el grid se entera solo.
- Texto localizado: `rows.loading`.

---

## 📋 Filtros tipo Excel (conteo por valor)

Las columnas de texto, enum y bool muestran un **checklist con valores distintos y conteos** en el popover:

- Los conteos respetan el contexto actual (búsqueda + otros filtros) e **ignoran el propio filtro de la columna** — semántica Excel clásica.
- Búsqueda interna, *Select all* y aviso de truncado (`FilterValuesLimit`, default 200).
- **Lista acotada con búsqueda en el servidor:** la lista nunca trae más de `FilterValuesLimit` valores. Con EF Core
  son `GROUP BY` + `ORDER BY` + `LIMIT n+1` en SQL; cuando hay más, lo que el usuario teclea en el buscador de la lista
  se busca **en la base** (`search=`), no entre los valores ya cargados, y los valores ya marcados no se pierden al buscar.
- **`WithFilterValuesScanLimit(filas)`:** para tablas donde agrupar todo lo filtrado sigue siendo caro. La lista mira
  solo las primeras `filas` filas filtradas y muestra los valores que encuentra, **sin conteos**.
  Desde 1.11.0 también en `NpgsqlGridDataSource` (antes lo ignoraba y agrupaba todo lo filtrado).
- **`FilterValues("1", "4", "7")`** en una columna cuyos valores se conocen (un estado, un tipo): la lista son esos
  valores, en ese orden y con sus etiquetas (`FilterValueLabels`), **sin leer los datos**: completa aunque haya
  millones de filas, y sin costo. Sin conteos. La columna pasa a checklist.
- **`FilterEditor(GridFilterEditor.Operators)`** en una columna de texto cambia el checklist por operador + valor
  (`contains` / `starts-with` / `ends-with`): lo que necesita una columna con casi tantos valores como filas (un
  número de teléfono, un nombre). `GridFilterEditor.ValueList` fuerza el checklist; `Auto` es lo de siempre.
- Al aplicar genera un filtro `in`:

```
filter=category:in:["Books","Toys"]
```

- Endpoint de valores (usado por el popover, útil también para tu propio UI):

```
GET /netgrid/:id/values?field=category&<contexto>
→ {"field":"category","totalDistinct":5,"limit":200,"hasMore":false,"hasCounts":true,"serverSearch":true,
   "values":[{"value":"Books","count":28},…]}

GET /netgrid/:id/values?field=category&search=bo&<contexto>     ← solo los valores que contienen "bo"
```

Implementado en los tres motores: in-memory (agrupación en snapshot), JSON (`JsonElement`) y EF Core (`GROUP BY` traducido a SQL). Las columnas numéricas/fecha mantienen el popover de operador. Cuando la lista viene recortada desde EF Core, `totalDistinct` es el número de valores devueltos y `hasMore` dice que hay más (contarlos todos sería el `DISTINCT` sin límite que se evita).

**Valor y etiqueta distintos.** Una columna que guarda un id (un Guid, un código) puede mostrar el nombre en la
lista y seguir filtrando por el id. Cada elemento lleva su valor crudo y, si la tiene, su etiqueta: el checklist,
el buscador de la lista y el chip muestran la etiqueta; el filtro (`equals`, `in`) manda el valor crudo, que es lo
que queda en la URL.

```csharp
.AddColumn(c => c.CallTypeId, c => c
    .Header("Tipo")
    .FilterEditor(GridFilterEditor.ValueList)                     // un Guid no trae checklist por defecto
    .RawCellHtml(c => WebUtility.HtmlEncode(c.CallType?.Name))    // la celda muestra el nombre
    .ExportFormat(id => nombres[id])                              // y el archivo también
    .FilterValueLabels(async (ctx, ct) =>                         // id → nombre: lista y chips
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

filter=callTypeId:in:["7d2f1c1a-0001-…"]          ← lo que manda el checklist al marcar «Mobile»
```

- **De dónde sale la etiqueta.** De `FilterValueLabels` de la columna, el mismo resolver de los
  [chips](#️-chips-de-filtro-encabezados-de-columnas-solo-filtro-y-etiquetas-de-valor): el runtime lo llama **una
  vez por request de `/values`** con todos los valores de la lista, después de la consulta de la fuente. Sirve con
  cualquier fuente (EF Core, en memoria, JSON, Npgsql, propia). Una fuente propia puede devolverla ella misma,
  `new GridValueCount(id, n) { Label = nombre }`: esa gana y ese valor no se manda al resolver.
- **Sin etiqueta no cambia nada.** El elemento va sin `"label"` y muestra su valor; una columna sin
  `FilterValueLabels` responde el mismo JSON de siempre.
- **Orden.** Una lista con etiquetas sale ordenada por etiqueta; sin etiquetas conserva el orden de la fuente.
- **Texto, nunca HTML.** La etiqueta viaja en el JSON y se pinta con `x-text`.
- **La celda.** Usa `RawCellHtml` (con el texto codificado) o una columna aparte para mostrar el nombre.
  `Format(...)` no sirve: también da el valor de la lista y de los grupos, y el filtro mandaría el nombre.

**El buscador de la lista busca en lo que se ve**: la etiqueta cuando la hay, el valor cuando no (teclear un
trozo de un Guid no encuentra nada en una lista de nombres). Con la lista completa en el navegador busca ahí
mismo. Con la lista recortada pide `/values?search=`, y entonces depende de quién sabe el nombre:

| Columna | Qué hace `/values?search=` |
|---|---|
| Sin etiquetas | Lo de 1.7.0: la fuente busca en el valor (`LIKE` en la base con EF Core) |
| Con `FilterValueLabels` | El resolver va de valor a etiqueta y no al revés, así que la base no puede buscar por nombre. El runtime pide a la fuente los primeros **1000** valores distintos de la columna bajo los filtros actuales (`GridFilterLabels.ListSearchWindow`, o `FilterValuesLimit` si es mayor), sin texto; los etiqueta en **una** llamada al resolver y devuelve los que contienen el texto, hasta `FilterValuesLimit` |
| Fuente propia que devuelve `Label` | Recibe el texto en `GridValueListRequest.Search` y lo busca en la etiqueta, en su base. Si la columna tiene además `FilterValueLabels` (para el chip de un filtro que llega en un link), la fuente lo declara con `SearchesLabels(column) => true` y recibe el texto igual |

El límite de la segunda fila: una columna con más de 1000 valores distintos (bajo los filtros actuales) se busca
solo entre los primeros 1000 en el orden de la fuente, y la respuesta lo avisa con `hasMore: true`. Para un
catálogo así de grande, la búsqueda por nombre va en una fuente propia con su `JOIN`, o en un filtro de tu página.

**Rango (`between`).** `.WithRangeFilter()` en una columna numérica o de fecha añade el operador `between` al popover:
dos campos (selector de fecha en las columnas de fecha), los dos extremos **incluidos** y cualquiera de los dos opcional.

```
filter=startedAt:between:2026-01-01..2026-01-31     ← desde el 1 hasta el 31 inclusive
filter=duration:between:60..                        ← 60 o más
```

En una columna de fecha y hora, un extremo superior escrito como fecha sola cubre **todo ese día**
(`< día siguiente`). En memoria, EF Core y Npgsql lo traducen a `col >= @desde AND col <= @hasta` (con parámetros en SQL). Es opt-in:
una columna que no lo pide conserva exactamente sus operadores de antes.

**Zona horaria de los días (`WithTimeZone`).** Sin ella, los días de un rango son días UTC. Si los valores son
instantes UTC (un `timestamptz`) y los usuarios piensan en otra hora, `.WithTimeZone(zona)` lee los extremos de
fecha sola en esa zona: con UTC-06, `2026-03-01..2026-03-31` va de `2026-03-01T06:00Z` (incluido) a
`2026-04-01T06:00Z` (excluido). El filtro sigue siendo `col >= @desde AND col < @hasta` sobre la columna, así que
usa sus índices y la poda de particiones. Un extremo con hora no cambia. Si la medianoche no existe ese día (un
cambio de horario a las 24:00) el día empieza en la primera hora válida; si ocurre dos veces, en la primera.

---

## 🏷️ Chips de filtro: encabezados de columnas solo-filtro y etiquetas de valor

Una columna oculta (`Visible(false)`) sigue siendo filtrable: sirve para los filtros que pone tu página (un rango
de fechas, un texto) o para un id que llega en un link (`?filter=sessionId:equals:<guid>`). El chip de esos filtros
debe leerse igual que cualquier otro: `Sesión igual a SES-2026-000010`, no `sessionId igual a 01a1d207-…`.

```csharp
// Nunca se dibuja; solo se filtra por ella.
.AddColumn(m => m.SessionId, c => c
    .Header("Sesión")
    .Visible(false)
    .FilterValueLabels(async (ctx, ct) =>
    {
        var db = ctx.Services.GetRequiredService<AppDbContext>();   // servicios del request
        var ids = ctx.Values.Select(Guid.Parse).ToArray();          // todos los valores, en un lote
        return await db.Sessions
            .Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id.ToString(), s => s.Number, ct);
    }))
.AddColumn(m => m.Naturaleza, c => c.Header("Naturaleza").Visible(false))
```

**Encabezado.** El chip de un filtro sobre una columna oculta y filtrable muestra su `Header` (pasa por
`TextLocalizer`, como los visibles). Esas columnas se publican aparte, en `__NETGRID__.filterHeaders[id]`, y no en
`__NETGRID__.columns`: una columna oculta no aparece en el selector de columnas ni se puede fijar, arrastrar o
agrupar desde la interfaz.

**Etiquetas de valor.** `.FilterValueLabels(...)` (columnas visibles u ocultas, también en modo JSON) devuelve un
diccionario `valor crudo → etiqueta`:

- `ctx.Values`: los valores distintos de los filtros `equals`, `not-equals` e `in` activos sobre la columna (en
  `in`, cada elemento), tal como llegaron. `ctx.Field` es el campo y `ctx.Services` los servicios del request
  (`HttpContext.RequestServices`), para usar tu `DbContext` o tu conexión scoped.
- Se llama **una vez por columna y por request**, con todos los valores, y **solo** si esa columna tiene uno de
  esos filtros. Sin filtro no hay llamada.
- El mismo resolver etiqueta la [lista de valores](#-filtros-tipo-excel-conteo-por-valor) de la columna: en un
  request de `/values`, `ctx.Values` son los valores de la lista (nunca el vacío, nunca una lista vacía), también
  en una sola llamada.
- Corre **después** de la consulta de filas y de totales, y los resolvers van uno tras otro: nunca hay dos comandos
  a la vez, así que puedes compartir una sola conexión por request (Npgsql no admite comandos simultáneos).
- Un valor que no devuelves (el registro ya no existe) se queda con su texto crudo. Si la clave solo difiere en
  mayúsculas (un Guid en el link), igual coincide.
- Si el resolver lanza o se cancela por su cuenta, se registra un *warning* (categoría `NetOpenGrid`) y el chip
  muestra el valor crudo: nunca rompe la página ni la respuesta de filas. Si el request se aborta, la cancelación
  se propaga como en el resto del pipeline.

**Cómo llegan al navegador.** En el primer render van en `__NETGRID__.initial[id].filterLabels`; en cada respuesta
de `/rows` (cambiar un filtro, aplicar una vista guardada, abrir un link) van en el header `X-Grid-Filter-Labels`
como JSON `{ campo: { crudo: etiqueta } }`. Un header HTTP no admite tildes ni ñ, así que el JSON sale en ASCII
puro: cada carácter no ASCII va como `\uXXXX` y el cliente hace un `JSON.parse` normal. Se eligió el header y no
un `<script>` dentro del fragmento porque el cuerpo de `/rows` es solo `<tr>`: se inserta tal cual en el `<tbody>`,
el scroll virtual lo guarda por bloques y los hosts lo reciben en `GridRowsResponse.Html`. Si el JSON pasa de
3072 caracteres (los proxies limitan los headers) no se envía, se registra un *warning* y los chips muestran los
valores crudos. Los bloques del scroll virtual piden `labels=0` para no repetir la resolución.

**Valor que no encaja en la columna.** Un filtro cuyo valor no parsea al tipo de la columna (`abc` contra un
número, un Guid roto en un link viejo: `filter=registerId:equals:basura`) **no encuentra nada**: la página y
`/rows` responden 200 sin filas, en los tres motores, y el chip de ese filtro queda marcado (⚠, estilo
`chip-invalid`) con un `title` que lo explica; un clic lo quita y vuelve el resto de la vista. Mostrar todas las
filas haría pasar los totales y el export del conjunto completo por los del filtro. Antes, con el data source de
Npgsql, ese filtro lanzaba una excepción.

- La validación usa el parser de la propia columna, para `equals`, `not-equals`, las comparaciones e `in` (cada
  elemento no vacío). Las columnas de texto y las del modo JSON aceptan cualquier valor.
- Con un filtro inválido no se consulta al data source: la respuesta va vacía, el export trae solo la fila de
  encabezados y los conteos de valores de las demás columnas salen vacíos (la lista de la propia columna sí se
  llena, para elegir un valor válido). A ese filtro no se le resuelven etiquetas.
- `GridRequestParser.Parse(...)` los devuelve en `InvalidFilters`. Al navegador llegan en
  `__NETGRID__.initial[id].invalidFilters` y, en `/rows`, en el header `X-Grid-Invalid-Filters` (arreglo JSON de
  campos).

**Reusar las etiquetas** (por ejemplo, en la cabecera de tu propio Excel):

```csharp
var runtime = HttpContext.RequestServices.GetRequiredKeyedService<IGridRuntime>("movements");
var labels = await runtime.ResolveFilterLabelsAsync(Request.ToGridRequestValues(), ct);
// labels["sessionId"]["01a1d207-…"] == "SES-2026-000010"
// también: ResolveFilterLabelsAsync(GridQuery query, IServiceProvider services, ct)
```

Si llamas al runtime con valores armados a mano, pásale los servicios con `values.WithServices(sp)`;
`Request.ToGridRequestValues()` ya lo hace. El export CSV/xlsx de la librería no describe los filtros, así que no
usa las etiquetas.

---

## 📌 Columnas fijadas, reordenables, redimensionables y ocultables

```csharp
.AddColumn("sku", p => p.Sku, c => c.Header("SKU").Pinned())
```

- **Pinned** (izquierda o derecha): `position: sticky` en `th`/`td`; la columna queda visible al hacer scroll horizontal
  (la de selección siempre se fija). `.Pinned()` fija a la izquierda, `.PinnedRight()` a la derecha, y
  `WithRowActions(a => a.Pinned()...)` fija la columna de acciones a la derecha. El botón de pin de cada encabezado
  rota **sin fijar → izquierda → derecha → sin fijar** (el ícono se voltea a la derecha y la etiqueta dice el siguiente paso).
  Las fijadas se agrupan en su borde: izquierda + resto + derecha. El estado se guarda en `localStorage`, incluso
  para desfijar lo que fijó el servidor.
- **Reordenables**: arrastra el `th` para reordenar. El orden se persiste en `localStorage` por grid y viaja al servidor como `cols=field1,field2,…`; el renderer valida contra la whitelist (campos desconocidos se ignoran, los no mencionados se agregan al final en su orden por defecto).
- **Redimensionables**: arrastra el borde derecho de un encabezado; doble clic lo ajusta al contenido de la página
  visible, y `Alt+←` / `Alt+→` sobre un botón del encabezado lo cambia de a 16 px. El primer ajuste congela todas las
  columnas en su ancho actual (`table-layout: fixed`, nada salta); lo que no cabe termina en "…". El mínimo es lo que
  ocupan los botones del encabezado. Los anchos se guardan en `localStorage` por grid. `.WithColumnResize(false)` lo apaga.
- **Mostrar/ocultar**: el botón de columnas de la barra abre una lista con un checkbox por columna y "Mostrar todas"
  (la última columna visible no se puede desmarcar). La elección viaja al servidor como `hide=field1,field2,…`, así
  que filas, totales, grupos y el **export CSV** salen sin esas columnas; se guarda en `localStorage` y en la URL.
  `.WithColumnChooser(false)` lo apaga.

## 🖱️ Fila clicable y acciones por fila

```csharp
.EnableRowSelection(p => p.Sku)          // o .WithRowKey(p => p.Sku) si no quieres selección
.WithRowLink(p => $"/products/{p.Sku}", target: "_top")
.WithRowActions(a => a
    .Link("Details", p => $"/products/{p.Sku}", target: "_top")
    .Event("archive", "Archive", RowActionStyle.Danger, visible: p => p.Available))
```

- **Fila clicable** (`WithRowLink`): un clic en cualquier parte de la fila navega. Se ignoran los clics sobre los
  controles de la fila (checkbox, links, botones) y la selección de texto; `Ctrl`/`⌘`+clic y el clic central abren
  una pestaña nueva. Con teclado, `Enter` sobre una celda sin control abre el link. `target: "_top"` sale del iframe.
- **Fila que avisa** (`WithRowEvent(name)`): en vez de navegar, el clic (o `Enter`) dispara `netgrid:action` con
  `{ grid, action: name, key }`, igual que una acción `Event`: para que la página abra un panel o un diálogo sin salir
  del grid. Necesita `WithRowKey`; una fila es un link o un evento, no las dos cosas.
- **Acciones** (`WithRowActions`): columna al final con los links y botones de cada fila.
  - `Link(label, href, target?)` → un `<a href>` normal.
  - `Event(name, label)` → un botón que dispara `netgrid:action` con `{ grid, action, key }` en la raíz del grid
    (burbujea hasta `document`). Si el grid está en un iframe, envía el mismo payload con `postMessage` **solo** a un
    padre del mismo origen. El componente no ejecuta nada en el servidor: tu página decide (llamar a tu API, abrir un modal…).
  - `style: RowActionStyle.Danger` las pinta en rojo; `visible:` las oculta por fila; `.Header("…")` cambia el título.
  - `Event` necesita una clave de fila (`WithRowKey` o `EnableRowSelection`); sin ella el grid falla al configurarse.
- **Refrescar** después de una acción: `document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'products' } }))`,
  o desde la página anfitriona: `frame.contentWindow.postMessage({ type: 'netgrid:refresh', grid: 'products' }, location.origin)`.
- **URLs seguras:** solo se renderizan URLs relativas, `http(s)`, `mailto` y `tel`; `javascript:`, `data:` y
  `vbscript:` se descartan (en el link de la fila y en las acciones).
- Si una celda tiene varios controles, `Enter` entra en ella, `←`/`→` los recorren y `Escape` vuelve a la celda.

```js
// Página anfitriona con el grid en un iframe (ver samples/NetOpenGrid.Example/Pages/Index.cshtml)
window.addEventListener("message", (e) => {
    if (e.origin !== location.origin || e.data?.type !== "netgrid:action") return;
    // e.data.action === "archive", e.data.key === "SKU-0001"
});
```

### Detalle expandible por fila

Un botón al inicio de cada fila despliega debajo una fila a todo el ancho con el detalle que tú renderizas
(tramos de una llamada, líneas de un pedido, historial…):

```csharp
.WithRowDetail(o => $"/orders/{o.Id}/detail")   // null = esa fila no tiene detalle
```

```csharp
// Tu endpoint devuelve un fragmento HTML (o un partial de Razor)
app.MapGet("/orders/{id:int}/detail", async (int id, ShopDb db) => Results.Content(
    await OrderDetailHtml(db, id), "text/html; charset=utf-8"));
```

Pensado para el rendimiento:

- **Nada por adelantado.** Con cada fila solo viaja la URL y un botón de unos pocos bytes (el chevron es CSS,
  no un SVG por fila); el detalle no se consulta ni se renderiza hasta que alguien expande la fila.
- **Una petición por detalle.** El fragmento se pide al primer clic y queda en una caché LRU del cliente
  (50 fragmentos por grid): colapsar y volver a expandir no vuelve al servidor. Colapsar mientras carga cancela
  la petición (`AbortController`).
- **Sobrevive a los re-renders.** Las filas abiertas siguen abiertas al ordenar, filtrar, refrescar o al volver
  un bloque del scroll virtual, y se reinsertan desde la caché sin parpadeo. En modo paginado, las filas que
  salen de la página se olvidan.
- **Sin coste en Alpine.** El botón no lleva directivas: un único listener delegado en el `<tbody>` atiende todas
  las filas, y el runtime solo cambia `aria-expanded`.
- `netgrid:refresh` vacía la caché (los datos cambiaron) y vuelve a pedir los detalles abiertos.

Comportamiento:

- Clic en el botón, o en cualquier parte de una fila sin `WithRowLink`/`WithRowEvent`. Con teclado, `Enter`
  sobre la fila (si no tiene link ni evento) o `Espacio` (si no tiene selección).
- La columna del botón queda fijada a la izquierda y el panel del detalle se ajusta al ancho visible de la
  tarjeta, así se ve completo aunque la tabla tenga scroll horizontal.
- La petición lleva el header `X-NetGrid-Detail: true` (útil para devolver un partial sin layout). Si falla,
  la fila muestra un mensaje con "Reintentar". Los atributos `hx-*` del fragmento funcionan.
- El fragmento es HTML de confianza, como `RawCellHtml`: escapa lo que venga del usuario.
- Textos localizados: `detail.header`, `detail.toggle.aria`, `detail.loading`, `detail.error`, `detail.retry`.

#### Maestro-detalle: el detalle en un panel de tu página

Con un segundo argumento, el detalle no se abre debajo de la fila: va a un elemento de tu página, y hay **una
fila activa** a la vez. Es el patrón de «resumen arriba, líneas abajo», y lo que va en el panel suele ser otro
grid.

```csharp
// Maestro: una fila por país. El detalle va a #country-orders, un elemento de TU página.
.AddGrid<CountryTotal>("countries", o => o
    .WithUrlState(GridUrlState.Prefixed("countries"))
    .WithRowKey(c => c.Country)
    .AddColumn(c => c.Country, c => c.Aggregate(GridAggregate.Count))
    .AddColumn(c => c.Total, c => c.Aggregate(GridAggregate.Sum))
    .WithRowDetail(c => $"/countries/{Uri.EscapeDataString(c.Country)}/orders", "#country-orders"), …)

// Detalle: un grid como cualquier otro. Toma "country" de la ruta bajo la que está montado.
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

// El fragmento que el maestro pide al activar una fila
app.MapGet("/countries/{country}/orders", async (HttpRequest request, IServiceProvider services) => Results.Content(
    await services.GetRequiredKeyedService<IGridRuntime>("lines").RenderFragmentAsync(request.ToGridRequestValues()),
    "text/html; charset=utf-8"));
```

```html
<section>@countries</section>
<section id="country-orders"></section>   <!-- la página lo renderiza vacío; el maestro lo llena -->
```

- **El destino** es un selector CSS de un elemento que tu página renderiza **fuera** del grid. Si no está, el
  navegador lo dice con un `console.error` y la fila no se activa.
- **Activar una fila** (su botón, un clic en la fila, el teclado) pide su fragmento y lo pone en el panel.
  Activar otra lo reemplaza; activar la misma lo vacía. La fila activa lleva `data-detail-active` (los temas la
  resaltan) y su botón `aria-expanded="true"`. Mientras carga, el panel lo dice; si falla, ofrece «Reintentar».
- **Cambiar rápido de fila** cancela las peticiones anteriores: solo llega la última. Los fragmentos ya
  vistos quedan en la misma caché de 50.
- **El grid del detalle es un grid normal**: se inicia al entrar al panel y, cuando el panel se reemplaza o se
  vacía, termina lo suyo (peticiones canceladas, parámetros fuera de la URL) antes de que llegue el siguiente.
- **Contexto de ruta.** El detalle se monta bajo una ruta con el id del padre
  ([parámetros de contexto](#-parámetros-de-contexto-y-montaje-por-ruta)): sus `/rows`, `/values` y `/export`
  salen de ahí y no se le puede cambiar el padre desde la query. Ponle `WithMinHeight("")`.
- **La URL recuerda la fila activa** en `detail` (bajo el prefijo del maestro: `countries.detail=…`), y el
  estado del grid del detalle bajo el suyo (`lines.sort=…`): recargar o compartir el enlace abre lo mismo. La
  petición del fragmento lleva `X-NetGrid-Detail: true`, y con eso `ToGridRequestValues()` renderiza el grid
  del detalle sin la URL de la página; el grid aplica lo que la URL tiene para él al iniciar (una petición
  `/rows`). Un grid de detalle sin `WithUrlState` queda fuera de la URL (`None`).
- **Nunca se pide una URL que venga de la dirección.** Al cargar, `detail` solo se reabre si una fila que el
  servidor renderizó tiene exactamente esa URL en su `data-detail`; lo que se pide es la URL de la fila. Si
  ninguna la tiene (otro filtro, un enlace hecho a mano), el parámetro se quita sin pedir nada.
- **Ordenar, filtrar o paginar el maestro** deja el panel como está y vuelve a marcar la fila activa si sigue
  entre las filas. `netgrid:refresh` del maestro tampoco toca el panel (vacía la caché de fragmentos); sin
  `grid`, el mensaje llega también al grid del detalle, que refresca sus filas sin perder su estado.
- **`netgrid:detail`** sale en el root del maestro (y por `postMessage` desde un iframe) cada vez que el
  usuario abre o cierra el detalle: `{ grid, url, key, open }`. `key` es la clave de la fila (`WithRowKey` o
  `EnableRowSelection`; `null` si el grid no tiene). Al cambiar de fila sale un solo evento, el `open: true` de
  la nueva. Reabrir desde la URL al cargar no lo dispara.

Como el tema solo compila las clases que emite el renderer, los temas traen **bloques para armar el detalle**
(funcionan en claro y oscuro, junto con los badges):

| Clase | Para qué |
|---|---|
| `ng-detail` | Contenedor: tarjetas en columnas que se acomodan solas al ancho |
| `ng-detail-card` · `ng-detail-wide` | Tarjeta; `wide` ocupa todo el ancho |
| `ng-detail-title` | Título de la tarjeta (mayúsculas, pequeño) |
| `ng-detail-fields` | `<dl>` de clave → valor (valor a la derecha, monoespaciado) |
| `ng-detail-table` | Tabla compacta |
| `ng-num` · `ng-mono` | Celda numérica alineada a la derecha · texto monoespaciado |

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

## ☑️ Acciones masivas

Botones propios en la barra flotante de la selección. La librería **no ejecuta nada**: cada botón solo avisa a tu
página con las claves de las filas marcadas, y tu página decide (confirmar, llamar a tu API, mostrar errores).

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

- **`AddBulkAction(name, a => ...)`**: un botón en la barra, antes de exportar, en el orden en que se declaran.
  Necesita `EnableRowSelection`. `name` admite letras, dígitos, `-` y `_`.
  - `.Label(text)`: texto del botón; pasa por `TextLocalizer`. Sin él se usa `name`.
  - `.Icon(cssClass)`: se emite tal cual como `<i class="...">`. La fuente de iconos la pone tu app (`WithStylesheet`).
  - `.Tone(...)`: `Primary` (por defecto) · `Success` · `Danger` · `Neutral`.
  - `.Confirm()`: el grid pregunta con el `confirm` del navegador antes de avisar. Apagado por defecto: lo normal es
    que confirme tu página con su propio diálogo.
  - `.When(fila => bool)`: filas a las que aplica la acción. Cada `<tr>` lleva `data-bulk="post approve"` con las que
    admite, y el botón solo se habilita cuando **todas** las filas marcadas la admiten (si no, queda deshabilitado
    con un `title` que lo explica).
- **`RowSelectable(fila => bool)`**: una fila que no cumple se dibuja con el checkbox deshabilitado (y un `title`),
  y "seleccionar todo" la salta. No lleva `data-id`, así que nunca aparece en los eventos.
- **`RowSelectionWhen(contexto => bool)`** (1.16): la selección, solo para algunos usuarios. Recibe los servicios de la
  petición y los parámetros de contexto; quien no cumple ve el grid como si no tuviera selección, también al paginar.
  Solo da forma a la página: autorice los endpoints a los que llaman sus acciones.

  ```csharp
  .RowSelectionWhen(c => c.Services.GetRequiredService<IHttpContextAccessor>().HttpContext!.User.IsInRole("Admin"))
  ```
- **`WithSelectionExport(false)`** (1.16): quita «Exportar CSV» de la barra de selección. Ese botón hace un
  `POST …/export` que atiende su aplicación; si no lo tiene, quítelo. El export de la barra de herramientas no cambia.

### Eventos que salen del grid

Se disparan en la raíz del grid con `bubbles` (llegan hasta `document`). Dentro de un iframe, el mismo payload va
además con `postMessage` al padre, con `{ type, ...detail }`.

| Evento | `detail` | Cuándo |
|---|---|---|
| `netgrid:bulk-action` | `{ grid, action, keys, count }` | Clic en un botón de la barra |
| `netgrid:selection` | `{ grid, keys, count }` | Cada vez que cambia la selección: marcar o desmarcar una fila, "seleccionar todo", limpiar, y (con alcance `Page`) el vaciado al cambiar de página, orden, filtros o búsqueda |
| `netgrid:action` | `{ grid, action, key }` | Acción `Event` de una fila (ya existía) |
| `netgrid:state` | `{ grid, urlPrefix, query, filters, q, sort, page, pageSize, cursor, groupBy }` | Cada vez que el grid cambia de estado y reescribe la URL: un filtro desde el encabezado, un chip que se quita, la búsqueda, el orden, otra página o tamaño de página, agrupar, ocultar o reordenar columnas |

**`netgrid:state`** es para la página que aloja el grid y tiene cosas que dependen de sus filtros (una barra de
filtros propia, un enlace de exportar, un total): en vez de vigilar la URL, escucha el evento.

```js
document.addEventListener('netgrid:state', (e) => {
  const { grid, query, filters } = e.detail;
  if (grid !== 'calls') return;
  exportLink.href = `/c/acme/grids/calls/export${query ? '?' + query : ''}`;
  typeSelect.value = filters.find((f) => f.field === 'callTypeId')?.values?.[0] ?? '';
});
```

| Campo | Contenido |
|---|---|
| `grid` | Id del grid |
| `urlPrefix` | El prefijo del grid en la URL (`"orders"`), o `null` si no tiene: usa los parámetros planos o no usa la URL ([varios grids](#-varios-grids-en-una-página)) |
| `query` | La query del grid tal como queda en la URL, sin `?` y **sin los parámetros de tu página** (`pageSize=25&sort=extension%3Aasc&filter=…`). Lleva todo lo que el grid escribe en la URL, también `cols`, `hide` y `expand`, y casi siempre `pageSize`: un grid sin filtros, orden ni búsqueda queda en `pageSize=25` |
| `filters` | `[{ field, op, value, values? }]`. `value` es el texto del filtro como va en la URL; `values`, solo en `in`, sus elementos ya separados |
| `q` | Texto de la búsqueda global (`''` si no hay) |
| `sort` | `[{ field, dir }]`, en orden de prioridad |
| `page` / `pageSize` | Página (grids con páginas numeradas) y tamaño de página |
| `cursor` | Grids con keyset: la posición opaca de la página (`''` en la primera) |
| `groupBy` | Campos de agrupamiento |

Ocultar o reordenar columnas y desplegar un grupo también disparan el evento, pero no tienen campo propio: esos
cambios se ven solo en `query`.

- **Una vez por cambio.** Se compara la query del grid con la última avisada: volver a cargar la misma vista (el
  mensaje `netgrid:refresh`, un reintento) no dispara nada.
- **No en el primer render**, ni cuando htmx vuelve a insertar el grid: ahí la página ya conoce la URL.
- **Cuándo sale.** Justo al reescribirse la URL, antes de que llegue la respuesta de `/rows`: `location.search` ya
  coincide con `query`, las filas todavía no. Si el servidor rechaza un cursor (`X-Grid-Cursor-Rejected`), sale
  un segundo evento con el estado corregido.
- Dentro de un iframe llega al padre como `{ type: 'netgrid:state', grid, query, … }`.
- Un grid maestro avisa además la fila cuyo detalle se abre o se cierra con `netgrid:detail`
  (`{ grid, url, key, open }`): ver [Maestro-detalle](#maestro-detalle-el-detalle-en-un-panel-de-tu-página).

### Mensajes que acepta el grid

Como evento DOM en el `document` del grid (`document.dispatchEvent(new CustomEvent(type, { detail }))`) o con
`postMessage` desde el padre. Sin `grid`, el mensaje vale para todos los grids del documento.

| Mensaje | Datos | Qué pasa con la selección |
|---|---|---|
| `netgrid:clear-selection` | `{ grid }` | Se vacía (y se dispara `netgrid:selection` con `count: 0`) |
| `netgrid:busy` | `{ grid, busy: true \| false }` | No se toca. Mientras `busy`, toda la barra queda deshabilitada (acciones, exportar y limpiar) |
| `netgrid:refresh` | `{ grid, keepSelection? }` | Se conserva, quitando las claves que estaban a la vista y ya no están en las filas nuevas (borradas, o que dejaron de ser seleccionables). Con `keepSelection: false` se vacía |
| `netgrid:activate` | `{ grid }` | No se toca. Carga ya un grid con [carga diferida](#-carga-diferida) que aún no se ha visto; en cualquier otro no hace nada |

Mientras tu página trabaja, la barra **no** se bloquea sola: pide `busy: true` si lo necesitas.

### Alcance de la selección

```csharp
.EnableRowSelection(e => e.Id.ToString("D"))
.WithSelectionScope(GridSelectionScope.Page)   // por defecto: GridSelectionScope.All
```

- **`All` (por defecto)**: la selección se mantiene al cambiar de página, orden, filtros o búsqueda, y la barra
  cuenta todo lo marcado. Los eventos pueden traer claves de filas que **no están a la vista**.
  - Los botones con `When` siguen funcionando: el grid recuerda qué acciones admitía cada fila cuando estuvo en
    pantalla. Si el estado de una fila cambia mientras está fuera de vista, ese dato se actualiza cuando vuelve a verse.
  - Un `netgrid:refresh` solo puede descartar las claves de la página visible. Una fila borrada en otra página
    sigue en la selección hasta que envíes `netgrid:clear-selection`: tu endpoint debe tolerar claves que ya no existen.
- **`Page`**: la selección cubre solo la página que se ve. Al cambiar de página, tamaño de página, orden, filtros,
  búsqueda o agrupamiento se vacía, así que un evento **nunca mezcla claves de varias páginas**. Si la consulta no
  cambia (un refresh, mover u ocultar una columna, plegar un grupo), se mantiene y se descartan las claves cuya
  fila ya no está.
- Con scroll virtual las filas se cargan por bloques y la selección nunca se poda al hacer scroll; con `Page` se
  vacía al cambiar orden, filtros o búsqueda.

### Seguridad

- Ningún `postMessage` se envía a `'*'`: el destino es siempre el origen del propio grid, así que un padre de otro
  origen no recibe nada.
- Los mensajes entrantes de otro origen se descartan sin leerlos.
- Las claves viajan como texto, tal como las devuelve el selector de `EnableRowSelection`. El grid no las guarda
  fuera de la página ni envía nada al servidor: la acción la ejecuta tu página.

### Ejemplo con el grid en un iframe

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

Ejemplo completo y ejecutable: `samples/NetOpenGrid.Example` (`Program.cs` y `Pages/Index.cshtml`).

---

## 📤 Export server-side (CSV y Excel)

`GET /netgrid/:id/export?<contexto>` descarga el **dataset completo** (todas las páginas) con el
filtro, búsqueda, orden, orden de columnas (`cols`) y columnas ocultas (`hide`) actuales. `format=csv` (default) o `format=xlsx`.

```csharp
// sin configuración: MapNetOpenGrid() ya publica la ruta
// GET /netgrid/employees/export?filter=department:equals:Design&sort=id              → employees.csv
// GET /netgrid/employees/export?format=xlsx&filter=department:equals:Design&sort=id  → employees.xlsx
.WithExportFormats(GridExportFormats.Csv | GridExportFormats.Xlsx)   // default: los dos; None quita el export
.AddColumn(p => p.Price, c => c.ExcelFormat("\"$\"#,##0.00"))         // formato de número en Excel
```

- El toolbar trae un botón de descarga (un menú CSV / Excel si están los dos formatos) que exporta la vista actual.
- **Streaming:** las filas se escriben directo a la respuesta; la memoria no crece con el tamaño del export. Con
  `EFCoreGridDataSource<T>` es **una sola consulta** leída con `AsAsyncEnumerable` (sin `OFFSET`, sin paginar), en el
  orden del grid; las demás fuentes iteran páginas de `MaxPageSize`. Una fuente propia lo hace igual implementando
  `IGridStreamingSource<T>`. El export ignora `cursor`, `page` y `pageSize`: siempre es todo el resultado filtrado.
- **Límite:** `.WithMaxExportRows(n)` (default `100_000`; en xlsx además el tope de Excel, 1.048.575 filas). Si el resultado lo supera, responde `422` antes de empezar a escribir. Con streaming el conteo previo también está acotado (`LIMIT n+1`): no cuenta la tabla entera para decir que es demasiado.
- **Condición para exportar (1.12):** `.WithExportGuard(query => motivo)` rechaza un export que el grid no debe
  servir. Recibe la consulta ya interpretada (sin los filtros inválidos) y devuelve el mensaje, o `null` para servirlo.
  Corre antes de leer la fuente; el endpoint responde `422` con ese mensaje. Ejemplo: exigir un periodo acotado sobre
  una tabla particionada.

  ```csharp
  .WithExportGuard(q => q.Filters.Any(f => f.Field == "fecha" && f.Operator == FilterOperator.Between)
      ? null
      : "Filtre por un periodo para exportar.")
  ```

  En un grid con guarda, el botón pregunta primero (`…/export?…&check=1`, que responde `204` o el `422`). Si el export
  se rechaza (por la guarda o por el límite), el motivo aparece en el grid y el usuario no sale de la página. Si se
  sirve, el navegador va al archivo como antes, en streaming. Un grid sin guarda no cambia en nada: ni el HTML ni el
  botón.
- **Sin export para quien no puede descargar (1.14):** `Request.ToGridRequestValues().WithoutExport()` al pintar el grid
  quita el botón de la barra y el de la selección, solo en ese render. No cierra el endpoint: eso va en su autorización
  (`MapNetOpenGrid().RequireAuthorization(…)`) o en `WithExportGuard`.
- **Formato distinto al de pantalla:** `.ExportFormat(valor => texto)` por columna. El archivo (CSV y xlsx) lleva ese
  texto y nada más del valor, por ejemplo un número enmascarado: `c.ExportFormat(n => n[..^4] + "****")`. En xlsx la
  celda va como texto, no como el número o la fecha tipados.

**CSV** (RFC-4180)
- Los valores usan los formatters de columna (`Format`); `RawCellHtml` se ignora por seguridad.
- **UTF-8 con BOM**, para que Excel abra bien tildes y ñ.
- **Inyección de fórmulas:** las celdas que empiezan con `=` `+` `-` `@` (o tab/CR) llevan un `'` delante; los números como `-12.5` no se tocan.

**Excel (.xlsx)** — sin dependencias: el paquete SpreadsheetML se escribe directo, en streaming.
- **Celdas tipadas:** números como números, fechas como fechas de Excel (`yyyy-mm-dd`, con hora si la tiene), booleanos como
  TRUE/FALSE; enums y texto como texto. El texto va como *inline string*, que Excel nunca evalúa como fórmula.
- **Zona horaria (1.12):** una fecha de Excel no tiene zona. Con `.WithTimeZone(zona)`, un instante (`DateTime` UTC o
  `DateTimeOffset`) se escribe con la hora de esa zona, la que muestra el grid. Una fecha sin `Kind` o local queda
  igual. En CSV manda el `Format` de la columna.
- `.ExcelFormat("...")` por columna para el formato de número (moneda, porcentaje…); sin él, formato General.
- Encabezado en negrita y fijo, autofiltro, anchos estimados con la primera página y nombre de hoja = título del grid.
- Validado con el validador de Open XML SDK (0 errores) y leído con openpyxl.

---

## 🌐 i18n

Todos los labels del cliente (botones, aria-labels, operadores, contadores, rangos) pasan por
`NetOpenGridLocalizationOptions`: defaults en inglés, preset **español** incluido y override por clave.

```csharp
builder.Services.AddNetOpenGrid(
    o => { o.AssetPrefix = "/_netgrid"; },
    loc => loc.UseCulture("es")                       // preset incluido
              .Set("filter.apply", "Filtrar"));       // override fino
```

- El shell inyecta `__NETGRID__.locale` con el diccionario efectivo: Alpine renderiza chips,
  contadores y rangos con las mismas cadenas (fallbacks EN embebidos en el JS).
- ~39 claves: `search.*`, `pager.*`, `records.*`, `range.*`, `filter.*`, `select.*`, `chips.*`, `ops.*`, `pin.aria`, `theme.aria`, `export.aria`.
  Dos solo las usa el servidor: `agg.count` (la etiqueta del agregado `Count`) y `rows.loading` (la fila de un grid con carga diferida).
- Varios idiomas en el mismo host: `loc.FollowCurrentUICulture = true` elige el preset por
  `CultureInfo.CurrentUICulture` en cada render (la cultura que fija `UseRequestLocalization`), y
  `loc.TextLocalizer = t => localizer[t]` traduce lo que escribiste tú: cabeceras, título,
  subtítulo, la cabecera del CSV, el mensaje de vacío (`WithEmptyMessage`), las etiquetas de las
  acciones por fila (`Link` y `Event`), la cabecera de acciones cuando la fijas con `Header(...)` (la
  de fábrica sigue saliendo de la clave `actions.header`), los nombres de las vistas predefinidas
  (`AddView`) y las etiquetas de `WithNavLinks`. El `lang` del documento sigue la misma cultura.
- Se aplica en **cada render**, así que puedes configurar claves de recurso
  (`.WithEmptyMessage("Grid.Empty")`, `a.Link("Grid.Open", …)`) y salen en la cultura de la
  petición. Un `TextLocalizer` que devuelve el texto tal cual produce exactamente el mismo HTML que
  no tener ninguno.

---

## 🗂️ Agrupamiento por columna (anidado)

![Grid de pedidos sobre EF Core, agrupado por país con United States expandido](docs/images/orders-grouped.png)

`groupby=field1,field2,…` (hasta 3 niveles) + `expand=` para desplegar grupos. **Los grupos se paginan** (no las filas); expandir un grupo muestra sus sub-grupos o sus filas (estilo DevEx, cada nivel se expande por separado). Estado en la URL → deep-links con grupos abiertos.

```
GET /netgrid/:id/rows?groupby=department,city&expand=department=Design|city=Lima
```

- **Panel de agrupamiento** sobre la tabla: arrastra el encabezado de una columna al panel para agrupar por ella;
  arrastra un chip sobre otro para cambiar el orden de los niveles; la ✕ de cada chip quita ese nivel.
  `.WithGroupPanel(false)` lo quita y deja chips simples.
- El selector "Agrupar por..." del toolbar sigue siendo el camino con teclado.
- Headers de grupo con chevron, conteo de filas y indentación por nivel; valores vacíos → bucket "(Vacíos)".
- El header de un grupo se lee como las celdas que agrupa: muestra el `.Format(...)` de la columna (un enum
  con su nombre para mostrar, un monto o una fecha formateados) y el valor crudo sigue viajando en `expand=`.
  Sin formato, o si el formato no devuelve nada, se muestra el valor crudo.
- El orden de los grupos respeta el sort de la columna agrupada; los sorts restantes ordenan dentro de cada grupo.
- Motores: in-memory y JSON agrupan en memoria; **EF Core** agrupa en SQL: un `GROUP BY` con conteo por nivel,
  ordenado y paginado en la base, y filas solo de los grupos expandidos. Nunca trae todo el conjunto filtrado:
  agrupar millones de filas cuesta un recorrido de agregación, no cargarlas. Una columna de grupo sin selector
  de expresión vuelve al agrupamiento en memoria.
- Un grupo expandido muestra hasta `.WithMaxGroupRows(n)` filas (500 por defecto); el header conserva el
  conteo total y una nota dice cuántas se muestran.

## ➕ Agregados (SUM · AVG · MIN · MAX)

Cada columna numérica declara sus funciones y el grid decide en qué filas mostrarlas. Se calculan sobre
**todo el conjunto filtrado** (todas las páginas), no solo sobre la página visible.

```csharp
.WithAggregateRows(GridAggregateRows.Footer | GridAggregateRows.GroupHeader | GridAggregateRows.GroupFooter)
.AddColumn(p => p.Price, c => c
    .Format(v => v.ToString("C2", usd))
    .Aggregate(GridAggregate.Avg | GridAggregate.Min | GridAggregate.Max))
.AddColumn(p => p.Stock, c => c.Aggregate(GridAggregate.Sum | GridAggregate.Avg))
```

| `GridAggregateRows` | Dónde |
|---|---|
| `Header` | Fila "Total" justo debajo de los encabezados |
| `Footer` | Fila "Total" después de la última fila |
| `GroupHeader` | En la fila de cada grupo, junto a su nombre y conteo (se ve con el grupo colapsado) |
| `GroupFooter` | Fila "Subtotal …" al final de cada grupo expandido |

- Default: `Footer | GroupHeader`. `GridAggregateRows.None` las apaga; `All` las muestra todas.
- Los valores se alinean bajo su columna; las columnas sin agregados del principio se funden en la celda de la etiqueta.
- **Formato:** reutiliza el `.Format(...)` de la columna (`$1,234.50`). `AVG` sobre enteros muestra hasta 2 decimales.
  `.AggregateFormat((fn, value) => ...)` lo reemplaza.
- **Nulls:** se ignoran, como en SQL (`AVG` divide por los valores no nulos). Un conjunto vacío no muestra totales.
- **Motores:** in-memory y JSON calculan en memoria; **EF Core** y **Npgsql** hacen push-down de los totales
  a un solo `SELECT SUM(…), AVG(…), MIN(…), MAX(…)`. Los subtotales de grupo se calculan al armar el árbol de grupos.
- Solo columnas numéricas: `.Aggregate(...)` sobre otro tipo falla al configurar el grid. En EF Core la columna
  necesita el selector de expresión. `Count` es la excepción: vale en cualquier columna.
- **`GridAggregate.Count`** es el número de filas del conjunto filtrado (`COUNT(*)`, no los valores no nulos de
  la columna): `c.Aggregate(GridAggregate.Count)` en la columna bajo la que quieras verlo, sola o junto a las
  demás (`Sum | Count`). Se muestra como entero con separador de miles; `.AggregateFormat(...)` lo cambia. EF
  Core y Npgsql lo calculan en el mismo `SELECT` que el resto. Una fuente propia lo devuelve en
  `GridAggregateValues.Count`.
- **Con paginación keyset** los totales son los de todo el conjunto filtrado, en cualquier página: ver
  [Paginación keyset](#-paginación-keyset-tablas-grandes).
- Etiquetas localizadas: `agg.sum`, `agg.avg`, `agg.min`, `agg.max`, `agg.count`, `agg.total`, `agg.subtotal`.

## ⌨️ Teclado y accesibilidad

El cuerpo de la tabla es **una sola parada de Tab** (tabindex móvil): los links, checkboxes y chevrons de las
filas salen del orden de Tab y se activan desde la celda.

| Tecla | Acción |
|---|---|
| `←` `→` `↑` `↓` | Moverse entre celdas (respeta `colspan` y las columnas ocultas por breakpoint) |
| `Home` / `End` | Primera / última celda de la fila |
| `Ctrl+Home` / `Ctrl+End` | Primera / última celda de la página |
| `PageUp` / `PageDown` | Página anterior / siguiente, conservando la columna |
| `Alt+←` / `Alt+→` en un encabezado | Angosta / ensancha la columna 16 px |
| `Enter` | Activa el control de la celda (link, checkbox); en una fila de grupo, lo expande o colapsa; en una fila clicable, abre su link; en una fila con detalle, lo despliega o lo oculta; con varios controles, entra en la celda |
| `Espacio` | Selecciona la fila; en una fila de grupo, lo expande o colapsa |
| `↑` en la primera fila | Sube al botón de orden de esa columna; `Enter` ordena, `Shift+Enter` suma al multi-sort |
| `↓` en un encabezado | Baja a la primera fila, en la misma columna |

- Al llegar filas nuevas (orden, página, grupo) el foco vuelve a la misma fila y columna.
- `aria-sort` en cada encabezado ordenable: `ascending` / `descending` en el orden principal, `other` en los
  secundarios de un multi-sort y `none` en el resto. La flecha ▲▼ es `aria-hidden`.
- La tabla conserva su semántica nativa (sin `role="grid"`): los lectores de pantalla siguen usando su
  propia navegación de tablas, y los botones de encabezado (orden, filtro, pin) siguen accesibles con `Tab`.

## 🔖 Vistas guardadas

Una vista es el estado del grid con nombre: orden, filtros, búsqueda, agrupamiento, orden de columnas, columnas
ocultas y tamaño de página (lo mismo que ya vive en la URL). El botón de vistas de la barra tiene tres secciones:

- **Vista por defecto**: vuelve al grid tal como está configurado.
- **Predefinidas**: las define el servidor y las ve todo el mundo.
- **Mis vistas**: cada usuario guarda la vista actual con un nombre (campo al pie del menú); quedan en su navegador
  (`localStorage`), se reemplazan si repites el nombre y se borran con ✕.

```csharp
.AddView("Delivered, biggest first", "filter=status:equals:delivered&sort=total:desc")
.AddView("Pending by country", "filter=status:equals:pending&groupby=country")
.WithSavedViews(false)   // quita "Mis vistas"; las predefinidas siguen
```

- Aplicar una vista reinicia primero todo el estado, así no se arrastra nada de la anterior (un filtro, una columna oculta).
- La vista activa lleva ✓ y el botón se resalta. La página y el tamaño de página no cuentan para saber cuál está activa.
- Las predefinidas se **validan al construir el grid**: nombres (1-60 caracteres, únicos), parámetros permitidos
  (`sort · filter · q · groupby · expand · cols · hide · pageSize`) y que cada campo sea una columna. Un error ahí
  lanza `GridConfigurationException` al arrancar, en vez de mostrar en silencio otra cosa.
- Los anchos y los pines siguen siendo por navegador, no por vista.

## 📜 Scroll virtual

Para listas largas, en vez del paginador: un área con scroll de alto fijo donde las filas llegan del servidor por
bloques mientras bajas, y en el DOM solo quedan los bloques cerca de lo que ves.

```csharp
.WithVirtualScroll(blockSize: 100, height: "70vh")
```

- Cada bloque es una página del endpoint de siempre (`/rows?page=N&pageSize=blockSize`), así que funciona igual con
  in-memory, JSON, EF Core y Npgsql. El tamaño de página pasa a ser el del bloque.
- En el DOM quedan el bloque visible y uno a cada lado; el resto son filas espaciadoras con la altura medida de cada
  bloque (o estimada hasta medirlo), así la barra de scroll representa el total. Los bloques lejanos también se
  descartan de memoria.
- El encabezado queda fijo arriba. Los totales de arriba salen solo en el primer bloque y los de abajo solo en el último.
- Cambiar orden, filtros o búsqueda vuelve al principio y cancela los bloques que estaban en camino.
- Teclado: las flechas cruzan bloques; `PageUp`/`PageDown` avanzan una pantalla y `Ctrl+Home`/`Ctrl+End` van a la
  primera/última fila del total, cargando lo necesario.
- Con agrupamiento el grid vuelve a paginar (los grupos expandibles no tienen alturas uniformes).
- El contenedor lleva `overflow-anchor: none`: sin eso, Chrome "corrige" el scroll al cambiar los bloques y salta al final.

---

## 🚫 Lo que no se combina

| Combinación | Qué pasa | Qué hacer |
|---|---|---|
| Paginación keyset con agrupamiento | `groupby` se ignora y el selector no se muestra: un grupo es un conteo de toda la tabla | Un grid con páginas numeradas para las vistas agrupadas |
| Paginación keyset con scroll virtual | Error al construir el grid | Uno u otro |
| Un grid dentro de la **fila** de detalle de otro grid (`WithRowDetail(url)`) | No está soportado: varias filas abiertas a la vez darían varios grids con el mismo `id` | [Maestro-detalle](#maestro-detalle-el-detalle-en-un-panel-de-tu-página): `WithRowDetail(url, target)` |
| Varios detalles abiertos a la vez en el panel de un maestro | El panel muestra un detalle: activar otra fila lo reemplaza | El detalle en la fila (`WithRowDetail(url)`) para comparar varias, con HTML propio |
| `Sum`, `Avg`, `Min` o `Max` en una columna no numérica | Error al configurar el grid | `Count` sí vale en cualquier columna |

---

## 📚 Referencia de configuración

### `GridOptionsBuilder<T>`

| Método | Default | Descripción |
|---|---|---|
| `.WithId(id)` | — | **Requerido.** `^[A-Za-z][A-Za-z0-9_-]{0,63}$` |
| `.WithTitle / .WithSubtitle` | `"Data grid"` | Encabezado del shell |
| `.WithDefaultPageSize(n)` | `25` | Se clampéa a `[1, MaxPageSize]` |
| `.WithMaxPageSize(n)` | `500` | Techo duro del servidor |
| `.WithMaxGroupRows(n)` | `500` | Filas que muestra un grupo expandido |
| `.WithPageSizeChoices([...])` | `[10,25,50,100]` | Se ordenan y deduplican |
| `.WithDebounce(ms)` | `300` | Búsqueda global |
| `.WithTheme(name)` | `"grid"` | Compila a `netopengrid-{name}.css` |
| `.WithBrandColor(color)` | `BrandColor` global | Color de marca (paso 600) de este grid; [ver Temas](#-temas-tailwind-v4) |
| `.WithStylesheet(url)` | — | Hoja extra tras el tema y las globales; relativa o `http(s)`; repetible |
| `.WithMinHeight(css)` | `"64rem"` | ≈25 filas; evita el colapso al filtrar. `""` lo desactiva |
| `.WithEmptyMessage(msg)` | `"No records found."` | Estado vacío centrado |
| `.WithMaxExportRows(n)` | `100000` | Tope del export (CSV y xlsx); por encima responde `422` |
| `.WithKeysetPaging(k => ...)` | off | [Paginación keyset](#-paginación-keyset-tablas-grandes): `.Ascending(expr)` · `.Descending(expr)` (terminar en clave única) · `.WithCountCap(n)` · `.NullsSortAs(GridKeysetNulls)` |
| `.WithContextParameters(nombres)` | `[]` | [Parámetros de contexto](#-parámetros-de-contexto-y-montaje-por-ruta) que el grid toma de la ruta; llegan a la fuente en `GridQuery.Context` |
| `.WithFilterValuesLimit(n)` | `200` | Valores que muestra una lista de filtro (con EF Core el resto se busca en el servidor) |
| `.WithFilterValuesScanLimit(filas)` | — | La lista de valores mira solo las primeras `filas` filas filtradas, sin conteos |
| `.WithTimeZone(zona)` | UTC | Zona en que se leen los extremos de fecha sola de un rango sobre fecha y hora |
| `.AddView(name, query)` | — | Vista predefinida (validada al construir) |
| `.WithSavedViews(bool)` | `true` | Los usuarios guardan sus propias vistas |
| `.WithExportFormats(formats)` | `Csv \| Xlsx` | Formatos del botón y del endpoint de export |
| `.WithColumnResize(bool)` | `true` | Tiradores para redimensionar columnas |
| `.WithColumnChooser(bool)` | `true` | Menú para mostrar/ocultar columnas |
| `.WithSearch(bool)` | `true` | Cuadro de búsqueda global; sin él, `q` se ignora |
| `.WithThemeToggle(bool)` | `true` | Botón claro/oscuro; apágalo si la página anfitriona maneja el tema (el grid sigue su `.dark`) |
| `.WithHeadingLevel(n)` | `1` | Nivel del encabezado del título (1–6); `2` si la página anfitriona ya tiene su `<h1>` |
| `.WithVirtualScroll(blockSize, height)` | off | Scroll virtual por bloques en vez de paginador |
| `.WithGroupPanel(bool)` | `true` | Panel para agrupar arrastrando encabezados |
| `.WithAggregateRows(rows)` | `Footer \| GroupHeader` | Filas donde se muestran los agregados |
| `.EnableRowSelection(keyFn)` | off | Barra flotante + export; `keyFn` debe ser estable y único |
| `.WithSelectionScope(scope)` | `All` | `All`: la selección sobrevive a página, orden y filtros · `Page`: solo las filas visibles |
| `.RowSelectionWhen(fn)` | todos | Peticiones que pueden seleccionar filas; el resto ve el grid sin selección |
| `.WithSelectionExport(bool)` | `true` | «Exportar CSV» en la barra de selección (su `POST …/export` lo atiende la aplicación) |
| `.RowSelectable(fn)` | todas | Filas que se pueden seleccionar; el resto lleva el checkbox deshabilitado |
| `.AddBulkAction(name, a => ...)` | — | Botón en la barra de selección: `.Label` · `.Icon` · `.Tone` · `.Confirm` · `.When` |
| `.WithRowKey(keyFn)` | — | Clave de fila sin activar la selección (la usan las acciones `Event`) |
| `.WithRowLink(hrefFn, target?)` | — | Toda la fila es clicable |
| `.WithRowEvent(name)` | — | El clic en la fila dispara `netgrid:action` (excluye `WithRowLink`) |
| `.WithRowDetail(urlFn)` | — | Detalle expandible por fila, cargado bajo demanda desde `urlFn(fila)` |
| `.WithRowDetail(urlFn, target)` | — | [Maestro-detalle](#maestro-detalle-el-detalle-en-un-panel-de-tu-página): el detalle de la fila activa va al elemento de tu página que selecciona `target` (`"#panel"`) |
| `.WithUrlState(GridUrlState)` | `Root` | Qué parte de la URL es del grid: `Root` · `Prefixed("orders")` · `None` ([varios grids](#-varios-grids-en-una-página)). Por render: `values.WithUrlState(...)` |
| `.WithDeferredLoad()` | off | [Carga diferida](#-carga-diferida): sin consulta al renderizar; las filas se piden cuando el grid se ve. Por render: `values.WithDeferredLoad()` |
| `.WithRowActions(a => ...)` | — | Columna de acciones: `.Link(...)`, `.Event(...)`, `.Header(...)` |
| `.WithNavLinks(...)` | `[]` | Navegación del shell |

### `GridColumnBuilder<T, TKey>`

| Método | Default | Descripción |
|---|---|---|
| `.Header(text)` | nombre humanizado | `birthDate` → "Birth date" |
| `.Selector(Func)` / `.Selector(Expression)` | — | La expresión se compila **una vez** aquí (y se conserva para push-down EF) |
| `.Format(Func<TKey,string?>)` | `DefaultValueFormatter` | Invariant culture, sin boxing |
| `.RawCellHtml(Func<T,string?>)` | — | ⚠️ HTML de confianza (badges); lo demás siempre se escapa |
| `.Sortable / .Filterable / .Searchable` | `true/true/auto` | `auto`: búsqueda solo en columnas de texto |
| `.AllowedOps(FilterOpSet)` | `All` | Se **intersecta** con lo soportado por el tipo |
| `.Comparer / .Parser / .SearchMatch` | built-ins | Overrides sin reflexión |
| `.Align / .WidthCss / .Visible` | `Start/–/true` | Presentación. Una columna oculta sigue siendo filtrable y da nombre a su chip |
| `.FilterValueLabels(async (ctx, ct) => …)` | — | Etiquetas `crudo → texto` para los valores de los filtros activos (chips) y para la lista de valores del checklist; una llamada por columna y request |
| `.Pinned() / .PinnedRight()` | — | Fija la columna al borde izquierdo / derecho |
| `.DataType(...)` | inferido | `Text · Numeric · Date · Boolean · Enum · Unknown` |
| `.ExcelFormat(numFmt)` | General | Formato de número de la columna en el export xlsx |
| `.ExportFormat(Func<TKey,string?>)` | el `Format` de la columna | Texto de la columna en CSV y xlsx cuando debe diferir de la pantalla (enmascarar) |
| `.WithRangeFilter()` | off | Añade `between` (rango inclusivo) a una columna numérica o de fecha |
| `.FilterEditor(GridFilterEditor)` | `Auto` | `Operators`: operador + valor en una columna de texto · `ValueList`: checklist |
| `.Aggregate(GridAggregate)` | `None` | `Sum \| Avg \| Min \| Max`; solo columnas numéricas |
| `.AggregateFormat(Func<GridAggregate,decimal,string?>)` | el `Format` de la columna | Formato propio para los agregados |

### Assets (servidos por el componente, embebidos en el ensamblado)

| Opción | Default | Descripción |
|---|---|---|
| `o.AssetPrefix` | `/_netgrid` | Prefijo para `netopengrid.js` + `vendor/*` + `css/netopengrid-{theme}.css` |
| `o.CssPath` | `null` | Si se asigna, sirve **tu** css de themes desde esa ruta en vez del tema embebido |
| `o.CssFilePrefix` | `netopengrid-` | Nomenclatura de tu css propio; solo aplica si `CssPath` está asignado |
| `o.BrandColor` | `null` | Color de marca (paso 600) del que cada tema deriva su escala `brand-*`; `null` = paleta del tema |
| `o.ExtraStylesheets` | `[]` | Hojas que se enlazan **después** del tema en todo documento del grid; relativas o `http(s)` |

Caché: `Cache-Control: immutable` + `?v={sha256-12}` — cero trabajo de copiado a `wwwroot` con el tema embebido por defecto.

---

## 🎛️ Tipos de columna y operadores

Los operadores ofrecidos en el popover se **intersectan** al construir las opciones:
`lo que pides ∩ preset por tipo ∩ capacidad real de la estrategia`. La UI nunca puede
pedir un operador que el motor no sepa ejecutar.

| Tipo (TKey) | Preset | Operadores |
|---|---|---|
| `string` | Text | `equals` · `not-equals` · `contains` · `starts-with` · `ends-with` · `is-empty` · `is-not-empty` |
| numéricos, `DateOnly`, `DateTime`, `DateTimeOffset` | Numeric | `equals` · `not-equals` · `gt` · `gte` · `lt` · `lte` · `between` (con `.WithRangeFilter()`) |
| `enum` | Equality | `equals` · `not-equals` |
| `bool` | Equality | `equals` · `not-equals` |
| otros (clases) | Equality | `equals` · `not-equals` (comparación textual) |

Símbolos compactos aceptados en la query: `=` `!=` `>` `>=` `<` `<=` `~` (contains).

---

## 📡 Contrato cliente ↔ servidor

| Param | Ejemplo | Notas |
|---|---|---|
| `page` | `2` | 1-based |
| `pageSize` | `25` | clamp a `MaxPageSize` |
| `sort` | `salary:desc` (repetible) | shift-click = multi-sort estable |
| `filter` | `city:contains:li` · `amount:>=100` · `status:is-empty` | whitelist por columna |
| `q` | `nico` | búsqueda global (OR sobre columnas `Searchable`) |
| `groupby` | `department,city` | agrupamiento anidado (máx 3 niveles); los grupos se paginan |
| `expand` | `department=Design\|city=Lima` | rutas de grupos desplegados (valores URL-encoded) |
| `cols` | `email,fullName` | orden de columnas (drag & drop; validado, faltantes se agregan al final) |
| `format` | `xlsx` | solo en `/export`: `csv` (default) o `xlsx` |
| `hide` | `email,city` | columnas ocultas (menú de columnas; validado, nunca oculta todas) |
| `cursor` | `eyJkIjoibiIs…` | solo grids con paginación keyset: posición opaca que devolvió la página anterior; inválido = primera página |
| `search` | `bo` | solo en `/values`: filtra la lista de valores en el servidor (máx. 100 caracteres). Busca en la etiqueta cuando el valor la tiene |
| `<prefijo>.<param>` | `orders.sort=total:desc` | solo en la URL de la página: los mismos parámetros para un grid con `GridUrlState.Prefixed` ([varios grids](#-varios-grids-en-una-página)). A `/rows`, `/values` y `/export` llegan sin prefijo |
| `detail` | `/countries/Peru/orders` | solo en la URL de la página de un grid [maestro](#maestro-detalle-el-detalle-en-un-panel-de-tu-página): la fila activa. Nunca viaja a los endpoints del grid |

**Respuesta** (fragmento `<tbody>` + headers):

| Header | Significado |
|---|---|
| `X-Grid-Total` | Total tras filtro (no paginado) |
| `X-Grid-Page` / `X-Grid-Page-Size` | Página servida (normalizada) |
| `X-Grid-Page-Count` | Total de páginas |
| `X-Grid-Paging: keyset` | El grid pagina por keyset; los cuatro siguientes solo vienen entonces |
| `X-Grid-Has-Prev` / `X-Grid-Has-Next` | `1` o `0`: hay página anterior / siguiente |
| `X-Grid-Prev-Cursor` / `X-Grid-Next-Cursor` | Cursor para pedirla (`cursor=`); ausente si no hay |
| `X-Grid-Count` | `unknown` (no se contó: `X-Grid-Total` no significa nada) · `exact` · `bounded` (con `X-Grid-Total-Capped: 1`, "más de N") |
| `X-Grid-Cursor-Rejected` | `1` cuando el cursor recibido no valía y se sirvió la primera página |
| `X-Grid-Invalid-Filters` | Campos cuyo filtro no encuentra nada porque su valor no encaja en la columna (arreglo JSON); solo si hay alguno |
| `X-Grid-Filter-Labels` | Etiquetas de los valores filtrados, JSON ASCII `{ campo: { crudo: etiqueta } }`; solo si hay alguna. `labels=0` en la query las omite |
| `Cache-Control: no-store` | Siempre fresco |

**Bloque de estado** (el `<template data-netgrid-state>` del shell y del fragmento). Tres
claves nuevas, que solo se escriben cuando aplican: un grid en `Root`, sin carga diferida y que no es detalle
escribe el mismo bloque que en 1.7.1.

| Clave | Valor | Significado |
|---|---|---|
| `url` | `"none"` · `{ "prefix": "orders" }` | Modo de URL del grid; ausente = `Root` |
| `deferred` | `true` | El servidor no pintó filas: el cliente las pide cuando el grid se ve |
| `detached` | `true` | El grid se renderizó sin la URL de la página (es el detalle de una fila): aplica al iniciar lo que la URL tenga para él |

🔗 **Deep links gratis**: el estado vive en la URL — comparte `?sort=salary:desc&filter=department:equals:design`
y el grid abre exactamente así (el shell server-renderiza esa vista y Alpine la siembra).

---

## 🧊 Modo JSON

Mismo pipeline, filas `JsonElement`. Sin reflexión: los "selectores" son nombres de propiedad.

```csharp
var options = new JsonGridOptionsBuilder()
    .WithId("orders")
    .AddColumn("customer", c => c.Searchable())
    .AddColumn("amount", c => c.AllowedOps(FilterOpSet.Numeric))
    .Build();

services.AddNetOpenGrid().AddGrid(options, (_, o) => new JsonGridDataSource(o, json));
// también: new JsonGridDataSource(o, streamLoader) · JsonGridDataSource.FromFileAsync(...)
```

Propiedades faltantes se comportan como `null` (orden inferior, `is-empty` ✓).

---

## 🎨 Temas (Tailwind v4)

```bash
./tools/build-themes.sh              # compila themes/*.css → Infrastructure/Assets/css
./tools/build-themes.sh --strict     # falla si el CLI de tailwindcss no está en el PATH
```

- La salida se compila **dentro del ensamblado** como `EmbeddedResource` y la sirve
  `MapNetOpenGrid` en `{AssetPrefix}/css/netopengrid-{tema}.css`. Las apps que consumen
  el paquete no necesitan `wwwroot` ni Tailwind. `tools/pack.sh` siempre usa `--strict`,
  así que nunca se publica un paquete sin CSS compilado.
- Los themes usan `@source "../src"`: **Tailwind escanea el C# del renderer** y detecta las clases
  que emite el servidor — por eso no hay CSS muerto ni safelist manual.
- `@custom-variant dark (&:where(.dark, .dark *))` + toggle persistido en `localStorage`
  (script anti-FOUC inline en el shell).
- Crea el tuyo copiando `themes/grid.css` y ajustando `@theme { --color-brand-*: … }`. Para solo
  cambiar el color no hace falta: basta `--ng-brand` (abajo).

### Adaptar el grid a la identidad de tu app

Sin copiar ni parchear el tema compilado: un color y, si hace falta, una hoja pequeña que se
carga **después** del tema.

```csharp
builder.Services.AddNetOpenGrid(assets =>
{
    assets.BrandColor = "#0d9488";                          // el brand-600 de tu app
    assets.ExtraStylesheets.Add("/css/grid-overrides.css"); // después del tema: tus reglas ganan
})
.AddGrid<Trunk>("trunks", o => o
    .WithBrandColor("oklch(0.600 0.118 185)")               // por grid: gana sobre el global
    .WithStylesheet("/css/trunks-grid.css")                 // por grid: después de las globales
    /* ...columnas... */, (_, opts) => /* ... */);
```

- **Un solo valor.** `--ng-brand` es el paso 600 (botón primario, enlaces, anillos de foco). Cada
  tema deriva los demás pasos (`--color-brand-50…900`, los que leen las utilidades) con
  `color-mix(in oklch, …)` hacia blanco o hacia negro, así que el modo claro y el oscuro siguen
  cuadrando. Sin `BrandColor` el tema conserva **su paleta exacta**, no una aproximación.
  Desde CSS también vale: `:root { --ng-brand: #0d9488; }`, y un paso suelto se afina con
  `--ng-brand-700: …`.
- `BrandColor` / `WithBrandColor` aceptan `#rgb`, `#rrggbb`, `#rrggbbaa`, un nombre (`teal`) o una
  función de color sin anidar (`rgb()`, `hsl()`, `hwb()`, `lab()`, `lch()`, `oklab()`, `oklch()`,
  `color()`). Cualquier otra cosa —`;`, llaves, `<`, comillas, `url(`, `var()`— lanza
  `GridConfigurationException` al configurar: el valor va dentro de un `<style>`.
- Orden en el `<head>` del documento del grid: el `<link>` del tema, `<style>:root{--ng-brand:…}</style>`,
  las `ExtraStylesheets` globales y las `WithStylesheet` del grid. Vale igual con el grid dentro de un
  iframe (`/netgrid/{id}?embed=1`), que es su propio documento. `GridAssetTags.Head` lleva el color y
  las hojas globales para una página anfitriona con grids incrustados.
- Las hojas extra son URL relativas o `http(s)` (las reglas de los enlaces de fila, sin `mailto:` ni
  `tel:`); otra cosa lanza al añadirla.

**Badges semánticos.** Tailwind solo conserva las clases que emite el renderer, así que una celda
`RawCellHtml` no puede contar con `bg-teal-100`. Estas clases son el contrato, en **todos** los temas
y con su variante oscura:

| Clase | Para |
|---|---|
| `badge` | la base (forma y tamaño; la define cada tema) |
| `badge-success` | activo, correcto |
| `badge-warning` | pendiente, requiere atención |
| `badge-danger` | fallido, suspendido |
| `badge-info` | informativo |
| `badge-neutral` | deshabilitado, inactivo |
| `badge-brand` | con el color de marca (sigue a `--ng-brand`) |

```csharp
.AddColumn("status", t => t.Status, c => c.RawCellHtml(t => t.Status switch
{
    TrunkStatus.Active    => "<span class=\"badge badge-success\">Active</span>",
    TrunkStatus.Suspended => "<span class=\"badge badge-warning\">Suspended</span>",
    TrunkStatus.Failed    => "<span class=\"badge badge-danger\">Failed</span>",
    _                     => "<span class=\"badge badge-neutral\">Disabled</span>",
}))
```

Los nombres anteriores siguen como alias: `badge-delivered` = success, `badge-pending` = warning,
`badge-cancelled` = danger, `badge-shipped` = info, `badge-muted` = neutral.

### Dentro del Tailwind (y la CSP estricta) de la app anfitriona

Una app con su propio Tailwind 4 y una sola hoja puede importar el tema compilado en vez de servirlo aparte. Copia
dos archivos a su proyecto: el tema (los bytes de `EmbeddedGridAssets.Themes["grid"]`) y su lista de utilidades
(`EmbeddedGridAssets.ThemeUtilities["grid"]`, desde 1.9.1), los dos de la misma versión del paquete:

```css
@layer theme, base, components, utilities;
@import "tailwindcss/theme.css" layer(theme);
@import "tailwindcss/preflight.css" layer(base);
@import "./netopengrid-grid.css";                 /* entre la base y las utilidades de la app */
@import "tailwindcss/utilities.css" layer(utilities);
@source "./netopengrid-grid.txt";                 /* las utilidades del grid, en el orden de la app */
@source not "./ruta/al/netopengrid.js";           /* sus clases ya vienen en el tema */
```

- Con un solo `@import "tailwindcss"` las utilidades de la app quedan **antes** que las del grid y,
  por ejemplo, un `.hidden` del grid tapa un `lg:flex` de la app. Partido así, en cada capa la app va
  después y gana.
- **La lista de utilidades no es opcional** si la app usa Tailwind. Una utilidad que usan los dos
  (`bg-neutral-50`, `border-neutral-200`, `text-neutral-600`…) la vuelve a emitir el build de la app, después del
  tema, en la misma capa y con la misma especificidad, y tapa la variante `dark:` del grid: la cabecera y los bordes
  del grid quedan claros en modo oscuro. Con la lista como fuente, el build de la app emite todas las utilidades
  del grid, ordenadas con las suyas (base y después variantes). Se copia otra vez con el tema en cada versión.
- Las clases de componente del tema (`.btn-ghost`, `.badge`, `.chip`…) solo aplican dentro de un
  grid (`[data-netgrid]` en su raíz): las de la app con el mismo nombre no cambian.
- El modo oscuro es `.dark` en `<html>`: si la app usa otro mecanismo, que lo refleje y apague el
  botón del grid con `.WithThemeToggle(false)`.
- Con htmx y `allowScriptTags: false` (lo que pide una CSP estricta) htmx quita los `<script>` del
  contenido que intercambia; por eso el estado del grid viaja en `<template data-netgrid-state>`
  (desde 1.6.2) y el grid funciona aunque llegue por `hx-boost`.

---

## 🏎️ Rendimiento

| Decisión | Por qué |
|---|---|
| Delegados precompilados por columna | Cero reflexión/`Compile` en el hot path |
| Tabla de parsers cerrados (`int`, `decimal`, `DateOnly`, `Guid`…) | Sin `MakeGenericType` ni `Activator` |
| Stable multi-sort con array decorado de índices | 1 allocación, ties deterministas, sin cadenas LINQ |
| Renderer con `StringBuilder` pooled + `HtmlEncoder` directo | Cero strings intermedios por celda |
| Fragmento = solo `<tbody>` | El payload mínimo posible por interacción |
| `ValueTask` solo en la frontera de datos | Async donde importa, CPU sync por diseño |
| Assets embebidos con `?v=hash` | 1 request, caché inmutable, sin build steps |
| EF: literales parseados 1 vez e incrustados como constantes | Push-down a SQL con las mismas reglas del pipeline |

---

## 🗂️ Estructura del proyecto

```
NetOpenGrid.slnx
├─ src/
│  ├─ NetOpenGrid.Domain/              💎 modelo puro (queries, columnas, estrategias, contratos)
│  ├─ NetOpenGrid.Application/         ⚙️ builders, parser, pipeline, engine, modo JSON
│  ├─ NetOpenGrid.Infrastructure/      🛠️ runtime keyed-DI, renderer, endpoints, assets embebidos
│  ├─ NetOpenGrid.Persistence.EFCore/  🗄️ EFCoreGridDataSource<T> (push-down a SQL)
│  └─ NetOpenGrid.Host/                🖥️ demo (employees <T> + orders JSON + export CSV)
├─ samples/NetOpenGrid.Example/        📦 app Razor Pages que incrusta 3 grids (in-memory, EF Core, JSON)
├─ themes/                             🎨 fuentes Tailwind v4 (grid, midnight)
├─ tests/                              ✅ Domain · Application · EFCore · Integration
├─ tools/                              🔧 build-themes.sh/.cmd · fetch-vendor.sh · check-js.sh
```

---

## ✅ Testing

```bash
dotnet test
```

**1044 tests**: Domain (20) · Application (261) · Integration (497) · EFCore (220) · Npgsql (46).

Tres de EFCore prueban el paginador keyset contra un PostgreSQL real y solo corren si se les da uno
(crean y borran la tabla `nog_test_calls`); sin la variable se omiten:

```bash
NOG_TEST_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=…;Database=…" dotnet test
```

- **Domain**: paginado, operadores (incl. `In`), resultados.
- **Application**: builders (validación, pin, i18n-safe), parser (whitelist/clamps/símbolos/JSON `in`),
  pipeline (filtro+sort+slice, estabilidad, nulls-first), estrategias por tipo, `GridGrouper`
  (anidado/expand/paginación por grupos/blank bucket), modo JSON completo.
- **EFCore**: traducción a SQL sobre SQLite in-memory (filtros por tipo incl. `In`, búsqueda OR, orden,
  paginado, value-counts con `GROUP BY`, agrupamiento) y **paridad de resultados** contra el pipeline in-memory.
- **Integration**: HTTP real sobre `WebApplicationFactory` — sorting, filtros (operador + `in`), búsqueda,
  agrupamiento renderizado, headers de meta, deep-links (shell + `cols`), 404s, export CSV, i18n (shell ES),
  assets embebidos y salud del runtime JS (anti-regresión). Las pruebas del cliente (`Client*Tests`) ejecutan el
  `netopengrid.js` que se publica dentro de un motor JavaScript (Jint) contra el servidor de pruebas: qué
  requests manda, cómo reescribe la URL y qué eventos dispara. El DOM, Alpine y htmx son dobles.

---

## 🗺️ Roadmap

### ✅ Completado

- [x] `EFCoreGridDataSource<T>`: push-down de filtros/sort a SQL reutilizando las mismas estrategias
- [x] `NpgsqlGridDataSource<T>`: push-down a PostgreSQL con `GridSqlMap` / `GridSqlBuilder`
  - [x] `GridSqlMap.CountCap`: conteo con tope (`TotalCountIsCapped`, pager "más de N"); `GridSqlMap.SearchPredicateSql`: predicado de búsqueda propio con `@q` que reemplaza el OR de columnas `Searchable`. Las grids con scroll virtual nunca usan el tope (conteo exacto). (1.4.0)
  - [x] Ámbito por llamada (`NpgsqlGridScope`, una transacción para row-level security) y paginación keyset con `GridSqlMap.KeyColumns`. (1.9.0)
  - [x] Una base por inquilino (`NpgsqlGridDatabase`). (1.15.0)
  - [x] Selección solo para algunos usuarios (`RowSelectionWhen`) y barra sin su export (`WithSelectionExport`). (1.16.0)
  - [x] Barra sin el cuadro de búsqueda (`WithSearch(false)`). (1.17.0)
- [x] Filtros tipo Excel con conteo por valor
- [x] Columnas fijadas (pin) y reordenables
- [x] i18n de labels del cliente
- [x] Agrupamiento por columna (anidado hasta 3 niveles, expand/colapse por URL)
- [x] Export server-side genérico (CSV) como parte del componente

### 🐞 Correcciones y robustez

- [x] Export CSV: neutralizar inyección de fórmulas (celdas que empiezan con `=` `+` `-` `@` tab/CR)
- [x] Export CSV: BOM UTF-8 para que Excel abra bien tildes y ñ
- [x] Export CSV: streaming a `Response.Body` + límite configurable de filas (`MaxExportRows`)
- [x] Cliente: cada grid cancela su propia request en vuelo (`AbortController`); varios grids en una página ya no se pisan
- [x] Cliente: arrastrar columnas no reordenaba nada, y con un orden guardado el encabezado no seguía a las filas
- [x] Cliente: el botón de pin guardaba el estado pero no fijaba las celdas hasta la siguiente recarga de filas
- [x] Tema oscuro: el encabezado de una columna fijada era semitransparente y se veían las columnas de abajo
- [ ] Cliente: historial del navegador (`pushState` + `popstate`) para que "atrás" restaure la vista
- [x] A11y: `aria-sort` en encabezados ordenables
- [x] A11y: navegación por teclado entre celdas y páginas

### ✨ Features

- [x] Agregados por columna (`SUM` · `AVG` · `MIN` · `MAX`), con push-down a SQL
  - [x] En el header de la tabla y en el footer de la tabla
  - [x] En cada agrupación: header y footer del grupo
- [x] Redimensionar columnas (anchos persistidos en `localStorage`)
- [x] Menú para mostrar/ocultar columnas
- [x] Acciones por fila y fila clicable (`WithRowLink` · `WithRowActions`)
- [x] Export Excel (xlsx) en streaming
- [x] Vistas guardadas (estado de URL con nombre): predefinidas + del usuario
- [x] Drag de columnas al panel de grupos (y reordenar niveles arrastrando chips)
- [x] Pin derecho (columnas y columna de acciones)
- [x] Virtualización de filas (scroll virtual por bloques)
- [x] Identidad visual sin tocar el tema: `BrandColor` / `WithBrandColor` (`--ng-brand`), hojas extra (`ExtraStylesheets` / `WithStylesheet`) y badges semánticos en todos los temas (1.2.3)
- [x] i18n de los textos del grid: mensaje de vacío, acciones por fila, cabecera de acciones, vistas predefinidas y enlaces de navegación pasan por `TextLocalizer` (1.2.3)
- [x] Panel de agrupamiento sin borde: una banda tenue en reposo y el anillo de marca solo mientras se arrastra una columna (1.2.5)
- [x] Fila que dispara un evento en vez de navegar: `WithRowEvent` (1.2.6)
- [x] Detalle expandible por fila, cargado bajo demanda y en caché: `WithRowDetail` + bloques `ng-detail-*` en los temas (1.2.7)
- [x] Acciones masivas sobre la selección: `AddBulkAction` · `RowSelectable`, eventos `netgrid:bulk-action` y `netgrid:selection`, mensajes `netgrid:clear-selection` · `netgrid:busy` · `netgrid:refresh`. `WithSelectionScope(Page)` limita la selección a las filas visibles (1.4.3)
- [x] Chips de filtro legibles: encabezado de las columnas ocultas solo-filtro (`__NETGRID__.filterHeaders`) y etiquetas de valor resueltas en el servidor (`FilterValueLabels`, `IGridRuntime.ResolveFilterLabelsAsync`, header `X-Grid-Filter-Labels`) (1.5.0)
- [x] Un filtro con un valor que no encaja en la columna no devuelve filas en ningún motor (antes Npgsql fallaba) y su chip se marca como inválido (1.5.0)
- [x] Paginación keyset en `EFCoreGridDataSource` (`WithKeysetPaging`): sin `OFFSET` ni `COUNT`, cursor opaco validado, conteo acotado opcional (1.7.0)
- [x] Montaje bajo un grupo de rutas con parámetros y parámetros de contexto por grid (`WithContextParameters`, `EFCoreGridDataSource<T>.ForRequest`), varios montajes a la vez (1.7.0)
- [x] Filtro de rango (`WithRangeFilter`), `ILIKE` en PostgreSQL (`UseILike`), lista de valores acotada con búsqueda en el servidor, editor de filtro por columna (`FilterEditor`), formato propio para el export (`ExportFormat`) y export de EF Core en una sola consulta en streaming (1.7.0)
- [x] Lista de valores con valor y etiqueta distintos (`GridValueCount.Label`, `FilterValueLabels` también en el checklist, búsqueda por etiqueta) y evento `netgrid:state` en cada cambio de estado (1.7.1)
- [x] Varios grids por página con estado propio en la URL (`WithUrlState`: `Root` · `Prefixed` · `None`), maestro-detalle en un panel (`WithRowDetail(url, target)`, `netgrid:detail`), carga diferida (`WithDeferredLoad`, `netgrid:activate`), totales con paginación keyset y `GridAggregate.Count` (1.8.0)

### 🧪 Calidad

- [ ] Tests end-to-end del cliente JS con Playwright sobre `samples/NetOpenGrid.Example`
- [ ] Benchmarks con BenchmarkDotNet (hot path, render, pipeline in-memory)
- [ ] Tests de `NpgsqlGridDataSource` contra PostgreSQL real (Testcontainers)

---

## 📄 Licencia

[MIT](LICENSE) — úsalo, modifícalo y distribúyelo libremente; attribution incluida en el archivo.

---

<div align="center">

**NetOpenGrid** — *grids server-first para .NET 10*

`dotnet run --project samples/NetOpenGrid.Example` → `http://localhost:5188`

[![Docs: ES](https://img.shields.io/badge/docs-ES-4F46E5?style=flat-square)](README.md)
[![Docs: EN](https://img.shields.io/badge/docs-EN-9CA3AF?style=flat-square)](README.en.md)

</div>

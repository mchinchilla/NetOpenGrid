# NetOpenGrid.Example

A Razor Pages app that embeds NetOpenGrid grids in its own views, the way a real app would.

## Run

```bash
dotnet run --project samples/NetOpenGrid.Example
# http://localhost:5188
```

## Pages

| Page | Grid | What it shows |
|---|---|---|
| `/` | `products` | Typed in-memory source, computed column (`Price * Stock`), currency and date formats, status badges, pinned SKU, row selection with a selection-export endpoint, and a blank-header *Details* column that opens `/products/{sku}` |
| `/orders` | `orders` | EF Core over in-memory SQLite: filters, sorting, paging, Excel-style value counts and grouping run in SQL. Opens grouped by country; the page's query string is forwarded to the grid, so links such as `/orders?filter=status:equals:pending&sort=total:desc` are deep links |
| `/currencies` | `currencies` | JSON mode (`JsonElement` rows) with the `midnight` theme |
| `/products/{sku}` | none | Plain Razor page reached from the grid's row-action column |
| `/c/{tenant}/calls` (`acme`, `globex`) | `calls` | A customer portal's call explorer over 40,000 rows: **keyset paging** (first / previous / next, no `OFFSET`, a count bounded at 10,000) together with a **context parameter** (`tenant`) taken from the route. The grid is mounted a second time under `/c/{tenant}/grids` and rendered inline, under the strict CSP. Also a date range filter, a server-searched value list (`Extension`), text operators (`Destination`) and a masked export. The `Type` column stores an id and shows its name: the checklist and the chip read "Mobile", the URL carries `filter=callTypeId:in:["<guid>"]`. The bar above the grid listens to `netgrid:state` to keep its summary and its export link in step with the grid |
| `/strict` | `products`, `orders` | The same grids rendered inline under a strict Content-Security-Policy. `products` keeps the plain parameters and `orders` gets a prefix for this page (`?orders.sort=…`), so neither reads the other's sort or filters |
| `/multi` | `products`, `orders`, `top-customers`, `top-cities`, `top-products`, `countries`, `lines` | **Several grids in one page**, under the strict CSP. A master by country (`countries`, in memory, with a count and sums under the table) whose active row loads its orders into a panel of the page: the detail is the `lines` grid (EF Core, keyset paging, totals in SQL), mounted under `/multi/countries/{country}/grids` and rendered by `GET /multi/countries/{country}/orders`. Three "top 10" grids in tabs that query nothing until their tab is shown (deferred load), with a button that sends `netgrid:activate`. And two stacked grids, each with its own part of the URL. Reload after sorting, filtering or opening a country: the page comes back as it was |

Every grid also works standalone at `/netgrid/{id}`, for example `http://localhost:5188/netgrid/orders`.

## How the embedding works

- Each page renders `<iframe data-netgrid src="/netgrid/{id}?embed=1">`. `embed=1` drops the standalone
  chrome and makes the grid background transparent.
- The script at the end of `Pages/Shared/_Layout.cshtml` resizes every `data-netgrid` frame to its content.
  It can do that because the grid is served from the same origin.
- `wwwroot/css/site.css` styles the host pages only. The grid is styled by `wwwroot/css/netopengrid-{theme}.css`
  inside its frame, so neither stylesheet can affect the other.
- Grids use `WithMinHeight("")` because the frame, not the grid, decides the height.

## Features by file

| Feature | Where |
|---|---|
| Grid registration, EF Core wiring, seeding, selection-export endpoint | `Program.cs` |
| Humanized headers from expression columns (`ReleasedOn` becomes "Released on") | `AddColumn(p => p.ReleasedOn, ...)` |
| Blank header and trusted HTML for a row-action column | `details` column, `Header("")` + `RawCellHtml` |
| EF Core entity, `DbContext` and demo data | `Samples/Order.cs`, `Samples/ShopDb.cs`, `Samples/OrderData.cs` |
| Keyset paging + context parameter + mount under `/c/{tenant}` | grid `calls` and `app.MapGroup("/c/{tenant}").MapNetOpenGrid(...)` in `Program.cs`, `Pages/Calls.cshtml`, `Samples/Call.cs` (entity, index, demo data) |
| Value list that filters by id and shows the name (`FilterValueLabels`) | column `CallTypeId` of the grid `calls` in `Program.cs`; `CallType` and `CallData.Types` in `Samples/Call.cs` |
| Host bar that follows the grid's state (`netgrid:state`) | `Pages/Calls.cshtml` (`data-calls-bar`) and `wwwroot/strict/calls.js` |
| Per-grid URL state (`WithUrlState`), deferred load (`WithDeferredLoad`), master-detail (`WithRowDetail(url, target)`) | grids `top-*`, `countries` and `lines` and the third mount in `Program.cs`; `Pages/Multi.cshtml`; the page's tabs and its `netgrid:activate` / `netgrid:detail` handlers in `wwwroot/strict/multi.js`; `Samples/OrderSummaries.cs` |
| UI language (`en` or `es`) | `appsettings.json`, key `NetOpenGrid:Culture` |
| Host layout, navigation and frame sizing | `Pages/Shared/_Layout.cshtml` |

The component serves its own JS runtime, HTMX and Alpine.js from the assembly at `/_netgrid/*`. Only the
Tailwind theme CSS lives under `wwwroot/css`; `tools/build-themes.sh` recompiles it.

To use the published packages instead of the project references in the `.csproj`:

```bash
dotnet add package NetOpenGrid
dotnet add package NetOpenGrid.Persistence.EFCore
```

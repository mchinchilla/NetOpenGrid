using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Json;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Example.Samples;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Binding;
using NetOpenGrid.Infrastructure.Endpoints;
using NetOpenGrid.Infrastructure.Runtime;
using NetOpenGrid.Persistence;

var builder = WebApplication.CreateBuilder(args);

// The host app: plain Razor Pages. Each page embeds a grid through an <iframe src="/netgrid/{id}?embed=1">.
builder.Services.AddRazorPages();

// EF Core over an in-memory SQLite database that lives as long as the app (demo data only).
// A named shared-cache database: every DbContext opens its own connection (a SqliteConnection is
// not thread-safe, and the grid does issue concurrent requests, e.g. virtual-scroll blocks), while
// this keep-alive connection stops the in-memory database from vanishing between requests.
const string shopDb = "Data Source=netopengrid-shop;Mode=Memory;Cache=Shared";
var keepAlive = new SqliteConnection(shopDb);
keepAlive.Open();
builder.Services.AddDbContext<ShopDb>(o => o.UseSqlite(shopDb));

var usd = CultureInfo.GetCultureInfo("en-US");

// The demo orders: the database is seeded with them below, and the summaries of Pages/Multi.cshtml
// (top customers, top cities, totals by country) are computed from the same list.
var seedOrders = OrderData.Create(5000);
var countries = OrderSummaries.Countries(seedOrders);

// JSON mode: options built up front, rows are JsonElement, selectors are property names.
var currenciesOptions = new JsonGridOptionsBuilder()
    .WithId("currencies")
    .WithTitle("Currencies")
    .WithSubtitle("JSON mode, same pipeline")
    .WithTheme("midnight")
    .WithDefaultPageSize(10)
    .WithMinHeight("")                                   // the iframe sets the height
    .AddColumn("code", c => c.Header("Code"))
    .AddColumn("name", c => c.Header("Name").Searchable())
    .AddColumn("rate", c => c
        .Header("USD rate")
        .Align(ColumnAlign.End)
        .AllowedOps(FilterOpSet.Numeric))
    .Build();

builder.Services.AddNetOpenGrid(
        assets =>
        {
            assets.AssetPrefix = "/_netgrid";            // JS + HTMX + Alpine, served from the assembly
            // CssPath is deliberately left unset: the compiled themes are embedded in the
            // assembly and served from AssetPrefix/css, so a host needs no stylesheet of its own
            // and there is no vendored copy to keep in sync. Set it (e.g. "/css") only when you
            // want to serve your own build from wwwroot instead.
        },
        // Every client-facing label. "en" (default) or "es"; switch it in appsettings.json.
        loc => loc.UseCulture(builder.Configuration["NetOpenGrid:Culture"] ?? "en"))

    // 1) Typed in-memory grid: computed column, custom formats, badges, a row-action column,
    //    pinned SKU and row selection.
    .AddGrid<Product>("products", options => options
        .WithTitle("Product catalog")
        .WithSubtitle("In-memory source, precompiled delegates")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithPageSizeChoices([10, 25, 50])
        .WithDebounce(250)
        .WithMinHeight("")
        .EnableRowSelection(p => p.Sku)
        // Rows without stock cannot be picked; each bulk action only applies to some rows, so its
        // button is enabled while every selected row admits it. The buttons only raise
        // netgrid:bulk-action: the host page does the work (see Pages/Index.cshtml).
        .RowSelectable(p => p.Stock > 0)
        .AddBulkAction("discount", a => a
            .Label("Discount selected")
            .Tone(BulkActionTone.Primary)
            .When(p => p.Available))
        .AddBulkAction("relist", a => a
            .Label("Relist selected")
            .Tone(BulkActionTone.Success)
            .When(p => !p.Available))
        // Totals under the table, subtotals in each group header (visible while collapsed)
        // and after each expanded group. Computed over every filtered row, not just the page.
        .WithAggregateRows(GridAggregateRows.Footer | GridAggregateRows.GroupHeader | GridAggregateRows.GroupFooter)
        // Predefined views (menu next to the search box); users can save their own too.
        .AddView("In stock, cheapest first", "filter=available:equals:true&sort=price:asc")
        .AddView("Stock by category", "groupby=category&sort=stock:desc")
        .AddColumn("sku", p => p.Sku, c => c.Header("SKU").Pinned())
        // Expression overloads derive the field and a humanized header: Name, Category, Stock, "Released on".
        .AddColumn(p => p.Name, c => c.Searchable())
        .AddColumn(p => p.Category)
        .AddColumn(p => p.Price, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))
            .ExcelFormat("\"$\"#,##0.00")
            .Aggregate(GridAggregate.Avg | GridAggregate.Min | GridAggregate.Max))
        .AddColumn(p => p.Stock, c => c
            .Align(ColumnAlign.End)
            .Aggregate(GridAggregate.Sum | GridAggregate.Avg))
        .AddColumn("inventoryValue", p => p.Price * p.Stock, c => c
            .Header("Inventory value")
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C0", usd))
            .ExcelFormat("\"$\"#,##0")
            .Aggregate(GridAggregate.Sum))
        .AddColumn(p => p.ReleasedOn, c => c
            .Format(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
        .AddColumn("available", p => p.Available, c => c.Header("Status").RawCellHtml(p =>
            $"<span class=\"badge {(p.Available ? "badge-success" : "badge-muted")}\">{(p.Available ? "In stock" : "Sold out")}</span>"))
        // Clicking a row opens the product; target "_top" leaves the iframe.
        .WithRowLink(p => $"/products/{WebUtility.UrlEncode(p.Sku)}", target: "_top")
        // Trailing actions column: a link, and an event the host page handles (see Pages/Index.cshtml).
        // Event actions use the row key, here the SKU from EnableRowSelection.
        .WithRowActions(a => a
            .Pinned()   // actions stay on the right edge while scrolling sideways
            .Link("Details", p => $"/products/{WebUtility.UrlEncode(p.Sku)}", target: "_top")
            .Event("archive", "Archive", RowActionStyle.Danger, visible: p => p.Available)),
        (_, opts) => new InMemoryGridDataSource<Product>(opts, ProductData.All))

    // 2) EF Core grid: filters, sorting, paging, value counts and grouping run in SQL.
    //    Push-down needs the Expression overloads (o => o.Prop).
    .AddGrid<Order>("orders", options => options
        .WithTitle("Orders")
        .WithSubtitle("EF Core + SQLite, pushed down to SQL")
        .WithTheme("grid")
        .WithDefaultPageSize(15)
        .WithPageSizeChoices([15, 30, 60])
        .WithMinHeight("")
        .AddColumn(o => o.Number, c => c.Header("Order").Pinned())
        // A filter-only column: never shown, but a link (or a host filter bar) can filter by it,
        // e.g. /netgrid/orders?filter=id:equals:42. Its chip reads "Order id equals ORD-00042":
        // the header comes from here, and the number from the resolver, which gets every value of
        // the active filters in one call and uses the request's own scoped DbContext.
        .AddColumn(o => o.Id, c => c
            .Header("Order id")
            .Visible(false)
            .FilterValueLabels(async (ctx, ct) =>
            {
                var ids = ctx.Values
                    .Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (int?)null)
                    .OfType<int>()
                    .ToArray();
                var db = ctx.Services.GetRequiredService<ShopDb>();
                return await db.Orders.AsNoTracking()
                    .Where(o => ids.Contains(o.Id))
                    .ToDictionaryAsync(o => o.Id.ToString(CultureInfo.InvariantCulture), o => o.Number, ct);
            }))
        .AddView("Three orders by id (hidden filter)", "filter=id:in:[\"42\",\"43\",\"999999\"]")
        .AddColumn(o => o.Customer, c => c.Searchable())
        .AddColumn(o => o.Country)
        .AddColumn(o => o.City)
        .AddColumn(o => o.Status, c => c.RawCellHtml(o =>
            $"<span class=\"badge badge-{WebUtility.HtmlEncode(o.Status)}\">{WebUtility.HtmlEncode(o.Status)}</span>"))
        .WithAggregateRows(GridAggregateRows.Header | GridAggregateRows.GroupHeader)
        // 5,000 orders: no pager, rows load in blocks of 100 while scrolling (grouped views still page).
        .WithVirtualScroll(blockSize: 100, height: "70vh")
        .AddView("Delivered, biggest first", "filter=status:equals:delivered&sort=total:desc")
        .AddView("Pending by country", "filter=status:equals:pending&groupby=country")
        .AddColumn(o => o.Items, c => c
            .Align(ColumnAlign.End)
            .Aggregate(GridAggregate.Sum))
        .AddColumn(o => o.Total, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))
            .ExcelFormat("\"$\"#,##0.00")
            .Aggregate(GridAggregate.Sum | GridAggregate.Avg))
        .AddColumn(o => o.PlacedOn, c => c
            .Format(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
        // Expandable detail: only the URL goes out with each row; the fragment (GET /orders/{id}/detail
        // below) is fetched when a row is expanded and cached by the browser-side runtime.
        .WithRowDetail(o => $"/orders/{o.Id}/detail"),
        // sp is the root provider; the data source opens a scope per request, so the scoped DbContext is safe.
        (sp, opts) => new EFCoreGridDataSource<Order>(
            opts,
            sp,
            // OrderBy(Id) is the default order, so paging stays deterministic until the user sorts.
            scoped => scoped.GetRequiredService<ShopDb>().Orders.AsNoTracking().OrderBy(o => o.Id)))

    // 3) JSON grid.
    .AddGrid(currenciesOptions, (_, opts) => new JsonGridDataSource(opts, CurrenciesPayload.Json))

    // 4) Call explorer of a customer portal: a big table, one tenant per URL (/c/{tenant}/calls).
    //    Two things together:
    //    - Keyset paging: each page continues from the last row of the previous one (no OFFSET) and
    //      nothing counts the table; the pager is first / previous / next. The order must end in a
    //      unique key: here StartedAt DESC, then Id DESC. When the user sorts by a column, that
    //      column goes first and these two break the ties.
    //    - A context parameter: "tenant" comes from the route the grid is mounted under (see
    //      MapGroup below), never from the query string, and the source builds its query with it.
    .AddGrid<Call>("calls", options => options
        .WithTitle("Call explorer")
        .WithSubtitle("Keyset paging, tenant from the route")
        .WithTheme("grid")
        .WithDefaultPageSize(25)
        .WithPageSizeChoices([25, 50, 100])
        .WithMinHeight("")
        .WithContextParameters("tenant")
        .WithKeysetPaging(k => k
            .Descending(c => c.StartedAt)
            .Descending(c => c.Id)
            .WithCountCap(10_000))                       // the pager says "more than 10000 records"; leave it out for no count at all
        .WithFilterValuesLimit(50)                       // value lists show 50 values; the rest are found by typing
        .AddColumn(c => c.StartedAt, c => c
            .Header("Started")
            .WithRangeFilter()                           // adds "between": two date inputs
            .Format(d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)))
        .AddColumn(c => c.Extension)                     // 400 extensions: a checklist searched on the server
        .AddColumn(c => c.Destination, c => c
            .Searchable()
            .FilterEditor(GridFilterEditor.Operators)    // contains / starts with / ends with instead of a checklist
            .ExportFormat(MaskNumber))                   // the file hides the last digits; the screen does not
        .AddColumn(c => c.Direction)
        // A column filtered by id and read by name. The row and the filter carry the id of the call
        // type (filter=callTypeId:in:["7d2f1c1a-…"]), so the URL does not depend on how a type is
        // called; the checklist, its search box and the chip show the name.
        //  - FilterValueLabels gives the names: one call per request with every id to name (those
        //    of the list, or those of the active filter), on the request's own DbContext.
        //  - The cell shows the name with RawCellHtml, not with Format: Format is also the text of
        //    the value in the list, which has to stay the id.
        .AddColumn(c => c.CallTypeId, c => c
            .Header("Type")
            .FilterEditor(GridFilterEditor.ValueList)    // a Guid column gets operator + value otherwise
            .Sortable(false)                             // sorting by an id says nothing
            .RawCellHtml(c => WebUtility.HtmlEncode(c.CallType?.Name))
            .ExportFormat(id => CallData.TypeName(id))
            .FilterValueLabels(async (ctx, ct) =>
            {
                var ids = ctx.Values
                    .Select(v => Guid.TryParse(v, out var id) ? id : (Guid?)null)
                    .OfType<Guid>()
                    .ToArray();
                var db = ctx.Services.GetRequiredService<ShopDb>();
                return await db.CallTypes.AsNoTracking()
                    .Where(t => ids.Contains(t.Id))
                    .ToDictionaryAsync(t => t.Id.ToString(), t => t.Name, ct);
            }))
        .AddColumn(c => c.Trunk)                         // nullable: NULLs sort last, and paging walks through them
        .AddColumn(c => c.DurationSeconds, c => c
            .Header("Duration")
            .Align(ColumnAlign.End)
            .WithRangeFilter()
            .Format(s => TimeSpan.FromSeconds(s).ToString(@"m\:ss", CultureInfo.InvariantCulture))),
        // The query is built per request: the request's own DbContext, and the tenant of its route.
        // (On PostgreSQL add .UseILike() to match text with ILIKE instead of lower(...) LIKE.)
        (_, opts) => EFCoreGridDataSource<Call>.ForRequest(opts, request =>
        {
            var tenant = request["tenant"];
            return request.Services.GetRequiredService<ShopDb>().Calls.AsNoTracking()
                .Include(c => c.CallType)                // the name the "Type" cell shows
                .Where(c => c.Tenant == tenant);
        }))

    // 5) Several grids in one page (Pages/Multi.cshtml). "products" and "orders" above are in it too.
    //
    //    Three "top 10" grids, one per tab. Each keeps its state under its own prefix
    //    (?customers.sort=total:asc), so they do not step on each other or on the grids above; and
    //    each waits to be seen: the page is rendered with a "Loading…" row in its place and no query,
    //    and the rows are asked for when its tab is shown (or when the host sends netgrid:activate).
    .AddGrid<CustomerTotal>("top-customers", options => options
        .WithTitle("Top 10 customers")
        .WithSubtitle("Deferred: loaded when its tab is shown")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithMinHeight("")
        .WithUrlState(GridUrlState.Prefixed("customers"))
        .WithDeferredLoad()
        .AddColumn(c => c.Customer, c => c.Searchable())
        .AddColumn(c => c.Orders, c => c.Align(ColumnAlign.End))
        .AddColumn(c => c.Total, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))),
        (_, opts) => new InMemoryGridDataSource<CustomerTotal>(opts, OrderSummaries.TopCustomers(seedOrders)))

    .AddGrid<CityTotal>("top-cities", options => options
        .WithTitle("Top 10 cities")
        .WithSubtitle("Deferred: loaded when its tab is shown")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithMinHeight("")
        .WithUrlState(GridUrlState.Prefixed("cities"))
        .WithDeferredLoad()
        .AddColumn(c => c.City, c => c.Searchable())
        .AddColumn(c => c.Country)
        .AddColumn(c => c.Orders, c => c.Align(ColumnAlign.End))
        .AddColumn(c => c.Total, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))),
        (_, opts) => new InMemoryGridDataSource<CityTotal>(opts, OrderSummaries.TopCities(seedOrders)))

    .AddGrid<Product>("top-products", options => options
        .WithTitle("Top 10 products by inventory value")
        .WithSubtitle("Deferred: loaded when its tab is shown")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithMinHeight("")
        .WithUrlState(GridUrlState.Prefixed("products10"))
        .WithDeferredLoad()
        .AddColumn("sku", p => p.Sku, c => c.Header("SKU"))
        .AddColumn(p => p.Name, c => c.Searchable())
        .AddColumn(p => p.Category)
        .AddColumn("inventoryValue", p => p.Price * p.Stock, c => c
            .Header("Inventory value")
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C0", usd))),
        (_, opts) => new InMemoryGridDataSource<Product>(
            opts,
            ProductData.All.OrderByDescending(p => p.Price * p.Stock).Take(10).ToList()))

    // Master and detail. The master: one row per country, with a count and totals under the table.
    // Activating a row (its expander, a click, Enter) puts the fragment of its URL in the element of
    // the page that the selector names; one row is active at a time, and the address keeps it
    // (?countries.detail=…), so a reload opens the same country again.
    .AddGrid<CountryTotal>("countries", options => options
        .WithTitle("Orders by country")
        .WithSubtitle("Master: a row opens its orders in the panel below")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithMinHeight("")
        .WithUrlState(GridUrlState.Prefixed("countries"))
        .WithRowKey(c => c.Country)
        .WithAggregateRows(GridAggregateRows.Footer)
        .AddColumn(c => c.Country, c => c
            .Searchable()
            .Aggregate(GridAggregate.Count))             // "Count 6": how many countries the filters leave
        .AddColumn(c => c.Orders, c => c
            .Align(ColumnAlign.End)
            .Aggregate(GridAggregate.Sum))
        .AddColumn(c => c.Items, c => c
            .Align(ColumnAlign.End)
            .Aggregate(GridAggregate.Sum))
        .AddColumn(c => c.Total, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))
            .Aggregate(GridAggregate.Sum))
        .WithRowDetail(c => $"/multi/countries/{Uri.EscapeDataString(c.Country)}/orders", "#country-orders"),
        (_, opts) => new InMemoryGridDataSource<CountryTotal>(opts, countries))

    // The detail: the orders of one country. A grid like any other, rendered as a fragment by
    // GET /multi/countries/{country}/orders (below) and mounted under that route, from where it takes
    // "country" as a context parameter. It pages by keyset and still shows its totals: the count and
    // the sum under the table are computed over every filtered row, in SQL, without a cursor.
    .AddGrid<Order>("lines", options => options
        .WithTitle("Orders of the country")
        .WithSubtitle("Detail: EF Core, keyset paging, totals in SQL")
        .WithTheme("grid")
        .WithDefaultPageSize(10)
        .WithPageSizeChoices([10, 25, 50])
        .WithMinHeight("")
        .WithContextParameters("country")
        .WithUrlState(GridUrlState.Prefixed("lines"))
        .WithKeysetPaging(k => k
            .Descending(o => o.PlacedOn)
            .Descending(o => o.Id))
        .WithAggregateRows(GridAggregateRows.Footer)
        .AddColumn(o => o.Number, c => c
            .Header("Order")
            .Aggregate(GridAggregate.Count))
        .AddColumn(o => o.Customer, c => c.Searchable())
        .AddColumn(o => o.City)
        .AddColumn(o => o.Status, c => c.RawCellHtml(o =>
            $"<span class=\"badge badge-{WebUtility.HtmlEncode(o.Status)}\">{WebUtility.HtmlEncode(o.Status)}</span>"))
        .AddColumn(o => o.Items, c => c
            .Align(ColumnAlign.End)
            .Aggregate(GridAggregate.Sum))
        .AddColumn(o => o.Total, c => c
            .Align(ColumnAlign.End)
            .Format(v => v.ToString("C2", usd))
            .ExcelFormat("\"$\"#,##0.00")
            .Aggregate(GridAggregate.Sum))
        .AddColumn(o => o.PlacedOn, c => c
            .Format(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
        (_, opts) => EFCoreGridDataSource<Order>.ForRequest(opts, request =>
        {
            var country = request["country"];
            return request.Services.GetRequiredService<ShopDb>().Orders.AsNoTracking()
                .Where(o => o.Country == country);
        }));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
    db.Database.EnsureCreated();
    db.Orders.AddRange(seedOrders);
    db.CallTypes.AddRange(CallData.Types);
    db.Calls.AddRange(CallData.Create(40_000));
    db.SaveChanges();
}

// Pages/Strict.cshtml: the same Content-Security-Policy a strict host sends (no inline scripts or styles, no eval).
const string strictCsp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; "
    + "connect-src 'self'; frame-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'self'; object-src 'none'";
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/strict")
        || context.Request.Path.StartsWithSegments("/c")
        || context.Request.Path.StartsWithSegments("/multi"))
    {
        context.Response.Headers.ContentSecurityPolicy = strictCsp;
    }

    await next();
});

app.UseStaticFiles();      // site.css (the grid themes come from the assembly)
app.MapNetOpenGrid();      // GET /netgrid/{id} · /rows · /values · /export · /_netgrid/*

// A second mount, under a route with a parameter: GET /c/{tenant}/grids/{id}/rows · /values · /export.
// The "calls" grid only answers here (the mount above has no tenant to give it), and a page under
// /c/{tenant} (Pages/Calls.cshtml) renders its fragment with these URLs already filled in. The
// builder it returns takes the portal's own authorization or endpoint filters, apart from the
// mount above:  .RequireAuthorization("Portal").AddEndpointFilter<TenantAccessFilter>()
app.MapGroup("/c/{tenant}").MapNetOpenGrid(o => o.Prefix = "/grids");

// A third mount, for the detail grid of Pages/Multi.cshtml: GET /multi/countries/{country}/grids/lines/rows · …
app.MapGroup("/multi/countries/{country}").MapNetOpenGrid(o => o.Prefix = "/grids");
app.MapRazorPages();       // the host pages under Pages/

// The detail of a row of the "countries" grid: the fragment of the "lines" grid for that country.
// The master fetches it when a row is activated and puts it in #country-orders; the grid in it starts
// there like one rendered with the page. ToGridRequestValues() carries the route's "country" (the
// grid's context parameter) and knows the request is a detail, so the fragment is rendered without
// the address of the page; the grid applies what the address has for it (?lines.sort=…) when it starts.
app.MapGet("/multi/countries/{country}/orders", async (string country, HttpRequest request, IServiceProvider services) =>
{
    if (!countries.Any(c => c.Country == country))
    {
        return Results.NotFound();
    }

    var lines = await services.GetRequiredKeyedService<IGridRuntime>("lines")
        .RenderFragmentAsync(request.ToGridRequestValues(), request.HttpContext.RequestAborted);
    return Results.Content(
        $"<h3 class=\"multi-detail-title\">Orders of {WebUtility.HtmlEncode(country)}</h3>{lines}",
        "text/html; charset=utf-8");
});

// The toolbar's download button uses the built-in GET /netgrid/{id}/export (whole filtered dataset).
// The floating selection bar POSTs the selected row keys ("ids") here; this part is up to your app.
app.MapPost("/netgrid/{gridId}/export", (string gridId, HttpRequest request) =>
{
    if (gridId != "products")
    {
        return Results.BadRequest("Selection export is only wired for the products grid.");
    }

    var skus = request.Form["ids"].ToString()
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.Ordinal);

    if (skus.Count == 0)
    {
        return Results.BadRequest("No rows selected.");
    }

    var rows = ProductData.All.Where(p => skus.Contains(p.Sku));
    return Results.File(Encoding.UTF8.GetBytes(ProductData.ToCsv(rows)), "text/csv", "products-selected.csv");
});

// Row detail fragment for the orders grid: plain HTML built with the themes' ng-detail-* classes
// (cards, key/value fields, compact tables) and badges. Called only when a row is expanded.
app.MapGet("/orders/{id:int}/detail", async (int id, ShopDb db) =>
{
    var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
    if (order is null)
    {
        return Results.NotFound();
    }

    string E(string value) => WebUtility.HtmlEncode(value);

    // Demo lines picked deterministically from the order id; a real app would query its own tables.
    var random = new Random(order.Id);
    var products = ProductData.All;
    var lines = Enumerable.Range(0, order.Items)
        .Select(_ => products[random.Next(products.Count)])
        .GroupBy(p => p.Sku)
        .Select(g => (Product: g.First(), Quantity: g.Count()))
        .ToList();
    var subtotal = lines.Sum(l => l.Product.Price * l.Quantity);

    var html = new StringBuilder();
    html.Append("<div class=\"ng-detail\">");

    html.Append("<section class=\"ng-detail-card\"><h3 class=\"ng-detail-title\">Shipping</h3><dl class=\"ng-detail-fields\">");
    html.Append($"<dt>Customer</dt><dd>{E(order.Customer)}</dd>");
    html.Append($"<dt>City</dt><dd>{E(order.City)}, {E(order.Country)}</dd>");
    html.Append($"<dt>Placed on</dt><dd>{order.PlacedOn:yyyy-MM-dd}</dd>");
    html.Append($"<dt>Status</dt><dd><span class=\"badge badge-{E(order.Status)}\">{E(order.Status)}</span></dd>");
    html.Append($"<dt>Order</dt><dd>{E(order.Number)}</dd>");
    html.Append("</dl></section>");

    html.Append($"<section class=\"ng-detail-card\"><h3 class=\"ng-detail-title\">Lines ({lines.Count})</h3><table class=\"ng-detail-table\">");
    html.Append("<thead><tr><th>SKU</th><th>Product</th><th>Category</th><th class=\"ng-num\">Qty</th><th class=\"ng-num\">Price</th><th class=\"ng-num\">Amount</th></tr></thead><tbody>");
    foreach (var (product, quantity) in lines)
    {
        html.Append($"<tr><td class=\"ng-mono\">{E(product.Sku)}</td><td>{E(product.Name)}</td>");
        html.Append($"<td><span class=\"badge badge-neutral\">{E(product.Category.ToString())}</span></td>");
        html.Append($"<td class=\"ng-num\">{quantity}</td><td class=\"ng-num\">{product.Price.ToString("C2", usd)}</td>");
        html.Append($"<td class=\"ng-num\">{(product.Price * quantity).ToString("C2", usd)}</td></tr>");
    }

    html.Append("</tbody></table></section>");

    html.Append("<section class=\"ng-detail-card ng-detail-wide\"><h3 class=\"ng-detail-title\">Billing</h3><table class=\"ng-detail-table\">");
    html.Append("<thead><tr><th>Line</th><th>State</th><th class=\"ng-num\">Amount</th></tr></thead><tbody>");
    html.Append($"<tr><td><span class=\"badge badge-info\">Products</span></td><td><span class=\"badge badge-success\">Rated</span></td><td class=\"ng-num\">{subtotal.ToString("C2", usd)}</td></tr>");
    html.Append($"<tr><td><span class=\"badge badge-neutral\">Order total</span></td><td><span class=\"badge {(order.Status == "cancelled" ? "badge-danger\">Voided" : "badge-success\">Charged")}</span></td><td class=\"ng-num\">{order.Total.ToString("C2", usd)}</td></tr>");
    html.Append("</tbody></table></section>");

    html.Append("</div>");
    return Results.Content(html.ToString(), "text/html; charset=utf-8");
});

app.Run();

// What the export of the "calls" grid writes for a phone number: +50422123456 becomes +5042212****.
static string MaskNumber(string number) => number.Length > 6 ? number[..^4] + "****" : number;

public partial class Program;

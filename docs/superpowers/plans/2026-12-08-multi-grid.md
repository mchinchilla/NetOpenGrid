# NetOpenGrid 1.8.0 (varios grids, maestro-detalle, Count, carga diferida) — Plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Que una página pueda alojar varios grids sin que se pisen la dirección, con maestro-detalle en un panel, `GridAggregate.Count`, totales con keyset y carga diferida, sin cambiar nada de un grid que no usa las opciones nuevas.

**Architecture:** El servidor resuelve por render un modo de dirección (`GridUrlState`), si el render es diferido y si es para un detalle, y lo publica en el bloque de estado; el cliente (`netopengrid.js`) lee y escribe la dirección según ese modo y guarda su contabilidad en un registro por instancia con dueño. El maestro-detalle reutiliza el detalle por fila, con un contenedor de la página como destino. Count es una función más de la consulta de agregados que ya existe.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, EF Core (SQLite en pruebas), Npgsql, xUnit, Jint (arnés del cliente), Alpine.js + htmx (sin dependencias nuevas), Tailwind CLI v4 para los temas.

**Spec:** `docs/superpowers/specs/2026-12-08-multi-grid-design.md`

## Global Constraints

- Un grid sin opciones nuevas: mismo HTML, bloque de estado, URLs, parámetros, headers y JSON que en 1.7.1, byte a byte. Única diferencia admitida: `urlPrefix: null` en el `detail` de `netgrid:state`.
- Sin `<script>` en línea ni `style=""` en el HTML que emite el renderer; sin dependencias JS nuevas; expresiones Alpine compatibles con el build CSP (una sola expresión por handler, sin asignar propiedades del DOM desde el markup).
- Nada lanza una excepción por dos grids con la misma clave de dirección: log de error y `console.error`.
- Las claves de texto nuevas (`agg.count`, `rows.loading`) no viajan en el `locale` del bloque de estado.
- Repositorio público: sin nombres de empresas, productos ni clientes; datos ficticios.
- **Nadie hace commit, tag ni push.** Los pasos «Commit» de la skill no aplican: cada tarea termina con las pruebas en verde y los cambios en el árbol de trabajo.
- `TreatWarningsAsErrors` está activo: el build no admite advertencias.
- Comandos: `dotnet test NetOpenGrid.slnx --nologo -v q` (todo); `dotnet test tests/NetOpenGrid.Integration.Tests --nologo -v q --filter "FullyQualifiedName~<Clase>"` (una clase); `bash tools/check-js.sh` (sintaxis del runtime); `tools\build-themes.cmd` (temas).

## Review Focus

1. Un parámetro del anfitrión que empieza igual que el prefijo de un grid (`tops.tab=x`, que no es un parámetro del grid): se conserva al escribir la dirección y no se lee como estado. → Tarea 5.
2. Cambiar de fila rápido en el maestro (A, B, C con las peticiones en vuelo): solo llega el contenido de C; las de A y B se cancelan. → Tarea 7.
3. Un `detail=` en la dirección que no corresponde a ninguna fila pintada (enlace fabricado o fila que ya no está): no se pide nada y el parámetro sale de la dirección. → Tarea 7.
4. Un grid diferido que se destruye antes de verse (htmx cambia la página): ninguna petición y el observador se desconecta. → Tarea 6.
5. Count sobre un conjunto filtrado vacío, y con un filtro inválido en keyset: no hay fila de totales (como hoy con Sum). → Tarea 2.

---

## Mapa de archivos

| Archivo | Responsabilidad en este plan |
|---|---|
| `src/NetOpenGrid.Domain/Columns/GridAggregate.cs` | `Count = 16`, orden de `Functions()` |
| `src/NetOpenGrid.Domain/Results/GridAggregates.cs` | `GridAggregateValues.Count` |
| `src/NetOpenGrid.Domain/Columns/GridColumn.cs` | `HasAggregates` con Count en columnas no numéricas |
| `src/NetOpenGrid.Application/Options/GridUrlState.cs` (nuevo) | El tipo `GridUrlState` |
| `src/NetOpenGrid.Application/Options/GridOptions.cs` | `UrlState`, `DeferredLoad`, `RowDetailTarget` |
| `src/NetOpenGrid.Application/Builders/GridOptionsBuilder.cs`, `Json/JsonGridOptionsBuilder.cs` | `WithUrlState`, `WithDeferredLoad`, `WithRowDetail(url, target)` |
| `src/NetOpenGrid.Application/Builders/GridColumnBuilder.cs`, `Json/JsonColumnBuilder.cs` | Count en cualquier columna |
| `src/NetOpenGrid.Application/Engine/GridAggregator.cs` | Cuenta filas |
| `src/NetOpenGrid.Application/Binding/GridRequestValues.cs` | `UrlState`, `Deferred`, `IsDetail`, `Items` y sus `With…` |
| `src/NetOpenGrid.Infrastructure/Binding/GridRequestValuesHttpExtensions.cs` | `Items` y `IsDetail` desde la petición |
| `src/NetOpenGrid.Infrastructure/Runtime/GridRuntime.cs` | Resolver modo, traducir prefijo, render diferido, cursor fuera de los agregados, error de clave repetida |
| `src/NetOpenGrid.Infrastructure/Runtime/NetOpenGridLocalizationOptions.cs` | `agg.count`, `rows.loading`, claves solo de servidor |
| `src/NetOpenGrid.Infrastructure/Rendering/GridRenderOptions.cs`, `GridHtmlRenderer.cs` | Bloque de estado (`url`, `deferred`, `detached`), fila de carga, `data-detail-target`, celda Count |
| `src/NetOpenGrid.Persistence.EFCore/Persistence/EFGridAggregateProjection.cs` | `g.Count()` en la proyección |
| `src/NetOpenGrid.Persistence.Npgsql/GridSqlBuilder.cs`, `NpgsqlGridDataSource.cs` | `COUNT(*)` en el `SELECT` de agregados |
| `src/NetOpenGrid.Infrastructure/Assets/netopengrid.js` | Registro de instancias, dirección por modo, diferido, panel de detalle |
| `themes/shared/row-detail.css` + `Assets/css/*.css` (recompilados) | Fila activa |
| `tests/NetOpenGrid.Integration.Tests/ClientGrid.cs` | Arnés: varias instancias, `IntersectionObserver`, panel |
| `tests/NetOpenGrid.Integration.Tests/MultiGridHost.cs` (nuevo) | Host de pruebas con las páginas de este plan |
| `samples/NetOpenGrid.Example/…` | Página `/multi`, `Strict.cshtml` |
| `README.md`, `README.en.md`, `docs/nuget-readme.md`, `CHANGELOG.md`, `Directory.Build.props` | Documentación y versión |

---

### Task 0: Referencias de HEAD («un solo grid no cambia»)

Se hace **antes de tocar cualquier archivo de `src/`**.

**Files:**
- Create: `tests/NetOpenGrid.Integration.Tests/SingleGridUnchangedTests.cs`
- Create: `tests/NetOpenGrid.Integration.Tests/Goldens/*.txt` (copiados al output con `CopyToOutputDirectory`)
- Modify: `tests/NetOpenGrid.Integration.Tests/NetOpenGrid.Integration.Tests.csproj`

**Interfaces:**
- Produces: `Golden.Check(string name, string actual)`: compara con `Goldens/{name}.txt`; con la variable de entorno `NOG_UPDATE_GOLDENS=1` escribe el archivo en el árbol de fuentes y pasa.

- [ ] **Step 1:** Escribir `SingleGridUnchangedTests` con estos casos, todos sobre hosts que ya existen (`LabelsHost`, `PortalHost`, `GridHostFixture`):
  - `Fragment_Html`: el fragmento de `/page/calls` y `/page/tickets` de `LabelsHost` (el HTML entre la raíz del grid y el cierre de su `<template>`), sin enlace profundo y con `?sort=site:asc&filter=site:equals:La%20Ceiba&q=ceiba`.
  - `Shell_Html`: `/netgrid/products` y `/netgrid/products?embed=1` de `GridHostFixture`, con `?v=[0-9a-f]+` normalizado a `?v=X`.
  - `Rows_Response`: cuerpo y headers `X-Grid-*` de `/rows` de un grid paginado, uno agrupado (`groupby`) y uno keyset.
  - `Values_Response`: el JSON de `/values?field=…` de una columna con lista.
  - `Client_Session`: en `ClientGrid`, sobre `/page/calls`: ordenar, filtrar, buscar, pasar de página, exportar; se guarda el JSON de `{ requests, address, events }` (eventos `netgrid:state` y `netgrid:selection`).
- [ ] **Step 2:** `NOG_UPDATE_GOLDENS=1 dotnet test tests/NetOpenGrid.Integration.Tests --filter "FullyQualifiedName~SingleGridUnchanged"` para generar los archivos desde HEAD; correr otra vez sin la variable. Expected: PASS.
- [ ] **Step 3:** Cuando la Tarea 5 agregue `urlPrefix: null`, se regenera solo `Client_Session` y se revisa que el diff sea esa clave y nada más.

---

### Task 1: `GridAggregate.Count` en dominio, memoria, JSON y render

**Files:**
- Modify: `GridAggregate.cs`, `GridAggregates.cs`, `GridColumn.cs`, `GridColumnBuilder.cs`, `JsonColumnBuilder.cs`, `GridAggregator.cs`, `NetOpenGridLocalizationOptions.cs`, `GridHtmlRenderer.cs`
- Test: `tests/NetOpenGrid.Application.Tests/AggregateTests.cs`, `tests/NetOpenGrid.Integration.Tests/AggregateRenderingTests.cs`, `tests/NetOpenGrid.Integration.Tests/LocalizationTests.cs`

**Interfaces:**
- Produces:
  - `GridAggregate.Count = 16`; `Functions()` devuelve Sum, Avg, Min, Max, Count en ese orden.
  - `GridAggregateValues.Count { get; init; }` de tipo `long?`; `Get(GridAggregate.Count)` lo devuelve como `decimal?`. El constructor `(Sum, Avg, Min, Max)` no cambia.
  - `GridColumn<T>.HasAggregates`: verdadero también cuando `Aggregates` incluye Count y no hay `AggregateValue`.
  - `GridAggregator.Compute` llena `Count` con el número de filas recorridas (todas, también las de valor nulo) en cada columna que pide Count.
  - Claves `agg.count` («Count» / «Conteo») y `rows.loading` («Loading...» / «Cargando...») en los dos presets; `NetOpenGridLocalizationOptions.ClientStrings` (interno): `CurrentStrings` sin esas dos claves, en el mismo orden. El renderer serializa `ClientStrings` en el bloque de estado.

- [ ] **Step 1: Pruebas que fallan** (`AggregateTests`):
  - `Count_Is_The_Number_Of_Rows_Including_Null_Values`: 3 filas, una con el valor nulo, columna con `Sum | Count` → `Sum` de dos valores, `Count == 3`.
  - `Count_On_A_Text_Column_Builds_And_Counts`: `AddColumn(p => p.Name, c => c.Aggregate(GridAggregate.Count))` no lanza y da `Count`.
  - `Sum_On_A_Text_Column_Still_Fails` y `Sum_Or_Count_On_A_Text_Column_Fails`: `GridConfigurationException`.
  - `Functions_Lists_Count_Last`.
  - `Group_Aggregates_Carry_The_Group_Count` (`GridGrouper`): el `Count` de cada grupo es su número de filas.
- [ ] **Step 2:** Correr: FAIL (no compila: `GridAggregate.Count` no existe).
- [ ] **Step 3: Implementar** lo de «Produces». En `GridColumnBuilder.Build()` la validación numérica aplica solo si se piden funciones distintas de Count. El modo JSON igual.
- [ ] **Step 4: Render** (`AggregateRenderingTests`, fallan primero):
  - `Footer_Shows_The_Count_With_Its_Label`: la celda contiene `Count` y el número; con 1234 filas y cultura `en` se lee `1,234`.
  - `Count_Does_Not_Use_The_Column_Format`: columna de dinero con `Sum | Count` → la suma con `$`, el conteo sin él.
  - `AggregateFormat_Receives_Count`.
  - `State_Block_Locale_Has_No_Server_Only_Keys`: `locale` del bloque de estado no tiene `agg.count` ni `rows.loading` (en `LocalizationTests`).
  Implementar en `AppendAggregateValues`: Count se formatea con `AggregateFormat` si el host lo dio; si no, `N0` en la cultura de `LanguageTag` (invariante si no resuelve). `AggregateKey(Count) => "count"`.
- [ ] **Step 5:** `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: todo en verde, `SingleGridUnchanged` incluido.

---

### Task 2: Count empujado a SQL y totales con keyset

**Files:**
- Modify: `EFGridAggregateProjection.cs`, `GridSqlBuilder.cs`, `NpgsqlGridDataSource.cs`, `GridRuntime.cs`
- Test: `tests/NetOpenGrid.Persistence.EFCore.Tests/EFCoreAggregateTests.cs`, `EFCoreGroupingTests.cs`, `KeysetPagingTests.cs`, `tests/NetOpenGrid.Persistence.Npgsql.Tests/GridSqlBuilderTests.cs`, `tests/NetOpenGrid.Integration.Tests/TenantMountTests.cs` (o una clase nueva `KeysetTotalsTests.cs` sobre `PortalHost`)

**Interfaces:**
- Consumes: Tarea 1.
- Produces: `GridRuntime.LoadTotalsAsync` pide los agregados con `query with { Cursor = null }`.

- [ ] **Step 1: Pruebas que fallan:**
  - EF: `Count_Travels_In_The_Same_Select_As_The_Sums` (el interceptor de comandos ve **un** comando con `COUNT(*)` y `SUM(`); `Count_Only_Column_Needs_No_Selector_Expression`; `Count_Follows_The_Filter`; `Group_Count_Matches_The_Group_Size` (en `EFCoreGroupingTests`); `Empty_Set_Has_No_Count` (los valores quedan nulos y el runtime no pinta totales).
  - Npgsql: `BuildAggregateSelect_Adds_Count_Star_Once` → el SQL contiene `COUNT(*)::numeric` una sola vez aunque dos columnas pidan Count, y cada una recibe el valor; una columna que solo pide Count no necesita estar en el mapa.
  - Keyset (EF, `KeysetPagingTests`): `Totals_Are_The_Filtered_Set_On_Every_Page` (suma y conteo iguales en la primera página y en la segunda con cursor, y distintos de los de la página); `Aggregate_Query_Has_No_Cursor_Predicate`.
  - Runtime: `Aggregates_Are_Asked_Without_The_Cursor` con una fuente doble que implementa `IGridKeysetSource` e `IGridAggregateSource` y guarda la consulta recibida; `Keyset_With_An_Invalid_Filter_Renders_No_Totals`.
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar.** EF: un slot Count por columna que lo pida, todos leyendo un único `g.Count()` de la proyección; `TryCreate` ya no descarta una columna sin `SelectorExpression` si solo pide Count. Npgsql: una sola expresión `COUNT(*)::numeric` en el `SELECT`, repartida a los slots.
- [ ] **Step 4:** `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: PASS.

---

### Task 3: Ciclo de vida de una instancia en el cliente

**Files:**
- Modify: `netopengrid.js`, `tests/NetOpenGrid.Integration.Tests/ClientGrid.cs`
- Test: `tests/NetOpenGrid.Integration.Tests/ClientLifecycleTests.cs` (nuevo)

**Interfaces:**
- Produces (JS, en el módulo):
  - `instances`: `Map<id, record>`; `record = { owner, alive, inflight, detail, selection, virtual, announced, listTimer, listAbort, popoverObservers, urlKey }`. Reemplaza a `inflight`, `detailStore`, `selectionStore`, `virtualStore`, `announcedQuery` y `listTimers`.
  - `teardownInstance(id, owner?)`: cancela todo, marca `alive = false` y borra el registro; con `owner`, solo si el registro es suyo. Idempotente.
  - El componente guarda su registro en una variable de cierre (no reactiva); `destroy()` llama a `teardownInstance(id, registro.owner)`.
  - Toda continuación asíncrona (`fetchRows`, `loadDetail`, `loadVirtualBlock`, `loadListValues`, timers) sale sin tocar nada si su registro no está vivo.
- Produces (arnés): `ClientPage` con varias instancias sobre una sola `location`:
  - `ClientPage.OpenAsync(HttpClient client, string pageUrl, params string[] gridIds)`; `page.Grid(id)` devuelve un `ClientGrid`; `page.Address()`; `page.ConsoleErrors()`; `page.Requests()`; `page.ReloadAsync()` (abre otra página en la dirección actual, con el mismo `localStorage`).
  - `grid.Destroy()` (lo que hace Alpine al quitar el árbol); `page.Mount(html, id)` (inicia el grid de un fragmento insertado después).
  - `fetch` diferible: `page.HoldRequests()` / `page.ReleaseRequests()` para tener peticiones en vuelo; `AbortController` real (la promesa retenida se rechaza con `AbortError`).
  - `ClientGrid.OpenAsync` (un grid) queda como hoy para las pruebas existentes.

- [ ] **Step 1: Pruebas que fallan** (`ClientLifecycleTests`):
  - `Destroy_Aborts_The_Rows_Request`: con las peticiones retenidas, ordenar y destruir → al soltar, el cuerpo no cambia y no hay error en consola.
  - `Destroy_Aborts_The_Value_List_Request`.
  - `A_Late_Destroy_Of_The_Old_Instance_Leaves_The_New_One_Alone`: montar el mismo id de nuevo y después destruir el primero → el segundo sigue anunciando `netgrid:state` al ordenar.
  - `A_Second_Live_Instance_With_The_Same_Id_Is_An_Error`: `console.error` que contiene el id.
  - `Nothing_Leaks_After_Destroy`: `instances.size` vuelve a 0 (el arnés lo expone por un gancho de prueba `window.__NETGRID__.debug?.()` que el runtime define siempre: `{ instances: n, urlKeys: [...] }`).
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar.** Refactor mecánico de los seis mapas al registro; `signal` en el `fetch` de `/values`; `ResizeObserver` del popover registrado y desconectado en `teardownInstance`.
- [ ] **Step 4:** `bash tools/check-js.sh` y `dotnet test tests/NetOpenGrid.Integration.Tests --nologo -v q`. Expected: PASS, con todas las `Client*Tests` y `SingleGridUnchanged` sin cambios.

---

### Task 4: `GridUrlState` en el servidor

**Files:**
- Create: `src/NetOpenGrid.Application/Options/GridUrlState.cs`
- Modify: `GridOptions.cs`, `GridOptionsBuilder.cs`, `JsonGridOptionsBuilder.cs`, `GridRequestValues.cs`, `GridRequestValuesHttpExtensions.cs`, `GridRenderOptions.cs`, `GridHtmlRenderer.cs`, `GridRuntime.cs`
- Create: `tests/NetOpenGrid.Integration.Tests/MultiGridHost.cs`
- Test: `tests/NetOpenGrid.Application.Tests/GridUrlStateTests.cs` (nuevo), `tests/NetOpenGrid.Integration.Tests/UrlStateRenderingTests.cs` (nuevo)

**Interfaces:**
- Produces:

```csharp
namespace NetOpenGrid.Application.Options;

public enum GridUrlStateMode { Root, Prefixed, None }

public sealed class GridUrlState
{
    public const char Separator = '.';
    public static GridUrlState Root { get; }
    public static GridUrlState None { get; }
    public static GridUrlState Prefixed(string prefix);   // ^[A-Za-z][A-Za-z0-9_-]{0,31}$ o GridConfigurationException
    public GridUrlStateMode Mode { get; }
    public string? Prefix { get; }                         // solo en Prefixed
}
```

  - `GridOptions<T>.UrlState` (`GridUrlState?`, null = automático); `WithUrlState(GridUrlState)` en los dos builders.
  - `GridRequestValues`: `UrlState` (`GridUrlState?`) y `WithUrlState(GridUrlState?)`; `IsDetail` (`bool`) y `AsDetail(bool detail = true)`; `Items` (`IDictionary<object, object?>?`) y `WithItems(...)`. Todos los `With…` existentes conservan los campos nuevos.
  - `ToGridRequestValues()`: `Items = HttpContext.Items`; `IsDetail = true` si la petición trae el header `X-NetGrid-Detail: true`.
  - Modo resuelto de un render: `values.UrlState ?? options.UrlState ?? (values.IsDetail ? None : Root)`.
  - `GridRenderOptions<T>.UrlState` (`GridUrlState`, Root por defecto) y `.Detached` (`bool`). Bloque de estado: `"url":"none"` o `"url":{"prefix":"tops"}` cuando no es Root; `"detached":true` cuando `IsDetail` y el modo no es None. Van después de `"virtual"` y antes de `"views"`/`"columns"` (donde ya se escriben claves opcionales); un grid en Root no cambia.
  - `MultiGridHost` (pruebas): `StartAsync()`, `Client`, `Log` (errores registrados) y estas páginas, todas con datos ficticios en SQLite:
    - `/multi`: `orders` (Root), `tops` (render con `WithUrlState(Prefixed("tops"))`), `late` (diferido, Tarea 6);
    - `/twins`: dos grids en Root; `/twins-prefixed`: dos con el prefijo `a`;
    - `/summary`: maestro `customers` con `WithRowDetail(c => $"/customers/{c.Id}/lines", "#lines")` (Tarea 7);
    - `/customers/{customerId}/lines`: fragmento del grid `lines` (`WithContextParameters("customerId")`, keyset, `Prefixed("lines")`, pie con Count y Sum), montado en `app.MapGroup("/customers/{customerId}").MapNetOpenGrid(o => o.Prefix = "/grids")`.

- [ ] **Step 1: Pruebas que fallan:**
  - `GridUrlStateTests`: `Prefixed_Accepts` (`tops`, `a1`, `top_10`, `x-y`) y `Prefixed_Rejects` (``, `1a`, `a.b`, `a b`, 33 caracteres); `Root_And_None_Are_Singletons`.
  - `UrlStateRenderingTests`:
    - `A_Prefixed_Grid_Renders_From_Its_Own_Parameters`: `/multi?tops.sort=total:desc&tops.page=2&sort=id:asc` → `tops` sale ordenado por total en la página 2, `orders` por id.
    - `A_Prefixed_Grid_Ignores_Unprefixed_Parameters` y `A_Root_Grid_Ignores_Prefixed_Ones`.
    - `Repeated_Prefixed_Parameters_Are_All_Read`: dos `tops.filter`.
    - `Cols_And_Hide_Follow_The_Prefix`; `Embed_Is_Read_Without_Prefix`.
    - `State_Block_Carries_The_Mode`: `url` en `tops`, ausente en `orders`.
    - `A_Detail_Request_Renders_None_By_Default`: fragmento pedido con `X-NetGrid-Detail: true` y `?page=3` → `"url":"none"` y primera página.
    - `A_Detail_Request_With_A_Prefix_Is_Detached`: `lines` → `"url":{"prefix":"lines"}`, `"detached":true`.
    - `Two_Root_Grids_Log_An_Error_And_Still_Render` (`/twins`: 200, los dos grids en el HTML, un error en `Log` que nombra los dos ids y `WithUrlState`); `Two_Grids_With_The_Same_Prefix_Log_An_Error`; `Root_And_Prefixed_Log_Nothing`; `A_None_Grid_Never_Conflicts`.
    - `Data_Endpoints_Take_Unprefixed_Parameters_Only`: `/netgrid/tops/rows?tops.page=2` responde la página 1.
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar.** La traducción vive en un método privado de `GridRuntime` (`ForRender(values)`) que devuelve los valores ya sin prefijo y el modo; lo usan `RenderShellAsync` y `RenderFragmentAsync` y nadie más. La clave repetida se anota en `values.Items` bajo una clave privada (un diccionario clave → id del grid); sin `Items` no hay detección. El log usa el `ILogger` del runtime, nivel Error.
- [ ] **Step 4:** `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: PASS.

---

### Task 5: Dirección por grid en el cliente

**Files:**
- Modify: `netopengrid.js`, `ClientGrid.cs`, `tests/NetOpenGrid.Integration.Tests/HostParamPreservationTests.cs`
- Test: `tests/NetOpenGrid.Integration.Tests/ClientUrlStateTests.cs` (nuevo)

**Interfaces:**
- Consumes: `instances`/`ClientPage` (Tarea 3); bloque de estado `url` y `MultiGridHost` (Tarea 4).
- Produces (JS):
  - Componente: `urlMode` (`'root' | 'prefixed' | 'none'`), `urlPrefix` (`''` si no hay).
  - `ownAddress(state)`: `URLSearchParams` con lo que este grid escribe en la dirección (los de `toParams`, con prefijo si toca). `otherParams(state)`: lo que hay en la dirección y no es suyo. `writeAddress` = los dos juntos, o nada en None.
  - Qué es «suyo»: en Root, los nombres de `GRID_PARAMS` (`cursor` solo si este grid es keyset); en Prefixed, exactamente `prefijo.` + un nombre de `GRID_PARAMS`.
  - `urlOwners`: `Map<clave, id>` (`''` para Root, el prefijo para Prefixed); se ocupa en `init` y se suelta en `teardownInstance`.
  - `stateDetail(query).urlPrefix`: el prefijo o `null`.
- `toParams` no cambia. Sigue habiendo un solo `history.replaceState` en el archivo.

- [ ] **Step 1: Pruebas que fallan** (`ClientUrlStateTests`, sobre `/multi`):
  - `Each_Grid_Writes_Its_Own_Parameters`: ordenar `orders` y `tops` → la dirección tiene `sort=…` y `tops.sort=…`.
  - `A_Grid_Keeps_The_Others_And_The_Hosts_Parameters`: abrir con `?tab=2&tops.q=ana`, paginar `orders` → `tab=2` y `tops.q=ana` siguen; filtrar `tops` → `page` de `orders` sigue.
  - `A_Host_Parameter_That_Looks_Like_The_Prefix_Is_Left_Alone`: `?tops.tab=x` se conserva y no cambia el estado de `tops` (Review Focus 1).
  - `Requests_And_The_State_Query_Carry_No_Prefix`: las URLs de `/rows`, `/values` y export de `tops`, y `detail.query`, no contienen `tops.`.
  - `State_Event_Names_The_Prefix`: `urlPrefix == "tops"` en `tops`, `null` en `orders`.
  - `Reloading_Restores_Every_Grid`: ordenar, filtrar y paginar los dos; `ReloadAsync()`; cada grid arranca con su estado y no hay errores de consola.
  - `A_Root_Grid_Without_Keyset_Leaves_The_Hosts_Cursor` (página mixta con un grid keyset con prefijo).
  - `Two_Root_Grids_Are_An_Error_In_The_Console` (`/twins`) y `Same_Prefix_Is_An_Error` (`/twins-prefixed`); el texto nombra los dos ids y `WithUrlState`. `Root_And_Prefixed_Are_Not`.
  - `A_None_Grid_Never_Touches_The_Address` y `A_None_Grid_Still_Raises_State` (fragmento de detalle montado con `page.Mount`).
  - `Local_Storage_Stays_Per_Grid_Id`: ocultar una columna en `tops` escribe `netgrid:hidden:tops`.
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar.** Actualizar `HostParamPreservationTests` al texto nuevo, manteniendo lo que protege: la fusión con los parámetros ajenos ocurre en un solo sitio, pegado al único `replaceState`, y nunca envuelve un `toParams(this…)`; `GRID_PARAMS` cubre todo lo que `toParams` emite.
- [ ] **Step 4:** Regenerar el golden `Client_Session` (Tarea 0, paso 3) y revisar que el diff sea solo `"urlPrefix":null`.
- [ ] **Step 5:** `bash tools/check-js.sh`; `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: PASS.

---

### Task 6: Carga diferida

**Files:**
- Modify: `GridOptions.cs`, los dos builders, `GridRequestValues.cs`, `GridRuntime.cs`, `GridRenderOptions.cs`, `GridHtmlRenderer.cs`, `netopengrid.js`, `ClientGrid.cs`, `MultiGridHost.cs`
- Test: `tests/NetOpenGrid.Integration.Tests/DeferredLoadTests.cs` (nuevo: servidor y cliente)

**Interfaces:**
- Produces:
  - `GridOptions<T>.DeferredLoad` (`bool`); `WithDeferredLoad(bool deferred = true)` en los dos builders; `GridRequestValues.Deferred` (`bool?`) y `WithDeferredLoad(bool deferred = true)`. Resuelto: `values.Deferred ?? options.DeferredLoad`.
  - `GridRenderOptions<T>.Deferred` (`bool`). Render diferido: el `<tbody>` tiene una fila `<tr data-netgrid-loading><td colspan="…" role="status">…rows.loading…</td></tr>` (con la altura mínima de la fila vacía); bloque de estado con `"deferred":true`, `total: 0` y, en keyset, `keyset` sin anterior ni siguiente y `count: "unknown"`.
  - JS: `pending` (reactivo); `activate()` (una vez: desconecta el observador y hace `refresh()`); `HOST_EVENTS` gana `'netgrid:activate'`; `recordsLabel` y `rangeLabel` devuelven `''` mientras `pending`.
  - Arnés: `IntersectionObserver` doble; `page.Show(id)` dispara la intersección de la raíz de ese grid; por defecto nada es visible.

- [ ] **Step 1: Pruebas que fallan:**
  - Servidor: `A_Deferred_Render_Asks_The_Source_Nothing` (la fuente doble cuenta cero llamadas a filas, agregados, conteos y etiquetas); `It_Renders_One_Loading_Row_And_Says_So_In_The_State`; `Keyset_Flag_Survives`; `Loading_Text_Is_Localized` (es); `The_Rows_Endpoint_Answers_As_Always`; `Per_Render_Override_Wins` (`values.WithDeferredLoad(false)` sobre un grid diferido).
  - Cliente: `Nothing_Is_Requested_Until_Visible`; `Becoming_Visible_Loads_Once` (dos intersecciones → una petición); `The_Activate_Message_Loads_It` (evento en `document` con `{ grid }`, y sin `grid`); `A_Deep_Link_Is_Applied_By_The_First_Request` (`?late.sort=…&late.filter=…` van en la única petición); `Saved_Columns_Travel_In_That_Same_Request` (`cols`/`hide` de localStorage, sin segunda petición); `Refresh_Does_Not_Activate_It`; `Labels_Are_Empty_While_Pending`; `Destroyed_Before_Visible_Requests_Nothing` (Review Focus 4: destruir y después `Show` → cero peticiones); `Without_IntersectionObserver_It_Loads_At_Once`; `Activation_Raises_No_State_Event`.
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar.** En `init`, un grid `pending` no llama a `refresh()` por ninguna de sus ramas (orden guardado, `groupby`, scroll virtual): todo queda para `activate()`.
- [ ] **Step 4:** `bash tools/check-js.sh`; `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: PASS.

---

### Task 7: Maestro-detalle en panel

**Files:**
- Modify: `GridOptions.cs`, los dos builders, `GridHtmlRenderer.cs`, `netopengrid.js`, `themes/shared/row-detail.css`, `Assets/css/*.css` (recompilados), `ClientGrid.cs`, `MultiGridHost.cs`
- Test: `tests/NetOpenGrid.Integration.Tests/RowDetailRenderingTests.cs`, `tests/NetOpenGrid.Integration.Tests/ClientDetailPanelTests.cs` (nuevo), `tests/NetOpenGrid.Integration.Tests/EmbeddedThemeAssetTests.cs`

**Interfaces:**
- Consumes: registro de instancias y `teardownInstance` (Tarea 3); modo de dirección y `detached` (Tareas 4 y 5).
- Produces:
  - `GridOptions<T>.RowDetailTarget` (`string?`); `WithRowDetail(Func<T, string?> url, string target)` en los dos builders (`target` no vacío). La raíz lleva `data-detail-target="…"` solo cuando hay destino.
  - JS: con destino, `ds.open` tiene a lo sumo una URL; `toggleDetail(row)` llena o vacía el contenedor (`document.querySelector(target)`); la fila activa lleva `data-detail-active`.
  - Parámetro de dirección `detail` (`prefijo.detail` con prefijo), suyo solo si el grid tiene destino; fuera de `toParams`.
  - Evento `netgrid:detail`: `{ grid, url, key, open }` (`key`: `data-id` o `data-key` de la fila, o `null`).
  - Antes de reemplazar o vaciar el contenedor: por cada `[data-netgrid]` dentro, retirar de la dirección los parámetros de esa instancia y `teardownInstance(id)`.
  - Un grid `detached` (bloque de estado) hace `refresh()` al terminar `init` si leyó algún parámetro propio de la dirección.
  - Tema: `tr[data-detail-active]` resaltada (claro y oscuro) en `row-detail.css`.
  - Arnés: filas del cuerpo como elementos con los atributos del HTML del servidor (`data-detail`, `data-id`, `data-key`); `page.Element(selector)` (el contenedor, con `innerHTML`); `page.MountInserted(selector)` inicia el grid del fragmento que quedó en el contenedor.

- [ ] **Step 1: Pruebas que fallan:**
  - Render: `A_Target_Is_Published_On_The_Root`; `Rows_Are_The_Same_With_And_Without_A_Target`; `An_Empty_Target_Is_Refused` (builders); `Themes_Style_The_Active_Row`.
  - Cliente (`/summary`):
    - `Activating_A_Row_Fills_The_Panel`: una petición a `/customers/1/lines` con `X-NetGrid-Detail: true`; el contenedor tiene el fragmento; la fila lleva `data-detail-active`; `netgrid:detail` con `open: true`.
    - `Activating_Another_Row_Replaces_It`: una sola fila activa; el grid anterior queda destruido (su petición retenida se cancela) y sus parámetros `lines.*` salen de la dirección.
    - `Activating_The_Same_Row_Closes_It`: contenedor vacío, `open: false`, `detail` fuera de la dirección.
    - `Fast_Switching_Lands_Only_The_Last` (Review Focus 2): A, B, C con las peticiones retenidas → al soltar, el contenedor tiene C y hay dos `AbortError` silenciosos.
    - `The_Address_Keeps_The_Active_Row`: `detail=/customers/2/lines`; no aparece en `/rows`, `/values`, export, vistas guardadas ni `detail.query`.
    - `Reloading_Reopens_It_And_Restores_The_Detail_Grid`: paginar `lines`, `ReloadAsync()`, `MountInserted` → el maestro pide el fragmento de la fila 2 y `lines` hace una petición con su página.
    - `A_Detail_No_Row_Has_Is_Dropped` (Review Focus 3): `?detail=/evil` → cero peticiones a esa URL y el parámetro sale de la dirección.
    - `Sorting_The_Master_Keeps_The_Panel_And_Marks_The_Row_Again`.
    - `A_Failed_Load_Offers_Retry_In_The_Panel` (404 → texto de error y botón; al hacer clic se pide otra vez).
    - `A_Host_Refresh_Of_The_Master_Leaves_The_Panel` (vacía la caché de fragmentos y no vuelve a pedir el detalle).
    - `A_Missing_Target_Is_An_Error_In_The_Console`.
    - `Each_Parent_Uses_Its_Own_Endpoints`: las peticiones de `lines` van a `/customers/1/grids/lines/rows` y después a `/customers/2/grids/lines/rows`.
    - `A_Grid_Without_A_Target_Does_Not_Claim_Detail`: `?detail=x` del anfitrión se conserva en una página con detalle en fila.
    - `Row_Detail_Without_A_Target_Works_As_Before` (varias filas abiertas, sin evento `netgrid:detail`).
- [ ] **Step 2:** Correr: FAIL.
- [ ] **Step 3: Implementar**, y recompilar temas con `tools\build-themes.cmd`.
- [ ] **Step 4:** `bash tools/check-js.sh`; `dotnet test NetOpenGrid.slnx --nologo -v q`. Expected: PASS.

---

### Task 8: Página de ejemplo y verificación en el navegador

**Files:**
- Create: `samples/NetOpenGrid.Example/Pages/Multi.cshtml`, `samples/NetOpenGrid.Example/wwwroot/strict/multi.js`
- Modify: `samples/NetOpenGrid.Example/Program.cs`, `Pages/Strict.cshtml`, `Pages/Index.cshtml`, `wwwroot/strict/strict.css`, `samples/NetOpenGrid.Example/README.md`

- [ ] **Step 1:** `/multi`, bajo la misma CSP estricta que `/strict` (htmx 2, Alpine CSP), con datos del sample (`ShopDb`, `ProductData`):
  1. dos grids apilados: `products` (Root) y `orders` con `WithUrlState(Prefixed("orders"))` por render;
  2. pestañas (`multi.js`, sin script en línea): tres grids «Top 10» registrados con `WithDeferredLoad()` y prefijo; la primera pestaña visible; un botón que manda `netgrid:activate`;
  3. maestro-detalle: resumen por país (grid en memoria con `Count` y `Sum`) con `WithRowDetail(url, "#country-orders")`; el detalle es un grid de pedidos de ese país con EF Core, keyset, `WithContextParameters("country")`, `Prefixed("lines")`, `WithMinHeight("")` y pie con Count y Sum, montado bajo `app.MapGroup("/multi/countries/{country}").MapNetOpenGrid(o => o.Prefix = "/grids")`.
- [ ] **Step 2:** `Strict.cshtml`: `orders` se renderiza con `values.WithUrlState(GridUrlState.Prefixed("orders"))`.
- [ ] **Step 3: Chrome, a mano**, con `dotnet run --project samples/NetOpenGrid.Example`. En `/multi`: `window.__strict` y la consola sin errores; ordenar y filtrar cada grid y recargar; pestañas (ninguna petición `/rows` de las ocultas al cargar; una al mostrarlas); maestro: activar, cambiar y cerrar filas, ordenar el maestro con el panel abierto, paginar y filtrar el detalle, exportar, recargar; teclado en los dos grids. En `/strict`, `/orders`, `/` y `/c/acme/calls`: nada cambió y sin errores. Comprobar que al cambiar de fila Alpine destruye el grid anterior (`window.__NETGRID__.debug()` da una instancia de `lines`). Lo que falle vuelve a la tarea que lo causó, con su prueba primero.

---

### Task 9: Documentación y versión

**Files:**
- Modify: `README.md`, `README.en.md`, `docs/nuget-readme.md`, `CHANGELOG.md`, `Directory.Build.props`

- [ ] **Step 1:** README (es y en, mismas secciones): «Varios grids en una página» (modos, separador y regla del prefijo, por grid y por render, error de clave repetida, localStorage por id); «Maestro-detalle» dentro de «Detalle expandible por fila» (destino, fila activa, `detail` en la dirección y por qué no se pide una URL de la dirección, `netgrid:detail`, contexto de ruta, `WithMinHeight("")`); «Carga diferida»; Count en «Agregados» y totales en «Paginación keyset»; referencia de configuración; contrato cliente ↔ servidor (`url`, `deferred`, `detached`, `urlPrefix`, `netgrid:activate`, `netgrid:detail`); i18n (`agg.count`, `rows.loading`); tabla de contenidos; «Lo que no se combina» con las cuatro filas del spec; conteo de pruebas de «Testing» con los números reales de la última corrida.
- [ ] **Step 2:** `CHANGELOG.md` 1.8.0 con «Nuevo» y «Cambios de comportamiento» (el único: `urlPrefix` en `netgrid:state`, y el error en log y consola para páginas que ya tenían dos grids en Root, con el arreglo). `VersionPrefix` 1.8.0. `docs/nuget-readme.md`: lista de features.
- [ ] **Step 3:** Buscar en todo lo nuevo y lo modificado nombres de empresas, productos o clientes y datos que parezcan reales.
- [ ] **Step 4:** `dotnet build NetOpenGrid.slnx --nologo -v q` sin advertencias; `dotnet test NetOpenGrid.slnx --nologo -v q` en verde; `tools\pack.cmd` produce los paquetes 1.8.0.

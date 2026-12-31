# Changelog

Los paquetes `NetOpenGrid`, `NetOpenGrid.Infrastructure`, `NetOpenGrid.Application`, `NetOpenGrid.Domain`,
`NetOpenGrid.Persistence.EFCore` y `NetOpenGrid.Persistence.Npgsql` comparten número de versión.

## 1.17.0

### Nuevo

- **`WithSearch(false)`:** la barra de herramientas sin el cuadro de búsqueda, para un grid donde no hay nada que buscar por
  texto. Una búsqueda que llegue en la dirección (`q`) se ignora con un aviso: ninguna fila queda oculta por una búsqueda que
  nadie ve. También en `JsonGridOptionsBuilder`. Por defecto sigue como estaba.

## 1.16.0

### Nuevo

- **`RowSelectionWhen(contexto => bool)`:** la selección de filas, solo para las peticiones que cumplen; por ejemplo, las de
  quien puede ejecutar las acciones masivas. Recibe los servicios de la petición y los parámetros de contexto. Los demás ven
  el grid como si no tuviera selección, en la página y en cada petición de filas. Antes había que registrarlo dos veces.
- **`WithSelectionExport(false)`:** la barra de selección sin «Exportar CSV», para una aplicación que no atiende ese
  `POST …/export`. El export de la barra de herramientas no cambia. Por defecto sigue como estaba.
- Los dos, también en `JsonGridOptionsBuilder`.

### Corregido

- **Teléfono:** la barra de selección se cortaba por los lados. Por debajo de `sm` ocupa el ancho y pasa a dos renglones.

## 1.15.0

### Nuevo

- **`NpgsqlGridDatabase`:** un `NpgsqlGridDataSource` que pregunta en qué base leer cada llamada, para inquilinos que no viven
  todos en la misma. Vale para la página, los valores de filtro, los grupos, los totales, el keyset y el export, y se combina
  con el ámbito (`NpgsqlGridScope`). Los constructores de antes no cambian.

## 1.14.0

### Nuevo

- **`GridRequestValues.WithoutExport()`:** un render sin export, para un usuario que puede ver pero no descargar. Quita el
  botón de la barra (menú o directo), el de la selección y su aviso. Solo da forma a la página: si `…/export` responde o
  no lo decide la aplicación, con la autorización de los endpoints o con `WithExportGuard`.

## 1.13.0

### Nuevo

- **`WithRowActions(a => a.HideBelow(ResponsiveBreakpoint.Md))`:** oculta la columna de acciones por debajo de un ancho,
  como `HideBelow` en una columna de datos. En el teléfono le quitaba el espacio a los datos; ofrezca ahí las acciones
  en el detalle de la fila o en la página del registro.

### Corregido

- **Teléfono:** el paginador pasa a dos renglones en vez de ensanchar la página; el buscador ocupa todo el ancho; y la
  zona «Arrastra aquí…», vacía, no se muestra por debajo de `md` (un dedo no arrastra encabezados: queda «Agrupar por…»).

## 1.12.0

### Nuevo

- **`WithExportGuard(Func<GridQuery, string?>)`:** rechaza un export que el grid no debe servir (por ejemplo, sin un
  periodo acotado). Recibe la consulta ya interpretada (sin filtros inválidos) y corre antes de leer la fuente. El
  endpoint responde `422` con el motivo y `RenderExportAsync` lanza `GridException`. `GridExport.Refusal`,
  `IsRefused` y `RefusalMessage`.
- **Preflight del export:** `…/export?…&check=1` responde `204` o el `422` que daría el export (guarda o límite).
  En un grid con guarda, el botón pregunta primero: el motivo aparece en el grid y el usuario no sale de la página.
  Si se sirve, el navegador va al archivo como siempre, en streaming. **Un grid sin guarda no cambia**: el mismo HTML
  y el mismo botón.
- `JsonGridOptionsBuilder.WithExportGuard`.

### Corregido

- **xlsx con `WithTimeZone`:** las fechas con hora se escribían en UTC. Ahora un instante (`DateTime` UTC o
  `DateTimeOffset`) se escribe con la hora de la zona del grid. Sin `WithTimeZone`, nada cambia.

## 1.11.0

### Nuevo

- **`FilterValues(params string[])`** en una columna: su checklist ofrece exactamente esos valores, en ese orden y
  con sus etiquetas, y `/values` los responde **sin consultar la fuente**. Para estados, tipos y catálogos cortos
  sobre tablas grandes, donde agrupar lo filtrado cuesta y una muestra podría dejar fuera un valor.

### Corregido

- **`NpgsqlGridDataSource` ignoraba `WithFilterValuesScanLimit`:** la lista de valores agrupaba (y contaba) todas
  las filas filtradas. Ahora mira solo las primeras `filas` y la lista sale sin conteos, como en EF Core.

## 1.10.0

### Nuevo

- **`WithTimeZone(TimeZoneInfo)`:** los extremos de fecha sola de un filtro de rango sobre una columna de fecha y
  hora (`DateTime`/`DateTimeOffset` con instantes UTC) se leen en esa zona: el día va de su medianoche a la
  siguiente. En memoria, EF Core y Npgsql por igual; en SQL sigue siendo un rango sobre la columna (índices y poda de
  particiones intactos). Sin la opción, nada cambia: los días son días UTC.
- `FilterRange.LowerBound(parsed, raw, zona)` y `FilterRange.UpperBound(parsed, raw, zona, out exclusive)`;
  `GridSqlBuilder.BuildWhere(map, query, excludeField, zona)`; `EFGridExpressionTranslator.CreateFilter(…, zona)`;
  `IFilterStrategyFactory<T>.Create(op, raw, zona)` como método por defecto (una fábrica propia sigue compilando).

## 1.9.1

### Nuevo

- **`EmbeddedGridAssets.ThemeUtilities`:** por cada tema de `Themes` (mismas claves), sus clases de utilidad, una
  por línea y sin escapes (`text/plain`). Una app que importa el tema en su propio Tailwind 4 la copia junto al
  tema y la usa como `@source`.

### Corregido

- **La receta del README para importar el tema en el Tailwind de la app dejaba el grid claro en modo oscuro**
  cuando la app usa utilidades que el grid también usa (`bg-neutral-50`, `border-neutral-200`…): el build de la app
  las emitía después del tema y tapaban las variantes `dark:` del grid. La receta ahora incluye la lista de
  utilidades, y un test la compila con el CLI de Tailwind (si está en el PATH) y comprueba el orden.

## 1.9.0

Row-level security y paginación keyset en `NetOpenGrid.Persistence.Npgsql`. Todo es aditivo y se activa por
opción, salvo el export (ver «Cambios de comportamiento»). La documentación está en el
[README](README.md#-row-level-security-con-npgsql-190) ([inglés](README.en.md#-row-level-security-with-npgsql-190)).

### Nuevo

- **Ámbito por llamada:** `NpgsqlGridScope` y el constructor
  `NpgsqlGridDataSource<T>(dataSource, map, options, scope)`. Con un ámbito, cada llamada (filas, valores,
  grupos, totales, keyset, export) abre una transacción, corre el ámbito (típicamente
  `SELECT set_config('app.tenant_id', …, true)` con el tenant que saca de `GridQuery.Context`) y después todos
  sus comandos, y confirma al terminar. El parámetro termina con la transacción: una conexión del pool nunca
  lleva el tenant de un request al siguiente. Un ámbito que lanza hace fallar la llamada sin leer nada.
- **Paginación keyset:** `NpgsqlGridDataSource<T>` implementa `IGridKeysetSource<T>` y `IGridStreamingSource<T>`,
  con el mismo orden, cotas, dos tramos para una primera clave anulable, cursor rechazado y conteo acotado
  (`WithCountCap`) que la fuente de EF Core. Los NULL van explícitos en el `ORDER BY` (`NULLS FIRST` /
  `NULLS LAST`). Un cursor cuyos valores la base rechaza se responde con la primera página; dentro de un ámbito,
  la lectura va en un `SAVEPOINT` para que la transacción siga viva. Si es Npgsql el que no puede escribir un
  valor (un `DateTimeOffset` con offset distinto de cero para un `timestamptz`), rompe la conexión, y la página
  se relee en una conexión nueva, con el ámbito otra vez.
- **`GridSqlMap.KeyColumns`:** el SQL de una clave keyset que no es columna del grid. Una clave que sí lo es se
  encuentra por su `OutputAlias`. El constructor del data source valida que cada columna ordenable y cada clave
  tengan SQL (`GridConfigurationException` con el nombre).
- **Mapeo de filas:** un `timestamptz` llena una propiedad `DateTimeOffset` (offset cero) y un entero llena una
  propiedad enum. Antes las dos fallaban al mapear.

### Cambios de comportamiento

- **Export de un grid Npgsql paginado:** el data source implementa ahora `IGridStreamingSource<T>`, así que el
  export lee todo lo filtrado en una sola consulta ordenada, en lugar de páginas con `OFFSET`, y el total que
  decide si pasa de `MaxExportRows` se cuenta hasta `MaxExportRows + 1` (`SELECT count(*) FROM (… LIMIT n+1)`),
  no entero. Es lo que ya hacía `EFCoreGridDataSource<T>`. El archivo tiene las mismas filas, en el mismo orden.

## 1.8.0

Varios grids en una misma página: cada uno con su parte de la URL, uno como detalle de otro, y los que no se
ven sin consultar nada hasta que se ven. Además, totales con paginación keyset y el agregado `Count`. Todo es
aditivo y se activa por opción: una página con un solo grid produce las mismas URLs, el mismo HTML y los mismos
eventos que en 1.7.1 (salvo lo que dice «Cambios de comportamiento»). La documentación está en el
[README](README.md) ([inglés](README.en.md)), y la página `/multi` del ejemplo lo junta todo bajo una CSP
estricta.

### Nuevo

**Estado en la URL por grid** ([README](README.md#-varios-grids-en-una-página))

- `WithUrlState(GridUrlState.Root | GridUrlState.Prefixed("orders") | GridUrlState.None)` en el builder (también
  el de JSON), o `GridRequestValues.WithUrlState(...)` para un render. `Root` es el default y lo que había: los
  parámetros planos. Con prefijo, el grid lee y escribe `orders.sort=…`, `orders.filter=…` (el separador es el
  punto) y no toca los planos. `None` deja el grid fuera de la URL.
- Cada grid reescribe solo sus parámetros y conserva los de la página y los de los demás grids. Sus peticiones
  `/rows`, `/values` y `/export` llevan sus parámetros sin prefijo; `/rows` lleva además los de la página, como
  hasta ahora, sin el estado de los otros grids que haya en ella.
- Dos grids con la misma clave en una página no lanzan excepción: error en el log del servidor y
  `console.error` en el navegador, con los ids y el arreglo.
- El runtime del cliente lleva la cuenta de cada grid por separado: al salir del DOM (swap de htmx, panel
  reemplazado) cancela sus peticiones, suelta listeners, timers y observers y libera su parte de la URL.

**Maestro-detalle** ([README](README.md#maestro-detalle-el-detalle-en-un-panel-de-tu-página))

- `WithRowDetail(url, "#selector")`: el detalle de la fila activa se carga en un elemento de la página, no bajo
  la fila. Una fila activa a la vez (`data-detail-active`, resaltada por los temas); activar otra reemplaza el
  panel, activar la misma lo vacía. Cambiar rápido de fila cancela las peticiones anteriores.
- El detalle suele ser otro grid, renderizado por un endpoint tuyo con
  `RenderFragmentAsync(Request.ToGridRequestValues())` y montado bajo una ruta con el id del padre. Es un grid
  normal: con `WithUrlState(GridUrlState.Prefixed("lines"))` su orden, filtros y página viven en la URL y se
  recuperan al recargar.
- La fila activa va en la URL como `detail` (bajo el prefijo del maestro). Al cargar solo se reabre si una fila
  renderizada por el servidor tiene exactamente esa URL: nunca se pide una URL tomada de la dirección.
- Evento `netgrid:detail` (`{ grid, url, key, open }`) cuando el usuario abre o cierra el detalle. Las filas de
  un maestro con clave de fila llevan `data-detail-key`.
- `GridRequestValues.AsDetail()` / `IsDetail`, y `GridRequestValuesHttpExtensions.DetailHeader`
  (`X-NetGrid-Detail`): `ToGridRequestValues()` lo detecta solo.

**Carga diferida** ([README](README.md#-carga-diferida))

- `WithDeferredLoad()` en el builder, o `GridRequestValues.WithDeferredLoad()` para un render: el servidor
  renderiza el grid con una fila «Cargando…» y no llama a la fuente; el navegador pide las filas, una vez y con
  todo su estado, cuando el grid se ve (`IntersectionObserver`). Pensado para pestañas y acordeones.
- Mensaje `netgrid:activate` (`{ grid }`) para cargarlo antes desde la página.

**Agregados**

- `GridAggregate.Count`: número de filas del conjunto filtrado (`COUNT(*)`), en cualquier columna, también en
  los subtotales de grupo. EF Core y Npgsql lo calculan en el mismo `SELECT` que el resto. Etiqueta `agg.count`.
  `GridAggregateValues.Count` para fuentes propias.
- Los totales del encabezado y del pie funcionan con **paginación keyset**: se calculan sobre todo el conjunto
  filtrado, sin el cursor, en cualquier página. Una fuente propia (`IGridKeysetSource` + `IGridAggregateSource`)
  recibe la consulta de agregados sin cursor.

**Otros**

- Claves de texto nuevas: `agg.count` y `rows.loading` (inglés y español).
- `GridOptions`: `UrlState`, `DeferredLoad`, `RowDetailTarget`. `GridRenderOptions`: `UrlState`, `Detached`,
  `Deferred`. `GridRequestValues`: `WithUrlState`, `WithDeferredLoad`, `AsDetail`, `WithItems`.
- El bloque de estado del grid gana `url`, `deferred` y `detached`, que solo se escriben cuando aplican.

### Cambios de comportamiento

- `netgrid:state` lleva un campo más, `urlPrefix` (`null` en un grid sin prefijo). Los demás campos no cambian.
- **Un grid que se reemplaza por otro con el mismo id** (un swap de htmx) empieza limpio. Antes, las filas de
  detalle que estaban abiertas reaparecían en el grid nuevo en su primer refresco; ahora no. La selección
  tampoco se hereda (ya era así), y la página se entera antes: el grid nuevo dispara `netgrid:selection` con
  `count: 0` al iniciar, no en su primer refresco.
- **Un grid dentro de un fragmento de detalle** (`WithRowDetail(url)`) renderizado con
  `Request.ToGridRequestValues()`: la petición del detalle siempre llevó `X-NetGrid-Detail: true`, y ahora el
  servidor la reconoce. Ese grid sale fuera de la URL (`GridUrlState.None`) y ya no lee la query de la URL del
  fragmento (`?sort=…` en ella se ignora). Para darle estado en la URL de la página, `WithUrlState(Prefixed(...))`;
  para que no se trate como detalle, `values.AsDetail(false)`. Recuerda que un grid dentro de la *fila* de
  detalle no está soportado: usa el panel (`WithRowDetail(url, target)`).
- Una página que ya renderizaba **dos grids en línea** (sin iframe) los tenía a los dos leyendo y escribiendo
  los mismos parámetros. Sigue funcionando igual que antes, pero ahora lo dice: un error en el log por render y
  un `console.error` en el navegador. Arreglo: `WithUrlState(GridUrlState.Prefixed("..."))` en uno de los dos, o
  `values.WithUrlState(...)` al renderizarlo. Los enlaces guardados de ese grid pasan a llevar el prefijo.
- Los temas compilados (`netopengrid-{grid,cobalt,midnight}.css`) traen una regla más, la de la fila activa de
  un maestro (`tr[data-detail-active]`). Si sirves tu propia compilación de los temas (`CssPath`), vuelve a
  compilarla para tener el resaltado; sin ella todo lo demás funciona.

## 1.7.1

Dos cosas que pide una página que aloja el grid y le pone sus propios filtros: que la lista de valores de una
columna muestre un nombre y filtre por el id, y enterarse de cada cambio de estado del grid. Compatible con
1.7.0: una columna sin etiquetas responde y se ve exactamente igual, y ningún evento, parámetro ni header
existente cambia. La documentación está en el [README](README.md) ([inglés](README.en.md)).

### Nuevo

**Lista de valores con valor y etiqueta distintos** ([README](README.md#-filtros-tipo-excel-conteo-por-valor))

- Cada elemento de la lista lleva su valor crudo y, si la tiene, su etiqueta. El checklist, el buscador de la
  lista y el chip muestran la etiqueta; el filtro (`equals`, `in`) manda el valor crudo: se ve «Celular» y viaja
  `filter=callType:in:["<guid>"]`.
- `FilterValueLabels(...)` de la columna vale ahora también para la lista, no solo para los chips. El runtime lo
  llama **una vez por request de `/values`**, con todos los valores de la lista, después de la consulta de la
  fuente (nunca dos comandos a la vez). Sirve con cualquier fuente: `EFCoreGridDataSource<T>`, en memoria, JSON,
  Npgsql o propia.
- `GridValueCount.Label` (`string?`, `init`): una fuente propia (`IGridValueCountSource<T>`,
  `IGridValueSearchSource<T>`) devuelve la etiqueta junto al valor, `new GridValueCount(id, n) { Label = nombre }`.
  La etiqueta de la fuente gana, y esos valores no se le mandan al resolver.
- `/values` añade `"label"` a cada elemento que la tiene, y una lista con etiquetas sale ordenada por etiqueta.
- **Búsqueda por etiqueta.** El buscador de la lista busca en lo que se ve: la etiqueta cuando la hay, el valor
  cuando no. Con la lista completa en el navegador, ahí mismo. Con la lista recortada, en `/values?search=`:
  - Columna con `FilterValueLabels`: el resolver va de valor a etiqueta y no al revés, así que la base no puede
    buscar por nombre. El runtime pide a la fuente los primeros `GridFilterLabels.ListSearchWindow` (1000) valores
    distintos de la columna bajo los filtros actuales, sin texto, los etiqueta en **una** llamada al resolver y se
    queda con los que contienen el texto. Una columna con más valores distintos que eso se busca en parte, y la
    respuesta lo dice con `hasMore: true`.
  - Fuente propia que devuelve etiquetas: recibe el texto en `GridValueListRequest.Search` y lo busca en la
    etiqueta. Si la columna tiene además `FilterValueLabels` (para el chip de un filtro que llega en un link), la
    fuente lo declara con `IGridValueSearchSource<T>.SearchesLabels(column)` y el runtime le pasa el texto tal cual.
  - Columna sin etiquetas: igual que en 1.7.0 (`LIKE` en la base con EF Core).
- Las etiquetas viajan como texto (JSON, y `x-text` en el checklist), nunca como HTML.

**Evento `netgrid:state`** ([README](README.md#eventos-que-salen-del-grid))

- Se dispara en la raíz del grid, con `bubbles`, cada vez que el grid cambia de estado y reescribe la URL: un
  filtro desde el encabezado, un chip que se quita, la búsqueda, el orden, otra página o tamaño de página, y
  también agrupar u ocultar y reordenar columnas. Dentro de un iframe el mismo payload sale además con
  `postMessage`, como los demás eventos.
- `detail = { grid, query, filters, q, sort, page, pageSize, cursor, groupBy }`. `query` es la query del grid tal
  como queda en la URL, sin los parámetros de la página que lo aloja; `filters` es
  `[{ field, op, value, values? }]` (`values`: los elementos de un `in`).
- Una vez por cambio: recargar la misma vista (`netgrid:refresh`) no lo dispara. Tampoco el primer render, ni
  cuando htmx vuelve a insertar el grid.
- Sale al reescribirse la URL, antes de que llegue la respuesta de `/rows`.

### Cambios de comportamiento

- Una columna con checklist que **ya** tenía `FilterValueLabels` (para sus chips) muestra ahora las etiquetas
  también en la lista, ordenada por etiqueta, y su resolver recibe una llamada por cada request de `/values` con
  hasta `FilterValuesLimit` valores (hasta `ListSearchWindow` cuando se busca en una lista recortada). Conviene
  que resuelva el lote en una sola consulta (`WHERE id = ANY(@ids)`).
- En esas columnas el buscador de la lista ya no encuentra por el valor crudo (el id) sino por la etiqueta. Un
  valor sin etiqueta se sigue encontrando por su valor.

### Compatibilidad

- `GridValueCount(Value, Count)` conserva su constructor y su deconstrucción; `Label` es una propiedad `init`.
  Como en todo `record`, entra en la igualdad y en `ToString()`, y aparece (`null`) si tu código serializa el
  registro directamente.
- `IGridValueSearchSource<T>.SearchesLabels` tiene implementación por defecto (`false`): las fuentes existentes
  no cambian.
- El JSON de `/values` de una columna sin etiquetas es idéntico, byte a byte, al de 1.7.0.
- No hay parámetros de query nuevos. Lo que 1.7.0 garantiza sigue igual: sin `<script>` en línea ni `style=""`,
  estado en `<template data-netgrid-state>`, htmx 2 y build CSP de Alpine, `destroy()`, clases bajo
  `[data-netgrid]`.

### Notas

- Para mostrar el nombre en la **celda** de una columna que guarda el id usa `RawCellHtml` (con el texto
  codificado) y `ExportFormat` para el archivo. `Format(...)` no sirve aquí: también da el valor de la lista y de
  los grupos, y el filtro mandaría el nombre.
- Un `Guid` no trae checklist por defecto: `FilterEditor(GridFilterEditor.ValueList)`.
- Pruebas: 846. Las del cliente ejecutan el `netopengrid.js` que se publica dentro de un motor JavaScript
  ([Jint](https://github.com/sebastienros/jint), dependencia solo del proyecto de pruebas) contra el servidor de pruebas.

## 1.7.0

Dos cosas para grids sobre tablas grandes en aplicaciones multi-tenant, más varios filtros. Todo es
**opt-in**: un grid de 1.6 que no toca su configuración sigue paginando con `OFFSET` + conteo, publica las
mismas URLs y ofrece los mismos operadores. La documentación está en el [README](README.md)
([inglés](README.en.md)).

### Nuevo

**Paginación keyset en `EFCoreGridDataSource<T>`** ([README](README.md#-paginación-keyset-tablas-grandes))

- `GridOptionsBuilder<T>.WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id))`: el grid
  declara un orden total terminado en una clave única y pagina con un predicado *seek*
  (`a <= @a AND (a < @a OR (a = @a AND b < @b))`), sin `OFFSET` y sin `COUNT`. "Hay más" sale de pedir `tamaño + 1` filas.
- Paginador de primera / anterior / siguiente + tamaño de página; sin total de páginas.
- Orden del usuario permitido: la columna elegida va primero y las claves declaradas desempatan.
- NULLs tratados a propósito: `NullsSortAs(GridKeysetNulls.Explicit | Largest | Smallest)` (por defecto
  `Explicit`: siempre al final, `ORDER BY col IS NULL, col`).
- Conteo acotado opcional: `WithCountCap(n)` ("más de 10 000").
- Cursor opaco en `cursor` / `X-Grid-Next-Cursor` / `X-Grid-Prev-Cursor`, ligado al orden y a los filtros y validado
  (número y tipo de valores). Un cursor inválido o manipulado devuelve la primera página con `200` y
  `X-Grid-Cursor-Rejected: 1`; nunca un `500`, y nunca filas fuera de los filtros o del `IQueryable` base.
  También cuando la firma es válida y la base rechaza un valor (fecha no UTC para `timestamptz`, texto con `\0`).
- Con la primera clave anulable, la página se lee como dos consultas de rango (los valores y luego los NULL, o al
  revés) en vez de un `col >= @p OR col IS NULL` que el planificador no usa como rango; la segunda solo corre si
  la primera no llenó la página.
- Cabeceras nuevas en `/rows`: `X-Grid-Paging: keyset`, `X-Grid-Has-Prev`, `X-Grid-Has-Next`, `X-Grid-Count`.
- Para fuentes propias: `IGridKeysetSource<T>`, `GridKeysetPage`, `GridKeysetPlan<T>`, `GridKeysetCursor`.

**Parámetros de contexto y montaje bajo una ruta con parámetros** ([README](README.md#-parámetros-de-contexto-y-montaje-por-ruta))

- `app.MapGroup("/c/{tenant}").MapNetOpenGrid(o => o.Prefix = "/grids")` monta `/c/{tenant}/grids/{gridId}/rows|values|export`
  y devuelve el builder para `RequireAuthorization` y filtros. Varios montajes conviven (`/admin/grids` sigue igual).
- `GridOptionsBuilder<T>.WithContextParameters("tenant", …)`: parámetros que el grid toma de la ruta, nunca de la query string.
- `EFCoreGridDataSource<T>.ForRequest(options, request => …)`: la consulta se construye por request con
  `GridRequestContext` (`request["tenant"]`, `request.Services`). Fuentes propias: `GridQuery.Context`.
- `HttpRequest.ToGridRequestValues()` copia además los valores de ruta y el path; el fragmento publica el prefijo
  ya resuelto (`/c/acme/grids`). `GridRequestValues.WithContext(...)`, `WithRoutePrefix(...)` y `WithRequestPath(...)`
  para decidirlo a mano.
- `app.MapNetOpenGridAssets()` para el caso en que el único montaje está en un grupo de rutas.

**Filtros y export**

- Rango: `GridColumnBuilder.WithRangeFilter()` añade `between` (`filter=startedAt:between:2026-01-01..2026-01-31`,
  extremos incluidos y opcionales; una fecha sola como extremo superior cubre todo el día). En memoria, EF Core y Npgsql.
- `EFCoreGridDataSource<T>.UseILike()`: `ILIKE @p ESCAPE '\'` en PostgreSQL en vez de `lower(col) LIKE`.
- Lista de valores acotada con búsqueda en el servidor (`/values?search=`), `hasMore` / `hasCounts` / `serverSearch`
  en la respuesta; `WithFilterValuesScanLimit(filas)` para no agrupar tablas enormes. Para fuentes propias:
  `IGridValueSearchSource<T>`.
- `GridColumnBuilder.FilterEditor(GridFilterEditor.Operators)`: operador + valor en una columna de texto en vez del checklist.
- `GridColumnBuilder.ExportFormat(valor => texto)`: texto de la columna en CSV y xlsx distinto al de pantalla.
- `IGridStreamingSource<T>`: el export lee una sola consulta en streaming en vez de paginar.

### Cambios de comportamiento

Ninguno cambia una API ni el resultado de un grid existente; cambian el SQL que emite EF Core y algunos detalles:

- **EF Core: los valores de filtros y búsqueda van como parámetros SQL**, no como constantes en la sentencia
  (`in` es un parámetro de arreglo). Mismas filas; el texto del SQL en logs y planes cambia.
- **EF Core: el export es una sola consulta** leída con `AsAsyncEnumerable` (sin `OFFSET`), precedida de un conteo
  acotado por `MaxExportRows` (`LIMIT n+1`). Antes iteraba páginas de `MaxPageSize` tras un `COUNT(*)` completo.
- **EF Core: la lista de valores se limita en SQL** (`GROUP BY … ORDER BY … LIMIT n+1`). Cuando hay más valores que
  `FilterValuesLimit`, `totalDistinct` ya no es el total exacto de valores distintos: es el número devuelto, y
  `hasMore: true` indica que hay más. El buscador de la lista consulta entonces al servidor.
- **Los assets (`/_netgrid/*`) se mapean una sola vez.** Llamar dos veces a `MapNetOpenGrid` ya no produce endpoints
  de assets ambiguos. Un montaje hecho sobre un `RouteGroupBuilder` no publica assets.
- `MapNetOpenGrid` sobre un `RouteGroupBuilder` o con un prefijo con parámetros ya no cambia el prefijo global que
  publican los fragmentos de los demás grids.
- Tipos anulables por valor (`int?`, `DateTime?`) siguen sin ser filtrables por inferencia, como en 1.6;
  `WithRangeFilter()` sobre una columna así es un error de configuración con el motivo.

### Compatibilidad

- Sin cambios incompatibles en la API pública: los miembros nuevos de `IGridRuntime` tienen implementación por
  defecto, los records posicionales solo ganan propiedades `init` y el renderer gana sobrecargas.
- El cliente (`netopengrid.js`) reserva un parámetro más en la URL de la página, `cursor`, y solo en páginas que
  tienen un grid con paginación keyset.
- Las garantías de 1.6 se mantienen también en los grids keyset: sin `<script>` ni `style=""` inline, estado en
  `<template data-netgrid-state>`, htmx 2 + Alpine CSP, `destroy()`, clases con ámbito `[data-netgrid]`,
  `WithHeadingLevel` y contraste AA.

### Limitaciones conocidas

- Un grid keyset no agrupa ni usa scroll virtual.
- Varios grids keyset en la misma página comparten el parámetro `cursor` de la URL (el estado por grid en la URL
  queda fuera de esta versión, como para el resto de parámetros).
- `PathBase` (`app.UsePathBase`) sigue sin añadirse a las URLs que publica el grid, igual que en 1.6.
- Si la consulta con cursor falla en la base, el grid relee la primera página y marca `X-Grid-Cursor-Rejected`.
  Ese reintento también cubre un fallo que no sea culpa del cursor: `X-Grid-Cursor-Rejected` sobre un cursor que
  emitió el propio grid merece investigarse. Dentro de una transacción ambiente de PostgreSQL el reintento falla
  igual (la sentencia fallida aborta la transacción) y el error se propaga.

# Changelog

Los paquetes `NetOpenGrid`, `NetOpenGrid.Infrastructure`, `NetOpenGrid.Application`, `NetOpenGrid.Domain`,
`NetOpenGrid.Persistence.EFCore` y `NetOpenGrid.Persistence.Npgsql` comparten número de versión.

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

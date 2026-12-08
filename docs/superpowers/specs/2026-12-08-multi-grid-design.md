# NetOpenGrid 1.8.0 — varios grids en una página, maestro-detalle, conteo y carga diferida

- **Fecha:** 2026-12-08
- **Estado:** Aprobado el 2026-12-08 (la sección 2 cambió ese día de grid anidado a maestro + panel)
- **Alcance:** versión menor, aditiva. Un grid sin las opciones nuevas se comporta como en 1.7.1.

## Para qué

Una página anfitriona necesita mostrar varios grids a la vez: uno debajo de otro, uno por pestaña, y un
maestro-detalle (al elegir una fila de un resumen se ven los registros que la forman, con su paginación,
filtros, orden, búsqueda y exportación). Hoy todos los grids de una página leen y escriben los mismos
parámetros de la barra de direcciones, así que se pisan el estado.

## Metas

1. Estado en la dirección por grid: `Root` (como hoy), `Prefixed("tops")` y `None`.
2. Maestro-detalle: el detalle de una fila se carga en un panel de la página, fuera de la tabla, y ese
   detalle puede ser un grid completo. Se inicia al insertarse y se destruye al cambiar de fila o cerrar.
3. Totales con paginación keyset (documentar y cubrir con pruebas) y un agregado nuevo `GridAggregate.Count`.
4. Carga diferida: un grid oculto no consulta la base ni pide filas hasta que se ve.

## Lo que no entra

- Un proyecto de pruebas con un navegador real (Playwright). El repositorio no tiene uno y `publish.yml` corre
  las pruebas antes de publicar; agregarlo es una decisión del dueño del repositorio.
- Un grid dentro de la fila de detalle de otro grid (una tabla dentro de la otra). Se descartó el
  2026-12-08: los usuarios no necesitan ver el detalle de dos filas a la vez, y era la parte más cara y
  frágil. Queda documentado como no soportado.
- Varios detalles abiertos a la vez en el panel: uno por maestro.

## Lo que haría fallar la entrega aunque funcione

- Que una página de un solo grid cambie su HTML, sus URLs, sus eventos o su JSON.
- Que una página de 1.7.1 con dos grids en línea deje de renderizar al actualizar.
- Un `<script>` en línea o un `style=""` (CSP estricta), o una dependencia JS nueva.

## Cómo funciona hoy (lo que este cambio toca)

- `netopengrid.js` registra un componente Alpine `netgrid(id)`. Guarda su contabilidad en mapas de módulo por
  id (`inflight`, `detailStore`, `selectionStore`, `virtualStore`, `announcedQuery`, `listTimers`), encuentra su
  DOM con `document.getElementById(id)` y `${id}-body`, y lee su estado inicial de
  `<template data-netgrid-state="{id}">`, que archiva en `window.__NETGRID__` por id (prefijo de endpoints
  incluido).
- `writeAddress` es el único lugar que llama a `history.replaceState`: escribe los parámetros del grid sin
  prefijo y conserva los que no están en `GRID_PARAMS` (los del anfitrión). `seedFromUrl` lee
  `location.search`. `HostParamPreservationTests` fija el texto de esas funciones.
- El servidor pinta la primera página en el HTML (`RenderFragmentAsync` / `RenderShellAsync` consultan filas,
  totales y etiquetas). Al cargar la página no hay petición a `/rows`; el costo de ocho grids hoy son ocho
  juegos de consultas al renderizar la página.
- El detalle de una fila es un fragmento HTML del anfitrión que se inserta con `innerHTML` en una fila
  `tr[data-detail-row]` dentro del `<tbody>` del grid, se guarda en una caché por URL y se reinserta al
  re-renderizar. El `<tbody>` tiene los listeners delegados del grid (`@click`, `@auxclick`, `@keydown`,
  `@focusin`).
- `LoadTotalsAsync` ya pide los agregados con la consulta filtrada, sin el cursor: los totales con keyset
  funcionan en el código actual, pero no hay pruebas ni documentación que lo digan.
- `Strict.cshtml` (sample) ya pinta dos grids en línea, `products` y `orders`, los dos en Root; `orders` es
  además el grid del iframe de `/orders`.

## Enfoques considerados

**Para el maestro-detalle:**

**A. Maestro + panel (elegido).** El detalle de la fila activa se carga en un contenedor de la página que
indica el anfitrión. El detalle es un grid normal, de primer nivel. Un detalle a la vez; tiene todo el ancho,
su barra y su paginador; recargar la página restaura la fila activa y el estado del detalle; ordenar o filtrar
el maestro no lo toca. Código nuevo acotado: fila activa y destino del detalle.

**B. Grid anidado en la fila de detalle (lo pedido al principio).** Permite varios detalles abiertos. Exige un
id de instancia por grid (dos filas abiertas con el mismo grid se pisan hoy: estado inicial y prefijo de
endpoints van por id de grid), aislar clics, teclado y consultas de DOM entre las dos tablas, un estilo
compacto, y el detalle pierde su estado al recargar o al re-renderizar el maestro.

**C. Agrupamiento con subtotales**, que ya existe: sirve cuando el resumen es un `GROUP BY` de la misma tabla
y cada grupo tiene pocas filas (hasta `MaxGroupRows`). No pagina ni filtra dentro del grupo y no va con keyset.

**D. `WithRowLink` a una página de detalle**, que ya existe: sin código nuevo, pero se pierde el resumen de
vista.

Se elige A: los usuarios no necesitan comparar dos detalles, y un detalle que pagina, filtra y exporta es un
grid entero que merece su espacio.

## Diseño

### 0. Ciclo de vida de una instancia (base de lo demás)

Un grid sigue teniendo un solo id, que es su id de DOM, y no puede haber dos instancias vivas del mismo grid
en un documento. Lo que cambia es que un grid ahora se reemplaza con frecuencia por otro del mismo id (el
panel de detalle al cambiar de fila; ya pasaba con htmx):

- Toda la contabilidad de una instancia (peticiones en vuelo, detalle, selección, scroll virtual, query
  anunciada, timers) vive en un registro por id con dueño: `init` crea el registro, `destroy` lo borra solo si
  sigue siendo suyo. Un `destroy` tardío de la instancia vieja no borra el estado de la nueva.
- `destroy` cancela todo lo que la instancia tiene en vuelo: la petición de filas, los bloques del scroll
  virtual, los detalles, la lista de valores (hoy sin `signal`), timers, `ResizeObserver` del popover,
  `IntersectionObserver`, y suelta su entrada del registro de direcciones (§1). Una continuación que llega
  después de `destroy` no toca el DOM ni el estado.
- Si al iniciar ya hay otra instancia viva con el mismo id y su raíz sigue en el documento, `console.error`
  que lo dice.

### 1. Estado en la dirección, por grid

**API.** `GridUrlState` (en `NetOpenGrid.Application.Options`): `GridUrlState.Root`, `GridUrlState.None`,
`GridUrlState.Prefixed("tops")`.

- `GridOptionsBuilder<T>.WithUrlState(GridUrlState)` y su equivalente en el builder JSON. Sin llamarlo, el
  grid queda en «automático»: Root en una página, None cuando se renderiza para un detalle (la petición trae
  `X-NetGrid-Detail: true`, que el cliente ya manda; `GridRequestValues.AsDetail()` lo marca a mano).
- `GridRequestValues.WithUrlState(GridUrlState)` lo cambia para un render. El prefijo es de la página que
  compone los grids, no del grid: el mismo grid puede ir solo en una página (Root) y acompañado en otra.
  *Decisión mía; el pedido solo nombra la opción del grid.*
- **Separador:** punto. `tops.page`, `tops.sort`, `tops.filter`, `tops.q`, `tops.pageSize`, `tops.cursor`,
  `tops.groupby`, `tops.expand`, `tops.cols`, `tops.hide`. El prefijo se valida al construir:
  `[A-Za-z][A-Za-z0-9_-]{0,31}`, sin punto, así `prefijo.nombre` se parte sin ambigüedad. Los nombres de campo
  viajan en los valores (`sort=price:desc`), nunca en las claves, así que no pueden chocar con el separador.

**Cliente.**

- El bloque de estado lleva `"url":"none"` o `"url":{"prefix":"tops"}` cuando el modo resuelto no es Root. Un
  grid en Root no cambia su bloque de estado.
- `seedFromUrl`: None no lee la dirección. Prefixed lee solo sus claves `prefijo.*` y las pasa sin prefijo a
  `seedFromParams`. Root, como hoy.
- `writeAddress`: None no llama a `replaceState`. Prefixed escribe sus parámetros con prefijo y conserva todo
  lo demás de la dirección (lo que no empieza con `prefijo.`). Root conserva lo que no está en `GRID_PARAMS`,
  como hoy, lo cual ya incluye los parámetros con prefijo de otros grids.
- `cursor` es del grid solo si ese grid pagina con keyset. Hoy se pregunta al documento entero
  (`keysetOnPage`), y en una página mixta un grid Root sin keyset se quedaría con el `cursor` del anfitrión.
- `toParams` no cambia: `/rows`, `/values`, `/export`, las vistas guardadas y el `query` de `netgrid:state`
  siguen sin prefijo. `HostParamPreservationTests` se actualiza, no se borra.
- `netgrid:state` agrega `urlPrefix` (`"tops"` o `null`) a su `detail`. Un grid en None también lo dispara: su
  estado cambió aunque la dirección no.
  *El pedido dice «el prefijo»; lo llamo `urlPrefix` porque `prefix` ya nombra el de los endpoints.*
  `urlPrefix: null` en un grid Root es la única clave que gana un evento de un grid sin opciones nuevas; el
  pedido la exige («o null»).

**Servidor.**

- `RenderFragmentAsync` y `RenderShellAsync` resuelven el modo (`values.UrlState ?? options.UrlState`):
  Prefixed traduce los valores `prefijo.X` a `X` antes de parsear; None ignora la consulta de la petición. `embed` se lee siempre sin prefijo. Los endpoints
  de datos no cambian.
- **Dos grids con la misma clave de dirección** (dos en Root o el mismo prefijo):
  - cliente: un registro de las instancias vivas por clave; al iniciar una segunda con la misma clave,
    `console.error` que nombra los dos grids y el arreglo (`WithUrlState(GridUrlState.Prefixed(…))`);
  - servidor: `ToGridRequestValues()` pasa `HttpContext.Items` en `GridRequestValues.Items`; el runtime anota
    ahí cada clave renderizada en la petición y, a la segunda, registra un error en el log con el mismo texto.
  - **Pendiente de decisión (ver «Preguntas»):** si además lanza una excepción.

### 2. Maestro-detalle: el detalle en un panel

**API.** `WithRowDetail(url, target)` en los dos builders: `target` es un selector CSS de un contenedor de la
página anfitriona (`"#order-lines"`). Sin `target`, el detalle sigue en una fila debajo, como hoy. Con
`target`, la raíz del grid lleva `data-detail-target`; las filas se renderizan igual que hoy.

**Maestro (cliente).**

- Activar una fila (el botón, un clic en la fila sin link ni evento, `Enter`) pide su fragmento y lo pone en
  el contenedor, no en una fila. Hay una sola fila activa: activar otra reemplaza el contenido; activar la
  misma lo cierra y vacía el contenedor.
- La fila activa lleva `data-detail-active` y su botón `aria-expanded="true"`; los temas la resaltan. La marca
  se vuelve a poner cada vez que el maestro pinta filas (ordenar, filtrar, refrescar, un bloque del scroll
  virtual). Si la fila sale de la página, el panel se queda como está.
- El panel reutiliza lo del detalle en fila: una petición por URL cancelable, la caché LRU, «Cargando…» y el
  error con «Reintentar» (el maestro escucha ese botón en el contenedor).
- **Dirección.** El maestro guarda la fila activa en su dirección como `detail` (`tops.detail` con prefijo;
  nada en None). El valor es la URL de detalle de la fila. Al cargar la página, el maestro la reabre **solo si
  una fila pintada por el servidor tiene exactamente esa URL** en `data-detail`: lo que se pide sale siempre
  de la fila, nunca de la dirección (un enlace fabricado no puede hacer que la página pida e inserte otra
  URL). `detail` solo va en la dirección: no entra en `toParams`, así que no viaja a `/rows`, `/values`,
  `/export`, las vistas guardadas ni el `query` de `netgrid:state`. Un grid sin `target` no reclama `detail`
  (sigue siendo del anfitrión).
- Evento nuevo `netgrid:detail` en la raíz del maestro (y por `postMessage` en un iframe), solo en modo panel:
  `{ grid, url, key, open }`.
- `netgrid:refresh` al maestro vacía la caché de fragmentos y no toca el panel. Un `netgrid:refresh` sin
  `grid` llega también al grid del detalle, que se refresca conservando su estado.
- Si el contenedor no existe, `console.error` y no se hace nada.

**Detalle (un grid cualquiera).**

- El endpoint del anfitrión devuelve el fragmento del grid:
  `runtime.RenderFragmentAsync(Request.ToGridRequestValues())`. El padre llega por el contexto de ruta que ya
  existe: el grid declara `WithContextParameters("orderId")`, se monta bajo
  `app.MapGroup("/orders/{orderId}").MapNetOpenGrid(o => o.Prefix = "/grids")`, y el prefijo de sus endpoints
  (`/orders/42/grids`) va en su bloque de estado. Al cambiar de fila el grid nuevo lee su propio bloque.
- Modo de dirección: None por defecto (§1). Con `WithUrlState(GridUrlState.Prefixed("lines"))` su estado va
  en la dirección de la página y se restaura al recargar. El servidor renderiza el fragmento sin ver esa
  dirección, así que el bloque de estado lleva `"detached":true`: el cliente, después de leer sus parámetros
  de la dirección, hace un `refresh()` si encontró alguno.
- Al cambiar de fila o cerrar, el maestro desmonta de forma explícita los grids que haya dentro del
  contenedor antes de reemplazar el contenido (sin depender del momento en que corre el observador de Alpine;
  el `destroy` de Alpine que llega después no hace nada), y cada uno retira sus parámetros de la dirección: el
  detalle de otra fila empieza limpio.
- La altura mínima por defecto (64rem) también aplica al grid del detalle; el anfitrión la quita con
  `WithMinHeight("")`. Se documenta.

**No soportado:** un grid dentro de la fila de detalle de otro grid (sin `target`). No se bloquea, pero no se
aísla: va en «Lo que no se combina».

### 3. Totales con keyset y `GridAggregate.Count`

- **Keyset:** `EFCoreGridDataSource.GetAggregatesAsync` ya ignora el cursor (solo aplica los filtros), pero el
  runtime le pasa la consulta con el cursor puesto. El runtime lo quita antes de pedir los agregados, así vale
  también para una fuente propia que implemente `IGridKeysetSource` e `IGridAggregateSource`. Pruebas nuevas (EF Core) de que los totales del pie y del
  encabezado son los del conjunto filtrado en la primera página y en una con cursor, y de que la consulta de
  agregados no lleva el predicado del cursor. README: sección de keyset y de agregados.
- **`GridAggregate.Count = 16`.** Número de filas del conjunto filtrado: `COUNT(*)`, no los valores no nulos
  de la columna. Se declara en cualquier columna, numérica o no (`c.Aggregate(GridAggregate.Count)`); Sum, Avg,
  Min y Max siguen exigiendo columna numérica. Se muestra al final de las funciones de la celda.
- `GridAggregateValues` gana `long? Count { get; init; }`. El constructor posicional de cuatro parámetros no
  cambia (las fuentes propias lo usan). `Get(GridAggregate.Count)` lo devuelve.
- **Motores:** EF Core agrega `g.Count()` a la misma proyección `GroupBy(1).Select(…)` (un solo `SELECT`), sin
  exigir selector de expresión para una columna que solo cuenta. Npgsql agrega `COUNT(*)` al mismo `SELECT`.
  En memoria y JSON, `GridAggregator` cuenta filas. Los subtotales de grupo (`GroupHeader`, `GroupFooter`)
  muestran el conteo del grupo en los cuatro motores.
- **Formato:** entero con separador de miles de la cultura del render, no el `Format` de la columna (una
  columna de dinero no muestra «$1,234.00» como conteo). `AggregateFormat` lo reemplaza, como hoy.
- Etiqueta `agg.count`: «Count» (en), «Conteo» (es).
- Las claves de texto nuevas (`agg.count`, `rows.loading`) las pinta el servidor y no viajan en el `locale` del
  bloque de estado, que hoy lleva el diccionario entero: así el bloque de un grid sin opciones nuevas no cambia.

### 4. Carga diferida

- **API.** `GridOptionsBuilder<T>.WithDeferredLoad()` (y builder JSON), y `GridRequestValues.WithDeferredLoad()`
  para un render. *Nombre y forma son decisión mía: el pedido describe el comportamiento, no la opción.*
- **Servidor.** Un render diferido no consulta filas, totales ni etiquetas. Pinta el grid con una sola fila de
  estado «Cargando…» (clave nueva `rows.loading`) y `"deferred":true` en el bloque de estado; en keyset, el
  bloque conserva `keyset` (sin anterior ni siguiente).
- **Cliente.** Al iniciar siembra su estado desde la dirección según su modo y no pide nada. Un
  `IntersectionObserver` sobre su raíz lo activa la primera vez que se ve (una pestaña con `hidden`, un
  `<details>` cerrado y un contenedor con `display:none` no intersectan). También lo activa el mensaje
  `netgrid:activate` con `{ grid }` (evento en `document` o `postMessage`, como los demás). Activar es un
  `refresh()` con el estado completo: orden y columnas guardadas, `groupby` del enlace y filtros van en esa
  única petición. Una vez cargado, se queda. Sin `IntersectionObserver`, se activa al iniciar.
- Mientras está pendiente, las etiquetas de registros y de rango quedan vacías y `netgrid:refresh` no lo
  activa (cargará datos frescos cuando se vea).

## Pruebas

- **Sin cambios en un solo grid.** Antes de tocar código se capturan de HEAD, con los grids de las fixtures
  existentes: el fragmento y el shell (normalizando `?v=`), el bloque de estado, y la secuencia de peticiones,
  dirección y eventos de una sesión de cliente. Quedan como archivos de referencia y una prueba los compara
  byte a byte; la única diferencia admitida es `urlPrefix: null` en el `detail` de `netgrid:state`.
- **Cliente (arnés Jint, extendido).** Varias instancias en una página con una sola dirección; modos Root,
  Prefixed y None; `IntersectionObserver` doble; y un DOM mínimo para el panel (filas con `data-detail`, el
  contenedor). Casos:
  - tres grids (Root, Prefixed y uno diferido en una pestaña): la dirección se actualiza por grid, cada uno
    conserva los parámetros de los otros y los del anfitrión, y abrir la página con esa dirección restaura
    cada uno; las peticiones van sin prefijo; el diferido no pide nada hasta activarse (por visibilidad y por
    `netgrid:activate`) y pide una sola vez;
  - dos grids con la misma clave: `console.error`;
  - maestro con panel: activar una fila pide su URL y llena el contenedor; activar otra reemplaza, desmonta el
    grid anterior (cancela su petición) y retira sus parámetros de la dirección; activar la misma cierra; la
    dirección guarda `detail` y al abrir la página con ella se reabre solo si la fila está; `detail` no viaja
    a `/rows`; `netgrid:detail`; el grid del detalle con prefijo se refresca al restaurar (`detached`).
- **Servidor.** Render con prefijo desde la consulta de la página; error de clave repetida en el log; render
  para un detalle (None por defecto, `detached`, contexto de ruta en el prefijo, dos padres); `data-detail-target`;
  render diferido sin consultas a
  la fuente; Count en los cuatro motores (forma del SQL en EF Core y Npgsql), en totales y en grupos; totales
  con keyset.
- **En un navegador, a mano.** El arnés no tiene Alpine ni eventos reales. La página de ejemplo, que corre
  bajo CSP estricta con el build CSP de Alpine, se verifica en Chrome: consola y `window.__strict` limpios,
  cambiar de fila, cerrar y reabrir, ordenar el maestro con un detalle abierto, teclado en los dos grids,
  pestañas diferidas, y recarga con la dirección de los grids y del maestro-detalle. El resultado se reporta en la entrega.

## Ejemplo, documentación y versión

- **Sample:** una página nueva (`/multi`, CSP estricta) con los cuatro casos: dos grids apilados (Root y
  Prefixed), pestañas con grids diferidos, un resumen (maestro) cuyo detalle se abre en un panel y es un grid
  con keyset y un pie con Count y Sum, y el mensaje `netgrid:activate`. `Strict.cshtml` pasa a renderizar `orders` con prefijo.
- **README (es y en):** secciones «Varios grids en una página», «Maestro-detalle», «Carga diferida»;
  Count y keyset en «Agregados» y en «Paginación keyset»; referencia de configuración; contrato cliente ↔
  servidor; i18n; y la tabla «Lo que no se combina» al día:
  - keyset con agrupamiento y con scroll virtual (como hoy);
  - un grid dentro de la fila de detalle de otro grid (usar `target`);
  - el panel muestra un detalle a la vez;
  - Sum, Avg, Min y Max en columnas no numéricas (Count sí).
- `docs/nuget-readme.md`, `CHANGELOG.md` (1.8.0) y `VersionPrefix` 1.8.0. Conteo de pruebas del README al día.
- Sin nombres de empresas, productos ni clientes, y con datos ficticios.

## Orden de construcción sugerido

Referencias de HEAD → §3 (agregados) → §0 y §1 (ciclo de vida y dirección) → §4 (carga diferida) → §2
(maestro-detalle) → sample → documentación y versión.

## Lo que queda a criterio de quien construye

- Nombres internos, forma del registro de instancias y del DOM del arnés.
- El estilo de la fila activa en los temas.
- Cómo se reparten las pruebas entre los proyectos existentes.

## Decisiones tomadas con el dueño (2026-12-08)

- Dos grids con la misma clave de dirección: error en log y en consola, sin excepción.
- Maestro-detalle en panel en lugar de grid anidado: los usuarios no necesitan ver dos detalles a la vez.
- Aprobadas las decisiones propuestas: separador punto, modo de dirección también por render, `Count` como
  `COUNT(*)` en cualquier columna, `urlPrefix` en el evento, `WithDeferredLoad()`.

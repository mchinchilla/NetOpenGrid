using System.Globalization;

namespace NetOpenGrid.Infrastructure.Runtime;

/// <summary>
/// Client-facing UI strings. Ships English defaults plus a Spanish preset
/// (<c>UseCulture("es")</c>); every key can be overridden for custom locales.
/// The effective dictionary is injected into the shell as
/// <c>__NETGRID__.locale</c> so the JS runtime uses the exact same strings.
/// <para>
/// Two hooks let a host that serves several languages localize per request instead of once
/// at startup: <see cref="FollowCurrentUICulture"/> picks the preset that matches
/// <see cref="CultureInfo.CurrentUICulture"/> on every render (the culture the request
/// localization middleware sets), and <see cref="TextLocalizer"/> translates the strings the
/// host wrote itself — column headers, title and subtitle — through its own resources.
/// </para>
/// </summary>
public sealed class NetOpenGridLocalizationOptions
{
    private const string DefaultCulture = "en";
    private readonly Dictionary<string, string> _strings;

    public NetOpenGridLocalizationOptions()
    {
        _strings = new Dictionary<string, string>(Presets[DefaultCulture], StringComparer.Ordinal);
    }

    public string this[string key] => _strings.GetValueOrDefault(key, key);

    public IReadOnlyDictionary<string, string> Strings => _strings;

    /// <summary>
    /// When true, every render uses the preset of <see cref="CultureInfo.CurrentUICulture"/>
    /// (its two-letter language; unknown languages fall back to the strings configured here),
    /// with the overrides applied through <see cref="Set"/> on top. The page's
    /// <c>lang</c> attribute follows the same culture.
    /// </summary>
    public bool FollowCurrentUICulture { get; set; }

    /// <summary>
    /// Translates host-authored text (column headers and labels, grid title and subtitle,
    /// CSV header row) at render time. Null keeps the text as written.
    /// </summary>
    public Func<string, string>? TextLocalizer { get; set; }

    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    /// <summary>The strings for this render: the request culture's preset when following it, else the configured ones.</summary>
    public IReadOnlyDictionary<string, string> CurrentStrings
    {
        get
        {
            if (!FollowCurrentUICulture)
            {
                return _strings;
            }

            var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (!Presets.TryGetValue(language, out var preset))
            {
                return _strings;
            }

            if (_overrides.Count == 0)
            {
                return preset;
            }

            var merged = new Dictionary<string, string>(preset, StringComparer.Ordinal);
            foreach (var (key, value) in _overrides)
            {
                merged[key] = value;
            }

            return merged;
        }
    }

    /// <summary>
    /// Texts only the server paints. They are left out of the strings the client gets, so the state block of a
    /// grid that uses none of them is the one it was before these keys existed.
    /// </summary>
    private static readonly HashSet<string> ServerOnlyKeys = new(StringComparer.Ordinal) { "agg.count", "rows.loading" };

    /// <summary>The strings of this render that netopengrid.js uses: <see cref="CurrentStrings"/> without the server-only ones, in the same order.</summary>
    internal IReadOnlyDictionary<string, string> ClientStrings
    {
        get
        {
            var current = CurrentStrings;
            var client = new Dictionary<string, string>(current.Count, StringComparer.Ordinal);
            foreach (var (key, value) in current)
            {
                if (!ServerOnlyKeys.Contains(key))
                {
                    client.Add(key, value);
                }
            }

            return client;
        }
    }

    /// <summary>
    /// The culture a number the grid itself writes is formatted with (a row count): the request's when following
    /// it and it has a preset, else the configured preset's.
    /// </summary>
    internal CultureInfo NumberCulture =>
        FollowCurrentUICulture && Presets.ContainsKey(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            ? CultureInfo.CurrentUICulture
            : CultureInfo.GetCultureInfo(_configuredCulture);

    /// <summary>A UI string for this render (see <see cref="CurrentStrings"/>).</summary>
    public string Get(string key) => CurrentStrings.GetValueOrDefault(key, key);

    /// <summary>Host-authored text through <see cref="TextLocalizer"/>, or as written.</summary>
    public string Text(string? text) =>
        string.IsNullOrEmpty(text) || TextLocalizer is null ? text ?? string.Empty : TextLocalizer(text);

    /// <summary>Language tag for the document: the request culture when following it, else the configured preset's.</summary>
    public string LanguageTag =>
        FollowCurrentUICulture && Presets.ContainsKey(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
            : _configuredCulture;

    private string _configuredCulture = DefaultCulture;

    /// <summary>Overrides a single key.</summary>
    public NetOpenGridLocalizationOptions Set(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _strings[key] = value;
        _overrides[key] = value;
        return this;
    }

    /// <summary>Loads a built-in preset ("en", "es") keeping any overrides applied before this call.</summary>
    public NetOpenGridLocalizationOptions UseCulture(string culture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        var preset = Presets.GetValueOrDefault(culture, Presets[DefaultCulture]);
        _configuredCulture = Presets.ContainsKey(culture) ? culture.ToLowerInvariant() : DefaultCulture;

        foreach (var (key, value) in preset)
        {
            _strings[key] = value;
        }

        return this;
    }

    public static IReadOnlyDictionary<string, string> PresetFor(string culture) =>
        Presets.GetValueOrDefault(culture, Presets[DefaultCulture]);

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new Dictionary<string, string>
        {
            ["search.placeholder"] = "Search...",
            ["search.aria"] = "Search",
            ["theme.aria"] = "Toggle color theme",
            ["export.aria"] = "Export filtered rows",
            ["export.csv"] = "CSV (.csv)",
            ["export.xlsx"] = "Excel (.xlsx)",
            ["pager.rowsPerPage"] = "Rows per page",
            ["pager.prev"] = "Prev",
            ["pager.next"] = "Next",
            ["pager.first"] = "First",
            ["range.keysetPage"] = "{n} on this page",
            ["filter.values.more"] = "Showing the first {shown} values. Type to search for more.",
            ["filter.range.from"] = "From",
            ["filter.range.to"] = "To",
            ["chips.between"] = "between {from} and {to}",
            ["chips.from"] = "from {from}",
            ["chips.to"] = "up to {to}",
            ["records.one"] = "1 record",
            ["records.many"] = "{n} records",
            ["range.empty"] = "No records",
            ["range.format"] = "{from}-{to} of {total}",
            ["records.manyCapped"] = "more than {n} records",
            ["range.formatCapped"] = "{from}-{to} of more than {total}",
            ["filter.values.search"] = "Filter values...",
            ["filter.values.selectAll"] = "Select all",
            ["filter.values.loading"] = "Loading...",
            ["filter.values.truncated"] = "Showing {shown} of {total} values",
            ["filter.value.placeholder"] = "Value",
            ["filter.apply"] = "Apply",
            ["filter.clear"] = "Clear",
            ["filter.aria"] = "Filter {field}",
            ["pin.aria"] = "Pin column {field}",
            ["pin.left.aria"] = "Pin column {field} to the left",
            ["pin.right.aria"] = "Pin column {field} to the right",
            ["pin.none.aria"] = "Unpin column {field}",
            ["group.placeholder"] = "Group by...",
            ["group.aria"] = "Group by",
            ["group.blank"] = "(Blanks)",
            ["group.rows.truncated"] = "Showing {shown} of {total} rows in this group. Filter to narrow it down.",
            ["group.toggle.aria"] = "Toggle group",
            ["group.panel.hint"] = "Drag a column header here to group by it",
            ["group.remove.aria"] = "Remove grouping by {field}",
            ["agg.sum"] = "Sum",
            ["agg.avg"] = "Avg",
            ["agg.min"] = "Min",
            ["agg.max"] = "Max",
            ["agg.count"] = "Count",
            ["agg.total"] = "Total",
            ["agg.subtotal"] = "Subtotal",
            ["columns.aria"] = "Show or hide columns",
            ["columns.title"] = "Columns",
            ["columns.reset"] = "Show all",
            ["actions.header"] = "Actions",
            ["detail.header"] = "Detail",
            ["detail.toggle.aria"] = "Show or hide detail",
            ["detail.loading"] = "Loading...",
            ["rows.loading"] = "Loading...",
            ["detail.error"] = "Could not load the detail.",
            ["detail.retry"] = "Retry",
            ["views.aria"] = "Saved views",
            ["views.title"] = "Views",
            ["views.default"] = "Default view",
            ["views.shared"] = "Predefined",
            ["views.mine"] = "My views",
            ["views.empty"] = "No saved views yet.",
            ["views.placeholder"] = "Name this view",
            ["views.save"] = "Save",
            ["views.delete.aria"] = "Delete view {name}",
            ["select.all.aria"] = "Select all on page",
            ["select.row.aria"] = "Select row",
            ["select.selected.one"] = "1 selected",
            ["select.selected.many"] = "{n} selected",
            ["select.export"] = "Export CSV",
            ["select.clear"] = "Clear",
            ["select.row.disabled"] = "This row cannot be selected",
            ["bulk.unavailable"] = "Not available for some of the selected rows",
            ["bulk.confirm.one"] = "{action}: apply to the selected row?",
            ["bulk.confirm.many"] = "{action}: apply to the {n} selected rows?",
            ["chips.remove"] = "Remove filter",
            ["chips.invalid"] = "This value is not valid for the column, so the filter matches nothing. Click to remove it.",
            ["chips.anyOf"] = "any of {values}",
            ["chips.anyOfMore"] = "any of {values} +{n}",
            ["ops.equals"] = "equals",
            ["ops.not-equals"] = "not equals",
            ["ops.contains"] = "contains",
            ["ops.starts-with"] = "starts with",
            ["ops.ends-with"] = "ends with",
            ["ops.gt"] = "greater than",
            ["ops.gte"] = "greater or equal",
            ["ops.lt"] = "less than",
            ["ops.lte"] = "less or equal",
            ["ops.is-empty"] = "is empty",
            ["ops.is-not-empty"] = "is not empty",
            ["ops.between"] = "between"
        },
        ["es"] = new Dictionary<string, string>
        {
            ["search.placeholder"] = "Buscar...",
            ["search.aria"] = "Buscar",
            ["theme.aria"] = "Cambiar tema de color",
            ["export.aria"] = "Exportar filas filtradas",
            ["export.csv"] = "CSV (.csv)",
            ["export.xlsx"] = "Excel (.xlsx)",
            ["pager.rowsPerPage"] = "Filas por página",
            ["pager.prev"] = "Anterior",
            ["pager.next"] = "Siguiente",
            ["pager.first"] = "Primera",
            ["range.keysetPage"] = "{n} en esta página",
            ["filter.values.more"] = "Mostrando los primeros {shown} valores. Escribe para buscar más.",
            ["filter.range.from"] = "Desde",
            ["filter.range.to"] = "Hasta",
            ["chips.between"] = "entre {from} y {to}",
            ["chips.from"] = "desde {from}",
            ["chips.to"] = "hasta {to}",
            ["records.one"] = "1 registro",
            ["records.many"] = "{n} registros",
            ["range.empty"] = "Sin registros",
            ["range.format"] = "{from}-{to} de {total}",
            ["records.manyCapped"] = "más de {n} registros",
            ["range.formatCapped"] = "{from}-{to} de más de {total}",
            ["filter.values.search"] = "Filtrar valores...",
            ["filter.values.selectAll"] = "Seleccionar todo",
            ["filter.values.loading"] = "Cargando...",
            ["filter.values.truncated"] = "Mostrando {shown} de {total} valores",
            ["filter.value.placeholder"] = "Valor",
            ["filter.apply"] = "Aplicar",
            ["filter.clear"] = "Limpiar",
            ["filter.aria"] = "Filtrar {field}",
            ["pin.aria"] = "Fijar columna {field}",
            ["pin.left.aria"] = "Fijar la columna {field} a la izquierda",
            ["pin.right.aria"] = "Fijar la columna {field} a la derecha",
            ["pin.none.aria"] = "Dejar de fijar la columna {field}",
            ["group.placeholder"] = "Agrupar por...",
            ["group.aria"] = "Agrupar por",
            ["group.blank"] = "(Vacíos)",
            ["group.rows.truncated"] = "Mostrando {shown} de {total} filas de este grupo. Filtra para acotarlo.",
            ["group.toggle.aria"] = "Alternar grupo",
            ["group.panel.hint"] = "Arrastra aquí el encabezado de una columna para agrupar por ella",
            ["group.remove.aria"] = "Quitar agrupamiento por {field}",
            ["agg.sum"] = "Suma",
            ["agg.avg"] = "Prom.",
            ["agg.min"] = "Mín.",
            ["agg.max"] = "Máx.",
            ["agg.count"] = "Conteo",
            ["agg.total"] = "Total",
            ["agg.subtotal"] = "Subtotal",
            ["columns.aria"] = "Mostrar u ocultar columnas",
            ["columns.title"] = "Columnas",
            ["columns.reset"] = "Mostrar todas",
            ["actions.header"] = "Acciones",
            ["detail.header"] = "Detalle",
            ["detail.toggle.aria"] = "Mostrar u ocultar detalle",
            ["detail.loading"] = "Cargando...",
            ["rows.loading"] = "Cargando...",
            ["detail.error"] = "No se pudo cargar el detalle.",
            ["detail.retry"] = "Reintentar",
            ["views.aria"] = "Vistas guardadas",
            ["views.title"] = "Vistas",
            ["views.default"] = "Vista por defecto",
            ["views.shared"] = "Predefinidas",
            ["views.mine"] = "Mis vistas",
            ["views.empty"] = "Aún no hay vistas guardadas.",
            ["views.placeholder"] = "Nombre de la vista",
            ["views.save"] = "Guardar",
            ["views.delete.aria"] = "Borrar la vista {name}",
            ["select.all.aria"] = "Seleccionar todo en la página",
            ["select.row.aria"] = "Seleccionar fila",
            ["select.selected.one"] = "1 seleccionado",
            ["select.selected.many"] = "{n} seleccionados",
            ["select.export"] = "Exportar CSV",
            ["select.clear"] = "Limpiar",
            ["select.row.disabled"] = "Esta fila no se puede seleccionar",
            ["bulk.unavailable"] = "No disponible para algunas de las filas seleccionadas",
            ["bulk.confirm.one"] = "{action}: ¿aplicar a la fila seleccionada?",
            ["bulk.confirm.many"] = "{action}: ¿aplicar a las {n} filas seleccionadas?",
            ["chips.remove"] = "Quitar filtro",
            ["chips.invalid"] = "Este valor no es válido para la columna, así que el filtro no encuentra nada. Haz clic para quitarlo.",
            ["chips.anyOf"] = "alguno de {values}",
            ["chips.anyOfMore"] = "alguno de {values} +{n}",
            ["ops.equals"] = "igual a",
            ["ops.not-equals"] = "distinto de",
            ["ops.contains"] = "contiene",
            ["ops.starts-with"] = "comienza con",
            ["ops.ends-with"] = "termina con",
            ["ops.gt"] = "mayor que",
            ["ops.gte"] = "mayor o igual",
            ["ops.lt"] = "menor que",
            ["ops.lte"] = "menor o igual",
            ["ops.is-empty"] = "está vacío",
            ["ops.is-not-empty"] = "no está vacío",
            ["ops.between"] = "entre"
        }
    };
}

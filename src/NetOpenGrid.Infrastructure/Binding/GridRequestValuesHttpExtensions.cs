using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NetOpenGrid.Application.Binding;

namespace NetOpenGrid.Infrastructure.Binding;

public static class GridRequestValuesHttpExtensions
{
    /// <summary>
    /// The grid's view of a request: its query string as the grid parameters, its services, its
    /// path and its route values as <see cref="GridRequestValues.Context"/>. Route values are what
    /// routing matched in the path (<c>tenant</c> in <c>/c/{tenant}/calls</c>); nothing from the
    /// query string ever lands there, so a context parameter cannot be forged with <c>?tenant=…</c>.
    /// </summary>
    public static GridRequestValues ToGridRequestValues(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = request.Query;

        GridRequestValues values;
        if (query.Count == 0)
        {
            values = GridRequestValues.Empty;
        }
        else
        {
            var entries = new List<KeyValuePair<string, IReadOnlyList<string>>>(query.Count);
            foreach (var (key, queryValues) in query)
            {
                var list = new List<string>(queryValues.Count);
                foreach (var value in queryValues)
                {
                    if (value is not null)
                    {
                        list.Add(value);
                    }
                }

                entries.Add(new(key, list));
            }

            values = new GridRequestValues(entries);
        }

        values = values.WithServices(request.HttpContext.RequestServices).WithRequestPath(request.Path.Value);

        var routeValues = request.RouteValues;
        return routeValues.Count == 0 ? values : values.WithContext(RouteContext(routeValues));
    }

    private static IEnumerable<KeyValuePair<string, string?>> RouteContext(RouteValueDictionary routeValues)
    {
        foreach (var (name, value) in routeValues)
        {
            yield return new(name, Convert.ToString(value, CultureInfo.InvariantCulture));
        }
    }
}

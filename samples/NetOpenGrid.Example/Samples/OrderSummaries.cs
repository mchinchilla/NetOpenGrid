namespace NetOpenGrid.Example.Samples;

/// <summary>A customer and what it ordered: a row of the "top-customers" grid (Pages/Multi.cshtml).</summary>
public sealed record CustomerTotal(string Customer, int Orders, decimal Total);

/// <summary>A city and what was ordered from it: a row of the "top-cities" grid.</summary>
public sealed record CityTotal(string City, string Country, int Orders, decimal Total);

/// <summary>A country and what was ordered from it: a row of the "countries" grid, the master of Pages/Multi.cshtml.</summary>
public sealed record CountryTotal(string Country, int Orders, int Items, decimal Total);

/// <summary>Summaries of the demo orders, computed once at startup. A real app would query them.</summary>
public static class OrderSummaries
{
    public static IReadOnlyList<CustomerTotal> TopCustomers(IEnumerable<Order> orders, int count = 10) => orders
        .GroupBy(o => o.Customer)
        .Select(g => new CustomerTotal(g.Key, g.Count(), g.Sum(o => o.Total)))
        .OrderByDescending(c => c.Total)
        .Take(count)
        .ToList();

    public static IReadOnlyList<CityTotal> TopCities(IEnumerable<Order> orders, int count = 10) => orders
        .GroupBy(o => (o.City, o.Country))
        .Select(g => new CityTotal(g.Key.City, g.Key.Country, g.Count(), g.Sum(o => o.Total)))
        .OrderByDescending(c => c.Total)
        .Take(count)
        .ToList();

    public static IReadOnlyList<CountryTotal> Countries(IEnumerable<Order> orders) => orders
        .GroupBy(o => o.Country)
        .Select(g => new CountryTotal(g.Key, g.Count(), g.Sum(o => o.Items), g.Sum(o => o.Total)))
        .OrderBy(c => c.Country, StringComparer.Ordinal)
        .ToList();
}

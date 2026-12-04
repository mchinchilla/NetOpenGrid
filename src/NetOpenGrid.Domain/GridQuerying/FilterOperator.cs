namespace NetOpenGrid.Domain.GridQuerying;

public enum FilterOperator
{
    Equals,
    NotEquals,
    Contains,
    StartsWith,
    EndsWith,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
    IsEmpty,
    IsNotEmpty,
    In,

    /// <summary>Inclusive range, <c>from..to</c>; either end may be left out (<c>from..</c>, <c>..to</c>).</summary>
    Between
}

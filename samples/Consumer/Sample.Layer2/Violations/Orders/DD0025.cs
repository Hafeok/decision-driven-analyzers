#if DD_SAMPLE_VIOLATIONS
namespace Sample.Layer2.Violations.Orders;

// Not a violation: the declared result. It says which of the three ways an act ended.
internal sealed record Outcome<T>(T? Value, bool Succeeded, string? Refusal);

// DD0025: an act that throws and returns a bare value. A caller cannot tell a refusal from a
// failure, and nothing in the signature says either can happen.
internal sealed class PriceOrder
{
    internal int Handle(int quantity)
    {
        if (quantity > 100)
        {
            throw new System.InvalidOperationException("Too many.");
        }

        return quantity * 2;
    }
}

// Conforming, beside it: the same act saying how it ended.
internal sealed class PriceOrderStated
{
    internal Outcome<int> Handle(int quantity) =>
        quantity > 100
            ? new Outcome<int>(0, false, "Too many.")
            : new Outcome<int>(quantity * 2, true, null);
}
#endif

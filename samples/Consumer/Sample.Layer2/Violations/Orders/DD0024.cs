#if DD_SAMPLE_VIOLATIONS
namespace Sample.Layer2.Violations.Orders;

// DD0024: an act that changes its own state and returns nothing.
internal sealed class CountOrders
{
    private int count;

    internal void Handle() => count++;

    internal int Read() => count;
}
#endif

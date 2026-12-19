#if DD_SAMPLE_VIOLATIONS
namespace Sample.Layer2.Violations.Orders;

// DD0027: an act that writes a thing and traces itself. The next act will trace itself too, a
// little differently, and this one changes whenever tracing does.
internal sealed class BillOrder
{
    private readonly IOrderStore store;
    private readonly System.Diagnostics.ActivitySource source;

    internal BillOrder(IOrderStore store, System.Diagnostics.ActivitySource source)
    {
        this.store = store;
        this.source = source;
    }

    internal Outcome<int> Handle(int sum)
    {
        using System.Diagnostics.Activity? activity = source.StartActivity("bill");
        store.Save(new Invoice(sum));

        return new Outcome<int>(sum, true, null);
    }
}
#endif

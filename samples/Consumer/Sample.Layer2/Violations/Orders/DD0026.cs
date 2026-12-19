#if DD_SAMPLE_VIOLATIONS
namespace Sample.Layer2.Violations.Orders;

// Not violations: a store and a bus, and the two things written to them. Sample.Layer2.csproj names
// IOrderStore.Save and IOrderBus.Publish in ArchWritingMembers, which is how the act rules know
// that calling them writes.
internal interface IOrderStore
{
    void Save(Invoice invoice);
}

internal interface IOrderBus
{
    void Publish(Shipment shipment);
}

internal sealed record Invoice(int Sum);

internal sealed record Shipment(int Parcels);

// DD0026: an act that writes two things. If the bus is down after the invoice is saved, the invoice
// stands and the shipment was never announced, and nothing in the act says so.
internal sealed class CloseOrder
{
    private readonly IOrderStore store;
    private readonly IOrderBus bus;

    internal CloseOrder(IOrderStore store, IOrderBus bus)
    {
        this.store = store;
        this.bus = bus;
    }

    internal Outcome<int> Handle(int sum, int parcels)
    {
        store.Save(new Invoice(sum));
        bus.Publish(new Shipment(parcels));

        return new Outcome<int>(sum, true, null);
    }
}
#endif

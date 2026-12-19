#if DD_SAMPLE_VIOLATIONS
namespace Sample.Layer2.Violations.Orders;

// DD0028: a message published inside a transaction on the store. If the transaction rolls back,
// the invoice is gone and the shipment has still been announced.
internal sealed class ShipOrder
{
    private readonly IOrderStore store;
    private readonly IOrderBus bus;

    internal ShipOrder(IOrderStore store, IOrderBus bus)
    {
        this.store = store;
        this.bus = bus;
    }

    internal Outcome<int> Handle(int sum, int parcels)
    {
        using (System.Transactions.TransactionScope scope = new System.Transactions.TransactionScope())
        {
            store.Save(new Invoice(sum));
            bus.Publish(new Shipment(parcels));
            scope.Complete();
        }

        return new Outcome<int>(sum, true, null);
    }
}
#endif

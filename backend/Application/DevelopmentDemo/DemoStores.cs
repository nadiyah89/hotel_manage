namespace Dotnetdashboard.Application.DevelopmentDemo;

public sealed record DemoStock(string PropertyId, string ItemCode, string ItemName, int OnHand);
public sealed record DemoStoreReceipt(string Id, string PropertyId, string ItemCode, int Quantity,
    string Supplier, string RequestKey, DateTimeOffset ReceivedAt)
{
    public string Label => "DEMO STORES RECEIPT — NO REAL PURCHASE OR PAYMENT";
}

public sealed partial class DemoWorkspace
{
    private readonly Dictionary<string, int> stock = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DemoStoreReceipt> storeReceipts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> storeKeys = new(StringComparer.Ordinal);
    private static string StockKey(string property, string item) => property + ":" + item;
    private int OnHand(string property, string item) => stock.GetValueOrDefault(StockKey(property, item), 20);

    public DemoStock[] Stocks(string property)
    {
        lock (gate)
        {
            if (!catalogue.Any(p => p.Id == property)) throw new DemoFault(404, "property", "Demo property not found.");
            return diningMenu.Select(x => new DemoStock(property, x.Code, x.Name, OnHand(property, x.Code))).ToArray();
        }
    }

    public DemoStoreReceipt[] StoreReceipts(string property)
    {
        lock (gate) return storeReceipts.Values.Where(r => r.PropertyId == property).ToArray();
    }

    public DemoStoreReceipt Restock(string property, string itemCode, int quantity, string supplier, string requestKey)
    {
        lock (gate)
        {
            if (!catalogue.Any(p => p.Id == property)) throw new DemoFault(404, "property", "Demo property not found.");
            if (!diningMenu.Any(i => i.Code == itemCode)) throw new DemoFault(400, "item", "Unsupported Demo stores item.");
            if (quantity is < 1 or > 100 || string.IsNullOrWhiteSpace(supplier) || supplier.Length > 100 ||
                !Guid.TryParse(requestKey, out _)) throw new DemoFault(400, "receipt", "Use 1–100 items, fictional supplier and a UUID key.");
            var key = property + ":" + requestKey;
            if (storeKeys.TryGetValue(key, out var oldId))
            {
                var old = storeReceipts[oldId];
                if (old.ItemCode != itemCode || old.Quantity != quantity || old.Supplier != supplier.Trim())
                    throw new DemoFault(409, "key", "Demo receipt key reused with different data.");
                return old;
            }
            var receipt = new DemoStoreReceipt(Id(), property, itemCode, quantity, supplier.Trim(), requestKey, Now);
            var stockKey = StockKey(property, itemCode);
            stock[stockKey] = checked(OnHand(property, itemCode) + quantity);
            storeReceipts.Add(receipt.Id, receipt);
            storeKeys.Add(key, receipt.Id);
            return receipt;
        }
    }

    private void ConsumeStock(string property, string itemCode, int quantity)
    {
        var available = OnHand(property, itemCode);
        if (quantity > available) throw new DemoFault(409, "stock", "Demo kitchen item is out of stock.");
        stock[StockKey(property, itemCode)] = available - quantity;
    }
}

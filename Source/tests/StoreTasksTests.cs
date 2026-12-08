using System;
using System.Linq;
using InventarioCompras;
using Newtonsoft.Json;

static class StoreTasksTests
{
    static ProductStock Product(int id = 0, int shelf = 5, int storage = 40, int capacity = 60) => new ProductStock {
        Id = id, Name = "Producto " + id, Unlocked = true, Assortment = true, Shelf = shelf, Storage = storage,
        ShelfCapacity = capacity, AverageSold = 20, HistoryDays = 7, LastHistoryDay = 9, UnitsPerBox = 12, BoxPrice = 10
    };
    public static void Run(Action<bool, string> check)
    {
        var product = Product(shelf: 10, storage: 80);
        var task = StoreTasks.For(product, 10);
        check(task.Units == 50 && task.ShelfDays == .5, "restock units stop at assigned shelf capacity and shelf days exclude warehouse stock");
        product.Storage = 4;
        check(StoreTasks.For(product, 10).Units == 4, "small warehouse stock yields a partial restock rather than a purchase");
        product.Storage = 0; product.IncomingUnits = 100; product.CartBoxes = 100; product.Carried = 100; product.Loose = 100; product.InVehicles = 100;
        check(StoreTasks.For(product, 10) == null, "orders, carried, loose and vehicle stock cannot masquerade as available warehouse units");
        product.Storage = 40; product.Shelf = 60;
        check(StoreTasks.For(product, 10) == null, "full shelf is never assigned more restocking");
        product.Shelf = 70;
        check(StoreTasks.For(product, 10) == null, "overfull shelf never creates negative restock quantities");
        product.Shelf = 0; product.ShelfCapacity = 0;
        check(StoreTasks.For(product, 10) == null, "unassigned shelf space is excluded");
        product.ShelfCapacity = 60; product.Unlocked = false;
        check(StoreTasks.For(product, 10) == null, "locked products do not produce tasks");
        product.Unlocked = true; product.HistoryDays = 0;
        check(StoreTasks.For(product, 10).Priority == RestockPriority.Empty && !StoreTasks.For(product, 10).ShelfDays.HasValue, "empty shelf is urgent even when no historical forecast is available");
        product.Shelf = 5; product.HistoryDays = 2;
        check(!StoreTasks.For(product, 10).ShelfDays.HasValue, "two sales days cannot produce a confident shelf forecast");
        product.HistoryDays = 3; product.LastHistoryDay = 8;
        check(StoreTasks.For(product, 10).ShelfDays == .25, "three valid recent days support an explicitly approximate shelf forecast");
        product.LastHistoryDay = 7;
        check(!StoreTasks.For(product, 10).ShelfDays.HasValue && StoreTasks.For(product, 10).Reason.Contains("%"), "old sales fall back to actual shelf fill instead of predicting depletion");
        product.LastHistoryDay = 10;
        check(!StoreTasks.For(product, 10).ShelfDays.HasValue, "current incomplete day cannot qualify as recent completed sales");
        product.LastHistoryDay = 9;
        foreach (double demand in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            product.AverageSold = demand;
            check(!StoreTasks.For(product, 10).ShelfDays.HasValue, "invalid or zero demand never becomes a depletion estimate");
        }
        var empty = Product(1, shelf: 0);
        var low = Product(2, shelf: 3);
        var ordinary = Product(3, shelf: 40);
        var rows = new[] { ordinary, low, empty }.Select(p => new PlanRow { Product = p, Tracked = false }).ToList();
        var order = StoreTasks.Replenishment(rows, 10);
        check(order.Select(t => t.Product.Id).SequenceEqual(new[] { 1, 2, 3 }), "empty and low shelves precede routine top ups");
        check(StoreTasks.Replenishment(rows.AsEnumerable().Reverse(), 10).Select(t => t.Product.Id).SequenceEqual(order.Select(t => t.Product.Id)), "restock order is deterministic regardless of source enumeration");
        check(order.Count == 3, "excluding a product from purchasing does not hide an already assigned shelf from manual restocking");
        product = Product(shelf: 1, storage: int.MaxValue);
        product.ShelfCapacity = long.MaxValue;
        check(StoreTasks.For(product, 10).Units == int.MaxValue, "very large shelf capacity cannot overflow a warehouse quantity");
        var hostProducts=new[]{Product(10,shelf:0,storage:50),Product(11,shelf:20,storage:15),Product(12,shelf:60,storage:20)};
        var snapshot=new BoardSnapshot { Session="guest-restock",Serial=1,Day=10,Settings=new Settings(),Products=hostProducts,
            Cart=Array.Empty<CartLine>(),Funds=500,CanManage=false };
        var received=BoardWire.Decode<BoardResult>(BoardWire.Encode(new BoardResult { Snapshot=snapshot })).Snapshot;
        var hostTasks=StoreTasks.Replenishment(Planner.Calculate(hostProducts,snapshot.Settings,500,0),10);
        var guestTasks=StoreTasks.Replenishment(Planner.Calculate(received.Products,received.Settings,received.Funds,0),received.Day);
        check(!received.CanManage && guestTasks.Count>0 && hostTasks.Select(t=>t.Product.Id+":"+t.Units).SequenceEqual(guestTasks.Select(t=>t.Product.Id+":"+t.Units)),
            "guest without buying permission receives identical restock advice through the actual board wire codec");
        hostProducts[0].Shelf+=50; hostProducts[0].Storage=0; snapshot.Serial++;
        received=BoardWire.Decode<BoardResult>(BoardWire.Encode(new BoardResult { Snapshot=snapshot })).Snapshot;
        guestTasks=StoreTasks.Replenishment(Planner.Calculate(received.Products,received.Settings,received.Funds,0),received.Day);
        check(received.Serial==2 && guestTasks.All(t=>t.Product.Id!=10) && guestTasks.Any(t=>t.Product.Id==11),
            "new host snapshot removes completed guest task while retaining other available work");
        check(received.Cart.Length==0 && received.Funds==500 && !received.CanManage,"read-only task refresh preserves money, cart and permissions");

        var random = new Random(7081206);
        for (int pass = 0; pass < 200; pass++)
        {
            var sample = Enumerable.Range(0, 40).Select(id => Product(id, random.Next(0, 150), random.Next(0, 150), random.Next(0, 150))).ToArray();
            foreach (var p in sample) { p.HistoryDays = random.Next(8); p.LastHistoryDay = random.Next(5, 11); p.IncomingUnits = random.Next(100); p.CartBoxes = random.Next(3); }
            var settings = new Settings();
            var planned = Planner.Calculate(sample, settings, 100000, 0);
            string before = JsonConvert.SerializeObject(sample);
            int[] purchases = planned.Select(r => r.Boxes).ToArray();
            var tasks = StoreTasks.Replenishment(planned, 10);
            check(before == JsonConvert.SerializeObject(sample) && purchases.SequenceEqual(Planner.Calculate(sample, settings, 100000, 0).Select(r => r.Boxes)), "advice never alters stock, deliveries, cart or purchasing decisions");
            check(tasks.All(t => t.Units > 0 && t.Units <= t.Product.Storage && t.Units <= t.Product.ShelfMissing), "every suggestion fits actual warehouse stock and shelf space");
            check(tasks.Select(t => t.Priority).SequenceEqual(tasks.Select(t => t.Priority).OrderBy(p => p)), "priority ordering remains stable for mixed random catalogues");
            check(tasks.All(t => !t.ShelfDays.HasValue || (t.Product.HistoryDays >= 3 && t.Product.LastHistoryDay >= 8 && t.Product.LastHistoryDay < 10)), "forecasts require sufficient recent completed history");
            foreach (var t in tasks)
            {
                t.Product.Storage -= (int)t.Units; t.Product.Shelf += (int)t.Units;
                check(StoreTasks.For(t.Product, 10) == null, "finishing a suggested restock removes the task automatically");
            }
        }
    }
}

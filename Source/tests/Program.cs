using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using InventarioCompras;
using Mirror;

static class Tests
{
    static int checks;
    static void Check(bool condition, string message) { checks++; if (!condition) throw new Exception("FAIL: " + message); }
    static ProductStock P(int id = 0, int stock = 10, int box = 12, double price = 10, double sold = 30) => new ProductStock { Id = id, Name = "P" + id, Unlocked = true, Assortment = true, Shelf = stock, UnitsPerBox = box, BoxPrice = price, AverageSold = sold, HistoryDays = 7 };
    static PlanRow One(ProductStock p, Settings settings = null, double funds = 100000, double cart = 0) => Planner.Calculate(new[] { p }, settings ?? new Settings(), funds, cart)[0];
    static IEnumerator OrderSuccess(Action<string> done) { yield return null; done("Listo"); }
    static IEnumerator OrderFailure(Action<string> done) { yield return null; throw new InvalidOperationException("simulated partial order"); }
    static void Drain(IEnumerator routine) { while (routine.MoveNext()) { } }
    static void Main(string[] args)
    {
        OfflineRegression.Run(Check);
        StoreTasksTests.Run(Check);
        SmokeBreakTests.Run(Check);
        CargoSlotsTests.Run(Check);
        var p = P(stock: 20); p.IncomingUnits = 10;
        var row = One(p);
        Check(row.Coverage.HasValue && Math.Abs(row.Coverage.Value - 20.0 / 30) < 1e-9, "coverage excludes incoming");
        Check(row.Boxes == 0, "at minimum after incoming: no duplicate order");
        p.IncomingUnits = 0;
        Check(One(p).Boxes == 6, "70 missing rounded up to six 12-unit boxes");
        p.CartBoxes = 1;
        Check(One(p).Boxes == 0, "existing cart counted toward threshold");
        p = P(stock: 0, box: 7);
        Check(One(p).Boxes == 13, "small packages require more boxes");
        p.UnitsPerBox = 50;
        Check(One(p).Boxes == 2, "large packages require fewer boxes");
        p = P(stock: 0); p.Unlocked = false;
        Check(!One(p).Triggered && One(p).Boxes == 0, "locked products cannot be ordered");
        p = P(stock: 0); p.Assortment = false;
        Check(!One(p).Tracked, "unused products are visible but not auto included");
        var s = new Settings(); s.Rules[0] = new ProductRule { Tracking = Tracking.Included };
        Check(One(p, s).Boxes > 0, "explicit inclusion overrides assortment");
        s.Rules[0].Tracking = Tracking.Excluded;
        Check(One(P(stock: 0), s).Boxes == 0, "explicit exclusion");
        p = P(stock: 0); p.HistoryDays = 0;
        Check(One(p).Boxes == 0 && One(p).Reason.Contains("historial"), "unknown history must not invent demand");
        p.HistoryDays = 7; p.AverageSold = 0;
        Check(One(p).Boxes == 0, "zero demand is not infinite demand");
        s = new Settings { Unit = RuleUnit.Units, Minimum = 10, Target = 40 };
        p = P(stock: 9, box: 12, sold: 0); p.HistoryDays = 0;
        Check(One(p, s).Boxes == 3, "fixed units work without history");
        p.Shelf = 10;
        Check(One(p, s).Boxes == 0, "strictly below threshold, not equal");
        s.Unit = RuleUnit.Boxes; s.Minimum = 2; s.Target = 5;
        p.Shelf = 12;
        Check(One(p, s).Boxes == 4, "box thresholds converted to units");
        s.Rules[0] = new ProductRule { UseGlobal = false, Unit = RuleUnit.Units, Minimum = 13, Target = 25 };
        Check(One(p, s).Boxes == 2, "per-product rule overrides global");
        s = new Settings { Unit = RuleUnit.Units, Minimum = 100, Target = 1000, MaxBoxesPerProduct = 3 };
        Check(One(P(stock: 0), s).Boxes == 3, "per-product cap");
        s = new Settings { CashReserve = 950 };
        Check(One(P(stock: 0), s, 1000).Boxes == 5, "reserve funds preserved");
        Check(One(P(stock: 0), s, 900).Boxes == 0, "no spending below reserve");
        s = new Settings { OrderBudget = 35 };
        Check(One(P(stock: 0), s, 1000, 20).Boxes == 1, "budget includes cart cost");
        Check(One(P(stock: 0), s, 1000, 40).Boxes == 0, "cart exceeding budget adds nothing");
        p = P(stock: 0, price: 0);
        Check(One(p).Boxes == 0, "invalid price rejected");
        p = P(stock: 0, box: 0);
        Check(One(p).Boxes == 0, "zero-sized box rejected");
        p = P(stock: 0); p.Storage = 10; p.Loose = 10; p.InVehicles = 5; p.Carried = 5;
        Check(p.Stock == 30 && One(p).Boxes == 0, "all physical inventory counts once");
        var candidates = new[] { P(1, stock: 0), P(2, stock: 3) };
        var rows = Planner.Calculate(candidates, new Settings(), 20, 0);
        Check(rows.All(r => r.Boxes == 1), "fair one-box passes distribute limited funds");
        rows = Planner.Calculate(candidates, new Settings(), 10, 0);
        Check(rows[0].Boxes == 1 && rows[1].Boxes == 0, "lowest coverage gets first box");
        rows = Planner.Calculate(new[] { P(stock: 0, price: .1) }, new Settings(), .3, 0);
        Check(rows[0].Boxes == 3, "cents avoid floating budget errors");
        p = P(stock: 0); row = One(p); p.CartBoxes += row.Boxes;
        Check(One(p).Boxes == 0, "repeated add proposal is idempotent");
        var batch = new CargoBatch { Role = 3 };
        for (int i = 0; i < 5; i++) Check(batch.Add(new CargoBox(i % 2, i + 1, i + 100), 6), "five additional boxes fit beside one active box");
        Check(batch.Count == 5 && !batch.Add(new CargoBox(0, 50, 999), 6), "total capacity is six, never seven");
        Check(batch.UnitsFor(0) == 9 && batch.UnitsFor(1) == 6, "mixed products and partial boxes retain exact counts");
        try { batch.TransferFirst(_ => throw new InvalidOperationException("destination unavailable")); } catch (InvalidOperationException) { }
        Check(batch.Count == 5 && batch.UnitsFor(0) == 9, "failed destination retains original cargo for recovery");
        var savedCargo = new List<CargoBox>();
        while (batch.Count > 0) batch.TransferFirst(box => savedCargo.Add(box));
        Check(batch.Count == 0 && savedCargo.Count == 5 && savedCargo.Sum(x => x.Units) == 15, "save flush transfers all extra cargo once");
        batch.TransferFirst(box => savedCargo.Add(box));
        Check(savedCargo.Count == 5, "repeated flush is idempotent");
        Check(!batch.Add(new CargoBox(0, 0, 1), 6) && !batch.Add(new CargoBox(-1, 10, 2), 6), "empty and invalid boxes are excluded");
        Check(batch.Add(new CargoBox(0, 3, 1), 6) && !batch.Add(new CargoBox(0, 3, 1), 6), "source reservation prevents double pickup");
        Check(!new CargoBatch().Add(new CargoBox(0, 3, 1), 1), "capacity one restores single-box behavior");
        Check(CargoState.ActiveBoxAlreadyPlaced(3, 5) && CargoState.ActiveBoxAlreadyPlaced(2, 6), "cleanup states do not duplicate already deposited active box on save");
        Check(!CargoState.ActiveBoxAlreadyPlaced(3, 3) && !CargoState.ActiveBoxAlreadyPlaced(2, 4) && !CargoState.ActiveBoxAlreadyPlaced(3, 4), "in-transit and pending-delivery boxes still belong to employee");
        Check(!CargoState.ActiveBoxAlreadyPlaced(1, 5) && !CargoState.ActiveBoxAlreadyPlaced(7, 6), "other jobs retain their own state meanings");
        Check(CargoState.MustReleaseBeforeIdle(0, 1, 3, false, false), "resting worker must release every carried box");
        Check(CargoState.MustReleaseBeforeIdle(3, 10, 3, false, false) && CargoState.MustReleaseBeforeIdle(2, 0, 2, false, false), "both warehouse rest and restocker idle are cargo-free states");
        Check(CargoState.MustReleaseBeforeIdle(4, 0, 3, false, false) && CargoState.MustReleaseBeforeIdle(2, 0, 3, false, false), "changing jobs including warehouse to restocker releases the old load");
        Check(CargoState.MustReleaseBeforeIdle(2, 4, 2, true, false) && CargoState.MustReleaseBeforeIdle(3, 3, 3, false, true), "dismissal and riot release current and stored cargo");
        Check(!CargoState.MustReleaseBeforeIdle(2, -1, 2, false, false) && !CargoState.MustReleaseBeforeIdle(3, -1, 3, false, false), "ordinary short placement and merging waits do not drop goods");
        Check(!CargoState.MustReleaseBeforeIdle(3, 18, 3, false, false) && !CargoState.MustReleaseBeforeIdle(2, 3, 2, false, false), "productive warehouse and restocking trips keep their load");
        var visualChildren = new List<object>(); var deferredDestroyed = new List<object>();
        for (int change = 0; change < 100; change++)
        {
            var keep = change % 4 == 0 ? null : visualChildren.FirstOrDefault();
            HeldVisualSlot.Clean(visualChildren, keep, child => { visualChildren.Remove(child); deferredDestroyed.Add(child); });
            if (keep == null) visualChildren.Add(new object());
            Check(visualChildren.Count == 1, "repeated employee equipment updates own exactly one held model before deferred destroys run");
        }
        visualChildren.Add(new object()); visualChildren.Add(new object());
        HeldVisualSlot.Clean(visualChildren, null, child => { visualChildren.Remove(child); deferredDestroyed.Add(child); });
        Check(visualChildren.Count == 0 && deferredDestroyed.Count > 1, "unequip detaches every old model immediately, including existing stacked ghosts");
        var liveBox = new CargoBox(2, 13, 11);
        var savedEmployee = EmployeeCargoRecord.Capture(4, 17, "Empleado de prueba", 3, 18, liveBox,
            new[] { new CargoBox(4, 9, 12), new CargoBox(2, 7, 13) }, new[] { 1, 5 });
        liveBox.Units = 0;
        Check(savedEmployee.Active.Units == 13 && savedEmployee.AllBoxes.Count() == 5 && savedEmployee.AllBoxes.Sum(b => b.Units) == 29, "save snapshot copies active, additional and empty boxes without changing or spawning live cargo");
        var cargoDoc = new EmployeeCargoDocument { Employees = new List<EmployeeCargoRecord> { savedEmployee } };
        var cargoRoundTrip = Newtonsoft.Json.JsonConvert.DeserializeObject<EmployeeCargoDocument>(Newtonsoft.Json.JsonConvert.SerializeObject(cargoDoc));
        cargoRoundTrip.Validate();
        Check(cargoRoundTrip.Id == cargoDoc.Id && cargoRoundTrip.Employees[0].Slot == 4 && cargoRoundTrip.Employees[0].NpcId == 17 && cargoRoundTrip.Employees[0].AllBoxes.Sum(b => b.Units) == 29, "employee cargo survives native-cache JSON payload with stable owner and exact quantities");
        var deliveredSnapshot = EmployeeCargoRecord.Capture(0, 1, "Empleado", 3, 5, new CargoBox(0, 50, 0), new[] { new CargoBox(1, 8, 1) }, new[] { 2 });
        Check(deliveredSnapshot.Active == null && deliveredSnapshot.AllBoxes.Sum(b => b.Units) == 8, "warehouse delivery cleanup does not save another copy of already placed goods");
        deliveredSnapshot = EmployeeCargoRecord.Capture(0, 1, "Empleado", 2, 6, new CargoBox(0, 50, 0), new[] { new CargoBox(1, 8, 1) }, Array.Empty<int>());
        Check(deliveredSnapshot.Active == null && deliveredSnapshot.AllBoxes.Count() == 1, "restocker delivery cleanup likewise excludes the already stored active box");
        var restoreLedger = new CargoRestoreLedger(); int restoreCalls = 0;
        Check(restoreLedger.RestoreOnce(cargoDoc.Id, 4, () => restoreCalls++) && !restoreLedger.RestoreOnce(cargoDoc.Id, 4, () => restoreCalls++) && restoreCalls == 1, "repeated native cache reads cannot restore the same employee twice");
        try { restoreLedger.RestoreOnce(cargoDoc.Id, 5, () => throw new InvalidOperationException("employee not spawned")); } catch (InvalidOperationException) { }
        Check(restoreLedger.RestoreOnce(cargoDoc.Id, 5, () => restoreCalls++) && restoreCalls == 2, "failed restoration can retry once the employee is ready");
        Check(new CargoRestoreLedger().RestoreOnce(cargoDoc.Id, 4, () => restoreCalls++), "a genuine new game load may restore the same saved document again");
        var restoredBatch = new CargoBatch(); restoredBatch.ReplaceForRestore(new[] { new CargoBox(1, 3, 1), new CargoBox(1, 2, 1) });
        Check(restoredBatch.Count == 2 && restoredBatch.UnitsFor(1) == 5, "restored physical source ids do not collapse distinct same-product boxes");
        try { restoredBatch.ReplaceForRestore(Enumerable.Range(0, 6).Select(i => new CargoBox(i, 2, i))); Check(false, "reject oversized restored batch"); } catch (ArgumentException) { Check(restoredBatch.Count == 2 && restoredBatch.UnitsFor(1) == 5, "invalid restoration leaves existing cargo intact"); }
        try { new EmployeeCargoDocument { Employees = new List<EmployeeCargoRecord> { savedEmployee, savedEmployee } }.Validate(); Check(false, "reject duplicate saved owners"); } catch (ArgumentException) { Check(true, "reject duplicate saved owners"); }
        s = new Settings { Minimum = 2, Target = 4 };
        p = P(stock: 9, sold: 10);
        row = One(p, s);
        Check(row.Boxes == 3 && ProposalStatus.From(new[] { row }, false, s.OrderMode).CanAdd, "threshold cycle starts with actionable order");
        p.CartBoxes = row.Boxes;
        row = One(p, s);
        Check(!ProposalStatus.From(new[] { row }, false, s.OrderMode).CanAdd && ProposalStatus.From(new[] { row }, false, s.OrderMode).Button.Contains("lista"), "already queued order explains why add button is disabled");
        p.Shelf += p.CartBoxes * p.UnitsPerBox; p.CartBoxes = 0;
        row = One(p, s);
        Check(!row.Triggered && ProposalStatus.From(new[] { row }, false, s.OrderMode).Button.Contains("mínimo"), "delivered order remains covered without changing thresholds");
        p.Shelf = 19;
        row = One(p, s);
        Check(row.Boxes == 2 && ProposalStatus.From(new[] { row }, false, s.OrderMode).CanAdd, "sales below the same threshold re-enable button automatically");
        s = new Settings { OrderMode = OrderMode.FillShelves };
        p = P(stock: 10); p.ShelfCapacity = 60; p.Storage = 20; p.HistoryDays = 0;
        row = One(p, s);
        Check(p.ShelfMissing == 50 && row.Boxes == 3, "fill shelves distinguishes physical gap from purchase need after warehouse stock");
        p.IncomingUnits = 12; p.CartBoxes = 1;
        Check(One(p, s).Boxes == 1, "fill shelves subtracts paid delivery and existing order list");
        p.Storage = 50;
        Check(One(p, s).Boxes == 0 && One(p, s).Reason.Contains("existencias"), "warehouse supply fills shelves without buying again");
        p.Shelf = 60; p.ShelfCapacity = 60; p.Storage = 0; p.IncomingUnits = 0; p.CartBoxes = 0;
        Check(One(p, s).Boxes == 0 && One(p, s).Reason.Contains("llenos"), "full shelf has no purchase proposal");
        p.Shelf = 0; p.ShelfCapacity = 0;
        Check(One(p, s).Boxes == 0, "unassigned shelf space is never counted as product capacity");
        p.Shelf = 0; p.ShelfCapacity = 100;
        row = One(p, s, 0);
        Check(row.Triggered && ProposalStatus.From(new[] { row }, false, s.OrderMode).Button.Contains("presupuesto"), "zero budget has an explicit button state");
        var operation = new OrderOperation(); bool callbackSawIdle = false; int errors = 0;
        var run = operation.Run(OrderSuccess, _ => callbackSawIdle = !operation.Busy, _ => errors++);
        Check(run.MoveNext() && operation.Busy, "order operation reports running while yielding");
        Drain(run);
        Check(!operation.Busy && callbackSawIdle, "success callback sees busy reset before UI refresh");
        callbackSawIdle = false;
        Drain(operation.Run(OrderFailure, _ => callbackSawIdle = !operation.Busy, _ => errors++));
        Check(!operation.Busy && callbackSawIdle && errors == 1, "partial failure cannot leave add button busy");
        Drain(operation.Run(OrderSuccess, _ => { }, _ => errors++));
        Check(!operation.Busy && errors == 1, "a second order is possible after failure");
        run = operation.Run(OrderSuccess, _ => { }, _ => errors++); run.MoveNext();
        (run as IDisposable).Dispose();
        Check(!operation.Busy, "cancelling an order releases busy state");
        var playerLoad = new PlayerCargoInventory();
        int oldRevision = playerLoad.Revision;
        Check(playerLoad.Store(new CargoBox(0, 25, 1), oldRevision), "player can store the active box");
        Check(!playerLoad.Store(new CargoBox(0, 25, 1), oldRevision) && playerLoad.Count == 1, "replayed store request cannot duplicate box");
        for (int i = 1; i < 5; i++) Check(playerLoad.Store(new CargoBox(i, i + 2, i + 1), playerLoad.Revision), "five stored slots available");
        Check(!playerLoad.Store(new CargoBox(5, 10, 7), playerLoad.Revision), "player cannot store a sixth box beside the hand slot");
        Check(playerLoad.Swap(new CargoBox(9, 18, 8), playerLoad.Revision, out var selectedBox) && selectedBox.Product == 0 && playerLoad.Count == 5 && playerLoad.UnitsFor(9) == 18, "swap exchanges hand with first stored box without exceeding capacity");
        Check(!playerLoad.Swap(null, playerLoad.Revision - 1, out _), "stale swap request is rejected");
        int beforeFlushRevision = playerLoad.Revision;
        try { playerLoad.TransferFirst(_ => throw new Exception("save failed")); } catch { }
        Check(playerLoad.Count == 5 && playerLoad.Revision == beforeFlushRevision, "failed player save retains cargo and revision");
        var restored = new List<CargoBox>();
        while (playerLoad.Count > 0) playerLoad.TransferFirst(restored.Add);
        Check(restored.Count == 5 && restored.Sum(x => x.Units) == 36, "player saved load contains every box once");
        Check(playerLoad.Store(new CargoBox(1, 0, 10), playerLoad.Revision), "empty boxes can be carried for recycling");
        Check(new PlayerCargoInventory().Count == 0, "second player's inventory is independent");
        var fluidLoad = new PlayerCargoInventory();
        CargoBox fluidHand = null;
        int removedSources = 0;
        for (int i = 0; i < 6; i++)
        {
            var incoming = new CargoBox(i, i + 1, i + 200);
            Check(fluidLoad.Collect(fluidHand, incoming, fluidLoad.Revision, () => removedSources++), "consecutive pickups collect six without manual storage");
            fluidHand = incoming;
        }
        Check(fluidLoad.Count == 5 && fluidHand.Product == 5 && removedSources == 6, "six pickups retain one hand and five stored boxes");
        int fullRevision = fluidLoad.Revision;
        Check(!fluidLoad.Collect(fluidHand, new CargoBox(7, 3, 300), fullRevision, () => removedSources++) && removedSources == 6 && fluidLoad.Revision == fullRevision, "full cargo does not remove a seventh physical box");
        Check(!fluidLoad.Collect(fluidHand, new CargoBox(7, 3, 300), fullRevision - 1, () => removedSources++), "replayed pickup cannot take another world box");
        Check(fluidLoad.SwapAt(3, fluidHand, fluidLoad.Revision, out fluidHand) && fluidHand.Product == 3 && fluidLoad.Count == 5, "selector retrieves the requested mixed-product slot");
        Check(!fluidLoad.SwapAt(-1, fluidHand, fluidLoad.Revision, out _) && !fluidLoad.SwapAt(5, fluidHand, fluidLoad.Revision, out _), "invalid selector slots leave cargo unchanged");
        Check(fluidLoad.SwapAt(0, null, fluidLoad.Revision, out var unloadedNext) && fluidLoad.Count == 4, "after unloading next box moves from storage to free hand");
        var failureLoad = new PlayerCargoInventory();
        try { failureLoad.Collect(new CargoBox(0, 3, 1), new CargoBox(1, 4, 2), 0, () => throw new InvalidOperationException("box already taken")); } catch (InvalidOperationException) { }
        Check(failureLoad.Count == 0 && failureLoad.Revision == 0, "failed physical pickup leaves the current hand and revision untouched");
        Check(CargoSelection.Next(new[] { 1, 2, 1 }, new[] { 0, 8, 6 }, 1, false) == 2, "automatic unloading prefers a nonempty box of the same product");
        Check(CargoSelection.Next(new[] { 1, 2 }, new[] { 0, 8 }, 1, false) == 1, "automatic unloading skips empty boxes while products remain");
        Check(CargoSelection.Next(new[] { 1, 2 }, new[] { 0, 0 }, 1, false) == -1, "empty held box does not loop through other empties");
        Check(CargoSelection.Next(new[] { 1, 2 }, new[] { 0, 0 }, 1, true) == 0, "recycling or dropping retrieves remaining empty boxes");
        Check(CargoSelection.Next(Array.Empty<int>(), Array.Empty<int>(), 0, true) == -1, "empty inventory finishes automatic unloading");
        PlayerCargoMessages.Register();
        var wireRequest = new CargoRequest { Action = 5, Sequence = 42, Revision = 8, Equipped = 1, Product = 12, Units = 18, Epoch = 3, Slot = 4, BoxNetId = 4000000000U };
        var writer = new NetworkWriter();
        NetworkMessages.Pack(wireRequest, writer);
        var reader = new NetworkReader(writer.ToArraySegment());
        Check(reader.ReadUShort() == NetworkMessages.GetId<CargoRequest>(), "manual Mirror writer registers the correct request message id");
        var decodedRequest = Reader<CargoRequest>.read(reader);
        Check(decodedRequest.Action == 5 && decodedRequest.Sequence == 42 && decodedRequest.Revision == 8 && decodedRequest.Equipped == 1 && decodedRequest.Product == 12 && decodedRequest.Units == 18 && decodedRequest.Epoch == 3 && decodedRequest.Slot == 4 && decodedRequest.BoxNetId == 4000000000U && reader.Remaining == 0, "cargo pickup and selector requests round trip through actual game Mirror codec");
        var wireReply = new CargoReply { Kind = 1, Sequence = 42, Revision = 9, HandChanged = true, Equipped = 1, Product = 8, Units = 25, Epoch = 3, Products = new[] { 12, 4 }, Quantities = new[] { 18, 0 }, ActiveSlot = 0, Slots = new[] { 1, 4 }, Message = "Caja guardada · arroz y café" };
        writer.Reset(); NetworkMessages.Pack(wireReply, writer); reader = new NetworkReader(writer.ToArraySegment());
        Check(reader.ReadUShort() == NetworkMessages.GetId<CargoReply>(), "request and reply have distinct registered wire ids");
        var decodedReply = Reader<CargoReply>.read(reader);
        Check(decodedReply.Kind == 1 && decodedReply.Sequence == 42 && decodedReply.Revision == 9 && decodedReply.HandChanged && decodedReply.Product == 8 && decodedReply.Units == 25 && decodedReply.Epoch == 3 && decodedReply.Products.SequenceEqual(new[] { 12, 4 }) && decodedReply.Quantities.SequenceEqual(new[] { 18, 0 }) && decodedReply.Message == wireReply.Message && reader.Remaining == 0, "cargo reply preserves inventory, empty boxes and Spanish text");
        writer.Reset();
        try { Writer<CargoReply>.write(writer, new CargoReply { Products = new int[6], Quantities = new int[6] }); Check(false, "reject oversized wire cargo"); } catch (InvalidOperationException) { Check(true, "reject oversized wire cargo"); }
        try { Reader<CargoRequest>.read(new NetworkReader(new ArraySegment<byte>(new byte[2]))); Check(false, "reject truncated request"); } catch (EndOfStreamException) { Check(true, "reject truncated request"); }
        var shared = new BoardVersions();
        var buyA = new BoardCommand { Action = 6, Session = shared.Session, CartRevision = shared.CartRevision };
        var buyB = new BoardCommand { Action = 6, Session = shared.Session, CartRevision = shared.CartRevision };
        Check(shared.Validate(buyA) == null, "first player may confirm the current shared cart");
        shared.CartChanged();
        Check(shared.Validate(buyB) != null && shared.Validate(buyA) != null, "second confirmation or replay of the previous cart is rejected");
        Check(shared.Validate(new BoardCommand { Action = 4, Session = shared.Session, CartRevision = 0 }) != null, "stale removal cannot delete a different shared cart line");
        Check(shared.Validate(new BoardCommand { Action = 5, Session = shared.Session, CartRevision = shared.CartRevision }) == null, "clear applies only to the list the player actually reviewed");
        var edit = new BoardCommand { Action = 2, Session = shared.Session, SettingsRevision = 0 };
        Check(shared.Validate(edit) == null, "current settings revision may be saved");
        shared.SettingsChanged();
        Check(shared.Validate(edit) != null, "an old settings dialog cannot overwrite the other player's changes");
        Check(shared.Validate(new BoardCommand { Action = 1, Session = "previous-store" }) != null, "an action from another store session is rejected");
        BoardWire.Register();
        var boardData = new BoardResult { Sequence = 91, Message = "Lista compartida · Invitado y anfitrión", Snapshot = new BoardSnapshot {
            Session = shared.Session, Serial = 8, SettingsRevision = 1, CartRevision = 2, Day = 46, StoreName = "Tienda de prueba", HistoryWarning = "Historial con huecos",
            Settings = new Settings { Minimum = 2, Target = 4, SharedEditRevision = 123 }, Funds = 12345.67, CartCost = 25.5, CanManage = true,
            Products = Enumerable.Range(0, 1000).Select(id => new ProductStock { Id = id, Name = "Producto " + id, Brand = "Marca " + id * 13, Shelf = id, ShelfCapacity = id * 3L, Storage = id + 2, Unlocked = true, Assortment = true, UnitsPerBox = 12, AverageSold = id / 5.0, HistoryDays = 7, BoxPrice = id / 3.0 + 1 }).ToArray(),
            Cart = new[] { new CartLine { Product = 12, Price = 25.5f } }
        } };
        var compressedBoard = BoardWire.Encode(boardData);
        var pieces = BoardWire.Split(100, compressedBoard).ToArray();
        Check(pieces.Length > 1 && pieces.All(f => f.Data.Length <= 1024), "large metric panel is split into small reliable network frames");
        var assembly = new BoardAssembler(); byte[] assembled = null;
        Check(assembly.Accept(pieces[0].Transfer, pieces[0].Part, pieces[0].Count, pieces[0].Data) == null, "partial panel is not presented as a complete snapshot");
        Check(assembly.Accept(pieces[0].Transfer, pieces[0].Part, pieces[0].Count, pieces[0].Data) == null, "duplicate frame does not complete assembly early");
        foreach (var piece in pieces.Skip(1).Reverse())
        {
            writer.Reset(); NetworkMessages.Pack(piece, writer); reader = new NetworkReader(writer.ToArraySegment());
            Check(reader.ReadUShort() == NetworkMessages.GetId<BoardReplyFrame>(), "shared panel frame uses its own Mirror message id");
            var decoded = Reader<BoardReplyFrame>.read(reader);
            assembled = assembly.Accept(decoded.Transfer, decoded.Part, decoded.Count, decoded.Data) ?? assembled;
        }
        var restoredBoard = BoardWire.Decode<BoardResult>(assembled);
        Check(restoredBoard.Sequence == 91 && restoredBoard.Message == boardData.Message && restoredBoard.Snapshot.StoreName == "Tienda de prueba" && restoredBoard.Snapshot.Day == 46, "shared panel preserves store, day and Spanish status");
        Check(restoredBoard.Snapshot.Products.Length == 1000 && restoredBoard.Snapshot.Products[999].Stock == boardData.Snapshot.Products[999].Stock && restoredBoard.Snapshot.Products[999].ShelfCapacity == 2997 && restoredBoard.Snapshot.Cart[0].Price == 25.5f, "guest snapshot retains stock, shelf capacity and exact shared cart price");
        Check(restoredBoard.Snapshot.Settings.SharedEditRevision == 0, "local edit metadata is excluded from stored and shared settings");
        var requestData = new BoardCommand { Action = 2, Sequence = 16, Session = shared.Session, SettingsRevision = 1, CartRevision = 2, Settings = new Settings { Rules = new Dictionary<int, ProductRule> { [17] = new ProductRule { UseGlobal = false, Unit = RuleUnit.Boxes, Minimum = 2, Target = 5 } } } };
        var requestPiece = BoardWire.Split(101, BoardWire.Encode(requestData)).Single();
        writer.Reset(); NetworkMessages.Pack(new BoardRequestFrame { Transfer = requestPiece.Transfer, Part = requestPiece.Part, Count = requestPiece.Count, Data = requestPiece.Data }, writer);
        reader = new NetworkReader(writer.ToArraySegment());
        Check(reader.ReadUShort() == NetworkMessages.GetId<BoardRequestFrame>(), "board commands have a distinct request channel");
        var decodedFrame = Reader<BoardRequestFrame>.read(reader);
        var decodedCommand = BoardWire.Decode<BoardCommand>(new BoardAssembler().Accept(decodedFrame.Transfer, decodedFrame.Part, decodedFrame.Count, decodedFrame.Data));
        Check(decodedCommand.Sequence == 16 && decodedCommand.SettingsRevision == 1 && decodedCommand.Settings.Rules[17].Target == 5 && decodedCommand.Settings.Rules[17].Unit == RuleUnit.Boxes, "per-product settings and revision survive actual Mirror request encoding");
        try { new BoardAssembler().Accept(1, 0, BoardWire.MaximumParts + 1, new byte[1]); Check(false, "oversized shared board rejected"); } catch (InvalidDataException) { Check(true, "oversized shared board rejected"); }
        try { new BoardAssembler().Accept(1, 0, 1, new byte[BoardWire.ChunkSize + 1]); Check(false, "oversized panel frame rejected"); } catch (InvalidDataException) { Check(true, "oversized panel frame rejected"); }
        writer.Reset(); writer.WriteInt(1); writer.WriteUShort(0); writer.WriteUShort(1); writer.WriteUShort(65535);
        try { Reader<BoardReplyFrame>.read(new NetworkReader(writer.ToArraySegment())); Check(false, "invalid wire frame length rejected before allocation"); } catch (InvalidDataException) { Check(true, "invalid wire frame length rejected before allocation"); }
        var hostPlan = Planner.Calculate(boardData.Snapshot.Products, boardData.Snapshot.Settings, boardData.Snapshot.Funds, boardData.Snapshot.CartCost);
        var guestPlan = Planner.Calculate(restoredBoard.Snapshot.Products, restoredBoard.Snapshot.Settings, restoredBoard.Snapshot.Funds, restoredBoard.Snapshot.CartCost);
        Check(hostPlan.Select(r => r.Boxes).SequenceEqual(guestPlan.Select(r => r.Boxes)), "host and guest calculate the same purchase plan from shared metrics");
        try { new Settings { Minimum = 4, Target = 2 }.Validate(); Check(false, "reject inverted thresholds"); } catch (ArgumentException) { Check(true, "reject inverted thresholds"); }
        try { new Settings { Minimum = double.NaN }.Validate(); Check(false, "reject nonfinite rules"); } catch (ArgumentException) { Check(true, "reject nonfinite rules"); }

        var rng = new Random(3917);
        for (int session = 0; session < 100; session++)
        {
            var world = Enumerable.Range(0, 30).Select(i => new CargoBox(i % 4, rng.Next(1, 51), i)).ToList();
            var initial = Enumerable.Range(0, 4).Select(id => world.Where(b => b.Product == id).Sum(b => (long)b.Units)).ToArray();
            var carried = new[] { new PlayerCargoInventory(), new PlayerCargoInventory() };
            var hands = new CargoBox[2]; var placed = new long[4];
            for (int step = 0; step < 100; step++)
            {
                int who = rng.Next(2); var inv = carried[who]; int action = rng.Next(7);
                if (action == 0 && hands[who] == null && world.Count > 0) { hands[who] = world[0]; world.RemoveAt(0); }
                else if (action == 1 && inv.Store(hands[who], inv.Revision)) hands[who] = null;
                else if (action == 2 && inv.Swap(hands[who], inv.Revision, out var next)) hands[who] = next;
                else if (action == 3 && hands[who] != null && hands[who].Units > 0) { hands[who].Units--; placed[hands[who].Product]++; }
                else if (action == 4) while (inv.Count > 0) inv.TransferFirst(world.Add);
                else if (action == 5 && world.Count > 0)
                {
                    var incoming = world[0];
                    if (inv.Collect(hands[who], incoming, inv.Revision, () => world.RemoveAt(0))) hands[who] = incoming;
                }
                else if (action == 6 && inv.SwapAt(rng.Next(-1, 6), hands[who], inv.Revision, out var chosen)) hands[who] = chosen;
                Check(carried.All(x => x.Count <= 5), "two players never exceed stored capacity");
                Check(Enumerable.Range(0, 4).All(id => initial[id] == placed[id] + world.Where(b => b.Product == id).Sum(b => (long)b.Units) + hands.Where(b => b != null && b.Product == id).Sum(b => (long)b.Units) + carried.Sum(x => x.UnitsFor(id))), "two-player store/swap/place/save conserves each product");
            }
        }
        for (int pass = 0; pass < 1000; pass++)
        {
            var load = new CargoBatch(); var totals = new long[4]; var delivered = new long[4];
            int capacity = rng.Next(1, 7);
            for (int item = 0; item < 12; item++)
            {
                var box = new CargoBox(rng.Next(0, 4), rng.Next(1, 51), item + 1);
                if (load.Add(box, capacity)) totals[box.Product] += box.Units;
            }
            Check(load.Count <= capacity - 1, "random loads respect six-box cap");
            int step = 0;
            while (load.Count > 0)
            {
                if (step++ % 2 == 0) { try { load.TransferFirst(_ => throw new Exception("retry")); } catch { } }
                load.TransferFirst(box => delivered[box.Product] += box.Units);
                Check(Enumerable.Range(0, 4).All(id => totals[id] == delivered[id] + load.UnitsFor(id)), "per-product conservation through delivery and save recovery");
            }
            Check(Enumerable.Range(0, 4).All(id => totals[id] == delivered[id]), "random loads delivered without loss or duplication");
        }
        for (int pass = 0; pass < 500; pass++)
        {
            var sample = Enumerable.Range(0, 20).Select(id => P(id, rng.Next(0, 200), rng.Next(1, 51), rng.Next(1, 2000) / 100.0, rng.Next(1, 101))).ToArray();
            foreach (var item in sample) { item.IncomingUnits = rng.Next(0, 20); item.CartBoxes = rng.Next(0, 3); }
            double funds = rng.Next(0, 100000) / 100.0;
            double reserve = rng.Next(0, 10000) / 100.0;
            double cartCost = sample.Sum(x => x.CartBoxes * x.BoxPrice);
            s = new Settings { CashReserve = reserve, OrderBudget = rng.Next(1, 100000) / 100.0, MaxBoxesPerProduct = 500 };
            rows = Planner.Calculate(sample, s, funds, cartCost);
            double spend = rows.Sum(x => x.Cost);
            Check(spend <= Math.Max(0, funds - reserve - cartCost) + 1e-6 && spend <= Math.Max(0, s.OrderBudget - cartCost) + 1e-6, "random plan respects funds, reserve and cart budget");
            Check(rows.All(x => x.Boxes >= 0 && x.Boxes <= x.RequestedBoxes && x.Boxes <= s.MaxBoxesPerProduct), "random plan respects quantity caps");
            foreach (var planned in rows) planned.Product.CartBoxes += planned.Boxes;
            var second = Planner.Calculate(sample, s, funds, cartCost + spend);
            Check(second.All(x => x.Boxes == 0), "random repeated proposal cannot add duplicate target quantities or spend exhausted budget");
        }

        string scratch = Path.GetFullPath(args.Length > 0 ? args[0] : "history-test.json");
        Directory.CreateDirectory(Path.GetDirectoryName(scratch));
        File.WriteAllText(scratch, "{\"day2statproductsSoldList\":{\"value\":[10,0]},\"day3statproductsSoldList\":{\"value\":[]},\"day4statproductsSoldList\":{\"value\":[30,0]},\"day5statproductsSoldList\":{\"value\":[999,999]}}");
        var history = new SalesHistory(); history.Read(scratch);
        history.Get(0, 4, 2, out double average, out int n, out int first, out int last);
        Check(n == 2 && average == 20 && first == 1 && last == 3, "native next-day save keys normalized; missing day skipped and current partial day excluded");
        history.Get(1, 4, 7, out average, out n, out first, out last);
        Check(n == 2 && average == 0, "recorded zero differs from missing data");
        history.Get(5, 4, 7, out average, out n, out first, out last);
        Check(n == 0 && average == 0, "product absent from historical arrays");
        string suspect = scratch + ".suspect";
        File.WriteAllText(suspect, "{\"day2statproductsSoldList\":{\"value\":[0,0]},\"day2statbenefits\":{\"value\":\"500\"},\"day3statproductsSoldList\":{\"value\":[0,0]},\"day3statbenefits\":{\"value\":\"0\"}}");
        var suspectHistory = new SalesHistory(); suspectHistory.Read(suspect);
        suspectHistory.Get(0, 3, 7, out double suspectAverage, out int suspectN, out int suspectFirst, out int suspectLast);
        Check(suspectN == 1 && suspectAverage == 0 && suspectFirst == 2 && suspectHistory.Warning.Contains("incompleto"), "zero counters with revenue are incomplete; genuine zero-sales day remains valid");
        File.WriteAllText(scratch, "{"); File.SetLastWriteTimeUtc(scratch, DateTime.UtcNow.AddSeconds(1)); history.Read(scratch);
        history.Get(0, 4, 2, out average, out n, out first, out last);
        Check(n == 2 && average == 20 && history.Warning.Length > 0, "partial save retains last valid history");
        string another = scratch + ".other"; File.WriteAllText(another, "{"); history.Read(another);
        history.Get(0, 4, 2, out average, out n, out first, out last);
        Check(n == 0, "never mix history across saves");

        if (args.Length > 1)
        {
            history = new SalesHistory(); history.Read(args[1]);
            history.Get(0, 46, 7, out average, out n, out first, out last);
            Check(n > 0 && first > 0 && last < 46, "real game ES3 history parsed");
            Console.WriteLine("Real save history: " + n + " valid days, range " + first + "–" + last + ". Read only.");
        }
        Console.WriteLine("PASS: " + checks + " cargo, recovery, network, planning and history checks.");
    }
}

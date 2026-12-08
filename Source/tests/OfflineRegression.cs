using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using InventarioCompras;
using Newtonsoft.Json;

static class OfflineRegression
{
    static EmployeeCargoRecord Record(int count, int slot = 0)
    {
        var boxes = Enumerable.Range(0, count).Select(i => new CargoBox(i % 3, i % 2 == 0 ? i + 1 : 0, i + 1)).ToList();
        return EmployeeCargoRecord.Capture(slot, 12 + slot, "Empleado", 3, 18, boxes.FirstOrDefault(),
            boxes.Skip(1).Where(b => b.Units > 0), boxes.Skip(1).Where(b => b.Units == 0).Select(b => b.Product));
    }
    static T RoundTrip<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));
    static string Contents(IEnumerable<CargoBox> boxes) => string.Join(";", boxes.Select(b => b.Product + ":" + b.Units).OrderBy(s => s));
    static IEnumerator Visual(Action update, Action dispose)
    {
        try { for (int i = 0; i < 10; i++) { update(); yield return null; } }
        finally { dispose(); }
    }
    static IEnumerator BrokenVisual(Action dispose)
    {
        try { yield return null; throw new InvalidOperationException("visual test failure"); }
        finally { dispose(); }
    }
    public static void Run(Action<bool, string> check)
    {
        Recovery(check);
        Visuals(check);
        SaveSessions(check);
        GuardedSaves(check);
        StorageReturns(check);
        RemovalFailures(check);
        Planning(check);
        ConcurrentCargo(check);
    }
    static void Recovery(Action<bool, string> check)
    {
        for (int count = 1; count <= 6; count++)
        for (int failAt = 0; failAt <= count; failAt++)
        {
            var record = RoundTrip(Record(count));
            var progress = new Dictionary<int, int>();
            var floor = new List<CargoBox>();
            var ledger = new CargoRestoreLedger();
            try
            {
                ledger.RestoreOnce("load1", 0, () => CargoOperations.RecoverRemaining(record, progress, box => {
                    if (floor.Count == failAt) throw new InvalidOperationException("delivery point unavailable");
                    floor.Add(box);
                }));
            }
            catch (InvalidOperationException) { }
            check(progress.ContainsKey(0) && progress[0] == failAt, "failed recovery retains its cursor, even before the first box");
            check(floor.Count == failAt, "recovery transfers only completed boxes");

            var remainder = record.Remaining(progress[0]);
            var saved = EmployeeCargoDocument.MergePending(new EmployeeCargoDocument(),
                new EmployeeCargoDocument { Employees = remainder == null ? new List<EmployeeCargoRecord>() : new List<EmployeeCargoRecord> { remainder } }, new HashSet<int>());
            var reloaded = RoundTrip(saved); reloaded.Validate();
            check(Contents(floor.Concat(reloaded.Employees.SelectMany(e => e.AllBoxes))) == Contents(record.AllBoxes), "saving during partial recovery retains every full and empty box exactly once");
            var afterReload = new Dictionary<int, int>();
            foreach (var owner in reloaded.Employees)
            {
                CargoOperations.RecoverRemaining(owner, afterReload, floor.Add);
                CargoOperations.RecoverRemaining(owner, afterReload, floor.Add);
            }
            check(Contents(floor) == Contents(record.AllBoxes), "new load of remaining recovery neither duplicates nor drops goods");

            var sameSessionFloor = floor.Take(failAt).ToList();
            ledger.RestoreOnce("load1", 0, () => CargoOperations.RecoverRemaining(record, progress, sameSessionFloor.Add));
            ledger.RestoreOnce("load1", 0, () => CargoOperations.RecoverRemaining(record, progress, sameSessionFloor.Add));
            check(Contents(sameSessionFloor) == Contents(record.AllBoxes), "retry in the same session resumes after the last completed transfer");
        }
        var current = new EmployeeCargoDocument { Employees = new List<EmployeeCargoRecord> { Record(3, 0), Record(2, 1) } };
        var pending = new EmployeeCargoDocument { Employees = new List<EmployeeCargoRecord> { Record(6, 0), Record(1, 2) } };
        var merged = EmployeeCargoDocument.MergePending(current, pending, new HashSet<int> { 2 });
        check(merged.Employees.Count == 2 && merged.Employees.Single(e => e.Slot == 0).AllBoxes.Count() == 6, "unresolved saved owner replaces a partial live snapshot instead of duplicating it");
        check(merged.Employees.Single(e => e.Slot == 1).AllBoxes.Count() == 2, "unrelated live employee cargo remains in the save");
        check(EmployeeCargoDocument.MergePending(current, pending, new HashSet<int> { 0, 2 }).Employees.Sum(e => e.AllBoxes.Count()) == 5, "completed pending owners never overwrite their current live cargo");
        try { Record(3).Remaining(-1); check(false, "negative cursor rejected"); } catch (ArgumentOutOfRangeException) { check(true, "negative cursor rejected"); }
        try { Record(3).Remaining(4); check(false, "oversized cursor rejected"); } catch (ArgumentOutOfRangeException) { check(true, "oversized cursor rejected"); }
        var legacy = new CargoBatch(); legacy.ReplaceForRestore(Enumerable.Range(0, 5).Select(i => new CargoBox(i, i + 1, i)));
        check(!legacy.Add(new CargoBox(0, 1, 100), 3) && legacy.Count == 5, "legacy six-box employee load is preserved but cannot grow under the new three-box limit");
        var unloaded = new List<CargoBox>(); while (legacy.Count > 0) legacy.TransferFirst(unloaded.Add);
        check(unloaded.Count == 5 && unloaded.Sum(b => b.Units) == 15, "legacy extras unload completely before the new capacity applies");
        check(legacy.Add(new CargoBox(0, 1, 101), 3) && legacy.Add(new CargoBox(0, 1, 102), 3) && !legacy.Add(new CargoBox(0, 1, 103), 3), "employee capacity becomes one active plus two queued boxes");
        legacy.ReplaceForRestore(Enumerable.Range(0, 5).Select(i => new CargoBox(i, i + 1, i)));
        var excess = new List<CargoBox>(); legacy.ReleaseExcess(3, excess.Add);
        check(legacy.Count == 2 && excess.Count == 3 && legacy.Boxes.Concat(excess).Sum(b => b.Units) == 15, "legacy storage loads return their excess before continuing with three boxes");
        try { legacy.ReleaseExcess(1, _ => throw new InvalidOperationException("warehouse temporarily unavailable")); } catch (InvalidOperationException) { }
        check(legacy.Count == 2, "a failed excess return retains the original cargo");
        legacy.ReleaseExcess(1, excess.Add);
        check(legacy.Count == 0 && excess.Sum(b => b.Units) == 15, "changing to a single-box job releases every queued legacy box");
    }
    static void Visuals(Action<bool, string> check)
    {
        for (int interrupt = 1; interrupt < 10; interrupt++)
        {
            int current = 1, updates = 0, disposed = 0;
            var old = CargoOperations.WhileCurrent(Visual(() => updates++, () => disposed++), () => current == 1);
            for (int i = 0; i < interrupt; i++) old.MoveNext();
            current++;
            check(!old.MoveNext() && updates == interrupt && disposed == 1, "superseded hand visual stops before the next update and releases its coroutine");
            ((IDisposable)old).Dispose();
            check(disposed == 1, "repeated visual cancellation releases the old operation once");
        }
        int completed = 0;
        var broken = CargoOperations.WhileCurrent(BrokenVisual(() => completed++), () => true);
        broken.MoveNext();
        try { broken.MoveNext(); check(false, "visual exception propagates"); }
        catch (InvalidOperationException) { check(completed == 1, "failing visual also disposes its underlying coroutine"); }
        bool alive = true; int changes = 0;
        var destroyed = CargoOperations.WhileCurrent(Visual(() => changes++, () => completed++), () => alive);
        destroyed.MoveNext(); alive = false;
        check(!destroyed.MoveNext() && changes == 1, "destroyed player cannot receive a late visual update");
    }
    static void SaveSessions(Action<bool, string> check)
    {
        var save = new CargoSaveSession();
        check(!save.Begin(0) && !save.Frozen, "uninitialized save message cannot freeze input");
        check(save.Begin(1) && save.IsCurrent(1), "new save owns the freeze");
        check(!save.Begin(1) && save.Frozen, "duplicate freeze does not start another snapshot coroutine");
        check(save.End(1) && !save.IsCurrent(1), "completed save cancels a snapshot still waiting on a hand change");
        int sideEffects = 0;
        var delayed = CargoOperations.WhileCurrent(Visual(() => sideEffects++, () => { }), () => save.IsCurrent(1));
        check(!delayed.MoveNext() && sideEffects == 0, "delayed snapshot cannot re-lock input after the save has finished");
        check(!save.Begin(1) && !save.End(1) && !save.Frozen, "replayed completed save cannot freeze the player again");
        check(save.Begin(2) && !save.End(1) && save.Frozen, "old resume cannot unlock a later save");
        check(!save.End(3) && save.IsCurrent(2), "unrelated future resume cannot unlock the active save");
        int oldGeneration = save.Generation;
        save.Reset(); save.Begin(2);
        check(!save.IsCurrent(2, oldGeneration) && save.IsCurrent(2, save.Generation), "returning to another store cancels old coroutines even when epoch numbers match");
        for (int epoch = 3; epoch < 1000; epoch++)
        {
            check(save.Begin(epoch) && !save.End(epoch - 1) && save.Frozen, "only the newest save owns the input lock");
            check(save.End(epoch) && !save.IsCurrent(epoch) && !save.Begin(epoch), "save completion is idempotent and invalidates delayed work");
        }
    }
    static IEnumerator Preparation(Action complete) { yield return null; complete(); }
    static IEnumerator NativeSave(Action commit, Action dispose)
    {
        try { commit(); yield return null; commit(); }
        finally { dispose(); }
    }
    static void GuardedSaves(Action<bool, string> check)
    {
        for (int timeouts = 0; timeouts < 20; timeouts++)
        {
            int attempts = 0, depth = 0, commits = 0, leaves = 0, disposals = 0;
            bool ready = false;
            var save = CargoOperations.SaveWhenReady(NativeSave(() => commits++, () => disposals++),
                () => true, () => false, () => { depth++; ready = false; },
                () => Preparation(() => ready = ++attempts > timeouts), () => ready,
                () => { depth--; leaves++; }, () => "retry");
            while (save.MoveNext())
            {
                check(depth >= 0 && depth <= 1, "save preparation never overlaps another transaction");
                if (attempts <= timeouts) check(commits == 0, "missing player confirmation cannot commit any native save step");
                if (Equals(save.Current, "retry")) check(depth == 0, "a timed-out save releases cargo locks while waiting to retry");
            }
            check(attempts == timeouts + 1 && leaves == attempts && commits == 2 && depth == 0 && disposals == 1,
                "after any number of timeouts the native save runs exactly once and all locks are released");
        }
        int depth2 = 0, commits2 = 0, leaves2 = 0; bool valid = true, otherSave = true;
        var waiting = CargoOperations.SaveWhenReady(NativeSave(() => commits2++, () => { }), () => valid,
            () => otherSave, () => depth2++, () => Preparation(() => { }), () => true,
            () => { depth2--; leaves2++; }, () => null);
        check(waiting.MoveNext() && depth2 == 0 && commits2 == 0, "a concurrent save queues before touching the world or snapshot");
        valid = false;
        check(!waiting.MoveNext() && depth2 == 0 && leaves2 == 0 && commits2 == 0, "world shutdown cancels a queued save without committing or releasing someone else's lock");
        valid = true; otherSave = false;
        var interrupted = CargoOperations.SaveWhenReady(NativeSave(() => commits2++, () => { }), () => valid,
            () => otherSave, () => depth2++, () => Preparation(() => { }), () => true,
            () => { depth2--; leaves2++; }, () => null);
        interrupted.MoveNext();
        valid = false;
        check(!interrupted.MoveNext() && depth2 == 0 && leaves2 == 1 && commits2 == 0, "world change during preparation releases locks and never saves the previous store into the new one");
        valid = true;
        var throwing = CargoOperations.SaveWhenReady(BrokenVisual(() => { }), () => valid,
            () => false, () => depth2++, () => Preparation(() => { }), () => true,
            () => { depth2--; leaves2++; }, () => null);
        try { while (throwing.MoveNext()) { } check(false, "native save failure propagates"); }
        catch (InvalidOperationException) { check(depth2 == 0 && leaves2 == 2, "native save failure cannot strand cargo locks"); }
        var stopped = CargoOperations.SaveWhenReady(NativeSave(() => commits2++, () => { }), () => true,
            () => false, () => depth2++, () => Preparation(() => { }), () => true,
            () => { depth2--; leaves2++; }, () => null);
        stopped.MoveNext(); ((IDisposable)stopped).Dispose();
        check(depth2 == 0 && leaves2 == 3 && commits2 == 0, "explicit coroutine stop releases an incomplete save transaction");
        valid = true; otherSave = true;
        var changedWhileQueued = CargoOperations.SaveWhenReady(NativeSave(() => commits2++, () => { }), () => valid,
            () => otherSave, () => depth2++, () => Preparation(() => { }), () => true,
            () => { depth2--; leaves2++; }, () => null);
        changedWhileQueued.MoveNext(); valid = false; otherSave = false;
        check(!changedWhileQueued.MoveNext() && depth2 == 0 && leaves2 == 3, "finishing another save on the same tick as a world change cannot enter the new world");
    }
    static void StorageReturns(Action<bool, string> check)
    {
        for (int role = 0; role <= 12; role++) check(CargoStorage.MultipleAllowed(role) == (role == 3), "only the native storage job can collect multiple boxes");
        var product = new CargoBox(2, 8, 1);
        var free = new CargoStorageSlot { Product = -1, Units = -1 };
        var labelled = new CargoStorageSlot { Product = 2, Units = -1 };
        var wrong = new CargoStorageSlot { Product = 3, Units = -1 };
        var emptyCardboard = new CargoStorageSlot { Product = 2, Units = 0, Occupied = true };
        check(CargoStorage.Destination(product, new[] { free, labelled }) == labelled, "labelled product location is preferred over an unlabelled empty slot");
        check(CargoStorage.Destination(product, new[] { wrong, free }) == free && wrong.Product == 3, "returning a box never replaces another product's label");
        check(CargoStorage.Destination(product, new[] { emptyCardboard, wrong }) == null, "zero product units in a physical box do not mean a free location");
        labelled.Occupied = true;
        check(CargoStorage.Destination(product, new[] { labelled }) == null, "deferred destruction cannot make an occupied visual slot immediately reusable");
        var random = new Random(6081206);
        for (int scenario = 0; scenario < 1000; scenario++)
        {
            var slots = Enumerable.Range(0, random.Next(0, 10)).Select(i => {
                int units = random.Next(-1, 4);
                return new CargoStorageSlot { Index = i, Product = random.Next(-1, 4), Units = units, Occupied = units >= 0 || random.Next(5) == 0 };
            }).ToArray();
            var oldLabels = slots.Select(s => s.Product).ToArray();
            var oldUnits = slots.Select(s => s.Units).ToArray();
            var queue = new CargoBatch(); var original = new List<CargoBox>(); var returned = new List<CargoBox>(); var overflow = new List<CargoBox>();
            int count = random.Next(1, 6);
            for (int i = 0; i < count; i++)
            {
                var box = new CargoBox(random.Next(4), random.Next(1, 51), i + 1);
                queue.Add(box, 6); original.Add(box);
            }
            while (queue.Count > 0)
                queue.TransferFirst(box => {
                    var target = CargoStorage.Destination(box, slots);
                    if (target == null) overflow.Add(box);
                    else { target.Product = box.Product; target.Units = box.Units; target.Occupied = true; returned.Add(box); }
                });
            check(Contents(original) == Contents(returned.Concat(overflow)) && returned.Count + overflow.Count == count,
                "returning legacy loads with any warehouse capacity conserves every unit and releases every queued box");
            check(slots.All(s => oldUnits[s.Index] < 0 || (s.Units == oldUnits[s.Index] && s.Product == oldLabels[s.Index])), "storage returns never overwrite an existing full, partial or empty box");
            check(slots.All(s => oldLabels[s.Index] == -1 || oldLabels[s.Index] == s.Product), "storage returns preserve all pre-existing product labels");
        }
    }
    static void RemovalFailures(Action<bool, string> check)
    {
        var inv = new PlayerCargoInventory(); var source = new CargoBox(1, 8, 99);
        bool exists = true, active = true; int warnings = 0;
        try
        {
            inv.Collect(null, source, inv.Revision, () => CargoOperations.RemoveSource(
                () => { active = false; throw new InvalidOperationException("before destroy"); }, () => exists,
                () => active = true, _ => warnings++));
            check(false, "failed source removal must propagate");
        }
        catch (InvalidOperationException) { check(active && exists && inv.Count == 0 && inv.Revision == 0 && warnings == 0, "failure before source deletion restores its visibility and preserves the carrier"); }
        bool picked = inv.Collect(null, source, inv.Revision, () => CargoOperations.RemoveSource(
            () => { exists = false; active = false; throw new InvalidOperationException("after destroy"); }, () => exists,
            () => active = true, _ => warnings++));
        check(picked && !exists && inv.Revision == 1 && warnings == 1, "failure after committed deletion transfers ownership instead of losing the consumed box");
        try { inv.Store(source, inv.Revision, () => throw new InvalidOperationException("failed save restoration")); } catch (InvalidOperationException) { }
        check(inv.Count == 0 && inv.Revision == 1, "failed restoration source removal never adds a second stored copy");
        check(inv.Store(source, inv.Revision, () => { }) && inv.Count == 1 && inv.UnitsFor(1) == 8, "successful source removal restores the stored box exactly once");
    }
    static void Planning(Action<bool, string> check)
    {
        var settings = new Settings { Unit = RuleUnit.Units, Minimum = 100000, Target = 100001, MaxBoxesPerProduct = 3 };
        var product = new ProductStock { Id = 0, Name = "P", Unlocked = true, Assortment = true, UnitsPerBox = 12, BoxPrice = 10, CartBoxes = 2 };
        var row = Planner.Calculate(new[] { product }, settings, 1000000, 20).Single();
        check(row.Boxes == 1, "per-product cap includes boxes already in the cart");
        product.CartBoxes += row.Boxes;
        row = Planner.Calculate(new[] { product }, settings, 1000000, 30).Single();
        check(row.Boxes == 0 && !ProposalStatus.From(new[] { row }, false, settings.OrderMode).CanAdd, "repeat add at the cart cap is idempotent even far below demand");
        check(InventoryPresentation.Purchase(row).Contains("Máximo"), "a capped product is explained as a cart limit rather than insufficient funds");
        product.CartBoxes = 6;
        check(Planner.Calculate(new[] { product }, settings, 1000000, 60).Single().Boxes == 0 && product.CartBoxes == 6, "lowering the cap preserves already selected cart boxes");
        settings.MaxBoxesPerProduct = 500;
        var products = Enumerable.Range(0, 3).Select(i => new ProductStock { Id = i, Unlocked = true, Assortment = true, UnitsPerBox = 1, BoxPrice = 1, CartBoxes = i == 0 ? 500 : i == 1 ? 499 : 0 }).ToArray();
        var plan = Planner.Calculate(products, settings, 1000000, 999);
        check(plan.Sum(r => r.Boxes) == 1, "only one box fits when the shared cart already contains 999");
        foreach (var r in plan) r.Product.CartBoxes += r.Boxes;
        plan = Planner.Calculate(products, settings, 1000000, 1000);
        check(plan.All(r => r.Boxes == 0) && ProposalStatus.From(plan, false, settings.OrderMode).Button.Contains("1.000"), "global cart cap includes previous rows and explains why additions stop");
        check(plan.Where(r => r.Triggered && r.RequestedBoxes > 0).All(r => InventoryPresentation.Purchase(r) == "Lista completa"), "table distinguishes full cart from no budget");
    }
    static void ConcurrentCargo(Action<bool, string> check)
    {
        var random = new Random(5081206);
        for (int session = 0; session < 200; session++)
        {
            var world = Enumerable.Range(1, 20).Select(i => new CargoBox(i % 4, random.Next(0, 30), i)).ToList();
            var initial = Enumerable.Range(0, 4).Select(id => world.Where(b => b.Product == id).Sum(b => (long)b.Units)).ToArray();
            var delivered = new long[4]; var hands = new CargoBox[2];
            var players = new[] { new PlayerCargoInventory(), new PlayerCargoInventory() };
            for (int step = 0; step < 200; step++)
            {
                int who = random.Next(2); var inv = players[who];
                int action = random.Next(8);
                if (action == 0 && world.Count > 0)
                {
                    var source = world[random.Next(world.Count)];
                    if (inv.Collect(hands[who], source, inv.Revision, () => world.Remove(source))) hands[who] = source;
                }
                else if (action == 1 && inv.SwapAt(random.Next(-1, 7), hands[who], inv.Revision, out var next)) hands[who] = next;
                else if (action == 2 && hands[who] != null && hands[who].Units > 0) { delivered[hands[who].Product]++; hands[who].Units--; }
                else if (action == 3 && inv.Store(hands[who], inv.Revision)) hands[who] = null;
                else if (action == 4 && inv.Count > 0)
                {
                    int oldRevision = inv.Revision;
                    try { inv.TransferFirst(_ => throw new InvalidOperationException("save interrupted")); } catch (InvalidOperationException) { }
                    check(inv.Revision == oldRevision, "failed materialization retains both cargo and revision");
                }
                else if (action == 5)
                {
                    while (inv.Count > 0) inv.TransferFirst(world.Add);
                    if (hands[who] != null) { world.Add(hands[who]); hands[who] = null; }
                }
                else if (action == 6 && world.Count > 0)
                {
                    int removes = 0;
                    check(!inv.Collect(hands[who], world[0], inv.Revision - 1, () => removes++) && removes == 0, "stale replay never removes a source box");
                }
                else if (action == 7 && world.Count > 0 && (hands[who] == null || inv.Count < 5))
                {
                    int revision = inv.Revision;
                    try { inv.Collect(hands[who], world[0], revision, () => throw new InvalidOperationException("source already claimed")); } catch (InvalidOperationException) { }
                    check(inv.Revision == revision, "losing a pickup race cannot commit an inventory mutation");
                }
                var all = world.Concat(hands.Where(b => b != null)).Concat(players.SelectMany(p => p.Boxes)).ToList();
                check(all.Count == 20 && all.Select(b => b.Source).Distinct().Count() == 20, "two-player swaps, disconnects, failed saves and replays retain exactly one owner per physical box, including empty boxes");
                check(Enumerable.Range(0, 4).All(id => initial[id] == delivered[id] + all.Where(b => b.Product == id).Sum(b => (long)b.Units)), "every product unit is conserved during mixed operations");
                check(players.All(p => p.Count <= 5), "each player retains at most five stored boxes plus the hand");
            }
        }
    }
}

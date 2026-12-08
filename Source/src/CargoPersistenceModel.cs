using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public static class HeldVisualSlot
    {
        // The release callback must detach/deactivate before deferred destruction.
        public static void Clean<T>(IEnumerable<T> children, T keep, Action<T> release) where T : class
        {
            foreach (var child in children.ToArray()) if (!EqualityComparer<T>.Default.Equals(child, keep)) release(child);
        }
    }
    public sealed class EmployeeCargoRecord
    {
        public int Slot, NpcId, Role;
        public string Name;
        public CargoBox Active;
        public List<CargoBox> Additional = new List<CargoBox>();
        public List<int> EmptyProducts = new List<int>();
        [Newtonsoft.Json.JsonIgnore] public IEnumerable<CargoBox> AllBoxes => (Active == null ? Enumerable.Empty<CargoBox>() : new[] { Active }).Concat(Additional).Concat(EmptyProducts.Select(id => new CargoBox(id, 0, 0)));
        public void Validate()
        {
            if (Slot < 0 || NpcId < 0 || (Role != 2 && Role != 3) || Additional == null || EmptyProducts == null || Additional.Count > 5 || AllBoxes.Count() > 6 ||
                AllBoxes.Any(box => box == null || box.Product < 0 || box.Units < 0)) throw new ArgumentException("Carga persistente de empleado no válida.");
        }
        public EmployeeCargoRecord Remaining(int alreadyRecovered)
        {
            if (alreadyRecovered < 0 || alreadyRecovered > AllBoxes.Count()) throw new ArgumentOutOfRangeException(nameof(alreadyRecovered));
            var boxes = AllBoxes.Skip(alreadyRecovered).ToList();
            if (boxes.Count == 0) return null;
            var first = boxes[0]; boxes.RemoveAt(0);
            return Capture(Slot, NpcId, Name, Role, Role == 3 ? 18 : 3, first, boxes.Where(b => b.Units > 0), boxes.Where(b => b.Units == 0).Select(b => b.Product));
        }
        public static EmployeeCargoRecord Capture(int slot, int id, string name, int role, int state, CargoBox active, IEnumerable<CargoBox> additional, IEnumerable<int> empties)
        {
            CargoBox Copy(CargoBox box) => new CargoBox(box.Product, box.Units, box.Source);
            var record = new EmployeeCargoRecord { Slot = slot, NpcId = id, Name = name, Role = role,
                Active = active != null && !CargoState.ActiveBoxAlreadyPlaced(role, state) ? Copy(active) : null,
                Additional = additional.Select(Copy).ToList(), EmptyProducts = empties.ToList() };
            record.Validate(); return record;
        }
    }
    public sealed class EmployeeCargoDocument
    {
        public int Schema = 1;
        public string Id = Guid.NewGuid().ToString("N");
        public List<EmployeeCargoRecord> Employees = new List<EmployeeCargoRecord>();
        public void Validate()
        {
            if (Schema != 1 || string.IsNullOrEmpty(Id) || Employees == null || Employees.Count > 500 || Employees.Select(e => e?.Slot).Distinct().Count() != Employees.Count)
                throw new ArgumentException("Guardado de carga no válido.");
            foreach (var employee in Employees) { if (employee == null) throw new ArgumentException("Empleado no válido."); employee.Validate(); }
        }
        public static EmployeeCargoDocument MergePending(EmployeeCargoDocument current, EmployeeCargoDocument pending, ISet<int> finished)
        {
            var result = new EmployeeCargoDocument();
            var unresolved = pending?.Employees.Where(record => !finished.Contains(record.Slot)).ToList() ?? new List<EmployeeCargoRecord>();
            var unresolvedSlots = new HashSet<int>(unresolved.Select(record => record.Slot));
            result.Employees.AddRange(current.Employees.Where(record => !unresolvedSlots.Contains(record.Slot)));
            result.Employees.AddRange(unresolved); result.Validate(); return result;
        }
    }
    public sealed class CargoRestoreLedger
    {
        private readonly HashSet<string> restored = new HashSet<string>();
        public bool RestoreOnce(string document, int slot, Action restore)
        {
            string key = document + ":" + slot;
            if (restored.Contains(key)) return false;
            restore(); restored.Add(key); return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public sealed class PlayerCargoInventory
    {
        private readonly List<CargoBox> boxes = new List<CargoBox>();
        private readonly List<int> slots = new List<int>();
        public int ActiveSlot { get; private set; }
        public IEnumerable<int> BoxSlots => slots;
        public int FirstSlot => slots.Count > 0 ? slots[0] : -1;
        public int Revision { get; private set; }
        public int Count => boxes.Count;
        public IEnumerable<CargoBox> Boxes => boxes;
        private static bool Valid(CargoBox box) => box != null && box.Product >= 0 && box.Units >= 0;
        public bool Store(CargoBox hand, int revision, Action removeSource = null)
        {
            if (revision != Revision || !Valid(hand) || boxes.Count >= 5) return false;
            removeSource?.Invoke();
            boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source)); slots.Add(ActiveSlot);
            ActiveSlot = FreeSlot(); Revision++; return true;
        }
        private int FreeSlot() => Enumerable.Range(0,6).First(slot => !slots.Contains(slot));
        public bool RestoreStored(CargoBox box, int slot, int revision, Action removeSource)
        {
            if (revision != Revision || !Valid(box) || Count >= 5 || slot < 0 || slot >= 6 || slot == ActiveSlot || slots.Contains(slot)) return false;
            removeSource(); boxes.Add(new CargoBox(box.Product,box.Units,box.Source)); slots.Add(slot); Revision++; return true;
        }
        public bool Swap(CargoBox hand, int revision, out CargoBox next)
            => SwapAt(0, hand, revision, out next);
        public bool SwapAt(int index, CargoBox hand, int revision, out CargoBox next)
        {
            next = null;
            if (revision != Revision || index < 0 || index >= boxes.Count || (hand != null && !Valid(hand))) return false;
            next = boxes[index]; int target = slots[index]; boxes.RemoveAt(index); slots.RemoveAt(index);
            if (hand != null) { boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source)); slots.Add(ActiveSlot); }
            ActiveSlot = target;
            Revision++; return true;
        }
        public bool SelectSlot(int slot, CargoBox hand, int revision, out CargoBox next)
        {
            next = null;
            if (revision != Revision || slot < 0 || slot >= 6 || slot == ActiveSlot || (hand != null && !Valid(hand))) return false;
            int index = slots.IndexOf(slot);
            if (index >= 0) return SwapAt(index,hand,revision,out next);
            if (hand != null)
            {
                if (Count >= 5) return false;
                boxes.Add(new CargoBox(hand.Product,hand.Units,hand.Source)); slots.Add(ActiveSlot);
            }
            ActiveSlot = slot; Revision++; return true;
        }
        // The physical source is removed only after capacity/revision validation. A failed
        // removal leaves the hand and every stored slot untouched.
        public bool Collect(CargoBox hand, CargoBox incoming, int revision, Action removeSource)
        {
            if (revision != Revision || !Valid(incoming) || (hand != null && (!Valid(hand) || boxes.Count >= 5))) return false;
            removeSource();
            if (hand != null)
            {
                boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source)); slots.Add(ActiveSlot);
                ActiveSlot = FreeSlot();
            }
            Revision++; return true;
        }
        public void TransferFirst(Action<CargoBox> destination)
        {
            if (boxes.Count == 0) return;
            var box = boxes[0]; destination(box); boxes.RemoveAt(0); slots.RemoveAt(0); Revision++;
        }
        public long UnitsFor(int product) => boxes.Where(b => b.Product == product).Sum(b => (long)b.Units);
    }
}

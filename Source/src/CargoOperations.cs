using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public sealed class CargoSaveSession
    {
        public int Epoch { get; private set; }
        public int Generation { get; private set; }
        public bool Frozen { get; private set; }
        public bool Begin(int epoch)
        {
            if (epoch <= Epoch) return false;
            Epoch = epoch; Frozen = true; return true;
        }
        public bool IsCurrent(int epoch) => Frozen && Epoch == epoch;
        public bool IsCurrent(int epoch, int generation) => Generation == generation && IsCurrent(epoch);
        public bool End(int epoch)
        {
            if (!IsCurrent(epoch)) return false;
            Frozen = false; return true;
        }
        public void Reset() { Epoch = 0; Frozen = false; Generation++; }
    }
    public static class CargoOperations
    {
        public static void RemoveSource(Action remove, Func<bool> sourceStillExists, Action rollback, Action<Exception> committedWarning)
        {
            try { remove(); }
            catch (Exception ex)
            {
                if (sourceStillExists()) { rollback(); throw; }
                committedWarning(ex); // Removal already committed; ownership must move to the carrier.
            }
        }
        // Preparation may time out without committing the native save. Release
        // its locks, then retry; the native coroutine is started exactly once.
        public static IEnumerator SaveWhenReady(IEnumerator save, Func<bool> valid, Func<bool> otherSave,
            Action enter, Func<IEnumerator> prepare, Func<bool> ready, Action leave, Func<object> retryDelay)
        {
            try
            {
                while (valid())
                {
                    while (otherSave()) { if (!valid()) yield break; yield return null; }
                    if (!valid()) yield break;
                    try
                    {
                        enter();
                        var preparation = prepare();
                        try { while (preparation.MoveNext()) yield return preparation.Current; }
                        finally { (preparation as IDisposable)?.Dispose(); }
                        if (ready() && valid())
                        {
                            while (valid() && save.MoveNext()) yield return save.Current;
                            yield break;
                        }
                    }
                    finally { leave(); }
                    if (!valid()) yield break;
                    yield return retryDelay();
                }
            }
            finally { (save as IDisposable)?.Dispose(); }
        }
        // A superseded visual coroutine must stop before its next side effect.
        public static IEnumerator WhileCurrent(IEnumerator routine, Func<bool> current)
        {
            try { while (current() && routine.MoveNext()) yield return routine.Current; }
            finally { (routine as IDisposable)?.Dispose(); }
        }

        // Once recovery starts on the floor, it stays there even if the old NPC
        // reappears. The cursor advances only after a successful physical transfer.
        public static void RecoverRemaining(EmployeeCargoRecord record, IDictionary<int, int> progress, Action<CargoBox> spawn)
        {
            var boxes = record.AllBoxes.ToList();
            progress.TryGetValue(record.Slot, out int index);
            if (index < 0 || index > boxes.Count) throw new ArgumentOutOfRangeException(nameof(progress));
            progress[record.Slot] = index;
            while (index < boxes.Count)
            {
                spawn(boxes[index]);
                progress[record.Slot] = ++index;
            }
        }
    }
}

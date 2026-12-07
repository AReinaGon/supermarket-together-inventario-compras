using System;
using System.Collections;

namespace InventarioCompras
{
    public sealed class OrderOperation
    {
        public bool Busy { get; private set; }
        public IEnumerator Run(Func<Action<string>, IEnumerator> factory, Action<string> complete, Action<Exception> error)
        {
            if (Busy) yield break;
            Busy = true;
            IEnumerator routine = null;
            string result = null;
            try
            {
                try { routine = factory(message => result = message); }
                catch (Exception ex) { error(ex); result = "No se pudo preparar la propuesta. Revisa la lista y vuelve a calcular."; }
                while (routine != null)
                {
                    bool more; object current = null;
                    try { more = routine.MoveNext(); if (more) current = routine.Current; }
                    catch (Exception ex) { error(ex); result = "Propuesta interrumpida: revisa lo añadido en Productos antes de volver a calcular."; break; }
                    if (!more) break;
                    yield return current;
                }
            }
            finally
            {
                try { (routine as IDisposable)?.Dispose(); }
                finally { Busy = false; }
            }
            // The UI callback must see Busy=false, including on failure or a partial operation.
            complete(result ?? "Propuesta revisada.");
        }
    }
}

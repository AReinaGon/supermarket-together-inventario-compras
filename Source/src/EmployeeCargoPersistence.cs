using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker;
using Mirror;
using Newtonsoft.Json;
using UnityEngine;

namespace InventarioCompras
{
    public sealed class EmployeeCargoPersistence : MonoBehaviour
    {
        private const string Key = "InventarioCompras.EmployeeCargo.v1";
        internal static EmployeeCargoPersistence Instance;
        internal static bool Quitting;
        private int world;
        private bool worldLoaded;
        private float nextAudit;
        private EmployeeCargoDocument frozen, pending;
        private CargoRestoreLedger ledger = new CargoRestoreLedger();
        private readonly HashSet<int> finished = new HashSet<int>();
        private readonly Dictionary<int, int> recoveredBoxes = new Dictionary<int, int>();
        private float nextError;
        internal static bool Restoring => Instance && Instance.pending != null;
        internal static bool IsRestoring(NPC_Info employee) => Instance && Instance.pending != null && NPC_Manager.Instance &&
            Instance.pending.Employees.Any(record => !Instance.finished.Contains(record.Slot) && record.Slot < NPC_Manager.Instance.employeesArray.Length && NPC_Manager.Instance.employeesArray[record.Slot] == employee.gameObject);
        internal static string Status => Instance && Instance.pending != null ? "Recuperando " + (Instance.pending.Employees.Count - Instance.finished.Count) + " cargas de empleados…" : "";
        private void Awake() { Instance = this; Quitting = false; }
        private void OnApplicationQuit() { Quitting = true; }
        private void OnDestroy() { if (Instance == this) Instance = null; }
        private void Context()
        {
            if (!GameData.Instance) return;
            int current = GameData.Instance.GetInstanceID();
            if (world == current) return;
            world = current; worldLoaded = false; pending = frozen = null;
            ledger = new CargoRestoreLedger(); finished.Clear(); recoveredBoxes.Clear();
        }
        internal static void BeginSave()
        {
            if (!Instance) throw new InvalidOperationException("No está disponible el guardado de carga.");
            Instance.Context();
            EmployeeCargoDocument remaining = null;
            if (Instance.pending != null)
            {
                remaining = new EmployeeCargoDocument();
                foreach (var record in Instance.pending.Employees.Where(record => !Instance.finished.Contains(record.Slot)))
                {
                    Instance.recoveredBoxes.TryGetValue(record.Slot, out int recovered);
                    var rest = record.Remaining(recovered); if (rest != null) remaining.Employees.Add(rest);
                }
            }
            Instance.frozen = EmployeeCargoDocument.MergePending(Capture(), remaining, Instance.finished);
        }
        internal static void EndSave() { if (Instance) Instance.frozen = null; }
        private static EmployeeCargoDocument Capture()
        {
            var result = new EmployeeCargoDocument(); var manager = NPC_Manager.Instance;
            if (!manager || manager.employeesArray == null) return result;
            for (int i = 0; i < manager.employeesArray.Length; i++)
            {
                var employee = manager.employeesArray[i] ? manager.employeesArray[i].GetComponent<NPC_Info>() : null;
                if (!employee || employee.employeeDismissed || (employee.taskPriority != 2 && employee.taskPriority != 3)) continue;
                var cargo = EmployeeCargo.Track(employee);
                var record = cargo ? cargo.Capture(i) : EmployeeCargoRecord.Capture(i, employee.NPCID, employee.NPCName, employee.taskPriority, employee.state, null, Array.Empty<CargoBox>(), Array.Empty<int>());
                if (record.AllBoxes.Any()) result.Employees.Add(record);
            }
            result.Validate(); return result;
        }
        private static string CurrentPath(bool autosave) => Path.GetFullPath(Path.Combine(Application.persistentDataPath,
            autosave ? "Autosaves/Autosave001.es3" : FsmVariables.GlobalVariables.GetFsmString("CurrentFilename").Value));
        private static bool SamePath(string first, string second) => !string.IsNullOrEmpty(first) && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        internal static void BeforeStore(string filePath)
        {
            if (!Instance || !NetworkServer.active || !GameData.Instance || EmployeeCargo.SaveDepth == 0) return;
            if (!SamePath(filePath, CurrentPath(false)) && !SamePath(filePath, CurrentPath(true))) return;
            if (Instance.frozen == null) throw new InvalidOperationException("Falta la instantánea de carga; el guardado no debe perder cajas.");
            // Write into the cache the game has already opened. The game retains its
            // own encryption settings when committing it; no save password is copied.
            ES3.Save(Key, JsonConvert.SerializeObject(Instance.frozen), new ES3Settings(filePath, ES3.Location.Cache));
        }
        internal static void AfterCache(string filePath)
        {
            if (!Instance || !NetworkServer.active || !GameData.Instance || EmployeeCargo.SaveDepth > 0) return;
            Instance.Context(); if (Instance.worldLoaded) return;
            bool autosave = FsmVariables.GlobalVariables.GetFsmBool("LoadingFromAutosave").Value;
            if (!SamePath(filePath, CurrentPath(autosave))) return;
            var settings = new ES3Settings(filePath, ES3.Location.Cache);
            if (!ES3.KeyExists(Key, settings)) return; // Old saves already contain real boxes: leave them intact.
            string json = ES3.Load<string>(Key, settings);
            var document = JsonConvert.DeserializeObject<EmployeeCargoDocument>(json, new JsonSerializerSettings { MaxDepth = 16, TypeNameHandling = TypeNameHandling.None });
            if (document == null) throw new InvalidDataException("Carga de empleados vacía.");
            document.Validate();
            if (Instance.pending?.Id == document.Id) return;
            Instance.pending = document; Instance.finished.Clear(); Instance.recoveredBoxes.Clear();
        }
        internal static IEnumerator AfterWorldLoad(IEnumerator routine, bool markReady)
        {
            try { while (routine.MoveNext()) yield return routine.Current; }
            finally { (routine as IDisposable)?.Dispose(); }
            if (markReady && Instance && NetworkServer.active) { Instance.Context(); Instance.worldLoaded = true; }
        }
        private void Update()
        {
            if (!NetworkServer.active || !GameData.Instance || Time.unscaledTime < nextAudit) return;
            nextAudit = Time.unscaledTime + .5f; Context();
            var manager = NPC_Manager.Instance;
            if (pending == null || !worldLoaded || !manager || !manager.initialEmployeesSpawnIsFinished || EmployeeCargo.SaveDepth > 0) return;
            foreach (var record in pending.Employees)
            {
                if (finished.Contains(record.Slot)) continue;
                try
                {
                    var employee = record.Slot < manager.employeesArray.Length && manager.employeesArray[record.Slot] ? manager.employeesArray[record.Slot].GetComponent<NPC_Info>() : null;
                    if (!employee || employee.NPCID != record.NpcId || recoveredBoxes.ContainsKey(record.Slot))
                    {
                        // A missing employee cannot own invisible inventory. Recover it once
                        // at the delivery point, without deleting or matching world boxes.
                        ledger.RestoreOnce(pending.Id, record.Slot, () => CargoOperations.RecoverRemaining(record, recoveredBoxes,
                            box => GameData.Instance.GetComponent<ManagerBlackboard>().SpawnBoxFromEmployee(manager.employeeSpawnpoint.transform.position + Vector3.up, box.Product, box.Units)));
                    }
                    else
                    {
                        var cargo = employee.GetComponent<EmployeeCargo>() ?? employee.gameObject.AddComponent<EmployeeCargo>();
                        ledger.RestoreOnce(pending.Id, record.Slot, () => cargo.Restore(record, pending.Id));
                    }
                    finished.Add(record.Slot);
                }
                catch (Exception ex)
                { if (Time.unscaledTime >= nextError) { nextError = Time.unscaledTime + 10; Plugin.Log.LogError("Carga del empleado " + record.Slot + " conservada para reintentar: " + ex.Message); } }
            }
            if (finished.Count == pending.Employees.Count)
            { Plugin.Log.LogInfo("Carga de empleados restaurada: " + finished.Count + " empleados; sin materializarla al guardar."); pending = null; }
        }
        internal static int[] PendingUnits(int count)
        {
            var result = new int[count]; if (!Instance || Instance.pending == null) return result;
            foreach (var record in Instance.pending.Employees.Where(record => !Instance.finished.Contains(record.Slot)))
            {
                Instance.recoveredBoxes.TryGetValue(record.Slot, out int recovered);
                foreach (var box in record.AllBoxes.Skip(recovered)) if (box.Product < count) result[box.Product] += box.Units;
            }
            return result;
        }
    }
    [HarmonyPatch(typeof(ES3), "StoreCachedFile", new[] { typeof(string), typeof(ES3Settings) })]
    internal static class EmployeeCargoCacheSavePatch
    { private static void Prefix(string __0) => EmployeeCargoPersistence.BeforeStore(__0); }
    [HarmonyPatch(typeof(ES3), "CacheFile", new[] { typeof(string), typeof(ES3Settings) })]
    internal static class EmployeeCargoCacheLoadPatch
    { private static void Postfix(string __0) => EmployeeCargoPersistence.AfterCache(__0); }
    [HarmonyPatch(typeof(NetworkSpawner), "LoadSpawnCoroutine")]
    internal static class EmployeeCargoWorldLoadPatch
    { private static void Postfix(bool autosave, ref IEnumerator __result) => __result = EmployeeCargoPersistence.AfterWorldLoad(__result, !autosave); }
    [HarmonyPatch(typeof(GameData), "LoadingFromAutosave")]
    internal static class EmployeeCargoAutosaveLoadPatch
    { private static void Postfix(ref IEnumerator __result) => __result = EmployeeCargoPersistence.AfterWorldLoad(__result, true); }
}

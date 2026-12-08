using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mirror;
using UnityEngine;
using UnityEngine.AI;
using TMPro;

namespace InventarioCompras
{
    public sealed class EmployeeCargo : MonoBehaviour
    {
        internal static readonly HashSet<EmployeeCargo> Carriers = new HashSet<EmployeeCargo>();
        private static readonly Dictionary<int, int> consumedGroundBoxes = new Dictionary<int, int>();
        internal static int SaveDepth;
        internal static bool Flushing;
        internal readonly CargoBatch Batch = new CargoBatch();
        private readonly List<int> emptyProducts = new List<int>();
        private NPC_Info npc;
        private float nextAudit;
        private TextMeshPro badge;
        private int displayedCount;
        private Vector3 progressPosition;
        private int progressUnits = -1, progressCount = -1;
        private float lastProgress;
        private bool releasing;
        private string restoredFrom;
        private static readonly MethodInfo FreeStorage = AccessTools.Method(typeof(NPC_Manager), "GetFreeStorageContainer");
        private static readonly MethodInfo Unequip = AccessTools.Method(typeof(NPC_Manager), "UnequipBox");

        private void Awake() { npc = GetComponent<NPC_Info>(); Batch.Role = npc ? npc.taskPriority : 0; lastProgress = Time.unscaledTime; progressPosition = transform.position; Carriers.Add(this); }
        internal bool HasCargo => Batch.Count > 0 || emptyProducts.Count > 0 || (npc && npc.equippedItem == 1 && ValidProduct(npc.boxProductID));
        private void OnDestroy()
        {
            try { if (NetworkServer.active && GameData.Instance && !GameData.Instance.savedAndQuitted && !EmployeeCargoPersistence.Quitting) FlushExtras(); }
            catch (Exception ex) { Plugin.Log.LogError("No se pudo devolver carga extra: " + ex); }
            Carriers.Remove(this);
        }
        private void Update()
        {
            UpdateBadge();
            if (!npc || !NetworkServer.active || !NPC_Manager.Instance || !HasCargo || Saving || Time.unscaledTime < nextAudit) return;
            nextAudit = Time.unscaledTime + .5f;
            if (CargoState.MustReleaseBeforeIdle(npc.taskPriority, npc.state, Batch.Role, npc.employeeDismissed, NPC_Manager.Instance.employeesOnRiot) ||
                (!Plugin.CarryEnabled.Value && (Batch.Count > 0 || emptyProducts.Count > 0)))
            { ReleaseAll("descanso o cambio de tarea", false); return; }
            if (!CargoStorage.MultipleAllowed(npc.taskPriority) && (Batch.Count > 0 || emptyProducts.Count > 0))
            { FlushExtras(); return; }
            LimitStoredLoad();
            int count = Batch.Count + emptyProducts.Count;
            if ((npc.transform.position - progressPosition).sqrMagnitude > .04f || npc.boxNumberOfProducts != progressUnits || count != progressCount)
            { progressPosition = npc.transform.position; progressUnits = npc.boxNumberOfProducts; progressCount = count; lastProgress = Time.unscaledTime; }
            else if (Time.unscaledTime - lastProgress > 30)
                ReleaseAll("sin avanzar durante 30 segundos", true);
        }

        private void UpdateBadge()
        {
            int count = (Batch.Count > 0 || emptyProducts.Count > 0) && npc && npc.equippedItem == 1 ? Batch.Count + emptyProducts.Count + (CargoState.ActiveBoxAlreadyPlaced(npc.taskPriority, npc.state) ? 0 : 1) : 0;
            if (count == 0) { if (badge) badge.gameObject.SetActive(false); return; }
            if (!badge)
            {
                var sample = GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.font);
                if (!sample) return;
                var go = new GameObject("CargaMultiple_Indicador", typeof(TextMeshPro));
                go.transform.SetParent(transform, false); go.transform.localPosition = new Vector3(0, 2.45f, 0);
                badge = go.GetComponent<TextMeshPro>(); badge.font = sample.font;
                badge.fontSize = 2.6f; badge.alignment = TextAlignmentOptions.Center;
                badge.color = new Color(.8f, 1, .6f); badge.rectTransform.sizeDelta = new Vector2(3, .5f);
            }
            badge.gameObject.SetActive(true);
            if (displayedCount != count) { displayedCount = count; badge.text = count + " cajas"; }
            if (Camera.main) badge.transform.rotation = Camera.main.transform.rotation;
        }

        internal static bool Saving => SaveDepth > 0 || (GameData.Instance && (GameData.Instance.savedAndQuitted || GameData.Instance.GetComponent<NetworkSpawner>().isSaving));
        private static bool ValidProduct(int id) => ProductListing.Instance && id >= 0 && id < ProductListing.Instance.productsData.Length;

        internal static void AfterPickup(NPC_Manager manager, NPC_Info employee, int previousRole, int previousState, int previousEquipment)
        {
            if (!NetworkServer.active || !Plugin.CarryEnabled.Value || Saving || !employee || employee.employeeDismissed || manager.employeesOnRiot || previousEquipment != 0 || employee.equippedItem != 1 || employee.boxNumberOfProducts <= 0) return;
            bool storagePickup = previousRole == 3 && previousState == 1 && employee.state == 18;
            if (!storagePickup) return;
            var cargo = employee.GetComponent<EmployeeCargo>() ?? employee.gameObject.AddComponent<EmployeeCargo>();
            if (cargo.Batch.Count > 0 || cargo.emptyProducts.Count > 0) return;
            cargo.Batch.Role = previousRole;
            try
            {
                cargo.CollectGround(manager);
                if (cargo.Batch.Count > 0) Plugin.Log.LogInfo(employee.NPCName + ": lleva " + (cargo.Batch.Count + 1) + " cajas en este viaje.");
            }
            catch (Exception ex) { Plugin.Log.LogError("Recogida múltiple interrumpida; la carga se conserva: " + ex); }
        }

        private void CollectGround(NPC_Manager manager)
        {
            int capacity = Plugin.CarryCapacity.Value;
            float radius = Plugin.CarryRadius.Value;
            var reserved = new HashSet<int>();
            foreach (Transform worker in manager.employeeParentOBJ.transform)
            {
                var other = worker.GetComponent<NPC_Info>();
                if (other && other != npc && other.randomBox) reserved.Add(other.randomBox.GetInstanceID());
            }
            var candidates = new List<BoxData>();
            foreach (Transform child in manager.boxesOBJ.transform)
            {
                var box = child.GetComponent<BoxData>();
                if (!WorldBoxOwnership.Available(box) || box.gameObject == npc.randomBox || box.numberOfProducts <= 0 || !ValidProduct(box.productID) || reserved.Contains(box.gameObject.GetInstanceID())) continue;
                int key = box.gameObject.GetInstanceID();
                if (consumedGroundBoxes.TryGetValue(key, out var frame) && Time.frameCount - frame <= 2) continue;
                if (Vector3.Distance(box.transform.position, npc.transform.position) <= radius) candidates.Add(box);
            }
            foreach (var box in candidates.OrderBy(b => (b.transform.position - npc.transform.position).sqrMagnitude))
            {
                if (Batch.Count >= capacity - 1) break;
                if (!box || (int)FreeStorage.Invoke(manager, new object[] { box.productID }) < 0) continue;
                int key = box.gameObject.GetInstanceID();
                var payload = new CargoBox(box.productID, box.numberOfProducts, key);
                if (!Batch.Add(payload, capacity)) continue;
                try
                {
                    consumedGroundBoxes[key] = Time.frameCount;
                    // Remove the real source through the same authoritative API as the normal worker.
                    WorldBoxOwnership.Consume(box);
                }
                catch { Batch.Remove(payload); consumedGroundBoxes.Remove(key); throw; }
            }
            foreach (int stale in consumedGroundBoxes.Where(p => Time.frameCount - p.Value > 2).Select(p => p.Key).ToList()) consumedGroundBoxes.Remove(stale);
        }

        private void CollectStorage(NPC_Manager manager)
        {
            int capacity = Plugin.CarryCapacity.Value;
            float radius = Plugin.CarryRadius.Value;
            var containers = new List<Data_Container>();
            var reservations = new HashSet<long>();
            var deficits = new Dictionary<int, long>();
            foreach (Transform child in manager.employeeParentOBJ.transform)
            {
                var other = child.GetComponent<NPC_Info>();
                if (!other || other == npc || other.taskPriority != 2 || other.state != 2 || other.productAvailableArray == null || other.productAvailableArray.Length < 4) continue;
                int shelf = other.productAvailableArray[2], slot = other.productAvailableArray[3];
                if (shelf >= 0 && shelf < manager.storageOBJ.transform.childCount)
                {
                    int instance = manager.storageOBJ.transform.GetChild(shelf).GetComponent<Data_Container>().GetInstanceID();
                    reservations.Add(((long)instance << 32) ^ (uint)slot);
                }
            }
            foreach (Transform child in manager.storageOBJ.transform)
            {
                var container = child.GetComponent<Data_Container>();
                if (container && container.standSpot && Vector3.Distance(container.standSpot.position, npc.transform.position) <= radius) containers.Add(container);
            }
            foreach (var container in containers.OrderBy(c => (c.standSpot.position - npc.transform.position).sqrMagnitude))
            {
                bool labelled = container.transform.Find("CanvasSigns");
                var pairs = container.productInfoArray;
                for (int i = 0; pairs != null && i + 1 < pairs.Length && Batch.Count < capacity - 1; i += 2)
                {
                    int id = pairs[i], units = pairs[i + 1];
                    long source = ((long)container.GetInstanceID() << 32) ^ (uint)i;
                    if (!ValidProduct(id) || units <= 0 || reservations.Contains(source)) continue;
                    if (!deficits.TryGetValue(id, out var missing)) deficits[id] = missing = Deficit(manager, id);
                    if (missing <= 0) continue;
                    var box = new CargoBox(id, units, source);
                    if (!Batch.Add(box, capacity)) continue;
                    try { container.EmployeeUpdateArrayValuesStorage(i, labelled ? id : -1, -1); deficits[id] = Math.Max(0, missing - units); }
                    catch { Batch.Remove(box); throw; }
                }
                if (Batch.Count >= capacity - 1) break;
            }
        }

        private static long Deficit(NPC_Manager manager, int product)
        {
            long missing = 0;
            for (int c = 0; c < manager.shelvesOBJ.transform.childCount; c++)
            {
                var container = manager.shelvesOBJ.transform.GetChild(c).GetComponent<Data_Container>();
                var pairs = container ? container.productInfoArray : null;
                for (int i = 0; pairs != null && i + 1 < pairs.Length; i += 2)
                    if (pairs[i] == product) missing += Math.Max(0, manager.GetMaxProductsPerRow(c, product) - Math.Max(0, pairs[i + 1]));
            }
            foreach (Transform child in manager.employeeParentOBJ.transform)
            {
                var worker = child.GetComponent<NPC_Info>();
                if (worker && worker.taskPriority == 2 && worker.equippedItem == 1 && worker.boxProductID == product) missing -= Math.Max(0, worker.boxNumberOfProducts);
            }
            foreach (var carrier in Carriers)
                if (carrier && carrier.Batch.Role == 2) missing -= carrier.Batch.UnitsFor(product);
            return Math.Max(0, missing);
        }

        internal bool ActivateNext(NPC_Manager manager, bool beforeDisposal = false)
        {
            if (Batch.Count == 0) return false;
            if (!CargoStorage.MultipleAllowed(npc.taskPriority)) { FlushExtras(); return false; }
            bool completed = npc.taskPriority == 3 ? npc.state == 5 || npc.state == 33 || (beforeDisposal && npc.state == 6) : npc.taskPriority == 2 && (npc.state == 6 || npc.state == 30 || (beforeDisposal && npc.state == 5));
            if (Flushing || Saving || !completed || npc.taskPriority != Batch.Role || npc.employeeDismissed || manager.employeesOnRiot || !Plugin.CarryEnabled.Value)
            { FlushExtras(); return false; }
            var agent = npc.GetComponent<NavMeshAgent>();
            if (!agent || !agent.enabled || !agent.isOnNavMesh) { FlushExtras(); return false; }
            var next = Batch.First;
            if (!ValidProduct(next.Product)) { FlushExtras(); return false; }
            // Move ownership before visual RPCs or navigation can fail.
            npc.NetworkboxProductID = next.Product;
            npc.NetworkboxNumberOfProducts = next.Units;
            Batch.Remove(next);
            npc.state = 18;
            try { npc.EquipNPCItem(1); }
            catch (Exception ex) { Plugin.Log.LogWarning("Siguiente caja conservada; modelo visual pendiente: " + ex.Message); }
            agent.ResetPath();
            return true;
        }

        internal bool ContinueWithoutRecyclingTrip(NPC_Manager manager)
        {
            if (!CargoStorage.MultipleAllowed(npc.taskPriority) || Batch.Count == 0 || Saving || Flushing || npc.employeeDismissed || manager.employeesOnRiot || !Plugin.CarryEnabled.Value || npc.taskPriority != Batch.Role || npc.equippedItem != 1 || npc.boxNumberOfProducts > 0) return false;
            if (!((npc.taskPriority == 2 && npc.state == 5) || (npc.taskPriority == 3 && npc.state == 6))) return false;
            var agent = npc.GetComponent<NavMeshAgent>();
            if (!agent || !agent.enabled || !agent.isOnNavMesh || agent.pathPending || agent.remainingDistance > agent.stoppingDistance + .1f) return false;
            int emptiedProduct = npc.boxProductID;
            if (!ActivateNext(manager, true)) return false;
            emptyProducts.Add(emptiedProduct);
            return true;
        }

        internal bool BeforeUnequip(NPC_Manager manager)
        {
            if (!CargoStorage.MultipleAllowed(npc.taskPriority) || Saving || Flushing || npc.employeeDismissed || npc.taskPriority != Batch.Role || manager.employeesOnRiot || !Plugin.CarryEnabled.Value)
            { FlushExtras(); return false; }
            if (ActivateNext(manager)) return true;
            if (emptyProducts.Count == 0) return false;
            if (npc.boxNumberOfProducts > 0)
            {
                // A full/partial box was just put into storage. Start one disposal route for all empties.
                var agent = npc.GetComponent<NavMeshAgent>();
                if (!agent || !agent.enabled || !agent.isOnNavMesh) { FlushExtras(); return false; }
                int id = emptyProducts[0];
                npc.NetworkboxProductID = id; npc.NetworkboxNumberOfProducts = 0;
                npc.EquipNPCItem(1); agent.ResetPath();
                npc.state = npc.taskPriority == 3 ? 6 : 5;
                emptyProducts.RemoveAt(0);
                return true;
            }
            if ((npc.taskPriority == 2 && npc.state == 30) || (npc.taskPriority == 3 && npc.state == 33))
            {
                if (!npc.closestCardboardBaler) { FlushExtras(); return false; }
                var baler = npc.closestCardboardBaler.GetComponent<CardboardBaler>();
                while (emptyProducts.Count > 0)
                {
                    baler.AuxiliarAddBoxToBaler(emptyProducts[0]);
                    emptyProducts.RemoveAt(0);
                }
            }
            else emptyProducts.Clear(); // The native route has reached its chosen trash/recycling destination.
            return false;
        }

        internal void CreditRecycledEmpties()
        {
            if (emptyProducts.Count == 0) return;
            int count = emptyProducts.Count;
            GameData.Instance.CmdAlterFunds(1.5f * GameData.Instance.GetComponent<UpgradesManager>().boxRecycleFactor * count);
            StatisticsManager.Instance.totalBoxesRecycled += count;
            AchievementsManager.Instance.CmdAddAchievementPoint(2, count);
            emptyProducts.Clear();
        }

        private static int[] ShelfDestination(NPC_Manager manager, int product, Vector3 position)
        {
            int[] result = null;
            float best = float.MaxValue;
            for (int c = 0; c < manager.shelvesOBJ.transform.childCount; c++)
            {
                var container = manager.shelvesOBJ.transform.GetChild(c).GetComponent<Data_Container>();
                if (!container || !container.standSpot || container.productInfoArray == null) continue;
                var pairs = container.productInfoArray;
                for (int i = 0; i + 1 < pairs.Length; i += 2)
                    if (pairs[i] == product && pairs[i + 1] < manager.GetMaxProductsPerRow(c, product))
                    {
                        float distance = (container.standSpot.position - position).sqrMagnitude;
                        if (distance < best) { best = distance; result = new[] { c, i }; }
                    }
            }
            return result;
        }

        private void LimitStoredLoad()
        {
            if (!npc || !CargoStorage.MultipleAllowed(npc.taskPriority)) return;
            int capacity = Plugin.CarryCapacity.Value;
            int offset = 0;
            while (emptyProducts.Count > 0 && emptyProducts.Count + Batch.Count > capacity - 1)
            {
                ReturnBox(new CargoBox(emptyProducts[0], 0, 0), offset++); emptyProducts.RemoveAt(0);
            }
            Batch.ReleaseExcess(Math.Max(1, capacity - emptyProducts.Count), box => ReturnBox(box, offset++));
        }

        private void ReturnBox(CargoBox box, int offset)
        {
            var manager = NPC_Manager.Instance;
            var slots = new List<CargoStorageSlot>();
            if (manager && manager.storageOBJ)
                for (int c = 0; c < manager.storageOBJ.transform.childCount; c++)
                {
                    var container = manager.storageOBJ.transform.GetChild(c).GetComponent<Data_Container>();
                    var pairs = container ? container.productInfoArray : null;
                    var visuals = container ? container.transform.Find("BoxContainer") : null;
                    for (int i = 0; pairs != null && i + 1 < pairs.Length; i += 2)
                        slots.Add(new CargoStorageSlot { Container = c, Index = i, Product = pairs[i], Units = pairs[i + 1],
                            Occupied = !visuals || i / 2 >= visuals.childCount || visuals.GetChild(i / 2).childCount > 0 });
                }
            var target = CargoStorage.Destination(box, slots);
            if (target != null)
            {
                var container = manager.storageOBJ.transform.GetChild(target.Container).GetComponent<Data_Container>();
                try { container.EmployeeUpdateArrayValuesStorage(target.Index, box.Product, box.Units); }
                catch
                {
                    // This native method commits the data before sending its visual RPC.
                    // Once committed, the box already belongs to storage; never spawn it twice.
                    if (container.productInfoArray[target.Index] != box.Product || container.productInfoArray[target.Index + 1] != box.Units) throw;
                    Plugin.Log.LogWarning("Caja devuelta al almacén; su actualización visual necesita reintento.");
                }
                return;
            }
            Vector3 position = manager && manager.leftoverBoxesSpotOBJ ? manager.leftoverBoxesSpotOBJ.transform.position : transform.position;
            GameData.Instance.GetComponent<ManagerBlackboard>().SpawnBoxFromEmployee(position + new Vector3((offset % 3 - 1) * .5f, 1, offset / 3 * .5f), box.Product, box.Units);
        }

        internal void FlushExtras()
        {
            if ((Batch.Count == 0 && emptyProducts.Count == 0) || !NetworkServer.active || !GameData.Instance) return;
            int offset = 0;
            while (Batch.Count > 0)
            {
                Batch.TransferFirst(box => ReturnBox(box, offset));
                offset++;
            }
            while (emptyProducts.Count > 0)
            {
                ReturnBox(new CargoBox(emptyProducts[0], 0, 0), offset);
                emptyProducts.RemoveAt(0); offset++;
            }
        }

        internal void ReleaseAll(string reason, bool restart)
        {
            if (releasing || !NetworkServer.active || !npc || !GameData.Instance || !HasCargo) return;
            releasing = true;
            try
            {
                FlushExtras();
                if (npc.equippedItem == 1 && ValidProduct(npc.boxProductID))
                {
                    // Delivery cleanup still contains the old numeric fields: those goods
                    // already belong to storage/the world and must not be spawned again.
                    if (!CargoState.ActiveBoxAlreadyPlaced(Batch.Role, npc.state))
                        ReturnBox(new CargoBox(npc.boxProductID, Math.Max(0, npc.boxNumberOfProducts), 0), 0);
                    npc.NetworkboxProductID = -1; npc.NetworkboxNumberOfProducts = 0; npc.equippedItem = 0;
                    try { npc.EquipNPCItem(0); }
                    catch (Exception ex) { Plugin.Log.LogWarning("Carga ya devuelta; limpiando el modelo del empleado: " + ex.Message); }
                    var root = npc.transform.Find("EquippedItem");
                    if (root)
                    {
                        var oldModels = new List<Transform>(); foreach (Transform child in root) oldModels.Add(child);
                        HeldVisualSlot.Clean(oldModels, null, child => { child.gameObject.SetActive(false); child.SetParent(null); UnityEngine.Object.Destroy(child.gameObject); });
                    }
                    npc.instantiatedOBJ = null;
                }
                npc.randomBox = null;
                if (restart) { npc.StopCoroutinesFromManager(); npc.state = 0; }
                var agent = npc.GetComponent<NavMeshAgent>();
                if (agent && agent.enabled && agent.isOnNavMesh) agent.ResetPath();
                lastProgress = Time.unscaledTime; progressCount = -1;
                Plugin.Log.LogInfo(npc.NPCName + ": carga liberada (" + reason + ").");
            }
            finally { releasing = false; }
        }

        internal static EmployeeCargo Track(NPC_Info employee)
        {
            if (!employee) return null;
            var cargo = employee.GetComponent<EmployeeCargo>();
            if (!cargo && employee.isEmployee && (employee.taskPriority == 2 || employee.taskPriority == 3) && employee.equippedItem == 1 && ValidProduct(employee.boxProductID)) cargo = employee.gameObject.AddComponent<EmployeeCargo>();
            return cargo;
        }

        internal static int[] AdditionalUnits(int products)
        {
            var units = new int[products];
            foreach (var carrier in Carriers)
                if (carrier) foreach (var box in carrier.Batch.Boxes)
                    if (box.Product >= 0 && box.Product < products) units[box.Product] += box.Units;
            return units;
        }

        internal EmployeeCargoRecord Capture(int slot)
        {
            var active = npc.equippedItem == 1 && ValidProduct(npc.boxProductID) ? new CargoBox(npc.boxProductID, Math.Max(0, npc.boxNumberOfProducts), 0) : null;
            return EmployeeCargoRecord.Capture(slot, npc.NPCID, npc.NPCName, npc.taskPriority, npc.state, active, Batch.Boxes, emptyProducts);
        }

        internal void Restore(EmployeeCargoRecord record, string saveId)
        {
            string token = saveId + ":" + record.Slot;
            if (restoredFrom == token) return;
            if (HasCargo) throw new InvalidOperationException("El empleado ya tiene otra carga; se conserva el guardado pendiente.");
            var boxes = record.AllBoxes.ToList();
            if (boxes.Count == 0) { restoredFrom = token; return; }
            foreach (var box in boxes)
                if (!ValidProduct(box.Product) || box.Units > ProductListing.Instance.productsData[box.Product].maxItemsPerBox)
                    throw new InvalidOperationException("El producto guardado no es válido en esta versión.");
            var agent = npc.GetComponent<NavMeshAgent>();
            if (!agent || !agent.enabled || !agent.isOnNavMesh) throw new InvalidOperationException("El empleado todavía no está en la zona navegable.");
            var active = boxes.FirstOrDefault(b => b.Units > 0) ?? boxes[0];
            boxes.Remove(active);
            var next = boxes.Where(box => box.Units > 0).ToList();
            var empties = boxes.Where(box => box.Units == 0).Select(box => box.Product).ToList();
            npc.StopCoroutinesFromManager();
            Batch.ReplaceForRestore(next); emptyProducts.Clear(); emptyProducts.AddRange(empties); Batch.Role = npc.taskPriority;
            restoredFrom = token; // Ownership is now in this component, even if a visual RPC fails.
            npc.NetworkboxProductID = active.Product; npc.NetworkboxNumberOfProducts = active.Units;
            try { npc.EquipNPCItem(1); }
            catch (Exception ex) { Plugin.Log.LogWarning("Carga restaurada; modelo visual pendiente: " + ex.Message); }
            if (!CargoStorage.MultipleAllowed(npc.taskPriority)) FlushExtras();
            else LimitStoredLoad();
            agent.ResetPath(); lastProgress = Time.unscaledTime; progressCount = -1;
            if (npc.taskPriority != 2 && npc.taskPriority != 3) { npc.state = 0; ReleaseAll("tarea cambiada al cargar", true); return; }
            if (active.Units == 0) { npc.state = npc.taskPriority == 3 ? 6 : 5; return; }
            if (npc.taskPriority == 3) { npc.state = 18; return; }
            var destination = ShelfDestination(NPC_Manager.Instance, active.Product, npc.transform.position);
            if (destination == null) { npc.state = 5; return; }
            npc.productAvailableArray = new[] { destination[0], destination[1], 0, 0, active.Product, active.Product };
            agent.SetDestination(NPC_Manager.Instance.shelvesOBJ.transform.GetChild(destination[0]).GetComponent<Data_Container>().standSpot.position);
            npc.state = 3;
        }

        internal static void FlushAll(bool includeActive)
        {
            if (!NetworkServer.active || !NPC_Manager.Instance) return;
            Flushing = true;
            try
            {
                foreach (var carrier in Carriers.ToArray())
                {
                    if (!carrier) continue;
                    carrier.FlushExtras();
                    var employee = carrier.npc;
                    // Native saves do not keep NPC box inventories. Materialize the active box too.
                    if (includeActive && employee && employee.equippedItem == 1 && (employee.taskPriority == 2 || employee.taskPriority == 3))
                    {
                        if (!CargoState.ActiveBoxAlreadyPlaced(employee.taskPriority, employee.state))
                            GameData.Instance.GetComponent<ManagerBlackboard>().SpawnBoxFromEmployee(employee.transform.position + Vector3.up, employee.boxProductID, Math.Max(0, employee.boxNumberOfProducts));
                        Unequip.Invoke(NPC_Manager.Instance, new object[] { employee });
                    }
                }
            }
            finally { Flushing = false; }
        }

        internal static IEnumerator DuringSave(IEnumerator routine)
        {
            if (!NetworkServer.active) { while (routine.MoveNext()) yield return routine.Current; yield break; }
            var world = GameData.Instance;
            bool prepared = false;
            var guarded = CargoOperations.SaveWhenReady(routine,
                () => NetworkServer.active && world && GameData.Instance == world,
                () => SaveDepth > 0,
                () => { SaveDepth++; prepared = false; EmployeeCargoPersistence.BeginSave(); },
                () => PlayerCargo.PrepareSave(value => prepared = value),
                () => prepared,
                () =>
                {
                    try { if (world && GameData.Instance == world) PlayerCargo.EndSave(); }
                    finally
                    {
                        EmployeeCargoPersistence.EndSave(); SaveDepth--;
                        if (NPC_Manager.Instance && world && GameData.Instance == world && !world.savedAndQuitted)
                            AccessTools.Method(typeof(NPC_Manager), "AssignEmployeesPriorities").Invoke(NPC_Manager.Instance, null);
                    }
                }, () => new WaitForSecondsRealtime(2));
            try { while (guarded.MoveNext()) yield return guarded.Current; }
            finally { (guarded as IDisposable)?.Dispose(); }
        }
    }

    [HarmonyPatch(typeof(NPC_Manager), "EmployeeNPCControl")]
    internal static class EmployeeCargoControlPatch
    {
        internal sealed class Before { public NPC_Info Employee; public int Role, State, Equipment; }
        [HarmonyPrefix]
        private static bool Prefix(NPC_Manager __instance, int employeeIndex, out Before __state)
        {
            __state = null;
            if (!NetworkServer.active || !__instance.employeeParentOBJ || employeeIndex < 0 || employeeIndex >= __instance.employeeParentOBJ.transform.childCount) return true;
            var npc = __instance.employeeParentOBJ.transform.GetChild(employeeIndex).GetComponent<NPC_Info>();
            if (!npc) return true;
            if (npc.taskPriority == 3 && npc.state == 1 && npc.randomBox && !WorldBoxOwnership.Available(npc.randomBox.GetComponent<BoxData>()))
            { npc.randomBox = null; npc.state = 0; return false; }
            if (EmployeeCargoPersistence.IsRestoring(npc)) return false;
            var cargo = EmployeeCargo.Track(npc);
            if (cargo && CargoState.MustReleaseBeforeIdle(npc.taskPriority, npc.state, cargo.Batch.Role, npc.employeeDismissed, __instance.employeesOnRiot)) cargo.ReleaseAll("antes de descansar o cambiar de tarea", false);
            if (EmployeeCargo.Saving && !npc.employeeDismissed && (npc.taskPriority == 2 || npc.taskPriority == 3)) return false;
            if (cargo && cargo.ContinueWithoutRecyclingTrip(__instance)) return false;
            __state = new Before { Employee = npc, Role = npc.taskPriority, State = npc.state, Equipment = npc.equippedItem };
            return true;
        }
        [HarmonyPostfix]
        private static void Postfix(NPC_Manager __instance, Before __state)
        {
            if (__state == null) return;
            var employee = __state.Employee;
            if (employee && ((__state.Role == 2 && __state.State == 9 && employee.state == 6) || (__state.Role == 3 && __state.State == 7 && employee.state == 5)))
                employee.GetComponent<EmployeeCargo>()?.CreditRecycledEmpties();
            EmployeeCargo.AfterPickup(__instance, employee, __state.Role, __state.State, __state.Equipment);
        }
    }

    [HarmonyPatch(typeof(NPC_Manager), "UnequipBox")]
    internal static class EmployeeCargoNextPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(NPC_Manager __instance, NPC_Info npcInfo)
        {
            if (!NetworkServer.active || !npcInfo) return true;
            var cargo = npcInfo.GetComponent<EmployeeCargo>();
            return !cargo || !cargo.BeforeUnequip(__instance);
        }
    }

    [HarmonyPatch]
    internal static class EmployeeCargoSavePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(GameData), "Autosave");
            yield return AccessTools.Method(typeof(GameData), "WaitUntilNewDay");
        }
        [HarmonyPostfix]
        private static void Postfix(ref IEnumerator __result) => __result = EmployeeCargo.DuringSave(__result);
    }

    [HarmonyPatch]
    internal static class EmployeeCargoAutosaveBoxLimitPatch
    {
        private static MethodBase TargetMethod() => AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(GameData), "Autosave"));
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var clamp = AccessTools.Method(typeof(Mathf), "Clamp", new[] { typeof(int), typeof(int), typeof(int) });
            int changed = 0;
            for (int i = 0; i + 1 < code.Count; i++)
                if (code[i].LoadsConstant(250) && code[i + 1].Calls(clamp))
                {
                    // Batch cargo is materialized into normal boxes before saving. Keep every box,
                    // rather than silently truncating the native autosave snapshot at 250.
                    code[i].opcode = OpCodes.Ldc_I4; code[i].operand = int.MaxValue; changed++;
                }
            if (changed != 1) throw new InvalidOperationException("No se reconoce el límite de cajas del autoguardado de esta versión del juego.");
            return code;
        }
    }
}

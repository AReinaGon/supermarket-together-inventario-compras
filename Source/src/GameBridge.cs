using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HutongGames.PlayMaker;
using Mirror;
using Newtonsoft.Json;
using UnityEngine;

namespace InventarioCompras
{
    public sealed class GameBridge
    {
        private readonly SalesHistory history = new SalesHistory();
        private string store = "";
        private string settingsFile;
        private readonly OrderOperation orderOperation = new OrderOperation();
        private float refreshAfter;
        private int refreshedWorld;
        public Settings Settings { get; private set; } = new Settings();
        public ManagerBlackboard Board { get; private set; }
        public List<PlanRow> Rows { get; private set; } = new List<PlanRow>();
        public string Store => store;
        public string StoreName { get; private set; } = "";
        public int Day { get; private set; }
        public double Funds { get; private set; }
        public double CartCost { get; private set; }
        private string remoteHistoryWarning = "";
        public bool IsGuest => NetworkClient.active && !NetworkServer.active;
        public string HistoryWarning => IsGuest ? remoteHistoryWarning : history.Warning;
        public string RemoteStatus => IsGuest && SharedBoard.Instance ? SharedBoard.Instance.Status : "";
        public bool CanManage => !IsGuest || (SharedBoard.Instance && SharedBoard.Instance.CanManage);
        public bool Busy => orderOperation.Busy || (IsGuest && SharedBoard.Instance && SharedBoard.Instance.RemoteBusy);
        public bool IsReady => (NetworkServer.active || IsGuest) && GameData.Instance && ProductListing.Instance && Board && !string.IsNullOrEmpty(store);

        public void Invalidate() => refreshAfter = 0;
        public bool Refresh(bool force = false)
        {
            if (IsGuest) { if (force && SharedBoard.Instance) SharedBoard.Instance.RequestSnapshot(); return RefreshRemote(); }
            if (!NetworkServer.active || !GameData.Instance || !ProductListing.Instance) return false;
            int world = GameData.Instance.GetInstanceID();
            if (!force && world == refreshedWorld && Board && Time.unscaledTime < refreshAfter) return true;
            Board = GameData.Instance.GetComponent<ManagerBlackboard>();
            var npcManager = NPC_Manager.Instance;
            var listing = ProductListing.Instance;
            if (!Board || !npcManager || listing.productsData == null || Board.dummyArrayExistences == null || Board.dummyArrayExistences.Length < 3) return false;
            string filename = FsmVariables.GlobalVariables.GetFsmString("CurrentFilename")?.Value;
            if (string.IsNullOrWhiteSpace(filename)) return false;
            string nextStore = Path.GetFileName(filename);
            if (store != nextStore) LoadSettings(nextStore);
            StatisticsCapture.EnsureCounters();
            Day = GameData.Instance.gameDay;
            var spawner = GameData.Instance.GetComponent<NetworkSpawner>();
            StoreName = spawner && !string.IsNullOrWhiteSpace(spawner.SuperMarketName) ? spawner.SuperMarketName : Path.GetFileNameWithoutExtension(store);
            Funds = Math.Max(0, GameData.Instance.gameFunds);
            int count = listing.productsData.Length;
            var products = new ProductStock[count];
            var available = new HashSet<int>(listing.availableProducts);
            string statsName = filename.Split('.')[0] + "stats.es3"; // Matches the game's StatisticsManager.
            history.Read(Path.Combine(Application.persistentDataPath, statsName));
            var today = StatisticsManager.Instance ? StatisticsManager.Instance.productsSold : null;
            for (int id = 0; id < count; id++)
            {
                var data = listing.productsData[id];
                if (data == null) continue;
                history.Get(id, Day, Settings.LookbackDays, out double average, out int samples, out int firstDay, out int lastDay);
                string name = LocalizationManager.instance ? LocalizationManager.instance.GetLocalizationString("product" + id) : "";
                if (string.IsNullOrEmpty(name) || name == "LocError") name = "Producto " + id;
                double inflation = data.productTier >= 0 && data.productTier < listing.tierInflation.Length ? listing.tierInflation[data.productTier] : 1;
                // Use the same two rounding steps as the vanilla purchase board.
                float unitPrice = Mathf.Round(data.basePricePerUnit * (float)inflation * 100f) / 100f;
                float boxPrice = Mathf.Round(unitPrice * data.maxItemsPerBox * 100f) / 100f;
                products[id] = new ProductStock { Id = id, Name = name, Brand = data.productBrand ?? "", Unlocked = available.Contains(id), UnitsPerBox = data.maxItemsPerBox,
                    BoxPrice = boxPrice, AverageSold = average, HistoryDays = samples, FirstHistoryDay = firstDay, LastHistoryDay = lastDay, SoldToday = today != null && id < today.Count ? Math.Max(0, today[id]) : 0,
                    Assortment = false };
            }
            AddContainers(npcManager.shelvesOBJ, products, false);
            AddContainers(npcManager.storageOBJ, products, true);
            var boxesRoot = Board.dummyArrayExistences[2];
            if (boxesRoot)
                foreach (Transform child in boxesRoot.transform)
                {
                    var box = child.GetComponent<BoxData>();
                    if (box && Valid(products, box.productID)) products[box.productID].Loose += Math.Max(0, box.numberOfProducts);
                }
            if (npcManager.employeeParentOBJ)
                foreach (Transform employee in npcManager.employeeParentOBJ.transform)
                {
                    var info = employee.GetComponent<NPC_Info>();
                    if (info && !CargoState.ActiveBoxAlreadyPlaced(info.taskPriority, info.state) && Valid(products, info.boxProductID)) products[info.boxProductID].Carried += Math.Max(0, info.boxNumberOfProducts);
                }
            var extraCargo = EmployeeCargo.AdditionalUnits(count);
            var pendingCargo = EmployeeCargoPersistence.PendingUnits(count);
            for (int id = 0; id < count; id++) if (products[id] != null) products[id].Carried += extraCargo[id] + pendingCargo[id];
            var network = NetworkManager.singleton as CustomNetworkManager;
            if (network != null && network.GamePlayers != null)
                foreach (var player in network.GamePlayers)
                {
                    if (!player) continue;
                    var sync = player.GetComponent<PlayerSyncCharacter>();
                    if (!sync) continue;
                    bool transition = PlayerCargo.TryGetTransitionHand(sync, out int handId, out int handUnits);
                    if (!transition) { handId = sync.syncedProductID; handUnits = sync.syncedNumberOfProducts; }
                    if (Valid(products, handId)) products[handId].Carried += Math.Max(0, handUnits);
                }
            var playerCargo = PlayerCargo.AdditionalUnits(count);
            for (int id = 0; id < count; id++) if (products[id] != null) products[id].Carried += playerCargo[id];
            // Vehicle boxes are represented by inventory slots; they are not BoxData objects anymore.
            var vehicleObjects = new HashSet<int>();
            foreach (var cart in UnityEngine.Object.FindObjectsByType<MiniTransportRework>(FindObjectsSortMode.None))
            { AddVehicle(cart.productInfoArray, products); vehicleObjects.Add(cart.gameObject.GetInstanceID()); }
            foreach (var cart in UnityEngine.Object.FindObjectsByType<MiniTransportBehaviour>(FindObjectsSortMode.None))
                if (!vehicleObjects.Contains(cart.gameObject.GetInstanceID())) AddVehicle(cart.productInfoArray, products);
            if (Board.idsToSpawn != null)
                foreach (int id in Board.idsToSpawn)
                    if (Valid(products, id)) products[id].IncomingUnits += Math.Max(0, products[id].UnitsPerBox);
            CartCost = 0;
            if (Board.shoppingListParent)
                foreach (Transform child in Board.shoppingListParent.transform)
                {
                    var item = child.GetComponent<InteractableData>();
                    if (item && Valid(products, item.thisSkillIndex))
                    {
                        var p = products[item.thisSkillIndex];
                        p.CartBoxes++;
                        CartCost += p.BoxPrice;
                    }
                }
            if (Board.shoppingListParent && Board.shoppingListParent.transform.childCount > 0)
                CartCost = Math.Round(SharedBoard.NativeCart(Board).Sum(line => (double)line.Price), 2, MidpointRounding.AwayFromZero);
            foreach (var p in products)
                if (p != null && p.Stock > 0) p.Assortment = true;
            Rows = Planner.Calculate(products.Where(p => p != null), Settings, Funds, CartCost);
            refreshedWorld = world; refreshAfter = Time.unscaledTime + .5f;
            return true;
        }

        private bool RefreshRemote()
        {
            if (!GameData.Instance || !ProductListing.Instance || !SharedBoard.Instance || !SharedBoard.Instance.TrySnapshot(out var snapshot)) return false;
            Board = GameData.Instance.GetComponent<ManagerBlackboard>();
            if (!Board || !Board.tabsOBJ) return false;
            store = "Invitado-" + snapshot.Session; StoreName = snapshot.StoreName; Day = snapshot.Day;
            Funds = snapshot.Funds; CartCost = snapshot.CartCost; Settings = snapshot.Settings; remoteHistoryWarning = snapshot.HistoryWarning ?? "";
            Rows = Planner.Calculate(snapshot.Products, Settings, Funds, CartCost);
            return true;
        }

        private static bool Valid(ProductStock[] products, int id) => id >= 0 && id < products.Length && products[id] != null;
        private static void AddContainers(GameObject root, ProductStock[] products, bool storage)
        {
            if (!root) return;
            foreach (Transform child in root.transform)
            {
                var container = child.GetComponent<Data_Container>();
                if (!container || container.productInfoArray == null) continue;
                var pairs = container.productInfoArray;
                for (int i = 0; i + 1 < pairs.Length; i += 2)
                {
                    int id = pairs[i];
                    if (!Valid(products, id)) continue;
                    products[id].Assortment = true; // An empty but labelled slot still belongs to this store's assortment.
                    if (storage) products[id].Storage += Math.Max(0, pairs[i + 1]);
                    else
                    {
                        products[id].Shelf += Math.Max(0, pairs[i + 1]);
                        products[id].ShelfCapacity += Math.Max(0, NPC_Manager.Instance.GetMaxProductsPerRow(child.GetSiblingIndex(), id));
                    }
                }
            }
        }
        private static void AddVehicle(int[] pairs, ProductStock[] products)
        {
            if (pairs == null) return;
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                if (Valid(products, pairs[i])) products[pairs[i]].InVehicles += Math.Max(0, pairs[i + 1]);
        }

        private void LoadSettings(string filename)
        {
            store = filename;
            string directory = Path.Combine(Paths.ConfigPath, "InventarioCompras");
            Directory.CreateDirectory(directory);
            settingsFile = Path.Combine(directory, Path.GetFileNameWithoutExtension(filename) + ".json");
            Settings next = new Settings();
            if (File.Exists(settingsFile))
            {
                try { next = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(settingsFile)) ?? next; next.Validate(); }
                catch (Exception ex) { Plugin.Log.LogWarning("Ajustes no válidos; se usan valores por defecto: " + ex.Message); next = new Settings(); }
            }
            Settings = next;
        }

        public void SaveSettings(Settings next)
        {
            if (IsGuest) { next.Validate(); SharedBoard.Instance.SaveRemoteSettings(next); return; }
            if (Busy) throw new InvalidOperationException("Espera a que termine de añadirse la propuesta.");
            if (SharedBoard.Instance && next.SharedEditRevision != SharedBoard.Instance.SettingsRevision)
                throw new InvalidOperationException("Los ajustes han cambiado en el otro PC. Vuelve a abrirlos antes de guardar.");
            if (settingsFile == null) throw new InvalidOperationException("Abre una partida como anfitrión.");
            next.Validate();
            string json = JsonConvert.SerializeObject(next, Formatting.Indented);
            string temp = settingsFile + ".tmp";
            File.WriteAllText(temp, json);
            if (File.Exists(settingsFile)) File.Replace(temp, settingsFile, settingsFile + ".bak");
            else File.Move(temp, settingsFile);
            Settings = next;
            if (SharedBoard.Instance) SharedBoard.Instance.SettingsChanged();
            Refresh();
        }

        public Settings CopySettings()
        {
            var copy = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(Settings));
            copy.SharedEditRevision = SharedBoard.Instance ? SharedBoard.Instance.SettingsRevision : 0;
            return copy;
        }

        public IEnumerator AddSuggestion(Action<string> complete) => orderOperation.Run(
            done => AddSuggestionCore(done),
            message => { Refresh(); complete(message); },
            error => Plugin.Log.LogError("No se pudo añadir la propuesta al pedido: " + error));

        private IEnumerator AddSuggestionCore(Action<string> complete)
        {
            if (IsGuest)
            {
                yield return SharedBoard.Instance.AddRemoteSuggestion(complete);
                yield break;
            }
            int added = 0;
                if (!Refresh(true)) { complete("Abre una partida como anfitrión."); yield break; }
                var board = Board;
                string activeStore = store;
                // Snapshot on the main thread. Repeated clicks recalculate the cart before planning.
                var requested = Rows.Where(r => r.Boxes > 0).Select(r => new { r.Product.Id, r.Boxes, r.Product.BoxPrice }).ToList();
                foreach (var row in requested)
                    for (int i = 0; i < row.Boxes; i++)
                    {
                        if (!NetworkServer.active || !board || board != Board || activeStore != store) { complete("Se interrumpió el pedido al cambiar de partida."); yield break; }
                        SharedBoard.InternalCartDepth++;
                        try { board.AddShoppingListProduct(row.Id, (float)row.BoxPrice); }
                        finally { SharedBoard.InternalCartDepth--; }
                        added++;
                        if (added % 10 == 0) yield return null;
                    }
                yield return new WaitForEndOfFrame();
                if (board && board == Board)
                {
                    // The tablet refreshes its list when opened again; keep vanilla purchase handling intact.
                    Refresh();
                }
                complete(added > 0 ? added + " cajas añadidas. Revisa y compra desde Productos." : "No hay cajas pendientes de añadir según tus reglas.");
        }
    }
}

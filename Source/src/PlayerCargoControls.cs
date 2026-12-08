using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker;
using Mirror;
using Rewired;
using StarterAssets;
using UnityEngine;

namespace InventarioCompras
{
    public sealed partial class PlayerCargo
    {
        private readonly Queue<uint> pickupQueue = new Queue<uint>();
        private KeyCode selectorKey;
        internal static KeyCode ActiveSelectorKey => Instance ? Instance.selectorKey : KeyCode.None;
        private float nextKeyAudit, nextAutoAdvance, nextPickupAttempt;
        private bool readingOwnInput;
        private int wheelSteps, fifoSteps;
        private int consumedFrame = -1;
        private int previousEquipment = -1, previousProduct = -1, previousUnits = -1;
        private bool autoAdvance;
        private static readonly KeyCode[] NearbyKeys = { KeyCode.Q, KeyCode.R, KeyCode.Z, KeyCode.X, KeyCode.C, KeyCode.T, KeyCode.V, KeyCode.G, KeyCode.B };

        private static bool WorldReady => FirstPersonController.Instance && FirstPersonController.Instance.allowPlayerInput &&
            !FsmVariables.GlobalVariables.GetFsmBool("InChat").Value && !FsmVariables.GlobalVariables.GetFsmBool("InOptions").Value;

        private void ResetControls()
        {
            pickupQueue.Clear(); autoAdvance = false; wheelSteps = fifoSteps = 0;
            previousEquipment = previousProduct = previousUnits = -1; nextKeyAudit = 0;
        }

        private void AuditKey()
        {
            if (!ReInput.isReady || Time.unscaledTime < nextKeyAudit) return;
            nextKeyAudit = Time.unscaledTime + 1;
            var used = new HashSet<KeyCode>();
            // Disabled maps count too: entering builder or another mode must not create a conflict.
            foreach (var player in ReInput.players.AllPlayers.Concat(new[] { ReInput.players.SystemPlayer }).Distinct())
                foreach (var map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard))
                    foreach (var binding in map.ElementMaps) used.Add(binding.keyCode);
            var requested = Plugin.CargoSelectorKey.Value;
            var selected = requested != KeyCode.None && !used.Contains(requested) && NearbyKeys.Contains(requested)
                ? requested : NearbyKeys.FirstOrDefault(k => !used.Contains(k));
            if (selected == selectorKey) return;
            selectorKey = selected;
            Plugin.Log.LogInfo("Selector de cajas: " + (selectorKey == KeyCode.None ? "rueda; no hay tecla cercana libre" : selectorKey + " (sin asignacion en los mapas del juego)"));
        }

        private void UpdateControls()
        {
            var player = LocalPlayer;
            if (!Plugin.PlayerCarryEnabled.Value || !player || !GameData.Instance || !ReInput.isReady)
            { return; }
            AuditKey();
            if (!WorldReady || saveFrozen || !hostSupported || !clientReady || (player.equippedItem != 0 && player.equippedItem != 1))
            { pickupQueue.Clear(); wheelSteps = fifoSteps = 0; RememberHand(player); return; }

            bool primary;
            readingOwnInput = true;
            try { primary = ReInput.players.GetPlayer(0).GetButtonDown("Main Action"); }
            finally { readingOwnInput = false; }

            if (selectorKey != KeyCode.None && Input.GetKeyDown(selectorKey)) fifoSteps = Math.Min(6,fifoSteps+1);

            if (primary)
            {
                var target = AimBox(player);
                if (target)
                {
                    consumedFrame = Time.frameCount;
                    if (products.Length >= 5 && player.equippedItem == 1) notice = "Carga llena: 6/6. Descarga alguna caja.";
                    else if (!pickupQueue.Contains(target.netId) && (pending == null || pending.Request.BoxNetId != target.netId) && pickupQueue.Count < 6) pickupQueue.Enqueue(target.netId);
                }
            }

            if ((products.Length > 0 || player.equippedItem == 1) && Mathf.Abs(Input.mouseScrollDelta.y) > .01f)
            {
                int steps = Mathf.RoundToInt(Input.mouseScrollDelta.y);
                if (steps == 0) steps = Input.mouseScrollDelta.y > 0 ? 1 : -1;
                wheelSteps = Math.Max(-12,Math.Min(12,wheelSteps+steps)); consumedFrame = Time.frameCount;
            }
            if (BlockLocalInput) return;
            if (wheelSteps != 0)
            {
                int target = CargoSelection.WheelSlot(activeSlot,wheelSteps); wheelSteps = 0; autoAdvance = false;
                if (target != activeSlot) RequestAction(6,player,target);
                return;
            }
            if (fifoSteps > 0)
            {
                fifoSteps--; autoAdvance = false;
                if (products.Length > 0) RequestAction(2,player,0);
                return;
            }
            if (pickupQueue.Count > 0)
            {
                if (Time.unscaledTime < nextPickupAttempt) return;
                uint target = pickupQueue.Dequeue();
                if (NetworkClient.spawned.ContainsKey(target)) RequestAction(5,player,target:target);
                return;
            }

            // Native placement/drop finishes first. Its commands reach the server before our swap.
            if ((previousEquipment == 1 && player.equippedItem == 0) ||
                (previousEquipment == 1 && previousUnits > 0 && player.equippedItem == 1 && player.extraParameter2 == 0))
                autoAdvance = true;
            RememberHand(player);
            if (!autoAdvance || Time.unscaledTime < nextAutoAdvance) return;
            int next = CargoSelection.Next(products, quantities, previousProduct, player.equippedItem == 0);
            if (next < 0) { autoAdvance = false; return; }
            bool holdingAction;
            readingOwnInput = true;
            try { holdingAction = ReInput.players.GetPlayer(0).GetButton("Main Action"); }
            finally { readingOwnInput = false; }
            if (player.equippedItem == 1 && products[next] != previousProduct && holdingAction)
            { notice = "Caja agotada · suelta el botón para pasar al siguiente producto."; return; }
            RequestAction(2, player, next);
        }

        private void RememberHand(PlayerNetwork player)
        {
            if (!player) return;
            previousEquipment = player.equippedItem;
            if (player.equippedItem == 1) { previousProduct = player.extraParameter1; previousUnits = player.extraParameter2; }
            else previousUnits = -1;
        }

        private static NetworkIdentity AimBox(PlayerNetwork player)
        {
            var camera = Camera.main;
            if (!camera || !Physics.Raycast(camera.transform.position, camera.transform.forward, out var hit, 4f, player.lMask | player.interactableMask)) return null;
            var box = hit.collider.GetComponentInParent<BoxData>();
            if (!box || !ValidBox(box.productID, box.numberOfProducts)) return null;
            var board = GameData.Instance.GetComponent<ManagerBlackboard>();
            return board && box.transform.parent == board.boxParent ? box.GetComponent<NetworkIdentity>() : null;
        }

        private static bool TryCollect(Peer peer, CargoRequest request, CargoBox hand, out CargoBox next, out string message)
        {
            next = null;
            message = "La caja ya no está disponible o está demasiado lejos.";
            if (!NetworkServer.spawned.TryGetValue(request.BoxNetId, out var identity) || !identity || identity.netId == 0) return false;
            var box = identity.GetComponent<BoxData>();
            var board = GameData.Instance.GetComponent<ManagerBlackboard>();
            var permissions = peer.Player.GetComponent<PlayerPermissions>();
            if (!WorldBoxOwnership.Available(box) || !board || box.transform.parent != board.boxParent || !ValidBox(box.productID, box.numberOfProducts) ||
                Vector3.Distance(peer.Player.transform.position, box.transform.position) > 5.5f || (permissions && !permissions.RequestRP())) return false;
            var incoming = new CargoBox(box.productID, box.numberOfProducts, request.BoxNetId);
            if (!peer.Inventory.Collect(hand, incoming, request.Revision, () => WorldBoxOwnership.Consume(box)))
            { message = "Carga llena: seis cajas. Descarga alguna antes de recoger más."; return false; }
            next = incoming; message = "Caja recogida · " + (peer.Inventory.Count + 1) + "/6"; return true;
        }

        internal static bool SuppressAction(Rewired.Player player, string action)
        {
            var self = Instance;
            if (!self || player.id != 0 || self.readingOwnInput || !Plugin.PlayerCarryEnabled.Value) return false;
            bool hands = BlockLocalInput;
            if (action == "Escape Menu") return false;
            if (action == "Main Action") return hands || self.consumedFrame == Time.frameCount;
            if (action == "Secondary Action" || action == "Drop Item" || action == "Open Builder" || action == "Build") return hands;
            if (action == "Menu Next" || action == "Menu Previous") return self.hostSupported && self.clientReady && LocalPlayer && (self.products.Length > 0 || LocalPlayer.equippedItem == 1) && (LocalPlayer.equippedItem == 0 || LocalPlayer.equippedItem == 1) && WorldReady;
            return false;
        }

        internal static bool SelectorOpen => false;
        private static string ProductName(int id) => LocalizationManager.instance ? LocalizationManager.instance.GetLocalizationString("product" + id) : "Producto " + id;

        private GUIStyle cardName, cardQuantity, cardTitle;
        private void DrawProductIcon(Rect rect, int id)
        {
            if (!ProductListing.Instance || id < 0 || id >= ProductListing.Instance.productsData.Length) return;
            var sprite = ProductListing.Instance.productsData[id].productSprite;
            if (!sprite || !sprite.texture) return;
            try
            {
                var part = sprite.textureRect; var texture = sprite.texture;
                GUI.DrawTextureWithTexCoords(rect, texture, new Rect(part.x / texture.width, part.y / texture.height, part.width / texture.width, part.height / texture.height));
            }
            catch (UnityException) { } // A tightly packed sprite still has a readable product name.
        }
        private void OnGUI()
        {
            var player = LocalPlayer;
            if (!Plugin.PlayerCarryEnabled.Value || !player || !GameData.Instance || !FirstPersonController.Instance) return;
            if (cardName == null)
            {
                cardName = new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.MiddleCenter, fontSize = 11 };
                cardQuantity = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
                cardTitle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, fontStyle = FontStyle.Bold };
            }
            float scale = Mathf.Clamp(Screen.height / 900f, .85f, 1.8f);
            float screenWidth = Screen.width / scale, screenHeight = Screen.height / scale;
            var oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, Vector3.one * scale);
            try
            {
                float width = Mathf.Min(510, screenWidth - 28), left = screenWidth - width - 14, top = screenHeight - 180;
                GUI.Box(new Rect(left, top, width, 166), "Tus cajas · " + (products.Length + (player.equippedItem == 1 ? 1 : 0)) + "/6");
                for (int i = 0; i < 6; i++)
                {
                    int slot = Array.IndexOf(cargoSlots,i); bool active = i == activeSlot;
                    bool exists = active ? player.equippedItem == 1 : slot >= 0 && slot < products.Length;
                    int id = active ? player.extraParameter1 : exists ? products[slot] : -1;
                    int units = active ? player.extraParameter2 : exists ? quantities[slot] : -1;
                    float cardWidth = (width - 20) / 6;
                    var rect = new Rect(left + 10 + i * cardWidth, top + 24, cardWidth - 5, 88);
                    var old = GUI.backgroundColor; if (active) GUI.backgroundColor = new Color(.35f, .7f, .35f);
                    GUI.Box(rect, ""); GUI.backgroundColor = old;
                    GUI.Label(new Rect(rect.x, rect.y + 1, rect.width, 16), active ? exists ? "EN MANO" : "LIBRE ✓" : exists ? "CAJA " + (i + 1) : "HUECO " + (i + 1), cardTitle);
                    if (!exists) continue;
                    DrawProductIcon(new Rect(rect.x + rect.width / 2 - 16, rect.y + 18, 32, 32), id);
                    GUI.Label(new Rect(rect.x + 3, rect.y + 48, rect.width - 6, 23), ProductName(id), cardName);
                    GUI.Label(new Rect(rect.x, rect.y + 71, rect.width, 16), units == 0 ? "Vacía" : units + " u.", cardQuantity);
                }
                GUI.Label(new Rect(left + 12, top + 115, width - 24, 21), notice);
                string key = selectorKey == KeyCode.None ? "" : " · " + selectorKey + ": FIFO entre cajas";
                GUI.Label(new Rect(left + 12, top + 139, width - 24, 21), "Rueda: seis huecos, incluidos libres" + key);
            }
            finally { GUI.matrix = oldMatrix; }
        }

    }

    [HarmonyPatch]
    internal static class CargoRewiredInputPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "GetButton", "GetButtonDown", "GetButtonUp" })
                foreach (var type in new[] { typeof(string), typeof(int) })
                    yield return AccessTools.Method(typeof(Rewired.Player), name, new[] { type });
        }
        private static bool Prefix(Rewired.Player __instance, object __0, ref bool __result)
        {
            string name = __0 is string text ? text : ReInput.mapping.GetAction((int)__0)?.name;
            if (!PlayerCargo.SuppressAction(__instance, name)) return true;
            __result = false; return false;
        }
    }

    [HarmonyPatch]
    internal static class CargoPlacementInputPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "ContainerAddItem", "ContainerRemoveItem", "StorageAddBox" })
                yield return AccessTools.Method(typeof(InteractableContainer), name);
            foreach (string name in new[] { "AddItemToRow", "RemoveItemFromRow", "GetStorageBox", "BoxItemFromStorageTray" })
                yield return AccessTools.Method(typeof(Data_Container), name);
            yield return AccessTools.Method(typeof(MiniTransportRework), "GetStorageBox");
        }
        private static bool Prefix() => !PlayerCargo.BlockLocalInput && !PlayerCargo.SelectorOpen;
    }
}

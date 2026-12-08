using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace InventarioCompras
{
    [BepInPlugin("antonio.supermarkettogether.inventariocompras", "Inventario y compras", ModVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string ModVersion="0.9.1";
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> CarryEnabled;
        internal static ConfigEntry<int> CarryCapacity;
        internal static ConfigEntry<float> CarryRadius;
        internal static ConfigEntry<bool> PlayerCarryEnabled;
        internal static ConfigEntry<KeyCode> CargoSelectorKey;
        internal static ConfigEntry<bool> SmokeEnabled;
        internal static ConfigEntry<KeyCode> SmokeKey;
        private GameBridge bridge;
        private BlackboardPanel panel;
        private float nextUpdate;
        private float nextError;
        private Harmony patches;

        private void Awake()
        {
            Log = Logger;
            CarryEnabled = Config.Bind("Empleados", "TransporteMultiple", true, "Hasta tres cajas solo para empleados de almacenamiento. Los demas llevan una.");
            CarryCapacity = Config.Bind("Empleados", "MaximoCajas", 3, new ConfigDescription("Hasta tres cajas por empleado, incluida la activa. Los jugadores conservan seis.", new AcceptableValueRange<int>(1, 3)));
            CarryRadius = Config.Bind("Empleados", "RadioRecogida", 3.5f, new ConfigDescription("Distancia maxima para recoger cajas extra cercanas (metros).", new AcceptableValueRange<float>(1.5f, 8f)));
            PlayerCarryEnabled = Config.Bind("Jugadores", "TransporteMultiple", true, "Hasta cinco cajas guardadas y una en mano. Anfitrion e invitados necesitan esta version.");
            CargoSelectorKey = Config.Bind("Jugadores", "SelectorCarga", KeyCode.None, "None elige Q u otra tecla cercana libre para FIFO circular entre cajas. La rueda selecciona los seis huecos, incluidos los vacios.");
            SmokeEnabled = Config.Bind("Pausa", "Habilitada", true, "Pausa visual con porro, mechero y humo en el exterior, tambien detras. No altera ventas, velocidad ni inventarios.");
            SmokeKey = Config.Bind("Pausa", "Tecla", KeyCode.None, "None busca una letra libre, empezando por H, distinta del selector de cajas. El indicador de la puerta muestra la tecla elegida.");
            gameObject.AddComponent<PlayerCargo>();
            gameObject.AddComponent<SmokeBreak>();
            bridge = new GameBridge();
            gameObject.AddComponent<EmployeeCargoPersistence>();
            gameObject.AddComponent<SharedBoard>().Initialize(this, bridge);
            patches = new Harmony("antonio.supermarkettogether.inventariocompras");
            patches.PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo("Inventario y compras "+ModVersion+": reposicion de invitados con actualizacion automatica y aviso de versiones incompatibles.");
        }

        private void Update()
        {
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 2f;
            try
            {
                if (!bridge.Refresh())
                {
                    if (panel != null && panel.Alive && GameData.Instance) { panel.Refresh(); return; }
                    panel?.Dispose(); panel = null; return;
                }
                if (panel == null || !panel.Alive)
                    panel = new BlackboardPanel(this, bridge);
                panel.Refresh();
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= nextError)
                {
                    nextError = Time.unscaledTime + 30;
                    Logger.LogError("No se pudo actualizar Inventario y compras: " + ex);
                }
            }
        }

        private void OnGUI()
        {
            var shared=SharedBoard.Instance;
            if(!shared || !shared.VersionMismatch || bridge==null || !bridge.IsGuest || !GameData.Instance) return;
            var board=GameData.Instance.GetComponent<ManagerBlackboard>();
            if(!board || !board.tabsOBJ || !board.tabsOBJ.activeInHierarchy) return;
            GUI.Box(new Rect(Screen.width*.15f,Screen.height*.17f,Screen.width*.7f,46),shared.VersionHint);
        }

        private void OnDestroy()
        {
            try { if (!EmployeeCargoPersistence.Quitting && GameData.Instance && !GameData.Instance.savedAndQuitted) EmployeeCargo.FlushAll(true); }
            catch (Exception ex) { Logger.LogError("No se pudo devolver carga al cerrar el mod: " + ex); }
            panel?.Dispose(); patches?.UnpatchSelf();
        }
    }
}

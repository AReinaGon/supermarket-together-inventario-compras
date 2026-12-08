using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace InventarioCompras
{
    [BepInPlugin("antonio.supermarkettogether.inventariocompras", "Inventario y compras", "0.8.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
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
            CargoSelectorKey = Config.Bind("Jugadores", "SelectorCarga", KeyCode.None, "None elige una tecla libre cerca de WASD. Pulsar cambia de caja; mantener abre el selector. Una tecla ya asignada en el juego no se usa.");
            SmokeEnabled = Config.Bind("Pausa", "Habilitada", true, "Pausa visual con porro, mechero y humo en la puerta. No altera ventas, velocidad ni inventarios.");
            SmokeKey = Config.Bind("Pausa", "Tecla", KeyCode.None, "None busca una letra libre, empezando por H, distinta del selector de cajas. El indicador de la puerta muestra la tecla elegida.");
            gameObject.AddComponent<PlayerCargo>();
            gameObject.AddComponent<SmokeBreak>();
            bridge = new GameBridge();
            gameObject.AddComponent<EmployeeCargoPersistence>();
            gameObject.AddComponent<SharedBoard>().Initialize(this, bridge);
            patches = new Harmony("antonio.supermarkettogether.inventariocompras");
            patches.PatchAll(typeof(Plugin).Assembly);
            Logger.LogInfo("Inventario y compras 0.8.1: aviso de pausa junto a la puerta incluso bajo el tejadillo y mensajes al pulsar la tecla.");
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

        private void OnDestroy()
        {
            try { if (!EmployeeCargoPersistence.Quitting && GameData.Instance && !GameData.Instance.savedAndQuitted) EmployeeCargo.FlushAll(true); }
            catch (Exception ex) { Logger.LogError("No se pudo devolver carga al cerrar el mod: " + ex); }
            panel?.Dispose(); patches?.UnpatchSelf();
        }
    }
}

using HarmonyLib;
using Mirror;

namespace InventarioCompras
{
    [HarmonyPatch(typeof(NPC_Manager), "AssignEmployeesPriorities")]
    internal static class EmployeeCargoJobChangePatch
    {
        private static void Prefix(NPC_Manager __instance)
        {
            if (!NetworkServer.active || __instance.employeesArray == null || __instance.priorityArray == null) return;
            for (int i = 0; i < __instance.employeesArray.Length && i < __instance.priorityArray.Length; i++)
            {
                var employee = __instance.employeesArray[i] ? __instance.employeesArray[i].GetComponent<NPC_Info>() : null;
                if (employee && employee.taskPriority != __instance.priorityArray[i])
                    EmployeeCargo.Track(employee)?.ReleaseAll("cambio de trabajo", true);
            }
        }
    }
    [HarmonyPatch(typeof(NPC_Info), "StartWaitState")]
    internal static class EmployeeCargoRestPatch
    {
        private static void Prefix(NPC_Info __instance, int targetState)
        {
            // Target zero means finishing/returning to idle. Targets 4/19/etc. are
            // ordinary product-placement/merge delays and retain their active cargo.
            if (NetworkServer.active && __instance.isEmployee && targetState == 0)
                EmployeeCargo.Track(__instance)?.ReleaseAll("antes de la espera de descanso", false);
        }
    }
}

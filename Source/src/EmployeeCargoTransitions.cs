using HarmonyLib;
using Mirror;

namespace InventarioCompras
{
    [HarmonyPatch(typeof(NPC_Manager), "AssignEmployeesPriorities")]
    internal static class EmployeeCargoJobChangePatch
    {
        private static bool Prefix(NPC_Manager __instance)
        {
            if (NetworkServer.active && EmployeeCargo.SaveDepth > 0) return false;
            if (!NetworkServer.active || __instance.employeesArray == null || __instance.priorityArray == null) return true;
            for (int i = 0; i < __instance.employeesArray.Length && i < __instance.priorityArray.Length; i++)
            {
                var employee = __instance.employeesArray[i] ? __instance.employeesArray[i].GetComponent<NPC_Info>() : null;
                if (employee && employee.taskPriority != __instance.priorityArray[i])
                    EmployeeCargo.Track(employee)?.ReleaseAll("cambio de trabajo", true);
            }
            return true;
        }
    }
    [HarmonyPatch(typeof(NPC_Info), "StartWaitState")]
    internal static class EmployeeCargoRestPatch
    {
        private static void Prefix(NPC_Info __instance, int targetState)
        {
            // Target zero means finishing/returning to idle. Targets 4/19/etc. are
            // ordinary product-placement/merge delays and retain their active cargo.
            if (NetworkServer.active && EmployeeCargo.SaveDepth == 0 && __instance.isEmployee && targetState == 0)
                EmployeeCargo.Track(__instance)?.ReleaseAll("antes de la espera de descanso", false);
        }
    }
    [HarmonyPatch(typeof(NPC_Manager), "UserCode_CmdDismissEmployeeData__Int32")]
    internal static class EmployeeCargoDismissPatch
    {
        private static bool Prefix(NPC_Manager __instance, int employeeIndex)
        {
            if (NetworkServer.active && (EmployeeCargo.SaveDepth > 0 || EmployeeCargoPersistence.Restoring)) return false;
            if (!NetworkServer.active || employeeIndex < 0 || employeeIndex >= __instance.employeesArray.Length) return true;
            var employee = __instance.employeesArray[employeeIndex] ? __instance.employeesArray[employeeIndex].GetComponent<NPC_Info>() : null;
            if (employee) EmployeeCargo.Track(employee)?.ReleaseAll("antes del despido", true);
            return true;
        }
    }
}

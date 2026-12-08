using System;
using System.Collections.Generic;

namespace InventarioCompras
{
    public enum SmokeBreakReason : byte { Ready, Disabled, Busy, Hands, Door, Vehicle, Cooldown }
    public enum SmokeSequenceResult { Reject, Replay, New }
    public sealed class SmokeBreakSequence
    {
        private readonly string session;
        public int Last { get; private set; }
        public SmokeBreakSequence(string worldSession) { session = worldSession; }
        public SmokeSequenceResult Accept(string worldSession, int sequence)
        {
            if (worldSession != session || sequence <= 0) return SmokeSequenceResult.Reject;
            if (sequence <= Last) return SmokeSequenceResult.Replay;
            Last = sequence; return SmokeSequenceResult.New;
        }
    }
    public struct SmokeBreakPose
    {
        public bool Flame, Lit, Complete;
        public float Mouth, Exhale;
    }
    public static class SmokeBreakRules
    {
        public const double Duration = 12;
        public const double Cooldown = 16;
        public const float DoorRadius = 5;
        public static bool HintVisible(bool nearDoor, double now, double noticeUntil) => nearDoor || now < noticeUntil;
        public static int SelectKey(int requested, int[] candidates, ISet<int> reserved)
        {
            if (requested != 0 && Array.IndexOf(candidates,requested) >= 0 && !reserved.Contains(requested)) return requested;
            foreach (int candidate in candidates) if (!reserved.Contains(candidate)) return candidate;
            return 0;
        }
        public static SmokeBreakReason Check(bool enabled, bool busy, bool handsFree, bool nearDoor, bool vehicle, double now, double nextAllowed)
        {
            if (!enabled) return SmokeBreakReason.Disabled;
            if (busy) return SmokeBreakReason.Busy;
            if (!handsFree) return SmokeBreakReason.Hands;
            if (vehicle) return SmokeBreakReason.Vehicle;
            if (!nearDoor) return SmokeBreakReason.Door;
            return now < nextAllowed ? SmokeBreakReason.Cooldown : SmokeBreakReason.Ready;
        }
        public static bool NearDoor(double x, double y, double z, double doorX, double doorY, double doorZ) =>
            Finite(x) && Finite(y) && Finite(z) && Finite(doorX) && Finite(doorY) && Finite(doorZ) &&
            Math.Abs(y - doorY) < 2.5 && (x - doorX) * (x - doorX) + (z - doorZ) * (z - doorZ) <= DoorRadius * DoorRadius;
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static float Pulse(double t, double begin, double end)
        {
            if (t <= begin || t >= end) return 0;
            return (float)Math.Min(1, Math.Min((t - begin) / .25, (end - t) / .35));
        }
        public static SmokeBreakPose Pose(double elapsed)
        {
            if (!Finite(elapsed) || elapsed >= Duration) return new SmokeBreakPose { Complete = true };
            elapsed = Math.Max(0, elapsed);
            return new SmokeBreakPose { Flame = elapsed >= .7 && elapsed < 2.4, Lit = elapsed >= 2.1,
                Mouth = Math.Max(Pulse(elapsed, 2.7, 4), Math.Max(Pulse(elapsed, 5.7, 7), Pulse(elapsed, 8.7, 10))),
                Exhale = Math.Max(Pulse(elapsed, 4, 5.2), Math.Max(Pulse(elapsed, 7, 8.2), Pulse(elapsed, 10, 11.4))) };
        }
        public static string Explain(SmokeBreakReason reason) => reason == SmokeBreakReason.Hands ? "Deja la caja o herramienta: necesitas las manos libres." :
            reason == SmokeBreakReason.Door ? "Sal a la puerta del supermercado para hacer la pausa." :
            reason == SmokeBreakReason.Vehicle ? "Baja del vehículo antes de hacer la pausa." :
            reason == SmokeBreakReason.Cooldown ? "Un momento: acaba de terminar la pausa." :
            reason == SmokeBreakReason.Busy ? "Espera a que termine la operación o el guardado." :
            reason == SmokeBreakReason.Disabled ? "La pausa está desactivada en el anfitrión." : "Pausa en la puerta";
    }
}

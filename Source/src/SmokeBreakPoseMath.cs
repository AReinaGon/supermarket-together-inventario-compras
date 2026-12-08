using System;

namespace InventarioCompras
{
    public static class SmokeBreakPoseMath
    {
        public static bool Elbow(double upper,double lower,double requested,out double distance,out double along,out double height)
        {
            distance=along=height=0;
            if(!Settings.Finite(upper) || !Settings.Finite(lower) || !Settings.Finite(requested) || upper<.005 || lower<.005 || requested<0) return false;
            distance=Math.Max(Math.Abs(upper-lower)+.0001,Math.Min(upper+lower-.0001,requested));
            along=(upper*upper-lower*lower+distance*distance)/(2*distance);
            height=Math.Sqrt(Math.Max(0,upper*upper-along*along)); return true;
        }
    }
}

using System;

namespace BlightBlossom.Data
{
    /// <summary>Severity thresholds for Light / Heavy / Dying, from the config (Disease section).</summary>
    public static class SeverityBands
    {
        public static float ShowAt = 0.25f, HeavyAt = 0.5f, DyingAt = 0.85f;

        public static void Set(DiseaseSettings d)
        {
            if (d == null) return;
            ShowAt = Math.Clamp(d.SymptomsShowAt, 0f, 1f);
            HeavyAt = Math.Clamp(Math.Max(ShowAt, d.HeavyAt), 0f, 1f);
            DyingAt = Math.Clamp(Math.Max(HeavyAt, d.DyingAt), 0f, 1f);
        }

        /// <summary>0 = nothing visible, 1 = light, 2 = heavy, 3 = dying.</summary>
        public static int Stage(float severity)
        {
            if (severity >= DyingAt) return 3;
            if (severity >= HeavyAt) return 2;
            if (severity >= ShowAt) return 1;
            return 0;
        }

        public static string Word(float severity)
        {
            switch (Stage(severity))
            {
                case 3: return "dying";
                case 2: return "heavy";
                case 1: return "light";
                default: return "trace";
            }
        }
    }
}

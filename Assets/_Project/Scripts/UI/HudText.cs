using System.Collections.Generic;

namespace RiskOfMagic.UI
{
    /// <summary>
    /// Cached strings for numbers shown every frame by the HUD (cooldowns, stacks): no per-frame allocations.
    /// </summary>
    public static class HudText
    {
        private static readonly string[] integers = new string[1000];
        private static readonly string[] tenths = new string[10];
        private static readonly Dictionary<System.Enum, string> enumNames = new();

        /// <summary>"0".."999" cached; larger values are formatted (rare).</summary>
        public static string Int(int value)
        {
            if (value < 0 || value >= integers.Length)
                return value.ToString();
            return integers[value] ??= value.ToString();
        }

        /// <summary>"0.0".."0.9" for values below 1 (cached).</summary>
        public static string Tenths(float value)
        {
            int index = UnityEngine.Mathf.Clamp(UnityEngine.Mathf.CeilToInt(value * 10f), 0, 9);
            return tenths[index] ??= (index / 10f).ToString("0.0");
        }

        /// <summary>Enum names cached (Enum.ToString allocates).</summary>
        public static string Name(System.Enum value)
        {
            if (!enumNames.TryGetValue(value, out var name))
                enumNames[value] = name = value.ToString();
            return name;
        }
    }
}

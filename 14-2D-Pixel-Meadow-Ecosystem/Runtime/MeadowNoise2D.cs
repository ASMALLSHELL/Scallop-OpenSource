using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Deterministic spatial integer hash and multi-scale noise utilities shared across terrain
    /// fertility mapping, zero-save micro-grass distribution, and clustered wildflower patches.
    /// </summary>
    public static class MeadowNoise2D
    {
        public static uint Hash(int seed, int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u
                       ^ (uint)x * 0x85EBCA77u
                       ^ (uint)y * 0xC2B2AE3Du
                       ^ (uint)salt * 0x27D4EB2Fu;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        public static float Unit(uint h) => (h & 0xFFFFFFu) / 16777216f;

        public static float Smooth(float t) => t * t * (3f - 2f * t);

        public static float Step01(float from, float to, float x) =>
            Smooth(Mathf.Clamp01((x - from) / Mathf.Max(1e-5f, to - from)));

        public static float ValueNoise(int seed, float x, float y, float scale, int salt)
        {
            float fx = x / Mathf.Max(1e-4f, scale);
            float fy = y / Mathf.Max(1e-4f, scale);
            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            float tx = Smooth(fx - x0);
            float ty = Smooth(fy - y0);

            float a = Unit(Hash(seed, x0, y0, salt));
            float b = Unit(Hash(seed, x0 + 1, y0, salt));
            float c = Unit(Hash(seed, x0, y0 + 1, salt));
            float d = Unit(Hash(seed, x0 + 1, y0 + 1, salt));
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        /// <summary>Broad fertility field (~12 tiles wide): &lt;0.3 worn patches, ~0.5 ordinary meadow, &gt;0.65 lush meadow.</summary>
        public static float Lushness(int seed, int x, int y, float regionScale = 12f) =>
            ValueNoise(seed, x, y, regionScale, 11);

        /// <summary>
        /// Dual-scale dry/warm grass weight (0..255 byte) written into _MeadowOccupancyMap.b
        /// so shader shifts sparse turf slightly warm yellow without flattening painted highlights.
        /// </summary>
        public static byte DryGrassWeight(int seed, int x, int y, float regionScale = 12f)
        {
            float cover = 0.68f * Lushness(seed, x, y, regionScale) + 0.32f * ValueNoise(seed, x, y, 3.75f, 53);
            return (byte)Mathf.RoundToInt(255f * (1f - Step01(0.21f, 0.43f, cover)));
        }
    }
}

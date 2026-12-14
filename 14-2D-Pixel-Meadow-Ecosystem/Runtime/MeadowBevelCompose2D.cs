using System;
using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Gen 1 Dual-Grid Bevel Compositor (inspired by orthogonal pixel perspective):
    /// adds a 1.14x lit north rim along grass lips, a 0.90x southern lip, and a crisp
    /// 2px dark earth drop bevel (.42 / .58) onto underlying dirt/sand without bleeding across 16px atlas slots.
    /// </summary>
    public static class MeadowBevelCompose2D
    {
        public const int TileSize = 16;
        public const int AtlasSize = 64;
        static readonly int[] PhysicalToMask = { 0, 2, 9, 4, 8, 12, 14, 5, 6, 11, 15, 13, 1, 10, 7, 3 };

        public static Color32[] ComposeAtlas(Color32[] source, Color32[] underlyingTile, bool applyBevel = true)
        {
            if (source == null || source.Length != AtlasSize * AtlasSize || underlyingTile == null || underlyingTile.Length != TileSize * TileSize)
                throw new ArgumentException("Expected a 64x64 grass/earth dual-grid atlas and a 16x16 solid earth tile.");

            var slots = new int[16];
            for (int slot = 0; slot < 16; slot++) slots[PhysicalToMask[slot]] = slot;

            int rSum = 0, gSum = 0, bSum = 0;
            foreach (var p in underlyingTile) { rSum += p.r; gSum += p.g; bSum += p.b; }
            var earth = new Color32((byte)(rSum / 256), (byte)(gSum / 256), (byte)(bSum / 256), 255);

            var result = new Color32[source.Length];
            for (int slot = 0; slot < 16; slot++)
            for (int y = 0; y < TileSize; y++)
            for (int x = 0; x < TileSize; x++)
            {
                int index = (slot / 4 * TileSize + y) * AtlasSize + slot % 4 * TileSize + x;
                int mask = PhysicalToMask[slot];
                bool grass = IsGrass(source[index]);
                Color32 color = grass ? source[index] : underlyingTile[y * TileSize + x];

                if (applyBevel)
                {
                    if (grass)
                    {
                        if (!GrassAt(source, slots, mask, x, y + 1)) color = Shade(color, 1.14f);
                        else if (!GrassAt(source, slots, mask, x, y - 1)) color = Shade(color, 0.90f);
                    }
                    else
                    {
                        int depth = 0;
                        for (int dist = 1; dist <= 4; dist++)
                        {
                            if (GrassAt(source, slots, mask, x, y + dist)) { depth = dist; break; }
                        }
                        if (depth == 1) color = Shade(earth, 0.42f);
                        else if (depth == 2) color = Shade(earth, 0.58f);
                        else if (depth == 3) color = Shade(color, 0.76f);
                        else if (depth == 4) color = Shade(color, 0.90f);
                        else if (GrassAt(source, slots, mask, x - 1, y) || GrassAt(source, slots, mask, x + 1, y))
                            color = Shade(color, 0.92f);
                    }
                }
                result[index] = color;
            }
            return result;
        }

        /// <summary>
        /// Generates a complete zero-asset 64x64 4x4 Dual-Grid Grass/Dirt pixel-art atlas texture
        /// with optional 2px north/south perspective relief baked cleanly.
        /// </summary>
        public static Texture2D GenerateProceduralDualAtlas(bool applyBevel = true)
        {
            var src = new Color32[AtlasSize * AtlasSize];
            var dirt = new Color32[TileSize * TileSize];
            var slots = new int[16];
            for (int slot = 0; slot < 16; slot++) slots[PhysicalToMask[slot]] = slot;

            var gDark = new Color32(82, 134, 72, 255);
            var gMid = new Color32(98, 152, 82, 255);
            var gHi = new Color32(114, 168, 92, 255);

            var dBase = new Color32(142, 114, 82, 255);
            var dDark = new Color32(126, 98, 70, 255);

            for (int y = 0; y < TileSize; y++)
            for (int x = 0; x < TileSize; x++)
            {
                uint h = MeadowNoise2D.Hash(73, x, y, 5);
                dirt[y * TileSize + x] = (h % 9 == 0) ? dDark : dBase;
            }

            // Dual-grid bit convention: SW=1, SE=2, NW=4, NE=8
            for (int slot = 0; slot < 16; slot++)
            {
                int mask = PhysicalToMask[slot];
                bool sw = (mask & 1) != 0, se = (mask & 2) != 0, nw = (mask & 4) != 0, ne = (mask & 8) != 0;
                for (int y = 0; y < TileSize; y++)
                for (int x = 0; x < TileSize; x++)
                {
                    float u = (x + 0.5f) / TileSize;
                    float v = (y + 0.5f) / TileSize;
                    float edgeNoise = (MeadowNoise2D.Unit(MeadowNoise2D.Hash(301, x, y, slot)) - 0.5f) * 0.14f;
                    float w00 = (1f - u) * (1f - v);
                    float w10 = u * (1f - v);
                    float w01 = (1f - u) * v;
                    float w11 = u * v;
                    float field = (sw ? w00 : 0f) + (se ? w10 : 0f) + (nw ? w01 : 0f) + (ne ? w11 : 0f) + edgeNoise;

                    Color32 c = new Color32(0, 0, 0, 0);
                    if (field >= 0.45f)
                    {
                        uint gh = MeadowNoise2D.Hash(519, x + slot * 13, y, 9);
                        c = (gh % 11 == 0) ? gHi : (gh % 7 == 0) ? gDark : gMid;
                    }
                    src[(slot / 4 * TileSize + y) * AtlasSize + slot % 4 * TileSize + x] = c;
                }
            }

            var composed = ComposeAtlas(src, dirt, applyBevel);
            var tex = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = applyBevel ? "DualGrassDirt_Bevel" : "DualGrassDirt_Flat"
            };
            tex.SetPixels32(composed);
            tex.Apply(false, false);
            return tex;
        }

        static bool IsGrass(Color32 color) => color.a == 255 && color.g > color.r && color.g > color.b;

        static bool GrassAt(Color32[] source, int[] slots, int mask, int x, int y)
        {
            if (y < 0) { mask = (mask & 3) | ((mask & 3) << 2); y += TileSize; }
            else if (y >= TileSize) { mask = (mask & 12) | ((mask & 12) >> 2); y -= TileSize; }
            if (x < 0) { mask = (mask & 5) | ((mask & 5) << 1); x += TileSize; }
            else if (x >= TileSize) { mask = (mask & 10) | ((mask & 10) >> 1); x -= TileSize; }
            int slot = slots[mask];
            return IsGrass(source[(slot / 4 * TileSize + y) * AtlasSize + slot % 4 * TileSize + x]);
        }

        static Color32 Shade(Color32 color, float factor) =>
            new Color32(
                (byte)Mathf.Clamp((int)(color.r * factor), 0, 255),
                (byte)Mathf.Clamp((int)(color.g * factor), 0, 255),
                (byte)Mathf.Clamp((int)(color.b * factor), 0, 255),
                color.a);
    }
}

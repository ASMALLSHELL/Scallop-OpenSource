using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    public enum MeadowPieceKind
    {
        Daisy, Buttercup, Cornflower, CloverFlower, Violet, TinyFlowers,
        FlowerBush, SmallTuft, MediumTuft, TallGrass, CloverLeaves, Sprout,
        Pebble, Twig, DryTuft, FallenLeaf, Poppy, Marigold, Starflower
    }

    /// <summary>
    /// 12x8 grid of 16x16 pixel-art sprites for rooted meadow grass tufts, 9 flower species,
    /// ground debris, butterflies, dragonflies, birds, and fireflies.
    /// Can either load a user sheet or procedurally synthesize a crisp zero-asset sheet at startup.
    /// </summary>
    public sealed class MeadowSpriteBank2D : IDisposable
    {
        public const int CellPx = 16;
        public const int Columns = 12;
        public const int Rows = 8;
        public const float PixelsPerUnit = 16f;

        static readonly MeadowPieceKind[] Species =
        {
            MeadowPieceKind.Daisy, MeadowPieceKind.Buttercup, MeadowPieceKind.Cornflower,
            MeadowPieceKind.CloverFlower, MeadowPieceKind.Violet, MeadowPieceKind.TinyFlowers,
            MeadowPieceKind.Poppy, MeadowPieceKind.Marigold, MeadowPieceKind.Starflower
        };

        public static int FlowerSpeciesCount => Species.Length;

        static readonly int[,] Layout =
        {
            { 0, 0, 3 }, { 0, 3, 3 }, { 0, 6, 3 }, { 0, 9, 3 }, { 1, 0, 3 }, { 1, 3, 3 },
            { 7, 0, 9 },
            { 2, 0, 6 }, { 2, 6, 6 }, { 3, 0, 5 }, { 3, 5, 3 }, { 3, 8, 3 },
            { 4, 0, 4 }, { 4, 4, 2 }, { 4, 6, 3 }, { 4, 9, 3 },
            { 1, 6, 3 }, { 1, 9, 3 }, { 6, 2, 3 }
        };

        Texture2D _sheet;
        bool _ownsSheet;
        readonly Dictionary<int, Sprite> _cache = new Dictionary<int, Sprite>();

        public Texture2D SheetTexture => _sheet;

        public MeadowSpriteBank2D(Texture2D customSheet = null)
        {
            if (customSheet != null)
            {
                _sheet = customSheet;
                _ownsSheet = false;
            }
            else
            {
                _sheet = BuildProceduralSheet();
                _ownsSheet = true;
            }
        }

        public static int Variants(MeadowPieceKind piece) => Layout[(int)piece, 2];
        public static MeadowPieceKind FlowerForSpecies(int species) => Species[Mathf.Clamp(species, 0, Species.Length - 1)];
        public static bool IsFlower(MeadowPieceKind piece) => piece == MeadowPieceKind.FlowerBush || Array.IndexOf(Species, piece) >= 0;

        public Sprite GetGround(MeadowPieceKind piece, int variant)
        {
            int i = (int)piece;
            int count = Layout[i, 2];
            int v = ((variant % count) + count) % count;
            return GetCell(Layout[i, 0], Layout[i, 1] + v, true);
        }

        public Sprite GetButterfly(int colour, bool open) => GetCell(5, Mathf.Clamp(colour, 0, 2) * 2 + (open ? 0 : 1), false);
        public Sprite GetBird(int frame) => GetCell(5, 6 + Mathf.Clamp(frame, 0, 2), false);
        public Sprite GetBirdShadow() => GetCell(5, 9, false);
        public Sprite GetDragonfly(bool wingsUp) => GetCell(5, wingsUp ? 10 : 11, false);
        public Sprite GetFirefly(bool bright) => GetCell(6, bright ? 0 : 1, false);

        Sprite GetCell(int row, int column, bool grounded)
        {
            if (_sheet == null || row < 0 || row >= Rows || column < 0 || column >= Columns) return null;
            int key = (row * Columns + column) * 2 + (grounded ? 1 : 0);
            if (_cache.TryGetValue(key, out var sp) && sp != null) return sp;
            var rect = new Rect(column * CellPx, _sheet.height - (row + 1) * CellPx, CellPx, CellPx);
            sp = Sprite.Create(_sheet, rect, grounded ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 0.5f),
                PixelsPerUnit, 0, SpriteMeshType.FullRect);
            sp.name = $"meadow_{row}_{column}" + (grounded ? "_ground" : "");
            sp.hideFlags = HideFlags.DontSave;
            _cache[key] = sp;
            return sp;
        }

        public void Dispose()
        {
            foreach (var sp in _cache.Values)
            {
                if (sp == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(sp); else UnityEngine.Object.DestroyImmediate(sp);
            }
            _cache.Clear();
            if (_ownsSheet && _sheet != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_sheet); else UnityEngine.Object.DestroyImmediate(_sheet);
            }
            _sheet = null;
        }

        /// <summary>Procedural 192x128 pixel-art sheet so any empty Unity project runs Gen 3/4 out-of-the-box.</summary>
        public static Texture2D BuildProceduralSheet()
        {
            int w = Columns * CellPx, h = Rows * CellPx;
            var px = new Color32[w * h];
            var gStem = new Color32(58, 108, 52, 255);
            var gBlade = new Color32(92, 162, 76, 255);
            var gTip = new Color32(124, 194, 96, 255);
            var gDry = new Color32(182, 152, 82, 255);
            var pebbleC = new Color32(138, 138, 134, 255);
            var barkC = new Color32(118, 86, 54, 255);

            void Put(int row, int col, int lx, int ly, Color32 c)
            {
                if (lx < 0 || lx >= CellPx || ly < 0 || ly >= CellPx) return;
                int yBottom = h - (row + 1) * CellPx + ly;
                px[yBottom * w + col * CellPx + lx] = c;
            }

            void DrawTuft(int row, int col, int heightPx, int blades, Color32 dark, Color32 light, int seed)
            {
                for (int b = 0; b < blades; b++)
                {
                    int bx = 3 + b * Mathf.Max(2, 9 / Mathf.Max(1, blades)) + (seed + b) % 2;
                    int lean = (b % 2 == 0 ? -1 : 1);
                    for (int py = 1; py <= heightPx; py++)
                    {
                        int xOff = py > heightPx / 2 ? lean : 0;
                        Color32 c = py == heightPx ? light : py <= 2 ? dark : gBlade;
                        Put(row, col, bx + xOff, py, c);
                        if (py <= heightPx - 1) Put(row, col, bx + xOff + 1, py, py <= 2 ? dark : gBlade);
                    }
                }
            }

            // Tufts: Small (row 2, 0..5), Medium (row 2, 6..11), Tall (row 3, 0..4), Clover (row 3, 5..7), Sprout (row 3, 8..10)
            for (int v = 0; v < 6; v++) DrawTuft(2, v, 4 + v % 2, 2 + v % 2, gStem, gTip, v);
            for (int v = 0; v < 6; v++) DrawTuft(2, 6 + v, 6 + v % 2, 3, gStem, gTip, v + 7);
            for (int v = 0; v < 5; v++) DrawTuft(3, v, 9 + v % 2, 4, gStem, gTip, v + 13);
            for (int v = 0; v < 3; v++)
            {
                DrawTuft(3, 5 + v, 3, 2, gStem, gBlade, v);
                Put(3, 5 + v, 6, 4, gTip); Put(3, 5 + v, 9, 4, gTip);
            }
            for (int v = 0; v < 3; v++) { DrawTuft(3, 8 + v, 3, 1, gStem, gTip, v); Put(3, 8 + v, 7, 4, gTip); }

            // Debris: Pebble (row 4, 0..3), Twig (4, 4..5), DryTuft (4, 6..8), Leaf (4, 9..11)
            for (int v = 0; v < 4; v++) { Put(4, v, 7, 2, pebbleC); Put(4, v, 8, 2, pebbleC); Put(4, v, 7 + v % 2, 3, pebbleC); }
            for (int v = 0; v < 2; v++) { Put(4, 4 + v, 6, 2, barkC); Put(4, 4 + v, 7, 2, barkC); Put(4, 4 + v, 8, 3, barkC); }
            for (int v = 0; v < 3; v++) DrawTuft(4, 6 + v, 5, 3, barkC, gDry, v);
            for (int v = 0; v < 3; v++) { Put(4, 9 + v, 7, 2, new Color32(204, 128, 56, 255)); Put(4, 9 + v, 8, 3, new Color32(218, 152, 64, 255)); }

            // 9 Flower species colors
            Color32[] petals =
            {
                new Color32(252, 252, 244, 255), // Daisy
                new Color32(255, 214, 54, 255),  // Buttercup
                new Color32(94, 158, 248, 255),  // Cornflower
                new Color32(236, 156, 212, 255), // CloverFlower
                new Color32(168, 118, 240, 255), // Violet
                new Color32(255, 240, 178, 255), // TinyFlowers
                new Color32(238, 76, 68, 255),   // Poppy
                new Color32(255, 156, 44, 255),  // Marigold
                new Color32(104, 232, 224, 255)  // Starflower
            };

            for (int s = 0; s < Species.Length; s++)
            {
                var piece = Species[s];
                int row = Layout[(int)piece, 0], col0 = Layout[(int)piece, 1], vars = Layout[(int)piece, 2];
                for (int v = 0; v < vars; v++)
                {
                    DrawTuft(row, col0 + v, 5 + v % 2, 2, gStem, gBlade, s + v);
                    Put(row, col0 + v, 6, 6, petals[s]); Put(row, col0 + v, 9, 5 + v % 2, petals[s]);
                    if (s == 0 || s == 8) Put(row, col0 + v, 6, 5, new Color32(250, 200, 64, 255));
                }
                // FlowerBush (row 7, col s)
                DrawTuft(7, s, 7, 4, gStem, gBlade, s + 20);
                Put(7, s, 5, 7, petals[s]); Put(7, s, 8, 8, petals[s]); Put(7, s, 10, 6, petals[s]); Put(7, s, 7, 5, petals[s]);
            }

            // Critters (row 5): Butterfly 3 colours x2, Bird x3, BirdShadow, Dragonfly x2; Firefly (row 6, 0..1)
            Color32[] bf = { new Color32(248, 248, 240, 255), new Color32(255, 216, 78, 255), new Color32(114, 196, 255, 255) };
            for (int c = 0; c < 3; c++)
            {
                Put(5, c * 2, 7, 8, bf[c]); Put(5, c * 2, 8, 8, bf[c]); Put(5, c * 2, 6, 9, bf[c]); Put(5, c * 2, 9, 9, bf[c]);
                Put(5, c * 2 + 1, 7, 8, bf[c]); Put(5, c * 2 + 1, 8, 8, bf[c]);
            }
            for (int f = 0; f < 3; f++)
            {
                Color32 bd = new Color32(82, 74, 70, 255);
                Put(5, 6 + f, 7, 8, bd); Put(5, 6 + f, 8, 8, bd);
                if (f != 2) { Put(5, 6 + f, 6, 9 - f, bd); Put(5, 6 + f, 9, 9 - f, bd); }
            }
            Put(5, 9, 7, 8, new Color32(12, 16, 24, 140)); Put(5, 9, 8, 8, new Color32(12, 16, 24, 140));
            for (int u = 0; u < 2; u++)
            {
                Put(5, 10 + u, 7, 8, new Color32(88, 220, 200, 255));
                Put(5, 10 + u, 8, 8, new Color32(88, 220, 200, 255));
                Put(5, 10 + u, 7, 9 - u, new Color32(220, 245, 255, 210));
            }
            Put(6, 0, 7, 8, new Color32(228, 255, 128, 255)); Put(6, 0, 8, 8, new Color32(255, 255, 196, 255));
            Put(6, 0, 7, 7, new Color32(190, 240, 96, 160));
            Put(6, 1, 7, 8, new Color32(160, 220, 88, 180));

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "MeadowLifeProceduralSheet"
            };
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}

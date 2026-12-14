using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Gen 3 + Gen 4 Chunked Meadow Detail System:
    /// scatters 3..5 rooted 16px grass tufts + warped-noise wildflower patches per tile with zero save overhead,
    /// refreshes strictly per 16x16 dirty chunk when stone floors or buildings occupy ground,
    /// and binds GroundFoliageWind2D root encoding for coherent meadow wind waves.
    /// </summary>
    public sealed class MeadowDetailSpawner2D : MonoBehaviour
    {
        public sealed class Patch
        {
            public int TileX, TileY;
            public Vector2 Position;
            public Sprite Sprite;
            public MeadowPieceKind Piece;
            public int Variant;
            public bool Flower;
            public bool Earth;
            public bool Visible;
            internal Color Tint;
            internal bool FlipX;
            internal bool RootedInTile;
            internal Vector3Int Cell;
            internal float HalfWidth, Height;
        }

        [Header("Rendering & Grid")]
        public Material FoliageMaterial;
        public Texture2D CustomSpriteSheet;
        public int SortingOrder = 10;
        public string SortingLayerName = "Default";
        public float CellUnitSize = 1f;
        [Tooltip("Center of cell (0,0) in local world units. Standard Unity Tilemaps use (0.5, 0.5).")]
        public Vector2 CellOriginOffset = new Vector2(0.5f, 0.5f);

        [Header("Density & Scale")]
        public float LushRegionScale = 12f;

        const float Spread = 0.34f;
        const int PrimaryPiecesPerTile = 3;
        const int RootedGrassSlot = 10;
        const int MaxPiecesPerTile = 7;
        const float MinSpacing = 0.30f;
        const int MapPageSize = 64;

        enum GrassLayout : byte { Unplaced, Edge, Open }

        IMeadowTerrainQuery _grid;
        MeadowSpriteBank2D _sprites;
        GroundFoliageWind2D _wind;
        Material _ownedMat;
        Material _activeMat;

        List<Patch>[] _byChunk = Array.Empty<List<Patch>>();
        MeadowGroundKind[] _builtGround;
        GrassLayout[] _grassLayout;
        Tilemap[] _maps = Array.Empty<Tilemap>();
        readonly Dictionary<Sprite, Tile> _tiles = new Dictionary<Sprite, Tile>();
        readonly List<int> _dirtyChunks = new List<int>();
        readonly List<Vector2> _flowerPick = new List<Vector2>();

        int _season = -1, _seed, _chunkCols = 1, _pageCols = 1, _sortingLayerId;
        long _cursor, _terrainRevision;
        Vector3 _dx, _dy;

        bool _ownGridHost;
        Grid _pixelGrid;

        public int VisibleCount { get; private set; }
        public int BuildCount { get; private set; }
        public int ChunkRebuildCount { get; private set; }
        public MeadowSpriteBank2D SpriteBank => _sprites;

        public void Initialize(IMeadowTerrainQuery grid, Material foliageMaterial = null, Texture2D customSheet = null)
        {
            if (foliageMaterial != null) FoliageMaterial = foliageMaterial;
            if (customSheet != null) CustomSpriteSheet = customSheet;
            if (_sprites == null) _sprites = new MeadowSpriteBank2D(CustomSpriteSheet);

            if (FoliageMaterial == null)
            {
                Shader sh = Shader.Find("Unity2DGems/2D/Meadow Terrain & Foliage");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (sh != null)
                    _ownedMat = FoliageMaterial = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, name = "MeadowFoliageAuto" };
            }
            _activeMat = FoliageMaterial;
            _dx = new Vector3(CellUnitSize, 0f, 0f);
            _dy = new Vector3(0f, CellUnitSize, 0f);
            _wind = new GroundFoliageWind2D(_activeMat, _dx, _dy);
            _sortingLayerId = SortingLayer.NameToID(SortingLayerName);
            _grid = grid;
            _season = -1;
            Sync();
        }

        void Update()
        {
            if (_grid != null) Sync();
        }

        public void Sync()
        {
            if (_grid == null) return;
            if (_sprites == null) _sprites = new MeadowSpriteBank2D(CustomSpriteSheet);

            bool rebuild = _season != _grid.Season || _seed != _grid.Seed || _byChunk.Length != _grid.ChunkCount;
            if (rebuild)
            {
                ClearMaps();
                _season = _grid.Season;
                _seed = _grid.Seed;
                _chunkCols = _grid.ChunkColumns;
                _pageCols = (_grid.Width + MapPageSize - 1) / MapPageSize;
                int pageRows = (_grid.Height + MapPageSize - 1) / MapPageSize;
                _maps = new Tilemap[_pageCols * pageRows];
                _byChunk = new List<Patch>[_grid.ChunkCount];
                for (int i = 0; i < _byChunk.Length; i++) _byChunk[i] = new List<Patch>();
                _builtGround = new MeadowGroundKind[_grid.Width * _grid.Height];
                _grassLayout = new GrassLayout[_grid.Width * _grid.Height];
                _cursor = 0;
                _terrainRevision = -1;
                BuildCount++;
            }

            _grid.ConsumeDirtyChunks(ref _cursor, _dirtyChunks);
            if (_dirtyChunks.Count == 0 && !rebuild) return;

            if (rebuild)
            {
                _dirtyChunks.Clear();
                for (int i = 0; i < _byChunk.Length; i++) _dirtyChunks.Add(i);
            }

            bool terrainChanged = _terrainRevision != _grid.TerrainRevision;
            foreach (int chunk in _dirtyChunks)
            {
                if (rebuild || (terrainChanged && ChunkGroundChanged(chunk)))
                {
                    BuildChunk(chunk);
                    ChunkRebuildCount++;
                }
                RefreshChunk(_byChunk[chunk]);
            }
            _terrainRevision = _grid.TerrainRevision;
        }

        public bool TryPickFlower(Rect gridView, System.Random random, out Vector2 position)
        {
            position = default;
            if (_grid == null || random == null || VisibleCount == 0) return false;
            _flowerPick.Clear();
            int size = SimpleMeadowGrid.ChunkSize;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(gridView.xMin) / size);
            int x1 = Mathf.Min(_chunkCols - 1, Mathf.FloorToInt(gridView.xMax) / size);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(gridView.yMin) / size);
            int y1 = Mathf.Min(_grid.ChunkRows - 1, Mathf.FloorToInt(gridView.yMax) / size);
            for (int cy = y0; cy <= y1; cy++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    foreach (var p in _byChunk[cy * _chunkCols + cx])
                    {
                        if (p.Flower && p.Visible && gridView.Contains(p.Position))
                            _flowerPick.Add(p.Position);
                    }
                }
            if (_flowerPick.Count == 0) return false;
            position = _flowerPick[random.Next(_flowerPick.Count)];
            return true;
        }

        void BuildChunk(int chunk)
        {
            var patches = _byChunk[chunk];
            foreach (var p in patches) SetPatchVisible(p, false);
            patches.Clear();

            _grid.GetChunkBounds(chunk, out int x0, out int y0, out int x1, out int y1);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int tile = y * _grid.Width + x;
                var kind = _grid.GetGround(x, y);
                _builtGround[tile] = kind;
                _grassLayout[tile] = GrassLayout.Unplaced;

                bool meadow = kind == MeadowGroundKind.Grass || kind == MeadowGroundKind.FlowerMeadow;
                bool earth = kind == MeadowGroundKind.Dirt || kind == MeadowGroundKind.Sand;
                if (!meadow && (!earth || _season == 3)) continue;

                int first = patches.Count;
                float lush = meadow ? MeadowNoise2D.Lushness(_seed, x, y, LushRegionScale) : 0f;
                float expected = ExpectedExtras(x, y, kind, lush);
                if (meadow)
                {
                    var rootPiece = _season == 3 ? MeadowPieceKind.DryTuft : expected >= 1f ? MeadowPieceKind.MediumTuft : MeadowPieceKind.SmallTuft;
                    int ox = (int)(MeadowNoise2D.Hash(_seed, x, y, 831) % 9) - 4;
                    int oy = (int)(MeadowNoise2D.Hash(_seed, x, y, 839) % 7) - 6;
                    AddPatch(patches, x, y, RootedGrassSlot, rootPiece, PickVariant(x, y, RootedGrassSlot, rootPiece),
                        false, new Vector2(x + CellOriginOffset.x + ox / 16f, y + CellOriginOffset.y + oy / 16f), true);
                }

                if (_season == 3) expected = Mathf.Min(1f, expected * 0.35f);
                int whole = (int)expected;
                int count = Mathf.Min(PrimaryPiecesPerTile,
                    whole + (MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 401)) < expected - whole ? 1 : 0));

                int firstExtra = patches.Count;
                for (int k = 0; k < count; k++)
                {
                    MeadowPieceKind piece;
                    int variant;
                    if (_season == 3) { piece = MeadowPieceKind.DryTuft; variant = PickVariant(x, y, k, piece); }
                    else piece = ChoosePiece(x, y, k, kind, lush, out variant);
                    TryPlaceExtra(patches, x, y, k, first, piece, variant, !meadow, null);
                }

                int end = patches.Count;
                float roots = meadow ? ExpectedRootedGrass(x, y, lush) : 0f;
                int rootCount = (int)roots;
                if (MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 811)) < roots - rootCount) rootCount++;
                rootCount = Mathf.Min(rootCount, MaxPiecesPerTile - (end - firstExtra));
                int companionLimit = MaxPiecesPerTile - Mathf.Max(0, rootCount - 1);

                for (int i = firstExtra; i < end && patches.Count - first < companionLimit; i++)
                {
                    var parent = patches[i];
                    int companions = parent.Piece == MeadowPieceKind.TallGrass ? 2 :
                        (parent.Piece == MeadowPieceKind.SmallTuft || parent.Piece == MeadowPieceKind.MediumTuft ? 1 : 0);
                    for (int n = 0; n < companions && patches.Count - first < companionLimit; n++)
                    {
                        int k = PrimaryPiecesPerTile + 2 * (i - firstExtra) + n;
                        var childPiece = parent.Piece == MeadowPieceKind.TallGrass ? MeadowPieceKind.MediumTuft : MeadowPieceKind.SmallTuft;
                        TryPlaceExtra(patches, x, y, k, first, childPiece, PickVariant(x, y, k, childPiece), !meadow, parent);
                    }
                }

                if (meadow)
                {
                    float mediumShare = Mathf.Lerp(0.2f, 0.85f, (roots - 3f) * 0.5f);
                    for (int n = 1; n < rootCount; n++)
                    {
                        int slot = RootedGrassSlot + n;
                        var piece = _season == 3 ? MeadowPieceKind.DryTuft :
                            MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 859 + 17 * n)) < mediumShare
                                ? MeadowPieceKind.MediumTuft
                                : MeadowPieceKind.SmallTuft;
                        AddPatch(patches, x, y, slot, piece, PickVariant(x, y, slot, piece), false,
                            new Vector2(x + CellOriginOffset.x, y + CellOriginOffset.y), true);
                    }
                }
            }
        }

        float ExpectedRootedGrass(int x, int y, float lush)
        {
            float patch = MeadowNoise2D.ValueNoise(_seed, x, y, 2.25f, 907);
            return 3f + 2f * MeadowNoise2D.Step01(0.30f, 0.75f, 0.68f * lush + 0.32f * patch);
        }

        float ExpectedExtras(int x, int y, MeadowGroundKind kind, float lush)
        {
            float clump = MeadowNoise2D.ValueNoise(_seed, x, y, 4f, 13);
            float uneven = 0.55f + 0.90f * clump;
            switch (kind)
            {
                case MeadowGroundKind.Grass:
                {
                    float lushW = MeadowNoise2D.Step01(0.58f, 0.78f, lush);
                    float bareW = 1f - MeadowNoise2D.Step01(0.22f, 0.40f, lush);
                    return Mathf.Lerp(0.28f, 2.6f, lushW) * Mathf.Lerp(1f, 0.15f, bareW) * uneven;
                }
                case MeadowGroundKind.FlowerMeadow:
                    return Mathf.Lerp(0.90f, 2.8f, MeadowNoise2D.Step01(0.50f, 0.75f, lush)) * uneven;
                case MeadowGroundKind.Dirt: return 0.03f + 0.08f * clump;
                case MeadowGroundKind.Sand: return 0.02f;
                default: return 0f;
            }
        }

        MeadowPieceKind ChoosePiece(int x, int y, int k, MeadowGroundKind kind, float lush, out int variant)
        {
            float pick = MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 409 + k * 17));
            float draw = MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 463 + k * 17));
            MeadowPieceKind piece;
            if (kind == MeadowGroundKind.Dirt || kind == MeadowGroundKind.Sand)
            {
                piece = pick < 0.55f ? MeadowPieceKind.Pebble : MeadowPieceKind.DryTuft;
            }
            else
            {
                bool flowerGround = kind == MeadowGroundKind.FlowerMeadow;
                bool isLush = lush > 0.60f, isWorn = lush < 0.35f;
                float seasonShare = _season == 0 ? 0.85f : _season == 1 ? 0.70f : _season == 2 ? 0.15f : 0f;
                if (flowerGround) seasonShare = Mathf.Min(1f, seasonShare + 0.10f);
                float flowerChance = (flowerGround || MeadowNoise2D.ValueNoise(_seed, x, y, 7f, 23) > 0.60f)
                    ? seasonShare
                    : (isLush ? 0.12f * seasonShare : 0f);

                if (pick < flowerChance)
                {
                    int gx = Mathf.FloorToInt((x + 3.5f * (MeadowNoise2D.ValueNoise(_seed, x, y, 7f, 31) - 0.5f)) / 6f);
                    int gy = Mathf.FloorToInt((y + 3.5f * (MeadowNoise2D.ValueNoise(_seed, x, y, 7f, 37) - 0.5f)) / 6f);
                    int species = (int)(MeadowNoise2D.Hash(_seed, gx, gy, 251) % (uint)MeadowSpriteBank2D.FlowerSpeciesCount);
                    float bush = MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 457 + k * 17));
                    if (bush < (isLush || flowerGround ? 0.35f : 0.10f)) { variant = species; return MeadowPieceKind.FlowerBush; }
                    piece = MeadowSpriteBank2D.FlowerForSpecies(species);
                }
                else
                {
                    float p = MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 419 + k * 17));
                    if (_season == 2 && p > 0.90f) piece = MeadowPieceKind.FallenLeaf;
                    else if (isLush)
                        piece = p < 0.35f ? MeadowPieceKind.TallGrass : p < 0.70f ? MeadowPieceKind.MediumTuft
                            : p < 0.85f ? MeadowPieceKind.SmallTuft : p < 0.95f ? MeadowPieceKind.CloverLeaves : MeadowPieceKind.Sprout;
                    else if (isWorn)
                        piece = p < 0.30f ? MeadowPieceKind.Pebble : p < 0.50f ? MeadowPieceKind.Sprout
                            : p < 0.75f ? MeadowPieceKind.DryTuft : MeadowPieceKind.SmallTuft;
                    else
                        piece = p < 0.50f ? MeadowPieceKind.SmallTuft : p < 0.62f ? MeadowPieceKind.MediumTuft
                            : p < 0.74f ? MeadowPieceKind.CloverLeaves : p < 0.82f ? MeadowPieceKind.Sprout
                            : p < 0.87f ? MeadowPieceKind.TallGrass : p < 0.95f ? MeadowPieceKind.Pebble
                            : p < 0.985f ? MeadowPieceKind.Twig : MeadowPieceKind.FallenLeaf;
                }
            }
            variant = Mathf.Min(MeadowSpriteBank2D.Variants(piece) - 1, (int)(draw * MeadowSpriteBank2D.Variants(piece)));
            return piece;
        }

        int PickVariant(int x, int y, int slot, MeadowPieceKind piece) =>
            (int)(MeadowNoise2D.Hash(_seed, x, y, 463 + slot * 17) % (uint)MeadowSpriteBank2D.Variants(piece));

        void TryPlaceExtra(List<Patch> patches, int x, int y, int k, int first, MeadowPieceKind piece, int variant, bool earth, Patch parent)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int salt = 421 + (k * 4 + attempt) * 10;
                float px = x + CellOriginOffset.x + (MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, salt)) * 2f - 1f) * Spread;
                float py = y + CellOriginOffset.y + (MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, salt + 3)) * 2f - 1f) * Spread - 0.15f;
                var spot = new Vector2(Mathf.Round(px * 16f) / 16f, Mathf.Round(py * 16f) / 16f);
                if (parent != null && Mathf.Abs(spot.y - parent.Position.y) < 2f / 16f) continue;

                bool free = true;
                for (int i = first; i < patches.Count; i++)
                    if ((patches[i].Position - spot).sqrMagnitude < MinSpacing * MinSpacing) { free = false; break; }
                if (!free) continue;

                AddPatch(patches, x, y, k, piece, variant, earth, spot, false);
                return;
            }
        }

        void AddPatch(List<Patch> patches, int x, int y, int k, MeadowPieceKind piece, int variant, bool earth, Vector2 spot, bool rooted)
        {
            var sp = _sprites.GetGround(piece, variant);
            if (sp == null) return;
            float var01 = MeadowNoise2D.Unit(MeadowNoise2D.Hash(_seed, x, y, 600 + k));
            bool blade = piece == MeadowPieceKind.SmallTuft || piece == MeadowPieceKind.MediumTuft ||
                         piece == MeadowPieceKind.TallGrass || piece == MeadowPieceKind.DryTuft;
            float shade = blade ? 0.985f + 0.03f * var01 : 0.92f + 0.12f * var01;
            var tint = new Color(shade, shade, shade, 1f);
            if (_season == 2 && (blade || piece == MeadowPieceKind.CloverLeaves || piece == MeadowPieceKind.Sprout) && piece != MeadowPieceKind.DryTuft)
                tint *= new Color(1f, 0.9f, 0.6f, 1f);

            GetFootprint(piece, out float hw, out float h);
            patches.Add(new Patch
            {
                TileX = x, TileY = y, Position = spot, Sprite = sp, Piece = piece, Variant = variant,
                Flower = MeadowSpriteBank2D.IsFlower(piece), Earth = earth, Tint = tint,
                FlipX = (MeadowNoise2D.Hash(_seed, x, y, 610 + k) & 1) != 0,
                Cell = new Vector3Int(Mathf.RoundToInt(spot.x * 16f), Mathf.RoundToInt(spot.y * 16f), 0),
                RootedInTile = rooted, HalfWidth = hw, Height = h
            });
        }

        static void GetFootprint(MeadowPieceKind piece, out float halfW, out float height)
        {
            switch (piece)
            {
                case MeadowPieceKind.TallGrass: halfW = 5f / 16f; height = 8f / 16f; break;
                case MeadowPieceKind.FlowerBush: halfW = 0.40f; height = 0.50f; break;
                case MeadowPieceKind.SmallTuft: halfW = 3f / 16f; height = 4f / 16f; break;
                case MeadowPieceKind.MediumTuft: halfW = 4f / 16f; height = 6f / 16f; break;
                case MeadowPieceKind.DryTuft: halfW = 3f / 16f; height = 5f / 16f; break;
                default: halfW = 0.25f; height = 0.45f; break;
            }
        }

        bool FreeCell(int x, int y, bool earth)
        {
            if (x < 0 || y < 0 || x >= _grid.Width || y >= _grid.Height) return false;
            var g = _grid.GetGround(x, y);
            bool isM = g == MeadowGroundKind.Grass || g == MeadowGroundKind.FlowerMeadow;
            bool isB = g == MeadowGroundKind.Dirt || g == MeadowGroundKind.Sand;
            if (earth ? !isB : !isM) return false;
            return !_grid.IsOccupied(x, y);
        }

        bool CanShow(Patch patch)
        {
            int cx = Mathf.FloorToInt(patch.Position.x + (0.5f - CellOriginOffset.x));
            int cy = Mathf.FloorToInt(patch.Position.y + (0.5f - CellOriginOffset.y));
            if (patch.RootedInTile) return FreeCell(cx, cy, false);
            if (_grid.IsShoreOrCliff(cx, cy)) return false;

            float hw = patch.HalfWidth, h = patch.Height;
            for (int i = 0; i < 4; i++)
            {
                int nx = Mathf.FloorToInt(patch.Position.x + ((i & 1) == 0 ? -hw : hw) + (0.5f - CellOriginOffset.x));
                int ny = Mathf.FloorToInt(patch.Position.y + ((i & 2) == 0 ? 0f : h) + (0.5f - CellOriginOffset.y));
                if (!FreeCell(nx, ny, patch.Earth)) return false;
                if ((nx != cx || ny != cy) && _grid.GetElevation(nx, ny) != _grid.GetElevation(cx, cy)) return false;
            }
            return true;
        }

        bool OpenMeadow(int x, int y)
        {
            int level = _grid.GetElevation(x, y);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!FreeCell(x + dx, y + dy, false) || _grid.GetElevation(x + dx, y + dy) != level)
                        return false;
                }
            return true;
        }

        void RefreshChunk(List<Patch> patches)
        {
            for (int first = 0; first < patches.Count;)
            {
                int tx = patches[first].TileX, ty = patches[first].TileY;
                int end = first + 1;
                while (end < patches.Count && patches[end].TileX == tx && patches[end].TileY == ty) end++;

                if (patches[first].RootedInTile)
                {
                    bool open = OpenMeadow(tx, ty);
                    var layout = open ? GrassLayout.Open : GrassLayout.Edge;
                    int tidx = ty * _grid.Width + tx;
                    if (_grassLayout[tidx] != layout)
                    {
                        ScatterGrass(patches, first, end, tx, ty, open);
                        _grassLayout[tidx] = layout;
                    }
                }
                for (int i = first; i < end; i++) SetPatchVisible(patches[i], CanShow(patches[i]));
                first = end;
            }
        }

        void ScatterGrass(List<Patch> patches, int first, int end, int x, int y, bool open)
        {
            for (int i = first; i < end; i++)
                if (patches[i].RootedInTile) SetPatchVisible(patches[i], false);

            float centre = MeadowNoise2D.ValueNoise(_seed, x, y, 2.25f, 907);
            var slope = new Vector2(MeadowNoise2D.ValueNoise(_seed, x + 1, y, 2.25f, 907) - centre,
                                    MeadowNoise2D.ValueNoise(_seed, x, y + 1, 2.25f, 907) - centre);
            int n = 0;
            for (int i = first; i < end; i++)
            {
                var tuft = patches[i];
                if (!tuft.RootedInTile) continue;
                uint h = MeadowNoise2D.Hash(_seed, x, y, 1201 + 43 * n++);
                int insetX = open ? 0 : Mathf.CeilToInt(tuft.HalfWidth * 16f) + 1;
                int left = -8 + insetX, right = open ? 7 : 8 - insetX;
                int top = open ? 7 : 8 - Mathf.CeilToInt(tuft.Height * 16f);
                int width = Mathf.Max(1, right - left + 1), sites = Mathf.Max(1, width * (top + 9));
                int idx = (int)(h % (uint)sites), stride = (h & 256) == 0 ? 37 : 53;
                int gapWanted = (h & 512) == 0 ? 9 : 16;
                int choices = open && (h & 1024) != 0 ? 2 : 1;

                float bestScore = float.NegativeInfinity;
                var best = new Vector3Int(Mathf.RoundToInt((x + CellOriginOffset.x) * 16f), Mathf.RoundToInt((y + CellOriginOffset.y) * 16f), 0);
                for (int a = 0; a < sites; a++)
                {
                    int ox = left + idx % width, oy = -8 + idx / width;
                    int px = Mathf.RoundToInt((x + CellOriginOffset.x) * 16f) + ox;
                    int py = Mathf.RoundToInt((y + CellOriginOffset.y) * 16f) + oy;
                    int minGap = int.MaxValue;
                    for (int j = first; j < end; j++)
                    {
                        if (j >= i && patches[j].RootedInTile) continue;
                        int ddx = patches[j].Cell.x - px, ddy = patches[j].Cell.y - py;
                        minGap = Mathf.Min(minGap, ddx * ddx + ddy * ddy);
                    }
                    bool ok = minGap >= gapWanted;
                    float sc = ok ? 32f + ox * slope.x + oy * slope.y : minGap;
                    if (sc > bestScore) { best = new Vector3Int(px, py, 0); bestScore = sc; }
                    if (ok && --choices == 0) break;
                    idx = (idx + stride) % sites;
                }
                tuft.Cell = best;
                tuft.Position = new Vector2(best.x / 16f, best.y / 16f);
            }
        }

        void SetPatchVisible(Patch patch, bool visible)
        {
            if (patch.Visible == visible) return;
            patch.Visible = visible;
            VisibleCount += visible ? 1 : -1;
            var map = EnsurePageMap(patch.TileX, patch.TileY);
            if (!visible) { map.SetTile(patch.Cell, null); return; }

            if (!_tiles.TryGetValue(patch.Sprite, out var tile) || tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                tile.hideFlags = HideFlags.HideAndDontSave;
                tile.sprite = patch.Sprite;
                tile.colliderType = Tile.ColliderType.None;
                tile.flags = TileFlags.None;
                _tiles[patch.Sprite] = tile;
            }

            Color tint = patch.Tint;
            if (patch.Piece != MeadowPieceKind.Pebble && patch.Piece != MeadowPieceKind.Twig && patch.Piece != MeadowPieceKind.FallenLeaf)
            {
                Vector3 root = transform.TransformPoint(patch.Position.x * _dx + (patch.Position.y + 1.5f / 16f) * _dy);
                tint = _wind.EncodeRootedColor(tint, root);
            }

            var mat = Matrix4x4.identity;
            Vector3 bx = _dx * (patch.FlipX ? -1f : 1f);
            mat.SetColumn(0, new Vector4(bx.x, bx.y, bx.z, 0f));
            mat.SetColumn(1, new Vector4(_dy.x, _dy.y, _dy.z, 0f));
            Vector3 tr = patch.Position.x * _dx + patch.Position.y * _dy - new Vector3(patch.Cell.x / 16f, patch.Cell.y / 16f, 0f);
            mat.SetColumn(3, new Vector4(tr.x, tr.y, tr.z, 1f));
            map.SetTile(new TileChangeData(patch.Cell, tile, tint, mat), false);
        }

        Tilemap EnsurePageMap(int tx, int ty)
        {
            if (_pixelGrid == null)
            {
                var gridGo = new GameObject("MeadowPixelGrid", typeof(Grid));
                gridGo.hideFlags = HideFlags.DontSave;
                gridGo.transform.SetParent(transform, false);
                _pixelGrid = gridGo.GetComponent<Grid>();
                _pixelGrid.cellSize = new Vector3(CellUnitSize / 16f, CellUnitSize / 16f, 1f);
                _ownGridHost = true;
            }
            int page = (ty / MapPageSize) * _pageCols + (tx / MapPageSize);
            if (_maps[page] != null) return _maps[page];
            var go = new GameObject($"MeadowDetails_{page % _pageCols}_{page / _pageCols}", typeof(Tilemap), typeof(TilemapRenderer));
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(_pixelGrid.transform, false);
            var map = go.GetComponent<Tilemap>();
            map.tileAnchor = Vector3.zero;
            var tr = go.GetComponent<TilemapRenderer>();
            tr.mode = TilemapRenderer.Mode.Chunk;
            tr.chunkSize = new Vector3Int(512, 512, 1);
            tr.sortingLayerID = _sortingLayerId;
            tr.sortingOrder = SortingOrder;
            if (_activeMat != null) tr.sharedMaterial = _activeMat;
            _wind.Bind(tr);
            _maps[page] = map;
            return map;
        }

        bool ChunkGroundChanged(int chunk)
        {
            _grid.GetChunkBounds(chunk, out int x0, out int y0, out int x1, out int y1);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (_builtGround[y * _grid.Width + x] != _grid.GetGround(x, y)) return true;
            return false;
        }

        void ClearMaps()
        {
            foreach (var m in _maps)
                if (m != null) { if (Application.isPlaying) Destroy(m.gameObject); else DestroyImmediate(m.gameObject); }
            _maps = Array.Empty<Tilemap>();
            if (_ownGridHost && _pixelGrid != null)
            {
                if (Application.isPlaying) Destroy(_pixelGrid.gameObject); else DestroyImmediate(_pixelGrid.gameObject);
                _pixelGrid = null; _ownGridHost = false;
            }
            VisibleCount = 0;
        }

        void OnDisable()
        {
            ClearMaps();
            foreach (var t in _tiles.Values)
                if (t != null) { if (Application.isPlaying) Destroy(t); else DestroyImmediate(t); }
            _tiles.Clear();
            _sprites?.Dispose(); _sprites = null;
            if (_ownedMat != null) { if (Application.isPlaying) Destroy(_ownedMat); else DestroyImmediate(_ownedMat); }
        }
    }
}

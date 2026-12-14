using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    public enum MeadowGroundKind : byte
    {
        Void = 0,
        Water = 1,
        Grass = 2,
        FlowerMeadow = 3,
        Dirt = 4,
        Sand = 5
    }

    /// <summary>
    /// Minimal terrain &amp; obstacle adapter so projects can connect their existing tile grid
    /// (buildings, floors, roads, crops, elevation) without hard game dependencies.
    /// </summary>
    public interface IMeadowTerrainQuery
    {
        int Width { get; }
        int Height { get; }
        int Seed { get; }
        /// <summary>0=Spring, 1=Summer, 2=Autumn, 3=Winter.</summary>
        int Season { get; }
        int ChunkColumns { get; }
        int ChunkRows { get; }
        int ChunkCount { get; }
        long TerrainRevision { get; }

        MeadowGroundKind GetGround(int x, int y);
        int GetElevation(int x, int y);
        bool IsOccupied(int x, int y);
        bool IsShoreOrCliff(int x, int y);
        void GetChunkBounds(int chunkIdx, out int x0, out int y0, out int x1, out int y1);
        void ConsumeDirtyChunks(ref long cursor, List<int> outChunks);
    }

    /// <summary>
    /// Ready-to-use 16x16 chunked tile grid tracking terrain changes and floor/building occupancy.
    /// </summary>
    public sealed class SimpleMeadowGrid : IMeadowTerrainQuery
    {
        public const int ChunkSize = 16;

        readonly MeadowGroundKind[] _ground;
        readonly int[] _elevation;
        readonly bool[] _occupied;
        readonly long[] _chunkRev;
        readonly int _chunkCols, _chunkRows;
        long _rev = 1;

        public int Width { get; }
        public int Height { get; }
        public int Seed { get; set; }
        public int Season { get; set; }
        public int ChunkColumns => _chunkCols;
        public int ChunkRows => _chunkRows;
        public int ChunkCount => _chunkCols * _chunkRows;
        public long TerrainRevision { get; private set; } = 1;

        public SimpleMeadowGrid(int width, int height, int seed = 1042, int season = 0)
        {
            Width = Mathf.Max(1, width);
            Height = Mathf.Max(1, height);
            Seed = seed;
            Season = season;
            _ground = new MeadowGroundKind[Width * Height];
            _elevation = new int[Width * Height];
            _occupied = new bool[Width * Height];
            _chunkCols = (Width + ChunkSize - 1) / ChunkSize;
            _chunkRows = (Height + ChunkSize - 1) / ChunkSize;
            _chunkRev = new long[_chunkCols * _chunkRows];
            MarkAllDirty();
        }

        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public void SetGround(int x, int y, MeadowGroundKind kind)
        {
            if (!InBounds(x, y)) return;
            int idx = y * Width + x;
            if (_ground[idx] == kind) return;
            _ground[idx] = kind;
            TerrainRevision = ++_rev;
            TouchChunk(x, y);
        }

        public void SetElevation(int x, int y, int level)
        {
            if (!InBounds(x, y)) return;
            int idx = y * Width + x;
            if (_elevation[idx] == level) return;
            _elevation[idx] = level;
            TerrainRevision = ++_rev;
            TouchChunk(x, y);
        }

        public void SetOccupied(int x, int y, bool blocked)
        {
            if (!InBounds(x, y)) return;
            int idx = y * Width + x;
            if (_occupied[idx] == blocked) return;
            _occupied[idx] = blocked;
            TouchChunk(x, y);
        }

        public void MarkAllDirty()
        {
            _rev++;
            for (int i = 0; i < _chunkRev.Length; i++) _chunkRev[i] = _rev;
        }

        void TouchChunk(int x, int y)
        {
            int cx = x / ChunkSize;
            int cy = y / ChunkSize;
            // Also notify 1-cell border chunks when edges toggle Open/Inset grass layouts.
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int ncx = (x + dx) / ChunkSize;
                    int ncy = (y + dy) / ChunkSize;
                    if ((x + dx) < 0 || (y + dy) < 0 || ncx >= _chunkCols || ncy >= _chunkRows) continue;
                    int ci = ncy * _chunkCols + ncx;
                    if (_chunkRev[ci] != _rev) _chunkRev[ci] = ++_rev;
                }
            int self = cy * _chunkCols + cx;
            _chunkRev[self] = ++_rev;
        }

        public MeadowGroundKind GetGround(int x, int y) => InBounds(x, y) ? _ground[y * Width + x] : MeadowGroundKind.Void;
        public int GetElevation(int x, int y) => InBounds(x, y) ? _elevation[y * Width + x] : 0;
        public bool IsOccupied(int x, int y) => !InBounds(x, y) || _occupied[y * Width + x];

        public bool IsShoreOrCliff(int x, int y)
        {
            if (!InBounds(x, y)) return true;
            var g = GetGround(x, y);
            if (g == MeadowGroundKind.Water || g == MeadowGroundKind.Void) return true;
            int elev = GetElevation(x, y);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    if (!InBounds(x + dx, y + dy)) continue;
                    if (GetGround(x + dx, y + dy) == MeadowGroundKind.Water || GetElevation(x + dx, y + dy) != elev)
                        return true;
                }
            return false;
        }

        public void GetChunkBounds(int chunkIdx, out int x0, out int y0, out int x1, out int y1)
        {
            int cx = chunkIdx % _chunkCols;
            int cy = chunkIdx / _chunkCols;
            x0 = cx * ChunkSize;
            y0 = cy * ChunkSize;
            x1 = Mathf.Min(Width, x0 + ChunkSize);
            y1 = Mathf.Min(Height, y0 + ChunkSize);
        }

        public void ConsumeDirtyChunks(ref long cursor, List<int> outChunks)
        {
            outChunks.Clear();
            long maxSeen = cursor;
            for (int i = 0; i < _chunkRev.Length; i++)
            {
                if (_chunkRev[i] > cursor)
                {
                    outChunks.Add(i);
                    if (_chunkRev[i] > maxSeen) maxSeen = _chunkRev[i];
                }
            }
            cursor = maxSeen;
        }
    }
}

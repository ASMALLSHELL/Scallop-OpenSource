using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.PixelFishSwim
{
    /// <summary>
    /// Coarse water body classification used to pick appropriate fish archetypes,
    /// river corridor alignment, and underwater tinting.
    /// </summary>
    public enum WaterBodyKind : byte
    {
        None = 0,
        Lake = 1,
        River = 2,
        Sea = 3,
    }

    /// <summary>
    /// Minimal read-only spatial query abstraction decoupling fish steering from any game's map or tilemap implementation.
    /// </summary>
    public interface IWaterHabitatQuery2D
    {
        int Width { get; }
        int Height { get; }
        int Seed { get; }

        /// <summary>Returns the water body kind at integer grid coordinates (x, y), or WaterBodyKind.None if out of bounds / land.</summary>
        WaterBodyKind KindAt(int x, int y);

        /// <summary>Returns true if the continuous grid coordinate is inside navigable water.</summary>
        bool IsWaterAtGrid(Vector2 gridPos);

        /// <summary>Returns approximate Euclidean/Manhattan distance in tiles to the nearest non-water bank cell.</summary>
        float ShoreDistanceAtGrid(Vector2 gridPos);

        /// <summary>Converts continuous grid coordinates into Unity world space.</summary>
        Vector3 GridToWorld(Vector2 gridPos);

        /// <summary>Converts Unity world space coordinates back into continuous grid coordinates.</summary>
        Vector2 WorldToGrid(Vector3 worldPos);

        /// <summary>Optional water mask / shore-distance field texture for shader clipping and shallow-bed shadows (R=water, G=shoreDist/32, B=coastWeight).</summary>
        Texture2D WaterFieldTexture { get; }
    }

    /// <summary>
    /// Out-of-the-box grid adapter that accepts a 2D array of <see cref="WaterBodyKind"/>,
    /// precomputes an exact BFS shore-distance field, and builds an optional GPU mask texture automatically.
    /// </summary>
    public sealed class GridWaterHabitat2D : IWaterHabitatQuery2D, IDisposable
    {
        readonly WaterBodyKind[] _kinds;
        readonly float[] _shoreDistance;
        readonly Vector3 _originWorld;
        readonly float _cellSize;
        Texture2D _fieldTexture;

        public int Width { get; }
        public int Height { get; }
        public int Seed { get; }
        public Texture2D WaterFieldTexture => _fieldTexture;

        public GridWaterHabitat2D(
            int width,
            int height,
            WaterBodyKind[] flatKinds,
            Vector3 originWorld,
            float cellSize = 1f,
            int seed = 1337,
            bool buildGpuFieldTexture = true)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (flatKinds == null || flatKinds.Length < width * height) throw new ArgumentException("flatKinds length must be >= width * height", nameof(flatKinds));

            Width = width;
            Height = height;
            Seed = seed;
            _originWorld = originWorld;
            _cellSize = Mathf.Max(0.001f, cellSize);
            _kinds = flatKinds;
            _shoreDistance = ComputeShoreDistances(width, height, flatKinds);

            if (buildGpuFieldTexture)
                _fieldTexture = BuildFieldTexture(width, height, flatKinds, _shoreDistance);
        }

        public WaterBodyKind KindAt(int x, int y)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return WaterBodyKind.None;
            return _kinds[y * Width + x];
        }

        public bool IsWaterAtGrid(Vector2 gridPos)
        {
            int x = Mathf.FloorToInt(gridPos.x + 0.5f);
            int y = Mathf.FloorToInt(gridPos.y + 0.5f);
            return KindAt(x, y) != WaterBodyKind.None;
        }

        public float ShoreDistanceAtGrid(Vector2 gridPos)
        {
            float fx = Mathf.Clamp(gridPos.x, 0f, Width - 1.001f);
            float fy = Mathf.Clamp(gridPos.y, 0f, Height - 1.001f);
            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(Width - 1, x0 + 1);
            int y1 = Mathf.Min(Height - 1, y0 + 1);
            float tx = fx - x0;
            float ty = fy - y0;

            float d00 = _shoreDistance[y0 * Width + x0];
            float d10 = _shoreDistance[y0 * Width + x1];
            float d01 = _shoreDistance[y1 * Width + x0];
            float d11 = _shoreDistance[y1 * Width + x1];
            return Mathf.Lerp(Mathf.Lerp(d00, d10, tx), Mathf.Lerp(d01, d11, tx), ty);
        }

        public Vector3 GridToWorld(Vector2 gridPos)
        {
            return new Vector3(
                _originWorld.x + gridPos.x * _cellSize,
                _originWorld.y + gridPos.y * _cellSize,
                _originWorld.z);
        }

        public Vector2 WorldToGrid(Vector3 worldPos)
        {
            return new Vector2(
                (worldPos.x - _originWorld.x) / _cellSize,
                (worldPos.y - _originWorld.y) / _cellSize);
        }

        static float[] ComputeShoreDistances(int width, int height, WaterBodyKind[] kinds)
        {
            int total = width * height;
            var dist = new float[total];
            var queue = new Queue<int>(total / 4);

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int idx = y * width + x;
                if (kinds[idx] == WaterBodyKind.None)
                {
                    dist[idx] = 0f;
                    queue.Enqueue(idx);
                }
                else
                {
                    bool touchesEdge = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                    dist[idx] = touchesEdge ? 1f : float.MaxValue;
                    if (touchesEdge) queue.Enqueue(idx);
                }
            }

            int[] dx = { 1, -1, 0, 0 };
            int[] dy = { 0, 0, 1, -1 };
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int cx = cur % width;
                int cy = cur / width;
                float nextDist = dist[cur] + 1f;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + dx[d];
                    int ny = cy + dy[d];
                    if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                    int ni = ny * width + nx;
                    if (nextDist < dist[ni])
                    {
                        dist[ni] = nextDist;
                        queue.Enqueue(ni);
                    }
                }
            }
            return dist;
        }

        static Texture2D BuildFieldTexture(int width, int height, WaterBodyKind[] kinds, float[] shoreDist)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                name = "PixelFishWaterField",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                var k = kinds[i];
                byte mask = k == WaterBodyKind.None ? (byte)0 : (byte)255;
                byte sd = (byte)Mathf.Clamp(Mathf.RoundToInt(shoreDist[i] / 31.875f * 255f), 0, 255);
                byte coast = k == WaterBodyKind.Sea ? (byte)255 : (byte)0;
                byte isLake = k == WaterBodyKind.Lake ? (byte)255 : (byte)0;
                pixels[i] = new Color32(mask, sd, coast, isLake);
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        public void Dispose()
        {
            if (_fieldTexture != null)
            {
                UnityEngine.Object.DestroyImmediate(_fieldTexture);
                _fieldTexture = null;
            }
        }
    }
}

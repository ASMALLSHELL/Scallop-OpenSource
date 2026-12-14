using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>
    /// Batches two crisp pixel-stepped ambient contact bands (inner anchor + outer feather)
    /// under every blocking caster into 16x16 world chunks so buildings/props feel grounded even at noon or in shade.
    /// </summary>
    public sealed class ContactShadowBatch2D : IDisposable
    {
        sealed class ChunkBatch
        {
            public GameObject Go;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public readonly List<Vector3> Vertices = new List<Vector3>(128);
            public readonly List<Color32> Colors = new List<Color32>(128);
            public readonly List<int> Triangles = new List<int>(256);

            public void Clear()
            {
                Vertices.Clear();
                Colors.Clear();
                Triangles.Clear();
            }
        }

        readonly Transform _parent;
        readonly Material _material;
        readonly int _sortingOrder;
        readonly Dictionary<Vector2Int, ChunkBatch> _chunks = new Dictionary<Vector2Int, ChunkBatch>();
        GameObject _root;

        public ContactShadowBatch2D(Transform parent, Material material, int sortingOrder = 900)
        {
            _parent = parent;
            _material = material;
            _sortingOrder = sortingOrder;
        }

        public void Rebuild(IEnumerable<OcclusionCaster2D> casters, int pixelsPerUnit, float reachPixels, bool enabled)
        {
            EnsureRoot();
            _root.SetActive(enabled);
            if (!enabled || _material == null || reachPixels <= 0f) return;

            foreach (var c in _chunks.Values) c.Clear();

            float ppu = Mathf.Max(8, pixelsPerUnit);
            float reach = Mathf.Round(Mathf.Clamp(reachPixels, 0f, 4f)) / ppu;
            float inner = Mathf.Min(1f / ppu, reach);
            float outer = reach - inner;
            if (reach <= 0f) return;

            foreach (var caster in casters)
            {
                if (caster == null || !caster.isActiveAndEnabled || !caster.CastContactShadow) continue;
                Rect r = caster.GetContactFootprintRect();
                var batch = GetChunk(Mathf.FloorToInt(r.center.x / 16f), Mathf.FloorToInt(r.center.y / 16f));

                // Under-footprint ambient base
                AddQuad(batch, r.xMin, r.yMin, r.width, r.height, 70);
                // South, West, East inner & outer pixel-stepped grounding bands + corner quadrants
                AddQuad(batch, r.xMin, r.yMin - inner, r.width, inner, 185);
                AddQuad(batch, r.xMin, r.yMin - reach, r.width, outer, 68);
                AddQuad(batch, r.xMin - inner, r.yMin, inner, r.height, 155);
                AddQuad(batch, r.xMin - reach, r.yMin, outer, r.height, 55);
                AddQuad(batch, r.xMax, r.yMin, inner, r.height, 155);
                AddQuad(batch, r.xMax + inner, r.yMin, outer, r.height, 55);

                AddQuad(batch, r.xMin - reach, r.yMin - reach, reach, reach, 55);
                AddQuad(batch, r.xMax, r.yMin - reach, reach, reach, 55);
            }

            foreach (var b in _chunks.Values)
            {
                b.Mesh.Clear();
                if (b.Vertices.Count == 0)
                {
                    b.Renderer.enabled = false;
                    continue;
                }
                b.Mesh.indexFormat = b.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                b.Mesh.SetVertices(b.Vertices);
                b.Mesh.SetColors(b.Colors);
                b.Mesh.SetTriangles(b.Triangles, 0, true);
                b.Renderer.enabled = true;
            }
        }

        public void Dispose()
        {
            foreach (var b in _chunks.Values)
            {
                if (b.Mesh != null) DestroyObj(b.Mesh);
                if (b.Go != null) DestroyObj(b.Go);
            }
            _chunks.Clear();
            if (_root != null) DestroyObj(_root);
            _root = null;
        }

        void EnsureRoot()
        {
            if (_root != null) return;
            _root = new GameObject("ContactShadowBatches_25D") { hideFlags = HideFlags.DontSave };
            if (_parent != null) _root.transform.SetParent(_parent, false);
        }

        ChunkBatch GetChunk(int cx, int cy)
        {
            var key = new Vector2Int(cx, cy);
            if (_chunks.TryGetValue(key, out ChunkBatch b)) return b;

            b = new ChunkBatch();
            b.Go = new GameObject($"ContactChunk_{cx}_{cy}") { hideFlags = HideFlags.DontSave };
            b.Go.transform.SetParent(_root.transform, false);
            b.Mesh = new Mesh { name = $"ContactMesh_{cx}_{cy}", hideFlags = HideFlags.HideAndDontSave };
            b.Go.AddComponent<MeshFilter>().sharedMesh = b.Mesh;
            b.Renderer = b.Go.AddComponent<MeshRenderer>();
            b.Renderer.sharedMaterial = _material;
            b.Renderer.sortingOrder = _sortingOrder;
            b.Renderer.shadowCastingMode = ShadowCastingMode.Off;
            b.Renderer.receiveShadows = false;
            b.Renderer.lightProbeUsage = LightProbeUsage.Off;
            b.Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _chunks.Add(key, b);
            return b;
        }

        static void AddQuad(ChunkBatch b, float x, float y, float w, float h, byte alpha)
        {
            if (w <= 0f || h <= 0f || alpha == 0) return;
            int idx = b.Vertices.Count;
            var col = new Color32(255, 255, 255, alpha);
            b.Vertices.Add(new Vector3(x, y, -0.005f));
            b.Vertices.Add(new Vector3(x + w, y, -0.005f));
            b.Vertices.Add(new Vector3(x + w, y + h, -0.005f));
            b.Vertices.Add(new Vector3(x, y + h, -0.005f));
            for (int k = 0; k < 4; k++) b.Colors.Add(col);
            b.Triangles.Add(idx);
            b.Triangles.Add(idx + 1);
            b.Triangles.Add(idx + 2);
            b.Triangles.Add(idx);
            b.Triangles.Add(idx + 2);
            b.Triangles.Add(idx + 3);
        }

        static void DestroyObj(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}

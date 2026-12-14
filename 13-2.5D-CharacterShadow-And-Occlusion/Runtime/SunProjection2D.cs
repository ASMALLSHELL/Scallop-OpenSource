using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>Evaluated solar trajectory output for directional lighting and projected shadows.</summary>
    public struct SolarState2D
    {
        public Vector3 SunDirectionToLight;
        public Color SunRadiance;
        public Color AmbientColor;
        public Color ShadowTint;
        public float ShadowStrength;
    }

    /// <summary>Zero-Light2D projection solver with smooth dusk/dawn clamping.</summary>
    public static class SunProjectionSolver2D
    {
        /// <summary>
        /// Computes horizontal ground shadow offset per unit physical height along the anti-sun ray.
        /// Uses a soft quadratic knee between 60% and 100% of <paramref name="maxHeightMultiple"/> so
        /// grazing horizon sun angles stretch gracefully instead of exploding across the screen.
        /// </summary>
        public static Vector2 EvaluateOffsetPerHeight(Vector3 sunDirectionToLight, float shadowStrength = 1f, float maxHeightMultiple = 3f)
        {
            if (shadowStrength <= 0f || maxHeightMultiple <= 0f || !IsFinite(sunDirectionToLight))
                return Vector2.zero;

            var dir2D = new Vector2(-sunDirectionToLight.x, -sunDirectionToLight.y);
            float planarMag = dir2D.magnitude;
            if (planarMag < 1e-4f) return Vector2.zero;

            float elevDeg = Mathf.Atan2(Mathf.Abs(sunDirectionToLight.z), planarMag) * Mathf.Rad2Deg;
            float length = 1f / Mathf.Tan(Mathf.Clamp(elevDeg, 1f, 89.5f) * Mathf.Deg2Rad);

            float cap = maxHeightMultiple;
            float knee = cap * 0.60f;
            if (length > knee)
            {
                float span = cap - knee;
                float u = Mathf.Clamp01((length - knee) / Mathf.Max(1e-5f, span * 2f));
                length = knee + span * u * (2f - u);
            }

            return dir2D / planarMag * Mathf.Min(length, cap);
        }

        /// <summary>Procedural 24-hour celestial arc helper for zero-setup scene lighting.</summary>
        public static SolarState2D EvaluateCelestialSun(float hour24, float shadowTiltY = 0.55f)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            if (h >= 5.5f && h <= 19.0f)
            {
                float u = (h - 5.5f) / 13.5f;
                float azimuth = Mathf.Lerp(-76f, 76f, u) * Mathf.Deg2Rad;
                float elevation = Mathf.Sin(u * Mathf.PI);
                float fade = Mathf.SmoothStep(0f, 1f, Mathf.Min(u * 5f, (1f - u) * 5f));

                Vector3 sunDir = new Vector3(
                    -Mathf.Sin(azimuth),
                    -Mathf.Lerp(0.18f, shadowTiltY, 1f - elevation * 0.65f),
                    Mathf.Lerp(0.28f, 1.35f, elevation)
                ).normalized;

                Color sunCol = Color.Lerp(new Color(1.0f, 0.52f, 0.24f), new Color(1.0f, 0.96f, 0.88f), Mathf.SmoothStep(0f, 0.65f, elevation));
                Color ambCol = Color.Lerp(new Color(0.32f, 0.36f, 0.48f), new Color(0.68f, 0.72f, 0.78f), elevation);
                Color shTint = Color.Lerp(new Color(0.12f, 0.14f, 0.26f, 0.55f), new Color(0.05f, 0.08f, 0.14f, 0.25f), elevation);

                return new SolarState2D
                {
                    SunDirectionToLight = sunDir,
                    SunRadiance = sunCol * (0.62f * fade),
                    AmbientColor = ambCol,
                    ShadowTint = shTint,
                    ShadowStrength = fade
                };
            }

            // Moonlit night fallback
            float nightU = h >= 19.0f ? (h - 19.0f) / 10.5f : (h + 5.0f) / 10.5f;
            float nAzimuth = Mathf.Lerp(-44f, 44f, Mathf.Clamp01(nightU)) * Mathf.Deg2Rad;
            float nFade = Mathf.SmoothStep(0f, 1f, Mathf.Min(nightU * 4.5f, (1f - nightU) * 4.5f));
            return new SolarState2D
            {
                SunDirectionToLight = new Vector3(-Mathf.Sin(nAzimuth), -0.38f, 0.95f).normalized,
                SunRadiance = new Color(0.24f, 0.32f, 0.52f) * (0.35f * nFade),
                AmbientColor = new Color(0.18f, 0.22f, 0.34f),
                ShadowTint = new Color(0.03f, 0.05f, 0.12f, 0.70f),
                ShadowStrength = 0.42f * nFade
            };
        }

        public static Bounds ExtrudedBounds(Bounds basis, Vector2 displacement)
        {
            basis.Encapsulate(new Bounds(basis.center + new Vector3(displacement.x, displacement.y, 0f), basis.size));
            return basis;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }

    /// <summary>Builds physical (XY ground, Z height) occluder meshes split cleanly against [0, height].</summary>
    public sealed class OcclusionMeshBuilder : IDisposable
    {
        public sealed class Batch
        {
            public Texture Texture;
            public Mesh Mesh;
            public Bounds GroundBounds;
            public float MaxHeight;
            internal readonly List<Vector3> Vertices = new List<Vector3>(128);
            internal readonly List<Vector2> Uvs = new List<Vector2>(128);
            internal readonly List<int> Triangles = new List<int>(256);
        }

        struct PhysicalVertex
        {
            public Vector2 World;
            public Vector2 Uv;
            public float Height;
            public PhysicalVertex(Vector2 w, Vector2 uv, float h) { World = w; Uv = uv; Height = h; }
        }

        struct BatchKey : IEquatable<BatchKey>
        {
            public Texture Tex;
            public int CellX, CellY;
            public bool Equals(BatchKey o) => ReferenceEquals(Tex, o.Tex) && CellX == o.CellX && CellY == o.CellY;
            public override bool Equals(object o) => o is BatchKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Tex != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Tex) : 0;
                    return ((h * 397) ^ CellX) * 397 ^ CellY;
                }
            }
        }

        readonly Dictionary<BatchKey, Batch> _byKey = new Dictionary<BatchKey, Batch>();
        readonly List<Batch> _batches = new List<Batch>();
        readonly List<PhysicalVertex> _scratch = new List<PhysicalVertex>(6);

        public IReadOnlyList<Batch> Batches => _batches;
        public float MaximumHeight { get; private set; }

        public static Vector4 ComputeReceiverPlane(SpriteRenderer sr, float height, bool flatRoofTop, float footYOffset = 0f)
        {
            float clampedH = Mathf.Max(0f, height);
            if (flatRoofTop)
                return new Vector4(0f, 0f, clampedH, clampedH);

            float minY = sr != null ? sr.bounds.min.y + footYOffset : footYOffset;
            return new Vector4(0f, 1f, -minY, clampedH);
        }

        public void Clear()
        {
            foreach (var b in _batches)
            {
                b.Vertices.Clear();
                b.Uvs.Clear();
                b.Triangles.Clear();
                b.MaxHeight = 0f;
            }
            MaximumHeight = 0f;
        }

        public void AddSpriteCaster(SpriteRenderer sr, Vector4 receiverPlane)
        {
            if (sr == null || sr.sprite == null || receiverPlane.w <= 0f) return;
            var sprite = sr.sprite;
            var batch = GetBatch(sprite.texture, sr.bounds.center);

            Vector2[] verts = sprite.vertices;
            Vector2[] uvs = sprite.uv;
            ushort[] tris = sprite.triangles;

            var phys = new PhysicalVertex[verts.Length];
            var planeDir = new Vector2(receiverPlane.x, receiverPlane.y);
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 local = verts[i];
                if (sr.flipX) local.x = -local.x;
                if (sr.flipY) local.y = -local.y;
                Vector2 world = sr.transform.TransformPoint(local);
                float h = Vector2.Dot(world, planeDir) + receiverPlane.z;
                phys[i] = new PhysicalVertex(world, uvs[i], h);
            }

            // Clip every sprite triangle at ground (0) and eaves/top height before Z extrusion so roof pixels
            // stay level at maxHeight instead of stretching into diagonal spikes and causing self-shadow acne.
            for (int i = 0; i < tris.Length; i += 3)
            {
                _scratch.Clear();
                _scratch.Add(phys[tris[i]]);
                _scratch.Add(phys[tris[i + 1]]);
                _scratch.Add(phys[tris[i + 2]]);

                var belowGround = Clip(_scratch, 0f, above: false);
                EmitPolygon(batch, belowGround, receiverPlane.w);

                var uprightWall = Clip(Clip(_scratch, 0f, above: true), receiverPlane.w, above: false);
                EmitPolygon(batch, uprightWall, receiverPlane.w);

                var roofCap = Clip(_scratch, receiverPlane.w, above: true);
                EmitPolygon(batch, roofCap, receiverPlane.w);
            }
        }

        public void Upload()
        {
            MaximumHeight = 0f;
            foreach (var b in _batches)
            {
                b.Mesh.Clear();
                if (b.Vertices.Count == 0) continue;
                b.Mesh.indexFormat = b.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                b.Mesh.SetVertices(b.Vertices);
                b.Mesh.SetUVs(0, b.Uvs);
                b.Mesh.SetTriangles(b.Triangles, 0, true);
                MaximumHeight = Mathf.Max(MaximumHeight, b.MaxHeight);
            }
        }

        public void Dispose()
        {
            foreach (var b in _batches)
            {
                if (b.Mesh != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(b.Mesh);
                    else UnityEngine.Object.DestroyImmediate(b.Mesh);
                }
            }
            _batches.Clear();
            _byKey.Clear();
            MaximumHeight = 0f;
        }

        Batch GetBatch(Texture tex, Vector2 center)
        {
            var key = new BatchKey
            {
                Tex = tex,
                CellX = Mathf.FloorToInt(center.x / 16f),
                CellY = Mathf.FloorToInt(center.y / 16f)
            };
            if (!_byKey.TryGetValue(key, out Batch b))
            {
                b = new Batch
                {
                    Texture = tex,
                    Mesh = new Mesh { name = "Occlusion25D_Batch", hideFlags = HideFlags.HideAndDontSave }
                };
                _byKey.Add(key, b);
                _batches.Add(b);
            }
            return b;
        }

        void EmitPolygon(Batch batch, List<PhysicalVertex> poly, float maxHeight)
        {
            if (poly.Count < 3) return;
            int baseIdx = batch.Vertices.Count;
            foreach (var v in poly)
            {
                float h = Mathf.Clamp(v.Height, 0f, maxHeight);
                Vector2 ground = v.World - Vector2.up * h;
                var p = new Vector3(ground.x, ground.y, h);
                if (batch.Vertices.Count == 0) batch.GroundBounds = new Bounds(new Vector3(p.x, p.y, 0f), Vector3.zero);
                else batch.GroundBounds.Encapsulate(new Vector3(p.x, p.y, 0f));

                batch.MaxHeight = Mathf.Max(batch.MaxHeight, h);
                batch.Vertices.Add(p);
                batch.Uvs.Add(v.Uv);
            }
            for (int i = 1; i < poly.Count - 1; i++)
            {
                batch.Triangles.Add(baseIdx);
                batch.Triangles.Add(baseIdx + i);
                batch.Triangles.Add(baseIdx + i + 1);
            }
        }

        static List<PhysicalVertex> Clip(List<PhysicalVertex> poly, float limit, bool above)
        {
            var outPoly = new List<PhysicalVertex>(6);
            if (poly.Count == 0) return outPoly;
            PhysicalVertex prev = poly[poly.Count - 1];
            bool prevIn = above ? prev.Height >= limit : prev.Height <= limit;

            foreach (var curr in poly)
            {
                bool currIn = above ? curr.Height >= limit : curr.Height <= limit;
                if (currIn != prevIn)
                {
                    float denom = curr.Height - prev.Height;
                    float t = Mathf.Abs(denom) > 1e-6f ? (limit - prev.Height) / denom : 0f;
                    outPoly.Add(new PhysicalVertex(
                        Vector2.Lerp(prev.World, curr.World, t),
                        Vector2.Lerp(prev.Uv, curr.Uv, t),
                        limit
                    ));
                }
                if (currIn) outPoly.Add(curr);
                prev = curr;
                prevIn = currIn;
            }
            return outPoly;
        }
    }
}

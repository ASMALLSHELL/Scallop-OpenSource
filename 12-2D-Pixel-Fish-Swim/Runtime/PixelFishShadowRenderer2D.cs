using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unity2DGems.PixelFishSwim
{
    /// <summary>
    /// Single-DrawCall deterministic 2D swimming pixel fish silhouette renderer with:
    /// - Hydrodynamic Burst -> Glide -> Hover propulsion & coupled tail-stroke surge
    /// - 5-ray 2D water feelers + shore-distance gradient centering + neighbor separation
    /// - Flip-free 360-degree top-down symmetry blending across North/South headings
    /// - Species-specific traveling spine waves & C-bend cornering uploaded via zero-GC dynamic Mesh UVs
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PixelFishShadowRenderer2D : MonoBehaviour
    {
        const float Tau = 2f * Mathf.PI;
        const float MinSwimSpan = 0.72f;
        const float MaxPatrolRadius = 2.85f;
        const float ViewPadding = 2.5f;
        const float MaxSubstep = 0.04f;
        const float LateralPadUv = 0.42f;
        const int LegacyPixelsPerTile = 16;

        static readonly int AtlasGridProp = Shader.PropertyToID("_FishAtlasGrid");
        static readonly int TilePixelsProp = Shader.PropertyToID("_FishTilePixels");
        static readonly int TimeProp = Shader.PropertyToID("_FishTime");
        static readonly int UseWaterFieldProp = Shader.PropertyToID("_UseWaterField");
        static readonly int WaterFieldProp = Shader.PropertyToID("_WaterFieldTex");
        static readonly int GridOriginSizeProp = Shader.PropertyToID("_WaterGridOriginSize");

        [Header("Rendering")]
        [SerializeField] Camera _targetCamera;
        [SerializeField] Material _fishMaterial;
        [SerializeField] string _sortingLayerName = "Default";
        [SerializeField] int _sortingOrder = 2;

        [Header("Atlas Layout")]
        [SerializeField] int _atlasColumns = 8;
        [SerializeField] int _atlasRows = 4;
        [SerializeField] int _tilePixels = 16;

        [Header("Simulation")]
        [SerializeField, Range(4, 16)] int _sectorSize = 7;
        [SerializeField, Range(1, 24)] int _maxVisibleFish = 6;
        [Tooltip("Toggle on to preview classic 1D horizontal rail swimming for before/after comparison.")]
        [SerializeField] bool _legacy1DRailPreview;

        enum SwimState : byte { Burst, Glide, Hover }

        struct Swimmer
        {
            public bool Valid;
            public WaterBodyKind Kind;
            public int ProfileIndex;
            public Vector2 HomeCenter;
            public Vector2 Position;
            public Vector2 Size;
            public float PatrolRadius;
            public float BaseOpacity;
            public float PreferredAxis;
            public float Heading;
            public float Speed;
            public float TurnRate;
            public float TurnBend;
            public float WanderTurn;
            public float TurnPreference;
            public float TailPhase;
            public float SwimAmp;
            public float BurstEnergy;
            public float Depth;
            public float DepthPhase;
            public float DepthSpeed;
            public float StateTimer;
            public float StateDuration;
            public SwimState State;
            public uint Rng;
            public float LegacyTravel;
            public float LegacyAngularSpeed;
        }

        static readonly Vector2[] CompassDirs =
        {
            new Vector2(1f, 0f),
            new Vector2(0.70710678f, 0.70710678f),
            new Vector2(0f, 1f),
            new Vector2(-0.70710678f, 0.70710678f),
            new Vector2(-1f, 0f),
            new Vector2(-0.70710678f, -0.70710678f),
            new Vector2(0f, -1f),
            new Vector2(0.70710678f, -0.70710678f),
        };

        IWaterHabitatQuery2D _habitat;
        FishSwimProfiles.Profile[] _profiles = FishSwimProfiles.DefaultProfiles;
        int[] _lakeSlots, _riverSlots, _seaSlots;

        int _columns, _rows;
        Swimmer[] _swimmers;
        bool[] _searched;
        int[] _nearest;
        int[] _previous;
        float[] _distances;
        int _previousCount;

        readonly List<Vector3> _vertices = new List<Vector3>(64);
        readonly List<Vector3> _uvs = new List<Vector3>(64);
        readonly List<Vector4> _poses = new List<Vector4>(64);
        readonly List<Vector4> _anims = new List<Vector4>(64);
        readonly List<Vector4> _looks = new List<Vector4>(64);
        readonly List<Color> _colors = new List<Color>(64);
        readonly List<int> _triangles = new List<int>(96);

        MeshFilter _meshFilter;
        MeshRenderer _renderer;
        Mesh _mesh;
        Material _runtimeMaterial;
        double _elapsed;

        public bool Legacy1DRailPreview
        {
            get => _legacy1DRailPreview;
            set => _legacy1DRailPreview = value;
        }

        /// <summary>
        /// Binds any <see cref="IWaterHabitatQuery2D"/> and optional custom species profiles.
        /// Call once after your map/tilemap is ready, or again whenever terrain water cells change.
        /// </summary>
        public void Bind(IWaterHabitatQuery2D habitat, FishSwimProfiles.Profile[] customProfiles = null, Material overrideMaterial = null)
        {
            _habitat = habitat ?? throw new ArgumentNullException(nameof(habitat));
            _profiles = (customProfiles != null && customProfiles.Length > 0) ? customProfiles : FishSwimProfiles.DefaultProfiles;
            _lakeSlots = FishSwimProfiles.FilterSlotsByWaterKind(_profiles, WaterBodyKind.Lake);
            _riverSlots = FishSwimProfiles.FilterSlotsByWaterKind(_profiles, WaterBodyKind.River);
            _seaSlots = FishSwimProfiles.FilterSlotsByWaterKind(_profiles, WaterBodyKind.Sea);

            _columns = (_habitat.Width + _sectorSize - 1) / _sectorSize;
            _rows = (_habitat.Height + _sectorSize - 1) / _sectorSize;
            _swimmers = new Swimmer[_columns * _rows];
            _searched = new bool[_swimmers.Length];
            _nearest = new int[_maxVisibleFish];
            _previous = new int[_maxVisibleFish];
            _distances = new float[_maxVisibleFish];
            _previousCount = 0;

            EnsureMeshComponents(overrideMaterial != null ? overrideMaterial : _fishMaterial);
        }

        /// <summary>Invalidates cached sector spawns when the player digs ponds/canals or alters terrain.</summary>
        public void InvalidateRoutes()
        {
            if (_searched != null) Array.Clear(_searched, 0, _searched.Length);
        }

        void LateUpdate()
        {
            if (_habitat == null) return;
            Camera cam = _targetCamera != null ? _targetCamera : Camera.main;
            StepAndRender(cam, Time.deltaTime);
        }

        /// <summary>Explicit simulation + mesh update entry point (also works cleanly in deterministic offline / Editor stepping).</summary>
        public void StepAndRender(Camera camera, float deltaSeconds)
        {
            if (_habitat == null || _renderer == null) return;
            float dt = Mathf.Clamp(deltaSeconds, 0f, 0.1f);
            if (camera == null)
            {
                _renderer.enabled = false;
                return;
            }

            var bounds = VisibleWorldBounds(camera, transform.position.z);
            var a = _habitat.WorldToGrid(bounds.min);
            var b = _habitat.WorldToGrid(bounds.max);
            var c = _habitat.WorldToGrid(new Vector3(bounds.min.x, bounds.max.y, bounds.center.z));
            var d = _habitat.WorldToGrid(new Vector3(bounds.max.x, bounds.min.y, bounds.center.z));
            var viewMin = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            var viewMax = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
            var view = Rect.MinMaxRect(viewMin.x, viewMin.y, viewMax.x, viewMax.y);
            var halfView = Vector2.Max(view.size * 0.5f, Vector2.one / 16f);
            var low = viewMin - Vector2.one * ViewPadding;
            var high = viewMax + Vector2.one * ViewPadding;

            int minX = Mathf.Max(0, Mathf.FloorToInt(low.x / _sectorSize));
            int minY = Mathf.Max(0, Mathf.FloorToInt(low.y / _sectorSize));
            int maxX = Mathf.Min(_columns - 1, Mathf.FloorToInt(high.x / _sectorSize));
            int maxY = Mathf.Min(_rows - 1, Mathf.FloorToInt(high.y / _sectorSize));
            int count = 0;

            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                int index = y * _columns + x;
                if (!_searched[index])
                {
                    _swimmers[index] = FindSwimmer(x, y);
                    _searched[index] = true;
                }

                var swimmer = _swimmers[index];
                if (!swimmer.Valid || swimmer.HomeCenter.x < low.x || swimmer.HomeCenter.x > high.x ||
                    swimmer.HomeCenter.y < low.y || swimmer.HomeCenter.y > high.y) continue;

                var offset = swimmer.HomeCenter - view.center;
                float distance = new Vector2(offset.x / halfView.x, offset.y / halfView.y).sqrMagnitude;
                // Hysteresis: keep already-visible fish selected while panning to avoid abrupt pop-in/out.
                if (!view.Contains(swimmer.HomeCenter)) distance += 3f;
                else if (Array.IndexOf(_previous, index, 0, _previousCount) >= 0) distance -= 3f;

                int insert = count;
                while (insert > 0 && distance < _distances[insert - 1]) insert--;
                if (insert == _maxVisibleFish) continue;
                count = Mathf.Min(count + 1, _maxVisibleFish);
                for (int i = count - 1; i > insert; i--)
                {
                    _nearest[i] = _nearest[i - 1];
                    _distances[i] = _distances[i - 1];
                }
                _nearest[insert] = index;
                _distances[insert] = distance;
            }

            Array.Copy(_nearest, _previous, count);
            _previousCount = count;
            _renderer.enabled = count > 0;
            if (count == 0) return;

            if (dt > 0f)
            {
                _elapsed += dt;
                if (!_legacy1DRailPreview)
                {
                    int steps = Mathf.Max(1, Mathf.CeilToInt(dt / MaxSubstep));
                    float subDt = dt / steps;
                    for (int step = 0; step < steps; step++)
                        for (int i = 0; i < count; i++)
                            StepSwimmer(ref _swimmers[_nearest[i]], i, count, subDt);
                }
            }

            _vertices.Clear();
            _uvs.Clear();
            _poses.Clear();
            _anims.Clear();
            _looks.Clear();
            _colors.Clear();
            _triangles.Clear();

            for (int i = 0; i < count; i++)
            {
                if (_legacy1DRailPreview) AddLegacyFish(in _swimmers[_nearest[i]]);
                else AddFish(in _swimmers[_nearest[i]]);
            }

            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetUVs(1, _poses);
            _mesh.SetUVs(2, _anims);
            _mesh.SetUVs(3, _looks);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_triangles, 0, true);
            SyncMaterialUniforms();
        }

        void EnsureMeshComponents(Material sourceMat)
        {
            if (_mesh == null)
            {
                _mesh = new Mesh { name = "PixelFishShadows", hideFlags = HideFlags.HideAndDontSave };
                _mesh.MarkDynamic();
            }
            if (_meshFilter == null)
            {
                _meshFilter = GetComponent<MeshFilter>();
                if (_meshFilter == null) _meshFilter = gameObject.AddComponent<MeshFilter>();
                _meshFilter.sharedMesh = _mesh;
            }
            if (_renderer == null)
            {
                _renderer = GetComponent<MeshRenderer>();
                if (_renderer == null) _renderer = gameObject.AddComponent<MeshRenderer>();
                _renderer.sortingLayerName = _sortingLayerName;
                _renderer.sortingOrder = _sortingOrder;
                _renderer.shadowCastingMode = ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
                _renderer.lightProbeUsage = LightProbeUsage.Off;
                _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            if (_runtimeMaterial != null) DestroyImmediate(_runtimeMaterial);
            Shader fallback = Shader.Find("Unity2DGems/2D/Pixel Fish Shadow");
            _runtimeMaterial = sourceMat != null
                ? new Material(sourceMat) { hideFlags = HideFlags.HideAndDontSave }
                : (fallback != null ? new Material(fallback) { hideFlags = HideFlags.HideAndDontSave } : null);
            _renderer.sharedMaterial = _runtimeMaterial;
        }

        void SyncMaterialUniforms()
        {
            if (_runtimeMaterial == null) return;
            _runtimeMaterial.SetVector(AtlasGridProp, new Vector4(_atlasColumns, _atlasRows, _atlasColumns * _tilePixels, _atlasRows * _tilePixels));
            _runtimeMaterial.SetFloat(TilePixelsProp, _tilePixels);
            _runtimeMaterial.SetFloat(TimeProp, (float)_elapsed);

            var fieldTex = _habitat.WaterFieldTexture;
            if (fieldTex != null)
            {
                Vector3 o0 = _habitat.GridToWorld(new Vector2(-0.5f, -0.5f));
                Vector3 o1 = _habitat.GridToWorld(new Vector2(_habitat.Width - 0.5f, _habitat.Height - 0.5f));
                _runtimeMaterial.SetFloat(UseWaterFieldProp, 1f);
                _runtimeMaterial.SetTexture(WaterFieldProp, fieldTex);
                _runtimeMaterial.SetVector(GridOriginSizeProp, new Vector4(o0.x, o0.y, Mathf.Max(0.001f, o1.x - o0.x), Mathf.Max(0.001f, o1.y - o0.y)));
            }
            else
            {
                _runtimeMaterial.SetFloat(UseWaterFieldProp, 0f);
            }
        }

        int[] SlotsFor(WaterBodyKind kind)
        {
            if (kind == WaterBodyKind.Sea) return _seaSlots;
            if (kind == WaterBodyKind.River) return _riverSlots;
            if (kind == WaterBodyKind.Lake) return _lakeSlots;
            return Array.Empty<int>();
        }

        Swimmer FindSwimmer(int sectorX, int sectorY)
        {
            int seed = _habitat.Seed;
            int cells = _sectorSize * _sectorSize;
            int start = (int)(Hash01(sectorX, sectorY, seed + 41) * (cells - 1));
            int sequence = Mathf.Abs(sectorX + 2 * sectorY + seed);

            Swimmer best = default;
            float bestScore = -1f;
            Swimmer fallback = default;
            float fallbackScore = -1f;

            for (int i = 0; i < cells; i++)
            {
                int offset = (start + i * 17) % cells;
                int x = sectorX * _sectorSize + offset % _sectorSize;
                int y = sectorY * _sectorSize + offset / _sectorSize;
                var kind = _habitat.KindAt(x, y);
                var choices = SlotsFor(kind);
                if (choices.Length == 0) continue;

                int profileIdx = choices[sequence % choices.Length];
                if (TryCreateSwimmer(x, y, kind, profileIdx, seed, out var candidate, out float score))
                {
                    if (score > bestScore) { best = candidate; bestScore = score; }
                }
                else if (profileIdx != choices[0] && TryCreateSwimmer(x, y, kind, choices[0], seed, out var small, out float smallScore))
                {
                    if (smallScore > fallbackScore) { fallback = small; fallbackScore = smallScore; }
                }
            }

            return best.Valid ? best : fallback;
        }

        bool TryCreateSwimmer(int x, int y, WaterBodyKind kind, int profileIdx, int seed, out Swimmer swimmer, out float score)
        {
            swimmer = default;
            score = -1f;

            float scale = Mathf.Lerp(0.90f, 1.10f, Hash01(x, y, seed + 47));
            var profile = _profiles[profileIdx];
            var size = profile.WorldSize * scale;
            var center = new Vector2(x, y);
            float bodyMargin = Mathf.Clamp(Mathf.Min(size.x, size.y) * 0.36f, 0.22f, 0.36f);

            if (!IsWaterSafe(center, bodyMargin, kind)) return false;

            float bestSpan = 0f, minAxisSpan = float.MaxValue, sumClear = 0f, bestDirClear = 0f;
            int bestAxisIdx = 0, bestDirIdx = 0;
            for (int d = 0; d < 4; d++)
            {
                float cPos = MeasureOpenClearance(center, CompassDirs[d], MaxPatrolRadius, bodyMargin, kind);
                float cNeg = MeasureOpenClearance(center, CompassDirs[d + 4], MaxPatrolRadius, bodyMargin, kind);
                float span = cPos + cNeg;
                sumClear += span;
                if (span < minAxisSpan) minAxisSpan = span;
                if (span > bestSpan) { bestSpan = span; bestAxisIdx = d; }
                if (cPos > bestDirClear) { bestDirClear = cPos; bestDirIdx = d; }
                if (cNeg > bestDirClear) { bestDirClear = cNeg; bestDirIdx = d + 4; }
            }

            if (bestSpan < MinSwimSpan) return false;

            float axisAngle = bestAxisIdx * (Mathf.PI * 0.25f);
            var axisDir = new Vector2(Mathf.Cos(axisAngle), Mathf.Sin(axisAngle));
            if (!IsPoseSafe(center, axisDir, size, kind)) return false;

            float shoreDist = _habitat.ShoreDistanceAtGrid(center);
            float avgRadius = sumClear / 8f;
            float sectorCenterX = (x / _sectorSize + 0.5f) * _sectorSize;
            float sectorCenterY = (y / _sectorSize + 0.5f) * _sectorSize;
            float sectorOffset = Vector2.Distance(center, new Vector2(sectorCenterX, sectorCenterY));
            score = Mathf.Min(shoreDist, 2.2f) * 4.8f
                  + Mathf.Min(minAxisSpan, 2.4f) * 2.2f
                  + Mathf.Min(bestSpan, 4.5f) * 0.45f
                  - sectorOffset * 0.65f;

            uint rng = SeedHash(x, y, seed);
            var trait = profile.Trait;

            if (NextFloat(ref rng) < 0.5f) axisAngle = WrapAngle(axisAngle + Mathf.PI);
            float heading = axisAngle;
            if (minAxisSpan >= 2.2f && shoreDist > 1.75f)
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    float candidateAngle = WrapAngle((NextFloat(ref rng) * 2f - 1f) * Mathf.PI);
                    var candidateDir = new Vector2(Mathf.Cos(candidateAngle), Mathf.Sin(candidateAngle));
                    if (IsPoseSafe(center, candidateDir, size, kind) &&
                        MeasureOpenClearance(center, candidateDir, 1.35f, bodyMargin, kind) >= 0.95f)
                    {
                        heading = candidateAngle;
                        break;
                    }
                }
            }
            else
            {
                float jitter = (NextFloat(ref rng) * 2f - 1f) * 0.24f;
                float candidateAngle = WrapAngle(axisAngle + jitter);
                var candidateDir = new Vector2(Mathf.Cos(candidateAngle), Mathf.Sin(candidateAngle));
                heading = IsPoseSafe(center, candidateDir, size, kind) ? candidateAngle : bestDirIdx * (Mathf.PI * 0.25f);
            }

            bool startBurst = NextFloat(ref rng) < 0.48f;
            float stateDuration = startBurst
                ? Mathf.Lerp(trait.MinBurst, trait.MaxBurst, NextFloat(ref rng))
                : Mathf.Lerp(trait.MinGlide, trait.MaxGlide, NextFloat(ref rng));

            float depthPhase = NextFloat(ref rng) * Tau;
            float depthBase = Mathf.Clamp01(trait.DepthBias + (NextFloat(ref rng) * 2f - 1f) * 0.14f);
            float depth = Mathf.Clamp(depthBase + 0.18f * Mathf.Sin(depthPhase), 0.12f, 0.88f);

            float legacyTravel = Mathf.Clamp(Mathf.Min(
                MeasureOpenClearance(center, Vector2.right, 1.35f, bodyMargin, kind),
                MeasureOpenClearance(center, Vector2.left, 1.35f, bodyMargin, kind)), 0.35f, 1.25f);

            swimmer = new Swimmer
            {
                Valid = true,
                Kind = kind,
                ProfileIndex = profileIdx,
                HomeCenter = center,
                Position = center,
                Size = size,
                PatrolRadius = Mathf.Clamp(Mathf.Max(avgRadius, bestSpan * 0.45f) * 0.92f, 0.75f, MaxPatrolRadius),
                BaseOpacity = Mathf.Lerp(0.41f, 0.54f, Hash01(x, y, seed + 53)),
                PreferredAxis = axisAngle,
                Heading = heading,
                Speed = trait.BurstSpeed * (startBurst ? Mathf.Lerp(0.62f, 0.90f, NextFloat(ref rng)) : Mathf.Lerp(0.48f, 0.72f, NextFloat(ref rng))),
                WanderTurn = (NextFloat(ref rng) * 2f - 1f) * 0.32f,
                TurnPreference = NextFloat(ref rng) < 0.5f ? 1f : -1f,
                TailPhase = NextFloat(ref rng) * Tau,
                SwimAmp = startBurst ? trait.TailAmplitude * 0.85f : trait.TailAmplitude * 0.48f,
                BurstEnergy = startBurst ? 0.65f : 0.12f,
                Depth = depth,
                DepthPhase = depthPhase,
                DepthSpeed = Mathf.Lerp(0.18f, 0.34f, NextFloat(ref rng)),
                StateDuration = stateDuration,
                StateTimer = stateDuration * Mathf.Lerp(0.35f, 0.95f, NextFloat(ref rng)),
                State = startBurst ? SwimState.Burst : SwimState.Glide,
                Rng = rng,
                LegacyTravel = legacyTravel,
                LegacyAngularSpeed = Mathf.Lerp(0.62f, 0.88f, Hash01(x, y, seed + 61)) / legacyTravel,
            };
            return true;
        }

        void StepSwimmer(ref Swimmer s, int selfSlot, int activeCount, float dt)
        {
            var trait = _profiles[s.ProfileIndex].Trait;
            float bodyMargin = Mathf.Clamp(Mathf.Min(s.Size.x, s.Size.y) * 0.34f, 0.20f, 0.34f);

            // 1. Organic Burst -> Glide -> Hover propulsion state machine.
            s.StateTimer -= dt;
            if (s.StateTimer <= 0f)
            {
                if (s.State == SwimState.Burst)
                {
                    s.State = SwimState.Glide;
                    s.StateDuration = Mathf.Lerp(trait.MinGlide, trait.MaxGlide, NextFloat(ref s.Rng));
                    s.WanderTurn = (NextFloat(ref s.Rng) * 2f - 1f) * 0.42f;
                }
                else if (s.State == SwimState.Glide)
                {
                    if (NextFloat(ref s.Rng) < trait.HoverChance)
                    {
                        s.State = SwimState.Hover;
                        s.StateDuration = Mathf.Lerp(0.55f, 1.35f, NextFloat(ref s.Rng));
                        s.WanderTurn = (NextFloat(ref s.Rng) * 2f - 1f) * 0.22f;
                    }
                    else
                    {
                        s.State = SwimState.Burst;
                        s.StateDuration = Mathf.Lerp(trait.MinBurst, trait.MaxBurst, NextFloat(ref s.Rng));
                        s.WanderTurn = (NextFloat(ref s.Rng) * 2f - 1f) * 0.65f;
                    }
                }
                else
                {
                    s.State = SwimState.Burst;
                    s.StateDuration = Mathf.Lerp(trait.MinBurst, trait.MaxBurst, NextFloat(ref s.Rng));
                    s.WanderTurn = (NextFloat(ref s.Rng) * 2f - 1f) * 0.85f;
                    if (NextFloat(ref s.Rng) < 0.35f) s.TurnPreference = -s.TurnPreference;
                }
                s.StateTimer = s.StateDuration;
            }

            // 2. Five-ray 2D water feelers + smooth shore-distance gradient avoidance.
            var forward = new Vector2(Mathf.Cos(s.Heading), Mathf.Sin(s.Heading));
            var left = new Vector2(-forward.y, forward.x);
            float lookAhead = Mathf.Clamp(s.Size.x * 0.95f + s.Speed * 0.90f + 0.38f, 0.95f, 2.55f);

            float cAhead = MeasureOpenClearance(s.Position, forward, lookAhead, bodyMargin, s.Kind);
            float cLeft1 = MeasureOpenClearance(s.Position, Rotate(forward, 0.58f), lookAhead, bodyMargin, s.Kind);
            float cRight1 = MeasureOpenClearance(s.Position, Rotate(forward, -0.58f), lookAhead, bodyMargin, s.Kind);
            float cLeft2 = MeasureOpenClearance(s.Position, Rotate(forward, 1.24f), lookAhead * 0.85f, bodyMargin, s.Kind);
            float cRight2 = MeasureOpenClearance(s.Position, Rotate(forward, -1.24f), lookAhead * 0.85f, bodyMargin, s.Kind);

            float obstacleUrgency = Mathf.Clamp01(1f - cAhead / lookAhead);
            float steer = s.WanderTurn;

            if (obstacleUrgency > 0.04f)
            {
                float sideBias = (cLeft1 + 0.65f * cLeft2) - (cRight1 + 0.65f * cRight2);
                float turnSign = Mathf.Abs(sideBias) > 0.14f ? Mathf.Sign(sideBias) : s.TurnPreference;
                steer = turnSign * trait.TurnAgility * Mathf.Lerp(0.45f, 1.45f, obstacleUrgency);
                if (obstacleUrgency > 0.50f && s.State == SwimState.Hover)
                {
                    s.State = SwimState.Burst;
                    s.StateDuration = Mathf.Lerp(trait.MinBurst, trait.MaxBurst, NextFloat(ref s.Rng));
                    s.StateTimer = s.StateDuration;
                }
            }
            else
            {
                float shoreHere = _habitat.ShoreDistanceAtGrid(s.Position);
                if (shoreHere < 1.85f)
                {
                    float dLeft = _habitat.ShoreDistanceAtGrid(s.Position + left * 0.50f);
                    float dRight = _habitat.ShoreDistanceAtGrid(s.Position - left * 0.50f);
                    steer += Mathf.Clamp((dLeft - dRight) * 1.95f, -1.45f, 1.45f) * (1f - shoreHere / 1.85f);
                }

                var toHome = s.HomeCenter - s.Position;
                float homeDist = toHome.magnitude;
                if (homeDist > s.PatrolRadius)
                {
                    float pull = Mathf.Clamp01((homeDist - s.PatrolRadius) / 1.4f);
                    float delta = WrapAngle(Mathf.Atan2(toHome.y, toHome.x) - s.Heading);
                    steer += Mathf.Clamp(delta * 1.35f, -trait.TurnAgility, trait.TurnAgility) * pull;
                }
                else if (s.Kind == WaterBodyKind.River)
                {
                    float df = WrapAngle(s.PreferredAxis - s.Heading);
                    float dr = WrapAngle(s.PreferredAxis + Mathf.PI - s.Heading);
                    float channelDelta = Mathf.Abs(df) < Mathf.Abs(dr) ? df : dr;
                    steer += Mathf.Clamp(channelDelta * 0.35f, -0.35f, 0.35f);
                }
            }

            // Gentle separation so visible fish glide around each other cleanly.
            const float SeparationRadius = 2.0f;
            for (int otherIdx = 0; otherIdx < activeCount; otherIdx++)
            {
                if (otherIdx == selfSlot) continue;
                var away = s.Position - _swimmers[_nearest[otherIdx]].Position;
                float sqrDist = away.sqrMagnitude;
                if (sqrDist > 0.0004f && sqrDist < SeparationRadius * SeparationRadius)
                {
                    float dist = Mathf.Sqrt(sqrDist);
                    float closeness = 1f - dist / SeparationRadius;
                    float cross = forward.x * away.y - forward.y * away.x;
                    float approach = Vector2.Dot(forward, -away / dist);
                    steer += (cross >= 0f ? 1f : -1f) * closeness * (1.25f + Mathf.Max(0f, approach) * 1.45f) * trait.TurnAgility;
                }
            }

            float maxTurn = trait.TurnAgility * (obstacleUrgency > 0.55f ? 1.45f : 1.0f);
            float desiredTurn = Mathf.Clamp(steer, -maxTurn, maxTurn);
            s.TurnRate = Mathf.Lerp(s.TurnRate, desiredTurn, 1f - Mathf.Exp(-6.8f * dt));
            s.Heading = WrapAngle(s.Heading + s.TurnRate * dt);

            float targetBend = Mathf.Clamp(s.TurnRate / Mathf.Max(0.5f, trait.TurnAgility), -1.20f, 1.20f) * 0.185f;
            s.TurnBend = Mathf.Lerp(s.TurnBend, targetBend, 1f - Mathf.Exp(-8.5f * dt));

            // 3. Hydrodynamic burst-and-coast velocity + coupled tail wave.
            float progress = 1f - Mathf.Clamp01(s.StateTimer / Mathf.Max(0.05f, s.StateDuration));
            float thrust = s.State == SwimState.Burst ? (0.25f + 0.75f * Mathf.Sin(progress * Mathf.PI))
                         : (s.State == SwimState.Hover ? 0.07f : 0f);

            float turnRatio = Mathf.Clamp01(Mathf.Abs(s.TurnRate) / Mathf.Max(0.5f, trait.TurnAgility));
            float cornerTrim = Mathf.Lerp(1f, 0.62f, turnRatio * obstacleUrgency);
            float drag = s.State == SwimState.Hover ? trait.GlideDrag * 2.2f : trait.GlideDrag;

            s.Speed += thrust * (trait.BurstSpeed * 2.45f * cornerTrim) * dt;
            s.Speed *= Mathf.Exp(-drag * dt);
            float floorSpeed = s.State == SwimState.Hover ? 0.04f : trait.BurstSpeed * 0.20f;
            s.Speed = Mathf.Clamp(Mathf.Max(s.Speed, floorSpeed), 0.04f, trait.BurstSpeed * 1.15f);

            float tailFreq = s.State == SwimState.Burst
                ? Mathf.Lerp(9.5f, 15.2f, thrust)
                : (s.State == SwimState.Hover ? 3.8f : 4.6f + s.Speed * 3.0f);
            tailFreq += turnRatio * 3.2f;
            s.TailPhase = (s.TailPhase + tailFreq * dt) % (Tau * 64f);

            float targetAmp = s.State == SwimState.Burst
                ? trait.TailAmplitude * Mathf.Lerp(0.75f, 1.15f, thrust)
                : (s.State == SwimState.Hover ? trait.TailAmplitude * 0.36f : trait.TailAmplitude * Mathf.Lerp(0.40f, 0.62f, s.Speed / trait.BurstSpeed));
            targetAmp += turnRatio * 0.022f;
            s.SwimAmp = Mathf.Lerp(s.SwimAmp, targetAmp, 1f - Mathf.Exp(-8.0f * dt));

            float targetBurst = s.State == SwimState.Burst ? thrust : 0f;
            s.BurstEnergy = Mathf.Lerp(s.BurstEnergy, targetBurst, 1f - Mathf.Exp(-6.0f * dt));

            // 4. Advance position with rhythmic tail-stroke surge & strict nose-to-tail water bounds protection.
            forward = new Vector2(Mathf.Cos(s.Heading), Mathf.Sin(s.Heading));
            float stepDist = s.Speed * (1f + 0.09f * thrust * Mathf.Abs(Mathf.Sin(s.TailPhase))) * dt;
            var nextPos = s.Position + forward * stepDist;

            if (IsPoseSafe(nextPos, forward, s.Size, s.Kind))
            {
                s.Position = nextPos;
            }
            else if (IsWaterSafe(s.Position + forward * (stepDist * 0.40f), bodyMargin, s.Kind))
            {
                s.Position += forward * (stepDist * 0.40f);
                s.Speed *= 0.80f;
            }
            else
            {
                s.Speed *= 0.72f;
                float bestOpen = -1f, bestAngle = s.Heading + Mathf.PI * 0.5f * s.TurnPreference;
                for (int d = 0; d < CompassDirs.Length; d++)
                {
                    float c = MeasureOpenClearance(s.Position, CompassDirs[d], lookAhead, bodyMargin * 0.8f, s.Kind);
                    if (c > bestOpen) { bestOpen = c; bestAngle = d * (Mathf.PI * 0.25f); }
                }
                s.TurnRate = Mathf.Clamp(WrapAngle(bestAngle - s.Heading) * 3.2f, -maxTurn * 1.4f, maxTurn * 1.4f);
                s.Heading = WrapAngle(s.Heading + s.TurnRate * dt);
            }

            // 5. Slow organic vertical depth cycling (deeper in open basins, shallower near banks).
            s.DepthPhase = (s.DepthPhase + s.DepthSpeed * dt) % Tau;
            float shoreDepthFactor = Mathf.Clamp01((_habitat.ShoreDistanceAtGrid(s.Position) - 0.6f) / 2.6f);
            float targetDepth = Mathf.Clamp(
                Mathf.Lerp(0.18f, trait.DepthBias, 0.45f + 0.55f * shoreDepthFactor)
                + 0.20f * Mathf.Sin(s.DepthPhase) + 0.06f * Mathf.Sin(s.DepthPhase * 2.13f + 1.1f),
                0.10f, 0.88f);
            s.Depth = Mathf.Lerp(s.Depth, targetDepth, 1f - Mathf.Exp(-1.6f * dt));
        }

        float MeasureOpenClearance(Vector2 origin, Vector2 dir, float maxDistance, float margin, WaterBodyKind kind)
        {
            const float step = 0.20f;
            float clear = 0f;
            for (float d = step; d <= maxDistance + 0.001f; d += step)
            {
                float dist = Mathf.Min(d, maxDistance);
                if (!IsWaterSafe(origin + dir * dist, margin, kind)) break;
                clear = dist;
            }
            return clear;
        }

        bool IsPoseSafe(Vector2 pos, Vector2 forward, Vector2 size, WaterBodyKind kind)
        {
            if (_habitat.KindAt(Mathf.FloorToInt(pos.x + 0.5f), Mathf.FloorToInt(pos.y + 0.5f)) != kind) return false;
            if (!_habitat.IsWaterAtGrid(pos)) return false;
            var left = new Vector2(-forward.y, forward.x);
            return _habitat.IsWaterAtGrid(pos + forward * (size.x * 0.50f + 0.12f)) &&
                   _habitat.IsWaterAtGrid(pos - forward * (size.x * 0.48f + 0.08f)) &&
                   _habitat.IsWaterAtGrid(pos + left * (size.y * 0.40f + 0.08f)) &&
                   _habitat.IsWaterAtGrid(pos - left * (size.y * 0.40f + 0.08f));
        }

        bool IsWaterSafe(Vector2 p, float margin, WaterBodyKind kind)
        {
            if (_habitat.KindAt(Mathf.FloorToInt(p.x + 0.5f), Mathf.FloorToInt(p.y + 0.5f)) != kind) return false;
            if (!_habitat.IsWaterAtGrid(p)) return false;
            if (margin <= 0.01f) return true;
            return _habitat.IsWaterAtGrid(new Vector2(p.x - margin, p.y)) &&
                   _habitat.IsWaterAtGrid(new Vector2(p.x + margin, p.y)) &&
                   _habitat.IsWaterAtGrid(new Vector2(p.x, p.y - margin)) &&
                   _habitat.IsWaterAtGrid(new Vector2(p.x, p.y + margin));
        }

        void AddLegacyFish(in Swimmer s)
        {
            float phase = (float)((_elapsed * s.LegacyAngularSpeed + s.DepthPhase) % Tau);
            var center = s.HomeCenter;
            center.x = Mathf.Round((center.x + Mathf.Sin(phase) * s.LegacyTravel) * LegacyPixelsPerTile) / LegacyPixelsPerTile;
            float facing = Mathf.Cos(phase) < 0f ? -1f : 1f;
            var along = Vector2.right * (facing * s.Size.x * 0.5f);
            var across = Vector2.up * (s.Size.y * 0.5f);
            int frame = (int)((_elapsed * 6.0 + s.DepthPhase) % 4.0);
            float legacyBend = (1 - Mathf.Abs(2 - frame)) * 0.025f;

            var profile = _profiles[s.ProfileIndex];
            var tile = new Vector2(profile.AtlasSlot % _atlasColumns, profile.AtlasSlot / _atlasColumns);
            var pose = new Vector4(profile.DorsalAxis.x, profile.DorsalAxis.y, tile.x, tile.y);
            var anim = new Vector4(0f, legacyBend, 0f, 0f);
            var color = new Color(1f, 1f, 1f, s.BaseOpacity);

            int v = _vertices.Count;
            AddVertex(center - along - across, Vector2.zero, in profile, pose, anim, Vector4.zero, color);
            AddVertex(center + along - across, Vector2.right, in profile, pose, anim, Vector4.zero, color);
            AddVertex(center + along + across, Vector2.one, in profile, pose, anim, Vector4.zero, color);
            AddVertex(center - along + across, Vector2.up, in profile, pose, anim, Vector4.zero, color);
            AddQuadTriangles(v);
        }

        void AddFish(in Swimmer s)
        {
            var profile = _profiles[s.ProfileIndex];
            var trait = profile.Trait;

            var forward = new Vector2(Mathf.Cos(s.Heading), Mathf.Sin(s.Heading));
            var left = new Vector2(-forward.y, forward.x);
            float flip = forward.x >= 0f ? 1f : -1f;
            var dorsalWorld = left * flip;

            // Smoothly narrow and symmetrize across North/South (cos(heading) -> 0) so 360-deg turns never flip or pop!
            float topDownBlend = 1f - SmoothStep(0.0f, 0.44f, Mathf.Abs(forward.x));
            float depthScale = Mathf.Lerp(1.04f, 0.88f, s.Depth);
            float halfLength = s.Size.x * 0.5f * depthScale;
            float halfWidth = s.Size.y * 0.5f * depthScale * Mathf.Lerp(1.0f, 0.54f, topDownBlend);

            var along = forward * halfLength;
            var across = dorsalWorld * (halfWidth * (1f + 2f * LateralPadUv));

            var tile = new Vector2(profile.AtlasSlot % _atlasColumns, profile.AtlasSlot / _atlasColumns);
            var pose = new Vector4(profile.DorsalAxis.x, profile.DorsalAxis.y, tile.x, tile.y);
            // Multiply signed lateral wave & C-bend by flip for C-infinity continuity across cos(heading)=0.
            var anim = new Vector4(s.TailPhase, flip * s.SwimAmp, flip * s.TurnBend, trait.WaveNumber);

            float bedFactor = Mathf.Lerp(1.0f, 0.25f, s.Depth);
            var bedWorld = new Vector2(0.065f, -0.095f) * bedFactor;
            float bedDu = (Vector2.Dot(bedWorld, forward) / Mathf.Max(0.2f, halfLength * 2f)) * profile.SourceSize.x;
            float bedDv = (Vector2.Dot(bedWorld, dorsalWorld) / Mathf.Max(0.2f, halfWidth * 2f)) * profile.SourceSize.y;

            float opacity = s.BaseOpacity * Mathf.Lerp(1.10f, 0.66f, s.Depth);
            var color = new Color(Mathf.Clamp01(0.5f + bedDu), Mathf.Clamp01(0.5f + bedDv), Mathf.Clamp01(s.BurstEnergy), opacity);

            float vLow = -LateralPadUv, vHigh = 1f + LateralPadUv;
            var lookLow = new Vector4(topDownBlend, s.Depth, profile.SignedLateral(vLow), trait.WaveExponent);
            var lookHigh = new Vector4(topDownBlend, s.Depth, profile.SignedLateral(vHigh), trait.WaveExponent);

            int v = _vertices.Count;
            AddVertex(s.Position - along - across, new Vector2(0f, vLow), in profile, pose, anim, lookLow, color);
            AddVertex(s.Position + along - across, new Vector2(1f, vLow), in profile, pose, anim, lookLow, color);
            AddVertex(s.Position + along + across, new Vector2(1f, vHigh), in profile, pose, anim, lookHigh, color);
            AddVertex(s.Position - along + across, new Vector2(0f, vHigh), in profile, pose, anim, lookHigh, color);
            AddQuadTriangles(v);
        }

        void AddVertex(Vector2 point, Vector2 uv, in FishSwimProfiles.Profile profile, Vector4 pose, Vector4 anim, Vector4 look, Color color)
        {
            _vertices.Add(_habitat.GridToWorld(point));
            var source = profile.Project(uv);
            _uvs.Add(new Vector3(source.x, source.y, uv.x));
            _poses.Add(pose);
            _anims.Add(anim);
            _looks.Add(look);
            _colors.Add(color);
        }

        void AddQuadTriangles(int v)
        {
            _triangles.Add(v); _triangles.Add(v + 1); _triangles.Add(v + 2);
            _triangles.Add(v); _triangles.Add(v + 2); _triangles.Add(v + 3);
        }

        static Bounds VisibleWorldBounds(Camera camera, float zPlane)
        {
            float dist = Mathf.Abs(zPlane - camera.transform.position.z);
            Vector3 bl = camera.ViewportToWorldPoint(new Vector3(0f, 0f, dist));
            Vector3 tr = camera.ViewportToWorldPoint(new Vector3(1f, 1f, dist));
            var b = new Bounds((bl + tr) * 0.5f, Vector3.zero);
            b.Encapsulate(bl);
            b.Encapsulate(tr);
            return b;
        }

        static Vector2 Rotate(Vector2 v, float rad)
        {
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        static float WrapAngle(float angle)
        {
            angle %= Tau;
            if (angle > Mathf.PI) angle -= Tau;
            if (angle < -Mathf.PI) angle += Tau;
            return angle;
        }

        static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        static float Hash01(int x, int y, int seed) => (SeedHash(x, y, seed) & 0x00FFFFFFu) / 16777216f;

        static uint SeedHash(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 ^ y * 668265263 ^ seed * 1442695041) | 1u;
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            return h == 0u ? 1u : h;
        }

        static float NextFloat(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) / 16777216f;
        }

        void OnDestroy()
        {
            if (_mesh != null) DestroyImmediate(_mesh);
            if (_runtimeMaterial != null) DestroyImmediate(_runtimeMaterial);
        }
    }
}

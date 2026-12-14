using UnityEngine;
using UnityEngine.Rendering;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>
    /// Drop-in zero-Light2D manager coordinating:
    /// 1) 2.5D RHalf Max-blended sun occlusion height buffer;
    /// 2) 4-tap PCF height-aware visibility globals for walls/roofs/ground;
    /// 3) Sprite-projected character ground shadows that fade cleanly inside shade;
    /// 4) 1/16-cell pixel-stepped building/prop contact shadows.
    /// </summary>
    [ExecuteAlways]
    public sealed class WorldSunOcclusion2D : MonoBehaviour
    {
        public static readonly int ShadowMapId = Shader.PropertyToID("_GemSunShadowMap");
        public static readonly int ShadowBoundsId = Shader.PropertyToID("_GemSunShadowBounds");
        public static readonly int ShadowSunId = Shader.PropertyToID("_GemSunShadowSun");
        public static readonly int HeightAxisId = Shader.PropertyToID("_GemSunHeightAxis");
        public static readonly int ReceiverPlaneId = Shader.PropertyToID("_GemReceiverPlane");
        public static readonly int ReceiverLiftId = Shader.PropertyToID("_GemReceiverLift");
        public static readonly int CharacterSunId = Shader.PropertyToID("_GemShadowSun");
        public static readonly int ShadowTintId = Shader.PropertyToID("_GemShadowTint");
        public static readonly int SunDirId = Shader.PropertyToID("_GemSunDirection");
        public static readonly int SunRadianceId = Shader.PropertyToID("_GemSunRadiance");
        public static readonly int AmbientColorId = Shader.PropertyToID("_GemAmbientColor");

        static readonly int OcclusionBoundsId = Shader.PropertyToID("_OcclusionBounds");
        static readonly int OcclusionSunId = Shader.PropertyToID("_OcclusionSun");
        static readonly int OcclusionTexId = Shader.PropertyToID("_MainTex");

        static bool s_staticDirty = true;
        public static void MarkStaticDirty() => s_staticDirty = true;

        [Header("Feature Toggles (Live A/B Comparison)")]
        public bool EnableSunOcclusion = true;
        public bool EnableCharacterGroundShadows = true;
        public bool EnableContactShadows = true;

        [Header("Solar Time & Geometry")]
        [Range(0f, 24f)] public float SolarHour = 15.8f;
        public bool AutoAdvanceTime = false;
        public float HoursPerSecond = 0.25f;
        [Range(1f, 5f)] public float MaxShadowLengthMultiple = 3f;

        [Header("Occlusion Map Quality")]
        [Range(8, 32)] public int OcclusionPixelsPerUnit = 16;
        [Range(0f, 0.35f)] public float DepthBias = 0.10f;
        [Range(0f, 1f)] public float OcclusionStrength = 0.85f;
        [Range(0f, 1f)] public float CharacterShadowOpacity = 0.85f;

        [Header("Pixel Contact Shadows")]
        [Range(8, 32)] public int SpritePixelsPerUnit = 16;
        [Range(0f, 4f)] public float ContactReachPixels = 2f;
        public int ContactSortingOrder = 5;

        [Header("Optional Materials (Auto-created from shaders if unassigned)")]
        [SerializeField] Material occlusionCasterMaterial;
        [SerializeField] Material characterShadowMaterial;
        [SerializeField] Material contactShadowMaterial;

        readonly OcclusionMeshBuilder _meshBuilder = new OcclusionMeshBuilder();
        MaterialPropertyBlock _cmdProps;
        CommandBuffer _cmd;
        RenderTexture _heightMap;
        ContactShadowBatch2D _contactBatch;

        Material _ownedOcclusionMat, _ownedCharacterMat, _ownedContactMat;
        Rect _lastRect;
        Vector2 _lastOffset;
        int _lastPpu = -1;
        float _lastReach = -1f;
        bool _lastContactEnabled;
        bool _mapDirty = true;

        public RenderTexture HeightMap => _heightMap;

        void OnEnable()
        {
            s_staticDirty = true;
            _mapDirty = true;
        }

        void OnDisable()
        {
            ClearGlobals();
            _contactBatch?.Dispose();
            _contactBatch = null;
            _meshBuilder.Dispose();
            _cmd?.Release();
            _cmd = null;
            if (_heightMap != null)
            {
                _heightMap.Release();
                DestroyObj(_heightMap);
                _heightMap = null;
            }
            DestroyOwnedMaterials();
        }

        void LateUpdate() => RefreshNow();

        /// <summary>Updates solar uniforms, rebuilds changed occlusion/contact batches, and syncs character ground shadows.</summary>
        public void RefreshNow()
        {
            if (Application.isPlaying && AutoAdvanceTime)
                SolarHour = (SolarHour + Time.deltaTime * HoursPerSecond) % 24f;

            SolarState2D sun = SunProjectionSolver2D.EvaluateCelestialSun(SolarHour);
            Vector2 offsetPerHeight = SunProjectionSolver2D.EvaluateOffsetPerHeight(
                sun.SunDirectionToLight, sun.ShadowStrength, MaxShadowLengthMultiple);

            // Global lighting uniforms for zero-Light2D scenes
            Shader.SetGlobalVector(SunDirId, new Vector4(sun.SunDirectionToLight.x, sun.SunDirectionToLight.y, sun.SunDirectionToLight.z, 0f));
            Shader.SetGlobalColor(SunRadianceId, sun.SunRadiance);
            Shader.SetGlobalColor(AmbientColorId, sun.AmbientColor);
            Shader.SetGlobalColor(ShadowTintId, sun.ShadowTint);
            Shader.SetGlobalVector(CharacterSunId, new Vector4(offsetPerHeight.x, offsetPerHeight.y, sun.ShadowStrength * CharacterShadowOpacity, 0f));

            Material occMat = ResolveMaterial(ref occlusionCasterMaterial, ref _ownedOcclusionMat, "Unity2DGems/2D/Height Occlusion Caster");
            Material chrMat = ResolveMaterial(ref characterShadowMaterial, ref _ownedCharacterMat, "Unity2DGems/2D/Character Ground Shadow");
            Material conMat = ResolveMaterial(ref contactShadowMaterial, ref _ownedContactMat, "Unity2DGems/2D/Contact Shadow");

            if (s_staticDirty)
            {
                RebuildStaticCasters();
                if (conMat != null)
                {
                    _contactBatch ??= new ContactShadowBatch2D(transform, conMat, ContactSortingOrder);
                    _contactBatch.Rebuild(OcclusionCaster2D.Active, SpritePixelsPerUnit, ContactReachPixels, EnableContactShadows);
                    _lastPpu = SpritePixelsPerUnit;
                    _lastReach = ContactReachPixels;
                    _lastContactEnabled = EnableContactShadows;
                }
                s_staticDirty = false;
                _mapDirty = true;
            }
            else if (conMat != null && (_lastPpu != SpritePixelsPerUnit || !Mathf.Approximately(_lastReach, ContactReachPixels) || _lastContactEnabled != EnableContactShadows))
            {
                _contactBatch ??= new ContactShadowBatch2D(transform, conMat, ContactSortingOrder);
                _contactBatch.Rebuild(OcclusionCaster2D.Active, SpritePixelsPerUnit, ContactReachPixels, EnableContactShadows);
                _lastPpu = SpritePixelsPerUnit;
                _lastReach = ContactReachPixels;
                _lastContactEnabled = EnableContactShadows;
            }

            if (EnableSunOcclusion && occMat != null && sun.ShadowStrength > 0.005f && _meshBuilder.Batches.Count > 0)
            {
                RenderOcclusionMap(occMat, offsetPerHeight, sun.ShadowStrength);
            }
            else
            {
                Shader.SetGlobalVector(ShadowSunId, Vector4.zero);
            }

            foreach (var chr in CharacterShadow2D.Active)
            {
                if (chr != null && chr.isActiveAndEnabled)
                    chr.SyncShadow(chrMat, offsetPerHeight, EnableCharacterGroundShadows);
            }
        }

        void RebuildStaticCasters()
        {
            _meshBuilder.Clear();
            foreach (var caster in OcclusionCaster2D.Active)
            {
                if (caster == null || !caster.isActiveAndEnabled) continue;
                caster.ApplyReceiverProperties();
                if (caster.CastSunOcclusion)
                    _meshBuilder.AddSpriteCaster(caster.Renderer, caster.GetReceiverPlane());
            }
            _meshBuilder.Upload();
        }

        void RenderOcclusionMap(Material occMat, Vector2 offset, float sunStrength)
        {
#if UNITY_2022_2_OR_NEWER
            Camera cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
#else
            Camera cam = Camera.main != null ? Camera.main : FindObjectOfType<Camera>();
#endif
            Rect worldRect = ComputeCameraBounds(cam);
            int ppu = Mathf.Clamp(OcclusionPixelsPerUnit * 2, 16, 64);
            const int maxTex = 2048;
            while (ppu > 8 && Mathf.Max(worldRect.width, worldRect.height) * ppu > maxTex)
                ppu /= 2;

            int w = Mathf.Clamp(Mathf.RoundToInt(worldRect.width * ppu), 32, maxTex);
            int h = Mathf.Clamp(Mathf.RoundToInt(worldRect.height * ppu), 32, maxTex);

            if (_heightMap == null || _heightMap.width != w || _heightMap.height != h)
            {
                if (_heightMap != null) { _heightMap.Release(); DestroyObj(_heightMap); }
                var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
                _heightMap = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.Linear)
                {
                    name = "GemSunOcclusion25D",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _heightMap.Create();
                _mapDirty = true;
            }

            var boundsVec = new Vector4(worldRect.xMin, worldRect.yMin, 1f / worldRect.width, 1f / worldRect.height);
            if (_mapDirty || worldRect != _lastRect || (offset - _lastOffset).sqrMagnitude > 1e-6f)
            {
                _cmd ??= new CommandBuffer { name = "Unity2DGems_Occlusion25D" };
                _cmdProps ??= new MaterialPropertyBlock();
                _cmd.Clear();
                _cmd.SetRenderTarget(_heightMap);
                _cmd.ClearRenderTarget(false, true, Color.clear);

                foreach (var batch in _meshBuilder.Batches)
                {
                    if (batch.Vertices.Count == 0) continue;
                    Bounds proj = SunProjectionSolver2D.ExtrudedBounds(batch.GroundBounds, offset * batch.MaxHeight);
                    if (proj.max.x < worldRect.xMin || proj.min.x > worldRect.xMax || proj.max.y < worldRect.yMin || proj.min.y > worldRect.yMax)
                        continue;

                    _cmdProps.Clear();
                    _cmdProps.SetTexture(OcclusionTexId, batch.Texture);
                    _cmdProps.SetVector(OcclusionBoundsId, boundsVec);
                    _cmdProps.SetVector(OcclusionSunId, new Vector4(offset.x, offset.y, 0f, 0f));
                    _cmd.DrawMesh(batch.Mesh, Matrix4x4.identity, occMat, 0, 0, _cmdProps);
                }

                Graphics.ExecuteCommandBuffer(_cmd);
                _lastRect = worldRect;
                _lastOffset = offset;
                _mapDirty = false;
            }

            Shader.SetGlobalTexture(ShadowMapId, _heightMap);
            Shader.SetGlobalVector(ShadowBoundsId, boundsVec);
            Shader.SetGlobalVector(ShadowSunId, new Vector4(offset.x, offset.y, DepthBias, Mathf.Clamp01(OcclusionStrength * sunStrength)));
            Shader.SetGlobalVector(HeightAxisId, new Vector4(0f, 1f, w, h));
        }

        Rect ComputeCameraBounds(Camera cam)
        {
            var b = new Bounds(transform.position, new Vector3(16f, 16f, 0f));
            bool has = false;
            if (cam != null && cam.orthographic)
            {
                float zDist = Mathf.Abs(cam.transform.position.z);
                for (int c = 0; c < 4; c++)
                {
                    Vector3 p = cam.ViewportToWorldPoint(new Vector3(c & 1, c >> 1, zDist));
                    if (!has) { b = new Bounds(new Vector3(p.x, p.y, 0f), Vector3.zero); has = true; }
                    else b.Encapsulate(new Vector3(p.x, p.y, 0f));
                }
            }
            float margin = Mathf.Max(4f, _meshBuilder.MaximumHeight * (MaxShadowLengthMultiple + 1f) + 2f);
            b.Expand(new Vector3(margin * 2f, margin * 2f, 0f));

            // Snap outward to 4-unit grid so small camera pans reuse the cached occlusion texture cleanly.
            float x0 = Mathf.Floor(b.min.x / 4f) * 4f;
            float y0 = Mathf.Floor(b.min.y / 4f) * 4f;
            float x1 = Mathf.Ceil(b.max.x / 4f) * 4f;
            float y1 = Mathf.Ceil(b.max.y / 4f) * 4f;
            return new Rect(x0, y0, Mathf.Max(4f, x1 - x0), Mathf.Max(4f, y1 - y0));
        }

        static Material ResolveMaterial(ref Material explicitMat, ref Material ownedMat, string shaderName)
        {
            if (explicitMat != null) return explicitMat;
            if (ownedMat != null) return ownedMat;
            Shader s = Shader.Find(shaderName);
            if (s == null) return null;
            ownedMat = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            return ownedMat;
        }

        void ClearGlobals()
        {
            Shader.SetGlobalTexture(ShadowMapId, null);
            Shader.SetGlobalVector(ShadowSunId, Vector4.zero);
            Shader.SetGlobalVector(CharacterSunId, Vector4.zero);
        }

        void DestroyOwnedMaterials()
        {
            DestroyObj(_ownedOcclusionMat);
            DestroyObj(_ownedCharacterMat);
            DestroyObj(_ownedContactMat);
            _ownedOcclusionMat = _ownedCharacterMat = _ownedContactMat = null;
        }

        static void DestroyObj(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}

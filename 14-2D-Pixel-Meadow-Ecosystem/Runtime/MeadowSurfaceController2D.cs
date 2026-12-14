using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Gen 2 + Gen 4 Global Shader Controller:
    /// packs dual-scale fertility/warmth weights into _MeadowOccupancyMap.b (blue channel)
    /// and updates traveling wind gusts plus daylight/dusk atmosphere uniforms.
    /// </summary>
    [ExecuteAlways]
    public sealed class MeadowSurfaceController2D : MonoBehaviour
    {
        public static readonly int OccupancyMapId = Shader.PropertyToID("_MeadowOccupancyMap");
        public static readonly int GridParamsId = Shader.PropertyToID("_MeadowGridParams");
        public static readonly int WindId = Shader.PropertyToID("_MeadowWind");
        public static readonly int WeatherId = Shader.PropertyToID("_MeadowWeather");
        public static readonly int GrassWarmthId = Shader.PropertyToID("_MeadowGrassWarmth");
        public static readonly int FoliageWarmthId = Shader.PropertyToID("_MeadowFoliageWarmth");
        public static readonly int SunDirId = Shader.PropertyToID("_MeadowSunDirection");
        public static readonly int SunRadianceId = Shader.PropertyToID("_MeadowSunRadiance");
        public static readonly int AmbientColorId = Shader.PropertyToID("_MeadowAmbientColor");

        [Header("Gen 2: Blue-Channel Fertility Warmth")]
        [Range(0f, 1.5f)] public float GrassWarmth = 0.90f;
        [Range(0f, 1.5f)] public float FoliageWarmth = 0.85f;
        public float RegionScale = 12f;

        [Header("Gen 4: Shared Ground Wind")]
        public bool EnableWind = true;
        [Range(0f, 2f)] public float WindStrength = 0.85f;
        [Range(0f, 2f)] public float GustStrength = 0.70f;
        public float WindSpeed = 1.0f;

        [Header("Day / Dusk Cycle")]
        [Range(0f, 24f)] public float SolarHour = 14.5f;
        public bool AutoAdvanceTime = false;
        public float HoursPerSecond = 0.25f;

        Texture2D _occupancyTex;
        Color32[] _pixels;
        int _texW, _texH, _lastSeed = int.MinValue;
        float _windTime;
        IMeadowTerrainQuery _boundGrid;
        Vector2 _gridOrigin;

        public Texture2D OccupancyTexture => _occupancyTex;

        public void BindGrid(IMeadowTerrainQuery grid, Vector2 gridOrigin = default)
        {
            _boundGrid = grid;
            _gridOrigin = gridOrigin;
            if (grid != null) RebuildOccupancyMap(grid.Width, grid.Height, grid.Seed);
        }

        public void RebuildOccupancyMap(int width, int height, int seed)
        {
            width = Mathf.Max(1, width);
            height = Mathf.Max(1, height);
            if (_occupancyTex == null || _texW != width || _texH != height || _lastSeed != seed)
            {
                if (_occupancyTex != null) DestroyObj(_occupancyTex);
                _texW = width;
                _texH = height;
                _lastSeed = seed;
                _occupancyTex = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    name = "MeadowOccupancyMap"
                };
                _pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    byte b = MeadowNoise2D.DryGrassWeight(seed, x, y, RegionScale);
                    _pixels[y * width + x] = new Color32(0, 0, b, 255);
                }
                _occupancyTex.SetPixels32(_pixels);
                _occupancyTex.Apply(false, false);
            }
            ApplyUniforms();
        }

        void Update()
        {
            float dt = Application.isPlaying ? Time.deltaTime : 0f;
            StepTime(dt);
            ApplyUniforms();
        }

        public void StepTime(float dt)
        {
            if (dt > 0f)
            {
                _windTime += dt * WindSpeed;
                if (AutoAdvanceTime) SolarHour = (SolarHour + dt * HoursPerSecond) % 24f;
            }
        }

        public void ApplyUniforms()
        {
            if (_occupancyTex != null)
            {
                Shader.SetGlobalTexture(OccupancyMapId, _occupancyTex);
                Shader.SetGlobalVector(GridParamsId, new Vector4(_gridOrigin.x, _gridOrigin.y, 1f / _texW, 1f / _texH));
            }
            else if (_boundGrid != null)
            {
                RebuildOccupancyMap(_boundGrid.Width, _boundGrid.Height, _boundGrid.Seed);
            }

            Shader.SetGlobalFloat(GrassWarmthId, GrassWarmth);
            Shader.SetGlobalFloat(FoliageWarmthId, FoliageWarmth);
            Shader.SetGlobalVector(WindId, new Vector4(_windTime, WindStrength, GustStrength, EnableWind ? 1f : 0f));
            Shader.SetGlobalVector(WeatherId, new Vector4(0f, _windTime, _boundGrid != null ? _boundGrid.Seed & 4095 : 17, 0f));

            EvaluateSky(SolarHour, out Vector3 sunDir, out Color sunCol, out Color ambCol);
            Shader.SetGlobalVector(SunDirId, new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            Shader.SetGlobalColor(SunRadianceId, sunCol);
            Shader.SetGlobalColor(AmbientColorId, ambCol);
        }

        static void EvaluateSky(float hour24, out Vector3 dir, out Color sun, out Color amb)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            if (h >= 5.5f && h <= 19.0f)
            {
                float u = (h - 5.5f) / 13.5f;
                float az = Mathf.Lerp(-72f, 72f, u) * Mathf.Deg2Rad;
                float el = Mathf.Sin(u * Mathf.PI);
                float fade = Mathf.SmoothStep(0f, 1f, Mathf.Min(u * 5f, (1f - u) * 5f));
                dir = new Vector3(-Mathf.Sin(az), -Mathf.Lerp(0.18f, 0.52f, 1f - el * 0.65f), Mathf.Lerp(0.32f, 1.35f, el)).normalized;
                sun = Color.Lerp(new Color(1.0f, 0.56f, 0.28f), new Color(1.0f, 0.96f, 0.88f), Mathf.SmoothStep(0f, 0.65f, el)) * (0.56f * fade);
                amb = Color.Lerp(new Color(0.34f, 0.36f, 0.48f), new Color(0.64f, 0.68f, 0.72f), el);
                return;
            }
            dir = new Vector3(-0.32f, -0.38f, 0.92f).normalized;
            sun = new Color(0.16f, 0.22f, 0.38f) * 0.28f;
            amb = new Color(0.18f, 0.22f, 0.36f);
        }

        void OnDisable()
        {
            Shader.SetGlobalFloat(GrassWarmthId, 0f);
            Shader.SetGlobalFloat(FoliageWarmthId, 0f);
            Shader.SetGlobalVector(WindId, Vector4.zero);
            if (_occupancyTex != null) { DestroyObj(_occupancyTex); _occupancyTex = null; }
        }

        static void DestroyObj(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }
    }
}

using UnityEngine;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>
    /// Zero-asset procedural sandbox for verifying 2.5D height occlusion,
    /// pixel contact shadows, and dynamic character ground shadows in an empty URP 2D scene.
    /// </summary>
    public sealed class ShadowOcclusionDemoBootstrap : MonoBehaviour
    {
        public bool AnimateWalkAndSun = true;
        WorldSunOcclusion2D _controller;
        Transform _walker;
        float _walkPhase;

        void Start()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("DemoCamera", typeof(Camera));
                cam = camGo.GetComponent<Camera>();
                cam.tag = "MainCamera";
            }
            cam.orthographic = true;
            cam.orthographicSize = 5.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.transform.position = new Vector3(0f, 1.0f, -10f);
            cam.backgroundColor = new Color(0.28f, 0.44f, 0.28f, 1f);

            Shader litShader = Shader.Find("Unity2DGems/2D/Sprite Lit Occlusion");
            var litMat = new Material(litShader) { hideFlags = HideFlags.HideAndDontSave };

            _controller = new GameObject("WorldSunOcclusion2D").AddComponent<WorldSunOcclusion2D>();
            _controller.SolarHour = 15.8f;
            _controller.AutoAdvanceTime = AnimateWalkAndSun;
            _controller.HoursPerSecond = 0.45f;

            // Ground lawn plane
            var groundGo = new GameObject("GroundLawn", typeof(SpriteRenderer));
            var groundSr = groundGo.GetComponent<SpriteRenderer>();
            groundSr.sprite = CreateSolidSprite(16, 16, new Color(0.42f, 0.64f, 0.36f), Vector2.one * 0.5f, 1f);
            groundSr.sharedMaterial = litMat;
            groundSr.sortingOrder = 0;
            groundGo.transform.localScale = new Vector3(2f, 1.5f, 1f);

            // Tall cottage occluder (casts 2.5D shadow onto lawn and taller than shorter fence)
            var house = CreateCaster("DemoCottage", new Vector3(-1.4f, 1.1f, 0f), 48, 48,
                new Color(0.76f, 0.42f, 0.31f), new Color(0.84f, 0.78f, 0.66f), height: 2.8f, litMat, 12);
            house.CustomFootprintSize = new Vector2(3.0f, 0.55f);

            // Shorter crate occluder (cannot shadow taller roof ridge)
            CreateCaster("LowCrate", new Vector3(2.2f, 0.5f, 0f), 16, 16,
                new Color(0.62f, 0.46f, 0.28f), new Color(0.54f, 0.38f, 0.22f), height: 0.9f, litMat, 10);

            // Walking explorer wearing Sprite Ground Shadow
            var charGo = new GameObject("DemoExplorer", typeof(SpriteRenderer), typeof(CharacterShadow2D));
            var charSr = charGo.GetComponent<SpriteRenderer>();
            charSr.sprite = CreateCharacterSprite();
            charSr.sharedMaterial = litMat;
            charSr.sortingOrder = 14;
            _walker = charGo.transform;
            _walker.position = new Vector3(-3.8f, -0.35f, 0f);
        }

        void Update()
        {
            if (!AnimateWalkAndSun || _walker == null) return;
            _walkPhase += Time.deltaTime * 0.55f;
            float x = Mathf.Sin(_walkPhase) * 4.2f;
            float y = -0.55f + Mathf.Cos(_walkPhase * 1.4f) * 1.35f;
            _walker.position = new Vector3(x, y, 0f);
            var sr = _walker.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.sortingOrder = Mathf.RoundToInt(20f - y * 10f);
                sr.flipX = Mathf.Cos(_walkPhase) < 0f;
            }
        }

        static OcclusionCaster2D CreateCaster(string name, Vector3 pos, int pxW, int pxH, Color topCol, Color wallCol, float height, Material mat, int order)
        {
            var go = new GameObject(name, typeof(SpriteRenderer), typeof(OcclusionCaster2D));
            go.transform.position = pos;
            var sr = go.GetComponent<SpriteRenderer>();
            sr.sprite = CreateBuildingSprite(pxW, pxH, topCol, wallCol);
            sr.sharedMaterial = mat;
            sr.sortingOrder = order;

            var caster = go.GetComponent<OcclusionCaster2D>();
            caster.Height = height;
            return caster;
        }

        static Sprite CreateSolidSprite(int w, int h, Color col, Vector2 pivot, float ppu)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = col;
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), pivot, ppu);
        }

        static Sprite CreateBuildingSprite(int w, int h, Color roofCol, Color wallCol)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool border = x == 0 || x == w - 1 || y == 0 || y == h - 1;
                    Color c = y > h * 0.45f ? roofCol : wallCol;
                    if (border) c *= 0.62f;
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0f), 16f);
        }

        static Sprite CreateCharacterSprite()
        {
            int w = 16, h = 24;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    if (y >= 17 && y <= 21 && x >= 4 && x <= 11) c = new Color(0.84f, 0.71f, 0.44f, 1f); // hat
                    else if (y >= 12 && y <= 16 && x >= 5 && x <= 10) c = new Color(0.95f, 0.80f, 0.68f, 1f); // face
                    else if (y >= 5 && y <= 11 && x >= 5 && x <= 10) c = new Color(0.32f, 0.56f, 0.42f, 1f); // tunic
                    else if (y >= 0 && y <= 4 && (x == 6 || x == 7 || x == 9 || x == 10)) c = new Color(0.36f, 0.25f, 0.18f, 1f); // boots
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0f), 16f);
        }
    }
}

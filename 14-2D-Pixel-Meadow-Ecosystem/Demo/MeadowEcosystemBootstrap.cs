using System;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Zero-asset procedural sandbox demonstrating all 4 evolutionary generations of the Pixel Meadow Ecosystem:
    /// 1) Dual-Grid 2px perspective north/south bevel relief;
    /// 2) Blue-channel fertility/warmth shift preserving painted highlights;
    /// 3) 16x16 chunked zero-save rooted tufts &amp; 9-species wildflower patches that cleanly yield under stone pavers;
    /// 4) Alpha 1..128 shared ground breeze bending + day butterflies &amp; twilight fireflies.
    /// </summary>
    public sealed class MeadowEcosystemBootstrap : MonoBehaviour
    {
        public bool AnimateCycle = true;
        public bool PlaceStonePlazaOnStart = false;

        SimpleMeadowGrid _grid;
        MeadowSurfaceController2D _surface;
        MeadowDetailSpawner2D _meadow;
        MeadowAmbientLife2D _ambient;

        Tilemap _groundMap, _dualBevelMap, _floorMap;
        Texture2D _dualAtlasTex, _waterTex, _stoneTex;
        Sprite[] _dualSprites;
        Tile[] _dualTiles;
        Tile _waterTile, _dirtTile, _stoneTile;
        Material _groundMat, _foliageMat;

        const int GridW = 36, GridH = 24;
        static readonly int[] MaskToPhysical = { 0, 12, 1, 15, 3, 7, 8, 14, 4, 2, 13, 9, 5, 11, 6, 10 };

        public SimpleMeadowGrid Grid => _grid;
        public MeadowDetailSpawner2D Meadow => _meadow;
        public MeadowSurfaceController2D Surface => _surface;
        public MeadowAmbientLife2D Ambient => _ambient;

        void Start()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var cgo = new GameObject("MeadowDemoCamera", typeof(Camera));
                cam = cgo.GetComponent<Camera>();
                cam.tag = "MainCamera";
            }
            cam.orthographic = true;
            cam.orthographicSize = 7.2f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.16f, 0.21f, 1f);
            cam.transform.position = new Vector3(GridW * 0.5f, GridH * 0.5f, -10f);

            BuildGridWorld();
            CreateMaterials();
            BuildTilemaps();

            _surface = new GameObject("MeadowSurfaceController2D").AddComponent<MeadowSurfaceController2D>();
            _surface.BindGrid(_grid, Vector2.zero);
            _surface.SolarHour = 14.4f;
            _surface.AutoAdvanceTime = AnimateCycle;
            _surface.HoursPerSecond = 0.40f;
            _surface.ApplyUniforms();

            _meadow = new GameObject("MeadowDetailSpawner2D").AddComponent<MeadowDetailSpawner2D>();
            _meadow.SortingOrder = 10;
            _meadow.CellOriginOffset = new Vector2(0.5f, 0.5f);
            _meadow.Initialize(_grid, _foliageMat);

            _ambient = new GameObject("MeadowAmbientLife2D").AddComponent<MeadowAmbientLife2D>();
            _ambient.SortingOrder = 25;
            _ambient.Initialize(_grid, _meadow, _foliageMat, null);

            if (PlaceStonePlazaOnStart)
                SetFloorPlaza(true);
        }

        void Update()
        {
            if (_surface == null || _ambient == null) return;
            if (AnimateCycle)
                _ambient.Step(Camera.main, Time.deltaTime, _surface.SolarHour);
        }

        public void StepSimulation(float dt)
        {
            _surface?.StepTime(dt);
            _surface?.ApplyUniforms();
            _meadow?.Sync();
            _ambient?.Step(Camera.main, dt, _surface != null ? _surface.SolarHour : 14.5f);
        }

        public void SetFloorPlaza(bool placed)
        {
            if (_grid == null || _floorMap == null) return;
            for (int y = 9; y <= 14; y++)
            for (int x = 14; x <= 21; x++)
            {
                _grid.SetOccupied(x, y, placed);
                _floorMap.SetTile(new Vector3Int(x, y, 0), placed ? _stoneTile : null);
            }
            _meadow?.Sync();
        }

        void BuildGridWorld()
        {
            _grid = new SimpleMeadowGrid(GridW, GridH, seed: 202612, season: 0);
            for (int y = 0; y < GridH; y++)
            for (int x = 0; x < GridW; x++)
            {
                // Pond in bottom-right
                float pd = Vector2.Distance(new Vector2(x, y), new Vector2(28.5f, 5.5f));
                if (pd < 4.3f) { _grid.SetGround(x, y, MeadowGroundKind.Water); continue; }

                // Winding bare earth path
                float pathCenterY = 12f + Mathf.Sin(x * 0.25f) * 3.2f;
                if (Mathf.Abs(y - pathCenterY) < 1.15f && x < 24)
                {
                    _grid.SetGround(x, y, MeadowGroundKind.Dirt);
                    continue;
                }

                bool blooming = MeadowNoise2D.ValueNoise(_grid.Seed, x, y, 7f, 19) > 0.52f;
                _grid.SetGround(x, y, blooming ? MeadowGroundKind.FlowerMeadow : MeadowGroundKind.Grass);
            }
        }

        void CreateMaterials()
        {
            var sh = Shader.Find("Unity2DGems/2D/Meadow Terrain & Foliage");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
            _groundMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, name = "DemoMeadowGroundMat" };
            if (_groundMat.HasProperty("_SampleGroundWarmth")) _groundMat.SetFloat("_SampleGroundWarmth", 1f);

            _foliageMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, name = "DemoMeadowFoliageMat" };
            if (_foliageMat.HasProperty("_SampleGroundWarmth")) _foliageMat.SetFloat("_SampleGroundWarmth", 1f);
        }

        void BuildTilemaps()
        {
            var gridGo = new GameObject("WorldTileGrid", typeof(Grid));
            gridGo.transform.SetParent(transform, false);

            _groundMap = MakeMap("BaseEarthWater", gridGo.transform, Vector3.zero, 0, _groundMat);
            _dualBevelMap = MakeMap("DualGridGrassBevel", gridGo.transform, new Vector3(-0.5f, -0.5f, 0f), 2, _groundMat);
            _floorMap = MakeMap("StonePlazaFloors", gridGo.transform, Vector3.zero, 4, _groundMat);

            // Base tiles
            _dirtTile = MakeSolidTile(new Color32(142, 114, 82, 255), new Color32(126, 98, 70, 255), ref _waterTex, 101);
            _waterTile = MakeSolidTile(new Color32(76, 146, 178, 255), new Color32(64, 132, 166, 255), ref _waterTex, 202);
            _stoneTile = MakeStoneTile(ref _stoneTex);

            _dualAtlasTex = MeadowBevelCompose2D.GenerateProceduralDualAtlas(applyBevel: true);
            _dualSprites = new Sprite[16];
            _dualTiles = new Tile[16];
            for (int slot = 0; slot < 16; slot++)
            {
                int col = slot % 4, rowBottom = slot / 4;
                var rect = new Rect(col * 16, rowBottom * 16, 16, 16);
                _dualSprites[slot] = Sprite.Create(_dualAtlasTex, rect, new Vector2(0.5f, 0.5f), 16f, 0, SpriteMeshType.FullRect);
                _dualTiles[slot] = ScriptableObject.CreateInstance<Tile>();
                _dualTiles[slot].hideFlags = HideFlags.HideAndDontSave;
                _dualTiles[slot].sprite = _dualSprites[slot];
            }

            // Fill base ground
            for (int y = 0; y < GridH; y++)
            for (int x = 0; x < GridW; x++)
            {
                var k = _grid.GetGround(x, y);
                _groundMap.SetTile(new Vector3Int(x, y, 0), k == MeadowGroundKind.Water ? _waterTile : _dirtTile);
            }

            // Paint -0.5 shifted DualGrid grass layer
            for (int y = 0; y <= GridH; y++)
            for (int x = 0; x <= GridW; x++)
            {
                bool g00 = IsGrassAt(x - 1, y - 1);
                bool g10 = IsGrassAt(x, y - 1);
                bool g01 = IsGrassAt(x - 1, y);
                bool g11 = IsGrassAt(x, y);
                int mask = (g00 ? 1 : 0) | (g10 ? 2 : 0) | (g01 ? 4 : 0) | (g11 ? 8 : 0);
                if (mask == 0) continue;
                int slot = MaskToPhysical[mask];
                _dualBevelMap.SetTile(new Vector3Int(x, y, 0), _dualTiles[slot]);
            }
        }

        bool IsGrassAt(int x, int y)
        {
            var g = _grid.GetGround(x, y);
            return g == MeadowGroundKind.Grass || g == MeadowGroundKind.FlowerMeadow;
        }

        static Tilemap MakeMap(string name, Transform parent, Vector3 localPos, int order, Material mat)
        {
            var go = new GameObject(name, typeof(Tilemap), typeof(TilemapRenderer));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tr = go.GetComponent<TilemapRenderer>();
            tr.sortingOrder = order;
            if (mat != null) tr.sharedMaterial = mat;
            return go.GetComponent<Tilemap>();
        }

        static Tile MakeSolidTile(Color32 main, Color32 accent, ref Texture2D keepTex, int salt)
        {
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color32[256];
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                px[y * 16 + x] = (MeadowNoise2D.Hash(salt, x, y, 3) % 8 == 0) ? accent : main;
            tex.SetPixels32(px);
            tex.Apply(false, false);
            keepTex = tex;
            var sp = Sprite.Create(tex, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f, 0, SpriteMeshType.FullRect);
            var t = ScriptableObject.CreateInstance<Tile>();
            t.hideFlags = HideFlags.HideAndDontSave;
            t.sprite = sp;
            return t;
        }

        static Tile MakeStoneTile(ref Texture2D keepTex)
        {
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color32[256];
            var light = new Color32(198, 194, 184, 255);
            var mid = new Color32(178, 174, 164, 255);
            var grout = new Color32(132, 128, 118, 255);
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                px[y * 16 + x] = (x == 0 || y == 0 || y == 8 || (y >= 8 && x == 8) || (y < 8 && x == 12)) ? grout : ((x + y) % 5 == 0 ? light : mid);
            tex.SetPixels32(px);
            tex.Apply(false, false);
            keepTex = tex;
            var sp = Sprite.Create(tex, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f, 0, SpriteMeshType.FullRect);
            var t = ScriptableObject.CreateInstance<Tile>();
            t.hideFlags = HideFlags.HideAndDontSave;
            t.sprite = sp;
            return t;
        }
    }
}

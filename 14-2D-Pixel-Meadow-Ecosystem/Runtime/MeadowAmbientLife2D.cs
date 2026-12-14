using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Gen 4 Ambient Wildlife Pool:
    /// day butterflies visiting live MeadowDetailSpawner2D wildflower patches, shore dragonflies,
    /// glowing night fireflies, and V-formation crossing birds with ground shadows.
    /// Zero simulation RNG/save state mutation; pixel-snapped at 16 PPU.
    /// </summary>
    public sealed class MeadowAmbientLife2D : MonoBehaviour
    {
        public int MaxButterflies = 8;
        public int MaxDragonflies = 3;
        public int MaxFireflies = 14;
        public int SortingOrder = 25;

        enum Kind { Butterfly, Dragonfly, Firefly, Bird }

        sealed class Critter
        {
            public Kind Kind;
            public SpriteRenderer Body, Shadow;
            public Vector2 Position, Home, Velocity;
            public float Height, Phase, Timer, Age, Life, Fade;
            public int Variant;
            public bool Active, Leaving;
        }

        readonly List<Critter> _pool = new List<Critter>();
        readonly System.Random _rng = new System.Random(5741);
        IMeadowTerrainQuery _grid;
        MeadowDetailSpawner2D _meadow;
        MeadowSpriteBank2D _sprites;
        Material _litMat, _glowMat;
        Material _ownedGlow;
        float _flockTimer = 10f;

        public int ActiveButterflies => Count(Kind.Butterfly);
        public int ActiveFireflies => Count(Kind.Firefly);
        public int ActiveDragonflies => Count(Kind.Dragonfly);
        public int ActiveBirds => Count(Kind.Bird);

        public void Initialize(IMeadowTerrainQuery grid, MeadowDetailSpawner2D meadow, Material litMat = null, Material glowMat = null)
        {
            _grid = grid;
            _meadow = meadow;
            _sprites = meadow != null ? meadow.SpriteBank : null;
            _litMat = litMat;
            _glowMat = glowMat;
            if (_glowMat == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (sh != null) _glowMat = _ownedGlow = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, name = "FireflyGlowAuto" };
            }
        }

        public void Step(Camera cam, float dt, double solarHour, float rain = 0f)
        {
            if (cam == null || _grid == null || _sprites == null || dt <= 0f) return;
            dt = Mathf.Min(dt, 0.1f);
            float dist = Mathf.Abs(cam.transform.position.z - transform.position.z);
            Vector3 pMin = cam.ViewportToWorldPoint(new Vector3(0f, 0f, dist));
            Vector3 pMax = cam.ViewportToWorldPoint(new Vector3(1f, 1f, dist));
            var view = Rect.MinMaxRect(pMin.x, pMin.y, pMax.x, pMax.y);
            var range = Rect.MinMaxRect(view.xMin - 2.5f, view.yMin - 2.5f, view.xMax + 2.5f, view.yMax + 2.5f);

            bool calm = rain < 0.15f;
            bool day = solarHour >= 7.0 && solarHour < 18.2;
            bool night = solarHour >= 18.8 || solarHour < 5.0;
            int season = _grid.Season;

            int wantButterflies = day && calm && season <= 2 ? MaxButterflies : 0;
            int wantDragonflies = day && calm && season <= 2 ? MaxDragonflies : 0;
            int wantFireflies = night && calm && season <= 1 ? MaxFireflies : 0;

            Trim(Kind.Butterfly, wantButterflies);
            Trim(Kind.Dragonfly, wantDragonflies);
            Trim(Kind.Firefly, wantFireflies);

            if (Count(Kind.Butterfly) < wantButterflies)
            {
                if ((_meadow != null && _meadow.TryPickFlower(view, _rng, out var pos)) || TryPickGround(view, false, out pos))
                    Spawn(Kind.Butterfly, pos);
            }
            if (Count(Kind.Dragonfly) < wantDragonflies && TryPickGround(view, true, out var shore))
                Spawn(Kind.Dragonfly, shore);
            if (Count(Kind.Firefly) < wantFireflies && TryPickGround(view, false, out var fspot))
                Spawn(Kind.Firefly, fspot);

            if (day && calm)
            {
                _flockTimer -= dt;
                if (_flockTimer <= 0f && Count(Kind.Bird) == 0)
                {
                    _flockTimer = Range(22f, 45f);
                    SpawnBirdFlock(view);
                }
            }

            foreach (var c in _pool)
            {
                if (!c.Active) continue;
                c.Age += dt;
                switch (c.Kind)
                {
                    case Kind.Butterfly: UpdateButterfly(c, dt); break;
                    case Kind.Dragonfly: UpdateDragonfly(c, dt); break;
                    case Kind.Firefly: UpdateFirefly(c, dt); break;
                    case Kind.Bird: c.Position += c.Velocity * dt; c.Height = 4f; break;
                }
                bool far = !range.Contains(c.Position) && !(c.Kind == Kind.Bird && c.Age < 6f);
                c.Fade = Mathf.MoveTowards(c.Fade, c.Leaving ? 0f : 1f, dt * 2f);
                if (far || (c.Leaving && c.Fade <= 0f)) { Deactivate(c); continue; }
                RenderCritter(c);
            }
        }

        void UpdateButterfly(Critter c, float dt)
        {
            c.Timer -= dt;
            if (c.Timer <= 0f)
            {
                var near = Rect.MinMaxRect(c.Position.x - 3f, c.Position.y - 3f, c.Position.x + 3f, c.Position.y + 3f);
                if (_meadow == null || !_meadow.TryPickFlower(near, _rng, out var next))
                    next = c.Position + new Vector2(Range(-2f, 2f), Range(-1.5f, 1.5f));
                c.Home = next;
                c.Timer = Range(2.5f, 6f);
            }
            Vector2 to = c.Home - c.Position;
            float dist = to.magnitude;
            var wander = new Vector2(Mathf.Sin(c.Age * 2.3f + c.Phase), Mathf.Cos(c.Age * 1.7f + c.Phase * 1.3f)) * 0.55f;
            var vel = (dist > 0.25f ? to / dist * 1.1f : Vector2.zero) + wander * (dist > 0.25f ? 1f : 0.35f);
            c.Position += vel * dt;
            c.Velocity = vel;
            c.Height = 0.40f + 0.12f * Mathf.Sin(c.Age * 5f + c.Phase);
        }

        void UpdateDragonfly(Critter c, float dt)
        {
            c.Timer -= dt;
            if (c.Timer <= 0f)
            {
                c.Velocity = (c.Home + new Vector2(Range(-1.3f, 1.3f), Range(-1f, 1f)) - c.Position);
                c.Timer = Range(0.6f, 1.8f);
            }
            var step = c.Velocity * Mathf.Min(1f, dt * 6f);
            c.Position += step;
            c.Velocity -= step;
            c.Height = 0.55f + 0.05f * Mathf.Sin(c.Age * 9f + c.Phase);
        }

        void UpdateFirefly(Critter c, float dt)
        {
            c.Timer -= dt;
            if (c.Timer <= 0f)
            {
                c.Velocity = new Vector2(Range(-0.3f, 0.3f), Range(-0.25f, 0.25f));
                c.Timer = Range(1.5f, 3.5f);
            }
            c.Position += c.Velocity * dt;
            c.Height = 0.45f + 0.15f * Mathf.Sin(c.Age * 1.3f + c.Phase);
            if (c.Age > 10f + c.Phase) c.Leaving = true;
        }

        void SpawnBirdFlock(Rect view)
        {
            bool right = _rng.Next(2) == 0;
            var dir = new Vector2(right ? 1f : -1f, Range(-0.22f, 0.22f)).normalized;
            var start = new Vector2(right ? view.xMin - 1.5f : view.xMax + 1.5f, Range(view.yMin + 2f, view.yMax - 2f));
            for (int i = 0; i < 4; i++)
            {
                int rank = (i + 1) / 2, side = i % 2 == 0 ? 1 : -1;
                var off = -dir * (rank * 0.9f) + new Vector2(-dir.y, dir.x) * (side * rank * 0.55f);
                var b = Acquire(Kind.Bird);
                Activate(b, start + off);
                b.Velocity = dir * Range(3.0f, 3.5f);
            }
        }

        void RenderCritter(Critter c)
        {
            var sr = c.Body;
            float a = c.Fade;
            sr.sortingOrder = SortingOrder + (c.Kind == Kind.Bird ? 8 : 0);
            if (c.Kind == Kind.Butterfly)
            {
                sr.sprite = _sprites.GetButterfly(c.Variant, Mathf.Sin(c.Age * 13f + c.Phase) > 0f);
                sr.flipX = c.Velocity.x < -0.05f;
                sr.color = new Color(1f, 1f, 1f, a);
            }
            else if (c.Kind == Kind.Dragonfly)
            {
                sr.sprite = _sprites.GetDragonfly(Mathf.Sin(c.Age * 26f + c.Phase) > 0f);
                sr.flipX = c.Velocity.x < -0.02f;
                sr.color = new Color(1f, 1f, 1f, a);
            }
            else if (c.Kind == Kind.Firefly)
            {
                float glow = 0.35f + 0.65f * Mathf.Max(0f, Mathf.Sin(c.Age * 2.4f + c.Phase));
                sr.sprite = _sprites.GetFirefly(glow > 0.65f);
                sr.color = new Color(1f, 1f, 0.85f, a * glow);
            }
            else
            {
                int frame = Mathf.FloorToInt(c.Age * 6f) % 3;
                sr.sprite = _sprites.GetBird(frame);
                sr.flipX = c.Velocity.x < 0f;
                sr.color = new Color(1f, 1f, 1f, a);
                if (c.Shadow != null)
                {
                    c.Shadow.sprite = _sprites.GetBirdShadow();
                    c.Shadow.color = new Color(1f, 1f, 1f, a * 0.45f);
                    c.Shadow.sortingOrder = SortingOrder - 2;
                    PlaceSnapped(c.Shadow, c.Position.x + 1.4f, c.Position.y - 1.4f);
                }
            }
            PlaceSnapped(sr, c.Position.x, c.Position.y + c.Height);
        }

        static void PlaceSnapped(SpriteRenderer sr, float x, float y)
        {
            sr.transform.position = new Vector3(Mathf.Round(x * 16f) / 16f, Mathf.Round(y * 16f) / 16f, 0f);
        }

        bool TryPickGround(Rect view, bool waterEdge, out Vector2 pos)
        {
            for (int i = 0; i < 36; i++)
            {
                int x = Mathf.FloorToInt(Range(view.xMin, view.xMax));
                int y = Mathf.FloorToInt(Range(view.yMin, view.yMax));
                if (x < 0 || y < 0 || x >= _grid.Width || y >= _grid.Height) continue;
                var g = _grid.GetGround(x, y);
                bool ok = waterEdge ? (g == MeadowGroundKind.Water && _grid.IsShoreOrCliff(x, y))
                                    : (g == MeadowGroundKind.Grass || g == MeadowGroundKind.FlowerMeadow);
                if (ok) { pos = new Vector2(x + Range(-0.35f, 0.35f), y + Range(-0.35f, 0.35f)); return true; }
            }
            pos = default;
            return false;
        }

        Critter Acquire(Kind kind)
        {
            foreach (var c in _pool) if (!c.Active && c.Kind == kind) return c;
            var nc = new Critter { Kind = kind };
            nc.Body = MakeRenderer(kind.ToString(), kind == Kind.Firefly ? _glowMat : _litMat);
            if (kind == Kind.Bird) nc.Shadow = MakeRenderer("BirdShadow", _litMat);
            _pool.Add(nc);
            return nc;
        }

        SpriteRenderer MakeRenderer(string n, Material m)
        {
            var go = new GameObject(n) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            if (m != null) sr.sharedMaterial = m;
            sr.enabled = false;
            return sr;
        }

        void Spawn(Kind kind, Vector2 pos) => Activate(Acquire(kind), pos);

        void Activate(Critter c, Vector2 pos)
        {
            c.Active = true; c.Leaving = false; c.Position = c.Home = pos; c.Velocity = Vector2.zero;
            c.Age = 0f; c.Fade = 0f; c.Phase = Range(0f, 10f); c.Timer = Range(1f, 3f);
            c.Variant = _rng.Next(3);
            c.Body.enabled = true;
            if (c.Shadow != null) c.Shadow.enabled = true;
        }

        void Deactivate(Critter c)
        {
            c.Active = false; c.Leaving = false;
            if (c.Body != null) c.Body.enabled = false;
            if (c.Shadow != null) c.Shadow.enabled = false;
        }

        int Count(Kind kind)
        {
            int n = 0;
            foreach (var c in _pool) if (c.Active && !c.Leaving && c.Kind == kind) n++;
            return n;
        }

        void Trim(Kind kind, int wanted)
        {
            int extra = Count(kind) - wanted;
            foreach (var c in _pool)
            {
                if (extra <= 0) break;
                if (c.Active && !c.Leaving && c.Kind == kind) { c.Leaving = true; extra--; }
            }
        }

        float Range(float a, float b) => Mathf.Lerp(a, b, (float)_rng.NextDouble());

        void OnDisable()
        {
            foreach (var c in _pool)
            {
                if (c.Body != null) { if (Application.isPlaying) Destroy(c.Body.gameObject); else DestroyImmediate(c.Body.gameObject); }
                if (c.Shadow != null) { if (Application.isPlaying) Destroy(c.Shadow.gameObject); else DestroyImmediate(c.Shadow.gameObject); }
            }
            _pool.Clear();
            if (_ownedGlow != null) { if (Application.isPlaying) Destroy(_ownedGlow); else DestroyImmediate(_ownedGlow); }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>
    /// Dynamically projects the character's active animation sprite frame onto the ground plane
    /// along the solar azimuth, fading smoothly when walking into taller building/tree shadows.
    /// Requires zero pre-drawn shadow sprite sheets.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class CharacterShadow2D : MonoBehaviour
    {
        public static readonly HashSet<CharacterShadow2D> Active = new HashSet<CharacterShadow2D>();
        static readonly int FootPropId = Shader.PropertyToID("_CharacterShadowFoot");

        [Header("Shadow Projection")]
        [Tooltip("Automatically anchor the projected shadow at SpriteRenderer.bounds.min.y so center-pivoted and bottom-pivoted sprites stay planted at the feet.")]
        public bool UseSpriteBottomAsFoot = true;
        public float FootYOffset = 0f;
        public float GroundZ = 0f;
        public int GroundSortingOrderOffset = -1;
        public float IndoorSunTransmit = 1f;

        SpriteRenderer _source;
        SpriteRenderer _projection;
        MaterialPropertyBlock _mpb;
        Vector4 _lastFoot;

        public SpriteRenderer Source => _source != null ? _source : (_source = GetComponent<SpriteRenderer>());

        void OnEnable()
        {
            _source = GetComponent<SpriteRenderer>();
            Active.Add(this);
        }

        void OnDisable()
        {
            Active.Remove(this);
            DestroyProjection();
        }

        public void SyncShadow(Material shadowMaterial, Vector2 offsetPerHeight, bool enabled)
        {
            if (Source == null || !enabled || shadowMaterial == null || Source.sprite == null || offsetPerHeight.sqrMagnitude < 1e-6f)
            {
                if (_projection != null) _projection.enabled = false;
                return;
            }

            if (_projection == null)
            {
                var go = new GameObject("CharacterGroundShadow_25D")
                {
                    hideFlags = HideFlags.DontSave,
                    layer = gameObject.layer
                };
                go.transform.SetParent(transform, false);
                _projection = go.AddComponent<SpriteRenderer>();
            }

            if (_projection.sharedMaterial != shadowMaterial)
                _projection.sharedMaterial = shadowMaterial;
            if (_projection.sprite != Source.sprite)
                _projection.sprite = Source.sprite;

            _projection.flipX = Source.flipX;
            _projection.flipY = Source.flipY;
            _projection.sortingLayerID = Source.sortingLayerID;
            _projection.sortingOrder = Source.sortingOrder + GroundSortingOrderOffset;

            Bounds b = Source.bounds;
            Vector3 footWorld = UseSpriteBottomAsFoot
                ? new Vector3(b.center.x, b.min.y + FootYOffset, GroundZ)
                : Source.transform.position + new Vector3(0f, FootYOffset, 0f);
            var anchor = new Vector4(footWorld.x, footWorld.y, GroundZ, Source.color.a * Mathf.Clamp01(IndoorSunTransmit));
            if (anchor != _lastFoot || !_projection.enabled)
            {
                _mpb ??= new MaterialPropertyBlock();
                _projection.GetPropertyBlock(_mpb);
                _mpb.SetVector(FootPropId, anchor);
                _projection.SetPropertyBlock(_mpb);
                _lastFoot = anchor;
            }

            // Expand bounds by max shadow sweep so low-angle long shadows stay visible even as the character steps off-screen.
            float halfW = Mathf.Max(Mathf.Abs(b.max.x - footWorld.x), Mathf.Abs(footWorld.x - b.min.x));
            float h = Mathf.Max(Mathf.Abs(b.max.y - footWorld.y), Mathf.Abs(footWorld.y - b.min.y));
            var baseBounds = new Bounds(new Vector3(footWorld.x, footWorld.y, GroundZ), new Vector3(2f * halfW, 2f * halfW, 0.05f));
            _projection.bounds = SunProjectionSolver2D.ExtrudedBounds(baseBounds, offsetPerHeight * h);
            _projection.enabled = true;
        }

        void DestroyProjection()
        {
            if (_projection == null) return;
            if (Application.isPlaying) Destroy(_projection.gameObject);
            else DestroyImmediate(_projection.gameObject);
            _projection = null;
            _lastFoot = Vector4.zero;
        }
    }
}

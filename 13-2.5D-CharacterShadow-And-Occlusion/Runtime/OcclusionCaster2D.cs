using System.Collections.Generic;
using UnityEngine;

namespace Unity2DGems.ShadowOcclusion25D
{
    /// <summary>
    /// Marks a 2D SpriteRenderer (building, tree, prop, wall) as a 2.5D sun occluder,
    /// height-aware shadow receiver, and optional pixel-stepped ground contact caster.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class OcclusionCaster2D : MonoBehaviour
    {
        public static readonly HashSet<OcclusionCaster2D> Active = new HashSet<OcclusionCaster2D>();

        [Header("2.5D Physical Geometry")]
        [Min(0.05f)] public float Height = 2.4f;
        public float FootYOffset = 0f;
        [Tooltip("True for upper roof layers sitting uniformly at Height; false for upright wall/tree silhouettes.")]
        public bool FlatRoofTop = false;

        [Header("Shadow Roles")]
        public bool CastSunOcclusion = true;
        public bool ReceiveSunOcclusion = true;
        public float ReceiverLift = 0f;

        [Header("Pixel Contact Shadow")]
        public bool CastContactShadow = true;
        [Tooltip("Optional custom ground footprint size (X=width, Y=depth). Leave (0,0) to use SpriteRenderer bounds width and a 0.35-unit contact depth.")]
        public Vector2 CustomFootprintSize = Vector2.zero;

        SpriteRenderer _sr;
        MaterialPropertyBlock _mpb;

        public SpriteRenderer Renderer => _sr != null ? _sr : (_sr = GetComponent<SpriteRenderer>());

        void OnEnable()
        {
            _sr = GetComponent<SpriteRenderer>();
            Active.Add(this);
            WorldSunOcclusion2D.MarkStaticDirty();
        }

        void OnDisable()
        {
            Active.Remove(this);
            WorldSunOcclusion2D.MarkStaticDirty();
        }

        void OnValidate() => WorldSunOcclusion2D.MarkStaticDirty();

        public Vector4 GetReceiverPlane() =>
            OcclusionMeshBuilder.ComputeReceiverPlane(Renderer, Height, FlatRoofTop, FootYOffset);

        public void ApplyReceiverProperties()
        {
            if (!ReceiveSunOcclusion || Renderer == null) return;
            _mpb ??= new MaterialPropertyBlock();
            Renderer.GetPropertyBlock(_mpb);
            _mpb.SetVector(WorldSunOcclusion2D.ReceiverPlaneId, GetReceiverPlane());
            _mpb.SetFloat(WorldSunOcclusion2D.ReceiverLiftId, ReceiverLift);
            Renderer.SetPropertyBlock(_mpb);
        }

        public Rect GetContactFootprintRect()
        {
            Bounds b = Renderer.bounds;
            float footY = b.min.y + FootYOffset;
            float w = CustomFootprintSize.x > 0.01f ? CustomFootprintSize.x : Mathf.Max(0.25f, b.size.x * 0.88f);
            float h = CustomFootprintSize.y > 0.01f ? CustomFootprintSize.y : Mathf.Min(0.45f, Mathf.Max(0.25f, b.size.y * 0.25f));
            return new Rect(b.center.x - w * 0.5f, footY, w, h);
        }
    }
}

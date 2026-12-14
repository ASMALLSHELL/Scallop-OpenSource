using UnityEngine;

namespace Unity2DGems.PixelMeadow
{
    /// <summary>
    /// Encodes grounded root coordinate modulo 128 pixels into Tilemap vertex alpha (bytes 1..128)
    /// so shared wind shaders bend grass blades proportionally above their roots while keeping static tiles rigid.
    /// </summary>
    public sealed class GroundFoliageWind2D
    {
        public static readonly int BasisId = Shader.PropertyToID("_MeadowGroundWindBasis");
        readonly Vector4 _basis;
        readonly bool _enabled;

        public GroundFoliageWind2D(Material material, Vector3 right, Vector3 up)
        {
            float det = right.x * up.y - right.y * up.x;
            _enabled = Mathf.Abs(det) > 0.0001f && (material == null || material.HasProperty(BasisId) || Shader.PropertyToID("_MeadowGroundWindBasis") != 0);
            if (_enabled)
                _basis = new Vector4(-right.y / det, right.x / det, right.x, right.y);
        }

        public void Bind(Renderer renderer)
        {
            if (!_enabled || renderer == null) return;
            var props = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(props);
            props.SetVector(BasisId, _basis);
            renderer.SetPropertyBlock(props);
        }

        /// <summary>Bytes 1..128 carry the root coordinate at 16 PPU; static tiles remain 255 opaque.</summary>
        public Color EncodeRootedColor(Color tint, Vector2 worldRoot)
        {
            if (!_enabled) return tint;
            int rootPixel = Mathf.RoundToInt((_basis.x * worldRoot.x + _basis.y * worldRoot.y) * 16f);
            tint.a = ((rootPixel & 127) + 1) / 255f;
            return tint;
        }
    }
}

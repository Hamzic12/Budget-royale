using UnityEngine;
using UnityEngine.Rendering;

namespace ClashRoyale.Core
{
    /// <summary>
    /// Creates runtime unlit transparent override materials (placement previews, range
    /// discs/rings, spell zones, splash indicators, ghost models).
    /// Uses the project's own PreviewOverlay shader under Resources. The built-in
    /// Standard shader cannot be used here: enabling _ALPHABLEND_ON at runtime only works
    /// in the Editor - the transparent variant is stripped from player builds when no
    /// authored material uses it, so previews rendered as solid opaque shapes in builds.
    /// </summary>
    public static class OverlayMaterial
    {
        private static Shader _overlayShader;

        public static Shader OverlayShader
        {
            get
            {
                if (_overlayShader == null) _overlayShader = Resources.Load<Shader>("Shaders/PreviewOverlay");
                if (_overlayShader == null) _overlayShader = Shader.Find("BudgetRoyale/PreviewOverlay");
                return _overlayShader;
            }
        }

        public static Material Create(Color color, int renderQueue, bool cullOff = true)
        {
            Material material = new Material(OverlayShader);
            material.SetColor("_Color", color);
            material.SetTexture("_MainTex", Texture2D.whiteTexture);
            SetBlend(material, BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, 0);
            material.SetInt("_Cull", (int)(cullOff ? CullMode.Off : CullMode.Back));
            material.renderQueue = renderQueue;
            return material;
        }

        public static void SetBlend(Material material, BlendMode src, BlendMode dst, int zWrite)
        {
            if (material == null) return;
            if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend", (int)src);
            if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend", (int)dst);
            if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite", zWrite);
        }

        /// <summary>Flat transparent copy of an existing material (keeps its base color and texture).</summary>
        public static Material CreateGhost(Material source, float alpha, int renderQueue)
        {
            Color baseColor = Color.white;
            Texture texture = null;
            if (source != null)
            {
                if (source.HasProperty("_Color")) baseColor = source.GetColor("_Color");
                if (source.HasProperty("_MainTex")) texture = source.GetTexture("_MainTex");
            }
            Material material = Create(new Color(baseColor.r, baseColor.g, baseColor.b, alpha), renderQueue);
            if (texture != null) material.SetTexture("_MainTex", texture);
            return material;
        }
    }
}

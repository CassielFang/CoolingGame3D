using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 运行时材质模板：模板材质放在 Resources/Materials 下，
    /// 保证打包时需要的 Shader 与关键字变体不会被 URP 的 Strip Unused Variants 剥掉。
    /// 运行时克隆模板，不再依赖 Shader.Find。
    /// </summary>
    public static class RuntimeMaterialTemplates
    {
        private const string UnlitTransparentPath = "Materials/RuntimeUnlitTransparent";
        private const string UnlitAlphaClipPath = "Materials/RuntimeUnlitAlphaClip";
        private const string UnlitOpaquePath = "Materials/RuntimeUnlitOpaque";
        private const string UnlitShaderName = "Universal Render Pipeline/Unlit";
        private const string LitShaderName = "Universal Render Pipeline/Lit";

        public static Material CreateUnlitTransparent()
        {
            Material material = CreateFromTemplate(UnlitTransparentPath);
            if (material != null)
            {
                return material;
            }

            Shader shader = FindUnlitShader();
            if (shader == null)
            {
                return null;
            }

            material = new Material(shader);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return material;
        }

        public static Material CreateUnlitAlphaClip()
        {
            Material material = CreateFromTemplate(UnlitAlphaClipPath);
            if (material != null)
            {
                return material;
            }

            Shader shader = FindUnlitShader();
            if (shader == null)
            {
                return null;
            }

            material = new Material(shader);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", 0.5f);
            material.EnableKeyword("_ALPHATEST_ON");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            return material;
        }

        public static Material CreateUnlitOpaque()
        {
            Material material = CreateFromTemplate(UnlitOpaquePath);
            if (material != null)
            {
                return material;
            }

            Shader shader = FindUnlitShader();
            if (shader == null)
            {
                return null;
            }

            material = new Material(shader);
            material.SetFloat("_Surface", 0f);
            return material;
        }

        private static Material CreateFromTemplate(string resourcePath)
        {
            Material template = Resources.Load<Material>(resourcePath);
            return template != null ? new Material(template) : null;
        }

        private static Shader FindUnlitShader()
        {
            Shader shader = Shader.Find(UnlitShaderName);
            if (shader == null)
            {
                shader = Shader.Find(LitShaderName);
            }
            return shader;
        }
    }
}

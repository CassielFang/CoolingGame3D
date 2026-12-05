using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学高亮：在卡牌背后垫一层比它稍大的金色光晕，边缘露出来就是"描边"，
    /// 透明度做正弦波动形成一闪一闪的效果。
    /// </summary>
    public sealed class TutorHighlight : MonoBehaviour
    {
        [SerializeField] private Color color = new Color(1f, 0.82f, 0.34f, 1f);

        [Tooltip("闪烁频率（次/秒）")]
        [SerializeField] private float blinkSpeed = 1.6f;

        [Tooltip("比卡牌外扩多少（米）")]
        [SerializeField] private float expand = 0.008f;

        private GameObject _glow;
        private Material _material;
        private float _time;

        /// <summary>给某个卡牌套上光晕描边（尺寸按 CardView 的 profile 算）。</summary>
        public static TutorHighlight Attach(GameObject target, float extra = 0.02f)
        {
            if (target == null)
            {
                return null;
            }

            var highlight = target.GetComponentInChildren<TutorHighlight>(true);
            if (highlight == null)
            {
                var host = new GameObject("TutorHighlight");
                host.transform.SetParent(target.transform, false);
                highlight = host.AddComponent<TutorHighlight>();
            }

            highlight.expand = extra;
            highlight.Build(target);
            return highlight;
        }

        private void Build(GameObject target)
        {
            float width = 0.26f;
            float height = 0.30f;

            var profile = Object.FindAnyObjectByType<CoolingGame.Runtime.Art.CardVisualProfile>(FindObjectsInactive.Include);
            if (profile != null)
            {
                width = profile.CardWidth;
                height = profile.CardHeight;
            }

            EnsureMaterial();

            if (_glow == null)
            {
                _glow = new GameObject("Glow", typeof(MeshFilter), typeof(MeshRenderer));
                _glow.transform.SetParent(transform, false);

                var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _glow.GetComponent<MeshFilter>().sharedMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);

                _glow.GetComponent<MeshRenderer>().sharedMaterial = _material;
            }

            // 垫在卡下面一点点，比卡大一圈，露出来的边就是"描边"
            _glow.transform.localPosition = new Vector3(0f, -0.002f, 0f);
            _glow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _glow.transform.localScale = new Vector3(
                width + expand * 2f,
                height + expand * 2f,
                1f);
        }

        private void EnsureMaterial()
        {
            if (_material != null)
            {
                return;
            }

            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            _material = new Material(shader);
            _material.SetColor("_BaseColor", color);
            _material.SetFloat("_Surface", 1f);
            _material.SetFloat("_Blend", 0f);
            _material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _material.SetFloat("_ZWrite", 0f);
            _material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _material.renderQueue = 2990;
        }

        private void Update()
        {
            if (_material == null)
            {
                return;
            }

            _time += Time.deltaTime * blinkSpeed;
            float alpha = 0.25f + Mathf.Abs(Mathf.Sin(_time * Mathf.PI)) * 0.55f;
            var c = color;
            c.a = alpha;
            _material.SetColor("_BaseColor", c);
        }
    }
}

using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学高亮：在卡牌/按钮外面描一圈一闪一闪的边。
    /// 用 4 条细长 Quad 拼成方框，透明度做正弦波动。
    /// </summary>
    public sealed class TutorHighlight : MonoBehaviour
    {
        [SerializeField] private Color color = new Color(1f, 0.83f, 0.35f, 1f);

        [Tooltip("闪烁频率（次/秒）")]
        [SerializeField] private float blinkSpeed = 1.6f;

        [Tooltip("边框线宽")]
        [SerializeField] private float thickness = 0.012f;

        private readonly GameObject[] _edges = new GameObject[4];
        private Material _material;
        private float _time;

        /// <summary>给某个物体套上高亮框（尺寸按它的 Renderer 包围盒算）。</summary>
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

            highlight.Build(target, extra);
            return highlight;
        }

        private void Build(GameObject target, float extra)
        {
            // 用贴图尺寸估算平面大小
            float width = 0.26f;
            float height = 0.36f;
            var view = target.GetComponentInChildren<CardView>(true);
            if (view != null)
            {
                var profile = Object.FindAnyObjectByType<CoolingGame.Runtime.Art.CardVisualProfile>(FindObjectsInactive.Include);
                if (profile != null)
                {
                    width = profile.CardWidth + extra;
                    height = profile.CardHeight + extra;
                }
            }

            EnsureMaterial();

            float halfW = width * 0.5f;
            float halfH = height * 0.5f;

            // 上 / 下 / 左 / 右 四条边
            CreateEdge(0, new Vector3(0f, 0f, halfH), new Vector3(width, thickness, 1f));
            CreateEdge(1, new Vector3(0f, 0f, -halfH), new Vector3(width, thickness, 1f));
            CreateEdge(2, new Vector3(-halfW, 0f, 0f), new Vector3(thickness, height, 1f));
            CreateEdge(3, new Vector3(halfW, 0f, 0f), new Vector3(thickness, height, 1f));
        }

        private void CreateEdge(int index, Vector3 localPosition, Vector3 scale)
        {
            GameObject edge = _edges[index];
            if (edge == null)
            {
                edge = new GameObject("Edge" + index, typeof(MeshFilter), typeof(MeshRenderer));
                edge.transform.SetParent(transform, false);

                var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                edge.GetComponent<MeshFilter>().sharedMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);

                edge.GetComponent<MeshRenderer>().sharedMaterial = _material;
                _edges[index] = edge;
            }

            edge.transform.localPosition = localPosition + new Vector3(0f, 0.008f, 0f);
            edge.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            edge.transform.localScale = scale;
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
            _material.renderQueue = 3020;
        }

        private void Update()
        {
            if (_material == null)
            {
                return;
            }

            _time += Time.deltaTime * blinkSpeed;
            float alpha = 0.35f + Mathf.Abs(Mathf.Sin(_time * Mathf.PI)) * 0.65f;
            var c = color;
            c.a = alpha;
            _material.SetColor("_BaseColor", c);
        }
    }
}

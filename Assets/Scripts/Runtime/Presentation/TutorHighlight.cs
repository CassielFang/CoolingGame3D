using System.Collections.Generic;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学高亮：按卡面 alpha 剪影做一圈**边缘光晕**，并做正弦呼吸。
    ///
    /// 以前是在卡牌下面垫一张比卡大的矩形 Quad，露出来的四边就是"描边"，
    /// 但矩形对不上胶片框/档案夹的异形轮廓。后来改成网格光晕，又受限于
    /// 卡牌挤出网格 52×58 的分辨率，边缘会台阶化、且贴图顶边或整张不透明时
    /// 会退回"整块亮板"。
    ///
    /// 现在把当前可见那一面的贴图交给 <see cref="TutorGlowTexture"/> 生成一张
    /// 带向外衰减的 RGBA 光晕图（按像素计算、带 padding），只用一个略大于卡面的
    /// 四边形贴在卡牌中面：
    ///  - 光晕形状逐像素贴合 alpha 剪影，不受卡牌网格分辨率限制；
    ///  - 卡面顶到图像边界、或整张图完全不透明，也一定能生成完整的一圈光；
    ///  - 翻面时只换一张贴图，不用重建网格。
    /// 贴图不可读时仍会生成矩形光晕，视觉上仍是边缘发光，不会退回实心亮板。
    /// </summary>
    public sealed class TutorHighlight : MonoBehaviour
    {
        private const float DefaultWidth = 0.26f;
        private const float DefaultHeight = 0.30f;
        private const float DefaultAlphaCutoff = 0.5f;

        [SerializeField] private Color color = new Color(1f, 0.82f, 0.34f, 1f);

        [Tooltip("闪烁频率（次/秒）")]
        [SerializeField] private float blinkSpeed = 1.6f;

        [Tooltip("光晕从卡牌边缘向外的宽度（米）")]
        [SerializeField] private float glowWidth = 0.018f;

        [Tooltip("光晕最亮时的颜色强度；大于 1 会吃到场景 Bloom，更像真正的光")]
        [SerializeField] private float intensity = 1.8f;

        /// <summary>每个可见面一张光晕贴图；按贴图 InstanceID 缓存，翻面回来不用重算。</summary>
        private struct GlowEntry
        {
            public Texture2D Texture;
            public float PadX;
            public float PadY;
        }

        private GlowEntry _frontGlow;
        private GlowEntry _backGlow;
        private bool _hasFrontGlow;
        private bool _hasBackGlow;

        private GameObject _glow;
        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _mesh;
        private Material _material;
        private CardView _view;
        private bool _builtFaceUp;
        private float _time;

        /// <summary>给某个卡牌套上沿轮廓的光晕（宽度单位：米）。</summary>
        public static TutorHighlight Attach(GameObject target, float extra = 0.018f)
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

            highlight.glowWidth = extra;
            highlight.Build();
            return highlight;
        }

        private void Build()
        {
            if (_view == null)
            {
                // 开局时桌面/卡牌可能还被主菜单藏着：includeInactive=true，
                // 否则拿不到 CardView，就会误判成"没有卡面"而退回矩形光晕。
                _view = GetComponentInParent<CardView>(true);
            }

            if (_view == null)
            {
                Debug.LogWarning("[教学高亮] 挂点不在 CardView 下，只能退回矩形光晕", this);
            }

            _builtFaceUp = _view == null || _view.IsFaceUp;

            float width = DefaultWidth;
            float height = DefaultHeight;
            float alphaCutoff = DefaultAlphaCutoff;

            CardVisualProfile profile = Object.FindAnyObjectByType<CardVisualProfile>(FindObjectsInactive.Include);
            if (profile != null)
            {
                width = profile.CardWidth;
                height = profile.CardHeight;
                alphaCutoff = profile.AlphaCutoff;
            }

            GlowEntry entry = ResolveGlowTexture(width, height, alphaCutoff);
            if (entry.Texture == null)
            {
                return;
            }

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            _mesh = BuildQuad(width + entry.PadX * 2f, height + entry.PadY * 2f);

            EnsureMaterial();
            if (_material == null)
            {
                return;
            }

            if (_glow == null)
            {
                _glow = new GameObject("Glow", typeof(MeshFilter), typeof(MeshRenderer));
                _glow.transform.SetParent(transform, false);

                _filter = _glow.GetComponent<MeshFilter>();
                _renderer = _glow.GetComponent<MeshRenderer>();
                _renderer.shadowCastingMode = ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
                _renderer.lightProbeUsage = LightProbeUsage.Off;
                _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            _material.SetTexture("_BaseMap", entry.Texture);
            _filter.sharedMesh = _mesh;
            _renderer.sharedMaterial = _material;

            // 贴图自带外扩的光晕，四边形比卡牌略大，直接放在卡牌中面
            _glow.transform.localPosition = Vector3.zero;
            _glow.transform.localRotation = Quaternion.identity;
            _glow.transform.localScale = Vector3.one;
        }

        private GlowEntry ResolveGlowTexture(float width, float height, float alphaCutoff)
        {
            bool faceUp = _builtFaceUp;
            if (faceUp ? _hasFrontGlow : _hasBackGlow)
            {
                GlowEntry cached = faceUp ? _frontGlow : _backGlow;
                if (cached.Texture != null)
                {
                    return cached;
                }
            }

            Texture2D face = ResolveFaceTexture();
            float padX;
            float padY;
            Texture2D texture = TutorGlowTexture.Generate(
                face, width, height, glowWidth, alphaCutoff, out padX, out padY);

            // 贴图不可读/全透明时 Generate 会给矩形光晕；只有内存分配失败才会是 null
            var entry = new GlowEntry
            {
                Texture = texture,
                PadX = texture != null ? padX : glowWidth,
                PadY = texture != null ? padY : glowWidth,
            };

            if (texture != null)
            {
                if (faceUp)
                {
                    _frontGlow = entry;
                    _hasFrontGlow = true;
                }
                else
                {
                    _backGlow = entry;
                    _hasBackGlow = true;
                }
            }

            return entry;
        }

        private Texture2D ResolveFaceTexture()
        {
            Renderer renderer = _view != null ? _view.VisibleFaceRenderer : null;
            Material material = renderer != null ? renderer.sharedMaterial : null;
            if (material == null)
            {
                return null;
            }

            Texture texture = null;
            if (material.HasProperty("_BaseMap"))
            {
                texture = material.GetTexture("_BaseMap");
            }

            // 有些卡面材质用的是 _MainTex（Built-in/自定义 shader），_BaseMap 存在但为空时别直接放弃
            if (texture == null && material.HasProperty("_MainTex"))
            {
                texture = material.GetTexture("_MainTex");
            }

            if (texture == null)
            {
                texture = material.mainTexture;
            }

            return texture as Texture2D;
        }

        private void EnsureMaterial()
        {
            if (_material != null)
            {
                return;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            if (shader == null)
            {
                return;
            }

            _material = new Material(shader) { name = "TutorEdgeGlow" };
            _material.SetColor("_BaseColor", color);
            _material.SetFloat("_Surface", 1f);
            _material.SetFloat("_Blend", 0f);
            _material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            _material.SetFloat("_ZWrite", 0f);
            _material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _material.renderQueue = 2990;

            // 光晕是薄薄一层，卡牌翻面后要能从背面也看到；双面渲染
            if (_material.HasProperty("_Cull"))
            {
                _material.SetFloat("_Cull", (float)CullMode.Off);
            }
        }

        private static Mesh BuildQuad(float width, float height)
        {
            float halfWidth = width * 0.5f;
            float halfHeight = height * 0.5f;

            var mesh = new Mesh { name = "TutorGlowQuad" };
            mesh.SetVertices(new List<Vector3>
            {
                new Vector3(-halfWidth, 0f, -halfHeight),
                new Vector3(-halfWidth, 0f, halfHeight),
                new Vector3(halfWidth, 0f, halfHeight),
                new Vector3(halfWidth, 0f, -halfHeight),
            });
            mesh.SetUVs(0, new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private void Update()
        {
            // 翻面后可见面的剪影换了，换一张对应面的光晕贴图
            if (_view != null && _view.IsFaceUp != _builtFaceUp)
            {
                Build();
            }

            if (_material == null)
            {
                return;
            }

            _time += Time.deltaTime * blinkSpeed;
            float alpha = 0.22f + Mathf.Abs(Mathf.Sin(_time * Mathf.PI)) * 0.6f;

            Color c = color * intensity;
            c.a = alpha;
            _material.SetColor("_BaseColor", c);
        }

        private void OnDestroy()
        {
            if (_material != null)
            {
                Destroy(_material);
            }

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_frontGlow.Texture != null)
            {
                Destroy(_frontGlow.Texture);
            }

            if (_backGlow.Texture != null)
            {
                Destroy(_backGlow.Texture);
            }
        }
    }
}

using System.Collections.Generic;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学高亮：按卡面 alpha 剪影做一圈**边缘光晕**，并做正弦呼吸。
    ///
    /// 把当前可见那一面的贴图交给 <see cref="TutorGlowTexture"/> 生成一张
    /// 带向外衰减的 RGBA 光晕图（按像素计算、带 padding），只用一个略大于卡面的
    /// 四边形贴在卡牌中面：
    ///  - 光晕形状逐像素贴合 alpha 剪影，不受卡牌网格分辨率限制；
    ///  - 卡面顶到图像边界、或整张图完全不透明，也一定能生成完整的一圈光；
    ///  - 翻面时只换一张贴图，不用重建网格。
    /// 贴图不可读时仍会生成矩形光晕，视觉上仍是边缘发光，不会退回实心亮板。
    ///
    /// 全部可调参数收在 <see cref="TutorGlowSettings"/>：TableConfig 在 Inspector
    /// 里推过来，Play 中改任何一项都会立刻重建或刷新。
    /// </summary>
    public sealed class TutorHighlight : MonoBehaviour
    {
        private const float DefaultWidth = 0.26f;
        private const float DefaultHeight = 0.30f;
        private const float DefaultAlphaCutoff = 0.5f;

        private TutorGlowSettings _settings = TutorGlowSettings.Default;

        /// <summary>每个可见面一张光晕贴图；按面缓存，翻面回来不用重算。</summary>
        private struct GlowEntry
        {
            public Texture2D Texture;
            public float PadX;
            public float PadY;
            public float FaceWidth;
            public float FaceHeight;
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

        /// <summary>给某个卡牌套上沿轮廓的光晕；参数由 TableConfig 提供。</summary>
        public static TutorHighlight Attach(GameObject target, TutorGlowSettings settings)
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

            highlight.SetSettings(settings, rebuild: false);
            highlight.Build();
            return highlight;
        }

        /// <summary>
        /// 整组替换光晕参数。宽度/分辨率/衰减变了才重建贴图；
        /// 只改颜色/亮度/闪烁时下一帧直接生效，不重算纹理。
        /// </summary>
        public void SetSettings(TutorGlowSettings settings, bool rebuild = true)
        {
            TutorGlowSettings clamped = settings.Clamped();

            bool textureChanged =
                !Mathf.Approximately(clamped.Width, _settings.Width) ||
                clamped.MaxResolution != _settings.MaxResolution ||
                !Mathf.Approximately(clamped.FalloffPower, _settings.FalloffPower);

            _settings = clamped;

            if (!textureChanged)
            {
                return;
            }

            InvalidateGlow();

            if (rebuild && Application.isPlaying)
            {
                Build();
            }
        }

        private void InvalidateGlow()
        {
            ReleaseGlowTexture(ref _frontGlow);
            ReleaseGlowTexture(ref _backGlow);
            _hasFrontGlow = false;
            _hasBackGlow = false;
        }

        private static void ReleaseGlowTexture(ref GlowEntry entry)
        {
            if (entry.Texture == null)
            {
                return;
            }

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                DestroyImmediate(entry.Texture);
                entry = default;
                return;
            }
#endif
            Destroy(entry.Texture);
            entry = default;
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
                ArtCatalog art = Object.FindAnyObjectByType<ArtCatalog>(FindObjectsInactive.Include);
                Vector2 cardSize = CardFactory.ResolveCardSize(art, profile);
                width = cardSize.x;
                height = cardSize.y;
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

            _mesh = BuildQuad(entry.FaceWidth + entry.PadX * 2f, entry.FaceHeight + entry.PadY * 2f);

            EnsureMaterial();
            if (_material == null)
            {
                return;
            }

            // 颜色/亮度是每帧刷的，这里先写一次，避免改完参数闪一帧旧色
            ApplyMaterialColor();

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
            // 正反面按贴图比例居中放进整张卡的框里；光晕也要跟实际这一面的尺寸一致。
            Vector2 faceSize = CardVisualProfile.FitTextureSize(face, width, height);
            float padX;
            float padY;
            Texture2D texture = TutorGlowTexture.Generate(
                face,
                faceSize.x,
                faceSize.y,
                _settings.Width,
                alphaCutoff,
                _settings.MaxResolution,
                _settings.FalloffPower,
                out padX,
                out padY);

            // 贴图不可读/全透明时 Generate 会给矩形光晕；只有内存分配失败才会是 null
            var entry = new GlowEntry
            {
                Texture = texture,
                PadX = texture != null ? padX : _settings.Width,
                PadY = texture != null ? padY : _settings.Width,
                FaceWidth = faceSize.x,
                FaceHeight = faceSize.y,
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

        private void ApplyMaterialColor()
        {
            if (_material == null)
            {
                return;
            }

            _time += Time.deltaTime;

            float pulse = _settings.EvaluateBlink(_time);
            float alpha = _settings.AlphaMin + pulse * (_settings.AlphaMax - _settings.AlphaMin);

            Color c = _settings.Color * _settings.Intensity;
            c.a = alpha;
            _material.SetColor("_BaseColor", c);
        }

        private void Update()
        {
            // 翻面后可见面的剪影换了，换一张对应面的光晕贴图
            if (_view != null && _view.IsFaceUp != _builtFaceUp)
            {
                Build();
            }

            ApplyMaterialColor();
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

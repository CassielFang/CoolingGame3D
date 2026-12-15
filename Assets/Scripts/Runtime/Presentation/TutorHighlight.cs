using System.Collections.Generic;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学高亮：在卡牌可见面外围叠一张固定的“外发光边框”贴图
    /// （默认用 Assets/Art/VFX/VFX_04_新卡外发光边框_520x670），并做呼吸闪烁。
    ///
    /// 贴图铺满的四边形 = 可见卡面实际尺寸 + 2×Width：
    ///  - 光框始终贴着卡牌边缘，与卡面图片是否满画面/镂空无关；
    ///  - 单张 Quad 贴在卡牌中面，不重建卡牌网格；
    ///  - 参数全部来自 <see cref="TutorGlowSettings"/>，由 TableConfig 在 Inspector
    ///    里推过来，Play 中改任何一项都会立刻重建或刷新。
    /// </summary>
    public sealed class TutorHighlight : MonoBehaviour
    {
        private const float DefaultWidth = 0.26f;
        private const float DefaultHeight = 0.30f;

        // VFX_04（520×670）里光带内缘距四边 42px：这圈边框映射成「卡牌轮廓外扩 Width」的边距，
        // 中间空腔映射到卡牌可见轮廓。这样改 Width 时亮线始终贴着卡牌边缘，而不是浮出去。
        private const float GlowBorderFractionX = 42f / 520f;
        private const float GlowBorderFractionY = 42f / 670f;

        private TutorGlowSettings _settings = TutorGlowSettings.Default;

        private GameObject _glow;
        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private Mesh _mesh;
        private Material _material;
        private CardView _view;
        private bool _builtFaceUp;
        private float _time;

        /// <summary>给某个卡牌套上外发光边框；参数由 TableConfig 提供。</summary>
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
        /// 整组替换光晕参数。宽度或贴图变了才重建四边形；
        /// 只改颜色/亮度/闪烁时下一帧直接生效。
        /// </summary>
        public void SetSettings(TutorGlowSettings settings, bool rebuild = true)
        {
            TutorGlowSettings clamped = settings.Clamped();

            bool shapeChanged =
                !Mathf.Approximately(clamped.Width, _settings.Width) ||
                clamped.GlowTexture != _settings.GlowTexture;

            _settings = clamped;

            if (!shapeChanged)
            {
                return;
            }

            if (rebuild && Application.isPlaying)
            {
                Build();
            }
        }

        private void Build()
        {
            if (_view == null)
            {
                // 开局时桌面/卡牌可能还被主菜单藏着：includeInactive=true，
                // 否则拿不到 CardView，会误判成"没有卡面"。
                _view = GetComponentInParent<CardView>(true);
            }

            if (_view == null)
            {
                Debug.LogWarning("[教学高亮] 挂点不在 CardView 下，光晕按默认卡牌尺寸摆放", this);
            }

            _builtFaceUp = _view == null || _view.IsFaceUp;

            Texture2D glowTexture = _settings.GlowTexture;
            if (glowTexture == null)
            {
                Debug.LogWarning("[教学高亮] 未设置光晕贴图（TutorGlow.GlowTexture），跳过光晕显示", this);
                if (_renderer != null)
                {
                    _renderer.enabled = false;
                }

                return;
            }

            float width = DefaultWidth;
            float height = DefaultHeight;

            CardVisualProfile profile = Object.FindAnyObjectByType<CardVisualProfile>(FindObjectsInactive.Include);
            if (profile != null)
            {
                ArtCatalog art = Object.FindAnyObjectByType<ArtCatalog>(FindObjectsInactive.Include);
                Vector2 cardSize = CardFactory.ResolveCardSize(art, profile);
                width = cardSize.x;
                height = cardSize.y;
            }

            // 光框贴当前可见面的实际轮廓（优先用网格包围盒，镂空/异形卡也贴边；
            // 拿不到网格时退回按贴图比例估算）
            Vector2 faceCenter;
            Vector2 faceSize;
            if (!TryGetFaceRect(out faceCenter, out faceSize))
            {
                faceCenter = Vector2.zero;
                faceSize = CardVisualProfile.FitTextureSize(ResolveFaceTexture(), width, height);
            }

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            _mesh = BuildQuad(faceCenter, faceSize, _settings.Width, GlowBorderFractionX, GlowBorderFractionY);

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

            _material.SetTexture("_BaseMap", glowTexture);
            _filter.sharedMesh = _mesh;
            _renderer.sharedMaterial = _material;
            _renderer.enabled = true;

            // 光框自带外扩边距，四边形比卡面略大，直接放在卡牌中面
            _glow.transform.localPosition = Vector3.zero;
            _glow.transform.localRotation = Quaternion.identity;
            _glow.transform.localScale = Vector3.one;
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

        /// <summary>当前可见面的网格包围盒，换算到本挂点（= 卡牌根节点）的本地 XZ 平面。</summary>
        private bool TryGetFaceRect(out Vector2 center, out Vector2 size)
        {
            center = Vector2.zero;
            size = Vector2.zero;

            Renderer renderer = _view != null ? _view.VisibleFaceRenderer : null;
            MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0)
            {
                return false;
            }

            Bounds bounds = mesh.bounds;
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity;
            float maxZ = float.NegativeInfinity;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + new Vector3(
                    (i & 1) == 0 ? -bounds.extents.x : bounds.extents.x,
                    (i & 2) == 0 ? -bounds.extents.y : bounds.extents.y,
                    (i & 4) == 0 ? -bounds.extents.z : bounds.extents.z);
                Vector3 local = transform.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                minX = Mathf.Min(minX, local.x);
                maxX = Mathf.Max(maxX, local.x);
                minZ = Mathf.Min(minZ, local.z);
                maxZ = Mathf.Max(maxZ, local.z);
            }

            size = new Vector2(maxX - minX, maxZ - minZ);
            if (size.x <= 0.0001f || size.y <= 0.0001f)
            {
                return false;
            }

            center = new Vector2((minX + maxX) * 0.5f, (minZ + maxZ) * 0.5f);
            return true;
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

        /// <summary>
        /// 9 宫格四边形：卡牌轮廓区域铺贴图中间的空腔，四周 Width 宽的外扩边距铺贴图的光带。
        /// <paramref name="borderX"/>/<paramref name="borderY"/> 是贴图里光带内缘的 UV 位置。
        /// </summary>
        private static Mesh BuildQuad(Vector2 faceCenter, Vector2 faceSize, float margin, float borderX, float borderY)
        {
            float halfX = faceSize.x * 0.5f + margin;
            float halfZ = faceSize.y * 0.5f + margin;

            float[] xs =
            {
                faceCenter.x - halfX,
                faceCenter.x - faceSize.x * 0.5f,
                faceCenter.x + faceSize.x * 0.5f,
                faceCenter.x + halfX,
            };
            float[] zs =
            {
                faceCenter.y - halfZ,
                faceCenter.y - faceSize.y * 0.5f,
                faceCenter.y + faceSize.y * 0.5f,
                faceCenter.y + halfZ,
            };
            float[] us = { 0f, borderX, 1f - borderX, 1f };
            float[] vs = { 0f, borderY, 1f - borderY, 1f };

            var vertices = new List<Vector3>(16);
            var uvs = new List<Vector2>(16);
            for (int iz = 0; iz < 4; iz++)
            {
                for (int ix = 0; ix < 4; ix++)
                {
                    vertices.Add(new Vector3(xs[ix], 0f, zs[iz]));
                    uvs.Add(new Vector2(us[ix], vs[iz]));
                }
            }

            var triangles = new List<int>(54);
            for (int iz = 0; iz < 3; iz++)
            {
                for (int ix = 0; ix < 3; ix++)
                {
                    int a = iz * 4 + ix;
                    int b = a + 1;
                    int c = a + 4;
                    int d = c + 1;
                    triangles.Add(a);
                    triangles.Add(c);
                    triangles.Add(b);
                    triangles.Add(b);
                    triangles.Add(c);
                    triangles.Add(d);
                }
            }

            var mesh = new Mesh { name = "TutorGlowQuad" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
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
            // 翻面后可见面的比例可能变了，光框要按新的一面重新套边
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
        }
    }
}

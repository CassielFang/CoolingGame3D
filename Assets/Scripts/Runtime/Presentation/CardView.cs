using CoolingGame.Core;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 把卡牌数据挂到它的 3D 物体上，并负责"只显示朝上的那一面"。
    ///
    /// 正面和背面是两块独立的挤出薄板（形状可以不同：正面是档案纸、背面是胶片框），
    /// 翻面动画转到 90° 时自动切换显示，看起来就是一张卡翻了个面。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardView : MonoBehaviour
    {
        [System.NonSerialized] private CardData _card;
        [System.NonSerialized] private GameObject _front;
        [System.NonSerialized] private GameObject _back;
        [System.NonSerialized] private bool _lastFaceUp;

        [System.NonSerialized] private GameObject _stamp;
        [System.NonSerialized] private Material _stampMaterial;
        [System.NonSerialized] private bool _stampShown;
        [System.NonSerialized] private Coroutine _stampRoutine;
        [System.NonSerialized] private StampSettings _stampSettings = StampSettings.Default;

        /// <summary>[CHECKED] 印章落定后的局部位置（卡面正上方）。</summary>
        private static readonly Vector3 StampLocalPosition = new Vector3(0f, 0.006f, 0f);

        /// <summary>[CHECKED] 印章落定后的局部角度（倾斜一点更像盖章）。</summary>
        private static readonly Vector3 StampLocalEuler = new Vector3(90f, 0f, -12f);

        /// <summary>由 TableConfig 下发：落章动画的时长、起手高度和缩放。</summary>
        public void ConfigureStamp(StampSettings settings)
        {
            _stampSettings = settings.Clamped();
        }

        /// <summary>落章动画是否正在播（发牌流程要等它播完）。</summary>
        public bool IsStamping => _stampRoutine != null;

        private void OnDisable()
        {
            // 收入卡槽时 SetActive(false) 会中断协程。重新上桌后不能让发牌一直等它。
            if (_stampRoutine == null) return;
            StopCoroutine(_stampRoutine);
            _stampRoutine = null;
            if (_stampShown) ApplyStampPose(0f, 1f, 1f);
        }

        // 只记录工厂为这张牌新建的实例，不回收贴图、材质模板或共用的印章网格。
        [System.NonSerialized] private Mesh _frontMesh, _backMesh;
        [System.NonSerialized] private Material _frontMaterial, _backMaterial;
        [System.NonSerialized] private string _frontFaceKey;

        public string FrontFaceKey => _frontFaceKey;

        internal void OwnFaceResources(
            Mesh frontMesh, Material frontMaterial, Mesh backMesh, Material backMaterial, string frontFaceKey)
        {
            _frontMesh = frontMesh;
            _frontMaterial = frontMaterial;
            _backMesh = backMesh;
            _backMaterial = backMaterial;
            _frontFaceKey = frontFaceKey;
        }

        /// <summary>
        /// 场景切换后替换正面网格/材质（例如同一张警局牌在不同地点显示不同车票）。
        /// 背面和卡牌尺寸不变，只换正面及用于点击穿透的轮廓掩码。
        /// </summary>
        internal void ReplaceFrontFace(
            Mesh frontMesh, Material frontMaterial, CardMeshBuilder.FaceMask frontMask, string frontFaceKey)
        {
            Release(_frontMesh);
            Release(_frontMaterial);
            _frontMesh = frontMesh;
            _frontMaterial = frontMaterial;
            _frontMask = frontMask;
            _frontFaceKey = frontFaceKey;

            if (_front != null)
            {
                MeshFilter filter = _front.GetComponent<MeshFilter>();
                if (filter != null) filter.sharedMesh = frontMesh;
                MeshRenderer renderer = _front.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.sharedMaterial = frontMaterial;
            }

            RefreshFace();
        }

        private void OnDestroy()
        {
            Release(_frontMesh);
            Release(_backMesh);
            Release(_frontMaterial);
            Release(_backMaterial);
            Release(_stampMaterial);
        }

        private static void Release(Object instance)
        {
            if (instance == null) return;
            if (Application.isPlaying) Destroy(instance);
            else DestroyImmediate(instance);
        }

        /// <summary>盖 [CHECKED] 印章（第一阶段"查看过的文件"用）。</summary>
        public void SetChecked(bool on)
        {
            if (!on)
            {
                _stampShown = false;
                if (_stampRoutine != null)
                {
                    StopCoroutine(_stampRoutine);
                    _stampRoutine = null;
                }

                if (_stamp != null)
                {
                    _stamp.SetActive(false);
                }

                return;
            }

            if (_stamp == null)
            {
                BuildStamp();
            }

            if (_stamp == null || _stampShown)
            {
                // 已经盖着：刷新时的重复调用不要重播
                return;
            }

            _stampShown = true;
            _stamp.SetActive(true);

            if (!isActiveAndEnabled)
            {
                ApplyStampPose(0f, 1f, 1f);
                return;
            }

            if (_stampRoutine != null)
            {
                StopCoroutine(_stampRoutine);
            }

            _stampRoutine = StartCoroutine(StampIn());
        }

        /// <summary>把印章子物体和材质建出来（只建一次）。</summary>
        private void BuildStamp()
        {
            Texture2D texture = Resources.Load<Texture2D>("UI/CheckedStamp");
            if (texture == null)
            {
                return;
            }

            _stamp = new GameObject("CheckedStamp", typeof(MeshFilter), typeof(MeshRenderer));
            _stamp.transform.SetParent(transform, false);

            // 和卡牌同层：印章只是卡面的一部分，不单独占别的图层
            _stamp.layer = gameObject.layer;

            _stamp.GetComponent<MeshFilter>().sharedMesh = PrimitiveMesh();

            _stampMaterial = RuntimeMaterialTemplates.CreateUnlitTransparent();
            if (_stampMaterial == null)
            {
                Destroy(_stamp);
                _stamp = null;
                return;
            }

            _stampMaterial.name = "CheckedStamp";
            _stampMaterial.SetTexture("_BaseMap", texture);
            _stampMaterial.SetFloat("_Surface", 1f);              // Transparent
            _stampMaterial.SetFloat("_Blend", 0f);
            _stampMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _stampMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _stampMaterial.SetFloat("_ZWrite", 0f);
            _stampMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _stampMaterial.renderQueue = 3000;
            _stamp.GetComponent<MeshRenderer>().sharedMaterial = _stampMaterial;

            // 平面按贴图真实宽高比缩放，否则 3:1 的印章会被压成横条
            _stampAspect = texture.width / (float)Mathf.Max(1, texture.height);
        }

        /// <summary>把印章摆到某个姿态上：抬多高、缩放倍数、透明度。</summary>
        private void ApplyStampPose(float lift, float scale, float alpha)
        {
            if (_stamp == null)
            {
                return;
            }

            _stamp.transform.localPosition = StampLocalPosition + Vector3.up * lift;
            _stamp.transform.localRotation = Quaternion.Euler(StampLocalEuler);
            _stamp.transform.localScale = new Vector3(
                0.068f * _stampAspect * scale, 0.068f * scale, 1f);
            SetStampAlpha(alpha);
        }

        private void SetStampAlpha(float alpha)
        {
            if (_stampMaterial != null)
            {
                _stampMaterial.SetColor("_BaseColor", new Color(1f, 1f, 1f, Mathf.Clamp01(alpha)));
            }
        }

        /// <summary>
        /// 落章：从卡面上方一点点的高度压下来，压一下再轻轻回弹定住。
        ///
        /// 角度从第一帧到最后一帧完全一致（都等于落定角度），不做任何偏转动画，
        /// 免得"动画里的章"和"最终盖上去的章"歪的角度对不上。
        /// </summary>
        private System.Collections.IEnumerator StampIn()
        {
            StampSettings settings = _stampSettings;
            float drop = settings.DropDuration;
            float bounce = settings.BounceDuration;
            float settle = settings.SettleDuration;

            Transform stamp = _stamp.transform;
            float scaleX = 0.068f * _stampAspect;
            float scaleY = 0.068f;

            stamp.localRotation = Quaternion.Euler(StampLocalEuler);

            // 1) 砸下来：越落越快，同时从透明浮出
            for (float time = 0f; time < drop; time += Time.deltaTime)
            {
                float e = Mathf.Clamp01(time / drop);
                e *= e;

                stamp.localPosition = StampLocalPosition + Vector3.up * Mathf.Lerp(settings.StartLift, 0f, e);

                float s = Mathf.Lerp(settings.StartScale, settings.PressScale, e);
                stamp.localScale = new Vector3(scaleX * s, scaleY * s, 1f);
                SetStampAlpha(Mathf.Clamp01(time / drop * 1.8f));
                yield return null;
            }

            // 2) 回弹：压扁之后轻轻弹回
            for (float time = 0f; time < bounce; time += Time.deltaTime)
            {
                float k = Mathf.Clamp01(time / bounce);
                float s = Mathf.Lerp(settings.PressScale, settings.BounceScale, k * (2f - k));
                stamp.localScale = new Vector3(scaleX * s, scaleY * s, 1f);
                yield return null;
            }

            // 3) 定住：回到原尺寸，贴平卡面
            for (float time = 0f; time < settle; time += Time.deltaTime)
            {
                float k = Mathf.Clamp01(time / settle);
                float s = Mathf.Lerp(settings.BounceScale, 1f, k);
                stamp.localScale = new Vector3(scaleX * s, scaleY * s, 1f);
                yield return null;
            }

            ApplyStampPose(0f, 1f, 1f);
            _stampRoutine = null;
        }

        [System.NonSerialized] private float _stampAspect = 3f;

        private static Mesh _quadMesh;

        private static Mesh PrimitiveMesh()
        {
            if (_quadMesh != null)
            {
                return _quadMesh;
            }

            var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quadMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(temp);
            return _quadMesh;
        }

        public CardData Card => _card;

        public string CardId => _card != null ? _card.Id : null;

        public string DisplayName => _card != null ? _card.DisplayName : StripObjectPrefix(name);

        /// <summary>
        /// 未绑定时不能把调试用的物体名（Card_&lt;Id&gt;_&lt;显示名&gt;）直接露给玩家。
        /// </summary>
        private static string StripObjectPrefix(string objectName)
        {
            const string prefix = "Card_";
            if (string.IsNullOrEmpty(objectName) || !objectName.StartsWith(prefix, System.StringComparison.Ordinal))
            {
                return objectName;
            }

            int separator = objectName.IndexOf('_', prefix.Length);
            if (separator < 0)
            {
                return objectName.Substring(prefix.Length);
            }

            return separator + 1 < objectName.Length ? objectName.Substring(separator + 1) : string.Empty;
        }

        public CardCategory Category => _card != null ? _card.Category : CardCategory.Item;

        public bool IsLocation => _card != null && _card.Category == CardCategory.Location;

        public bool IsPerson => _card != null && _card.Category == CardCategory.Person;

        public bool IsItem => _card != null && _card.Category == CardCategory.Item;

        /// <summary>正面朝上（法线朝上）为 true。</summary>
        public bool IsFaceUp => Vector3.Dot(transform.up, Vector3.up) > 0f;

        /// <summary>当前真正显示的那一面（正面或背面）的渲染器，用于取贴图生成边缘光。</summary>
        public Renderer VisibleFaceRenderer
        {
            get
            {
                GameObject face = IsFaceUp ? _front : _back;
                return face != null ? face.GetComponent<Renderer>() : null;
            }
        }

        public void Bind(CardData card)
        {
            _card = card;
        }

        [System.NonSerialized] private CardMeshBuilder.FaceMask _frontMask, _backMask;
        private static RaycastHit[] _hits = new RaycastHit[32];

        // 物理盒仍负责叠放；只有鼠标射线穿过齿孔、透明边缘时才继续找下层牌。
        public bool Covers(Ray ray)
        {
            bool front = IsFaceUp;
            GameObject face = front ? _front : _back;
            if (face == null) return true;
            Transform surface = face.transform;
            var plane = new Plane(surface.up, surface.position);
            return plane.Raycast(ray, out float distance) &&
                   (front ? _frontMask : _backMask).Contains(surface.InverseTransformPoint(ray.GetPoint(distance)));
        }

        public static CardView Pick(Ray ray, float maxDistance)
        {
            int count;
            while ((count = Physics.RaycastNonAlloc(ray, _hits, maxDistance, ~0,
                       QueryTriggerInteraction.Ignore)) == _hits.Length)
                System.Array.Resize(ref _hits, _hits.Length * 2);

            CardView best = null;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                if (hit.distance >= nearest) continue;
                CardView card = hit.collider.GetComponentInParent<CardView>();
                if (card != null && !card.Covers(ray)) continue;
                nearest = hit.distance;
                best = card; // 更近的桌面道具会挡住牌。
            }
            return best;
        }

        internal void BindFaces(GameObject front, GameObject back,
            CardMeshBuilder.FaceMask frontMask, CardMeshBuilder.FaceMask backMask)
        {
            _frontMask = frontMask;
            _backMask = backMask;
            BindFaces(front, back);
        }

        public void BindFaces(GameObject front, GameObject back)
        {
            _front = front;
            _back = back;
            RefreshFace();
        }

        /// <summary>按当前朝向立刻切换正反面（编辑模式也要用，Update 不跑）。</summary>
        public void RefreshFace()
        {
            Apply(IsFaceUp, force: true);
        }

        private void Update()
        {
            if (_front == null || _back == null)
            {
                return;
            }

            bool faceUp = IsFaceUp;
            if (faceUp != _lastFaceUp)
            {
                Apply(faceUp, force: false);
            }
        }

        private void Apply(bool faceUp, bool force)
        {
            if (!force && faceUp == _lastFaceUp)
            {
                return;
            }

            _lastFaceUp = faceUp;

            if (_front != null)
            {
                _front.SetActive(faceUp);
            }

            if (_back != null)
            {
                _back.SetActive(!faceUp);
            }
        }
    }
}

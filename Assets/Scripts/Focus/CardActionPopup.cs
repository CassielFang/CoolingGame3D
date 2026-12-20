using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FocusTest
{
    /// <summary>
    /// 把"点卡之后出现的操作条"从屏幕底部挪到被点卡牌旁边，并且可以整体关掉它的文字。
    ///
    /// 位置规则：
    ///   默认   —— 整个面板落在卡牌矩形之外的下方，面板右边与卡牌右边对齐；
    ///   兜底   —— 下方会掉出屏幕底边时，改到卡牌矩形的正上方，仍然与卡牌右边对齐。
    /// 位置由卡牌的屏幕包围盒算出，卡牌悬停抬起 / 翻面时会跟着走。
    ///
    /// 另外它负责卡牌另一侧的"卡槽"：当前行动需要附加卡时露出来，
    /// 卡槽是桌面上的 3D 贴图（高度与主卡未被选中时一致），
    /// 卡牌在左半屏就摆在卡右侧、在右半屏就摆在卡左侧；放进槽的牌由表现层缩小、斜放在槽上方。
    ///
    /// 挂在 ActionPanelUI 预制体的根节点上（和 ActionPanel 同一个物体）。
    /// TableInteraction 通过 ICardPopup 接口调用它，不需要在场景里连线。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardActionPopup : MonoBehaviour, ICardPopup
    {
        [Header("引用（留空自动查找）")]
        [Tooltip("操作条本体，留空 = 自动找子节点 Panel")]
        [SerializeField] private RectTransform panelRoot;

        [Tooltip("留空 = Camera.main")]
        [SerializeField] private Camera viewCamera;

        [Header("位置")]
        [Tooltip("面板与卡牌之间的间距（画布单位，1920 宽参考）")]
        [SerializeField] private float gap = 14f;

        [Tooltip("面板离屏幕边缘的最小留白（画布单位）")]
        [SerializeField] private float screenMargin = 12f;

        [Header("文字开关（勾上 = 关掉）")]
        [Tooltip("关掉左上角的卡名")]
        [SerializeField] private bool hideTitle = true;

        [Tooltip("关掉行动按钮上的字样：调查 / 交谈 / 前往")]
        [SerializeField] private bool hideActionLabels = true;

        [Tooltip("关掉提示行和错误说明")]
        [SerializeField] private bool hideHints = true;

        [Header("可点区域")]
        [Tooltip("勾上 = 点击范围就是按钮图案本身；取消 = 回到旧的透明按钮行（点哪儿都算）")]
        [SerializeField] private bool iconIsTheButton = true;

        [Header("卡槽")]
        [Tooltip("卡槽底图（桌面上的槽位贴图）")]
        [SerializeField] private Sprite slotSprite;

        [Tooltip("卡槽与主卡牌之间的间距（米）")]
        [SerializeField] private float slotWorldGap = 0.02f;

        [Tooltip("卡槽高度相对主卡牌高度的比例")]
        [SerializeField, Range(0.4f, 1.3f)] private float slotHeightFactor = 0.95f;

        [Tooltip("空着的时候卡槽的底色（场景里没找到 TableConfig 时用这个）")]
        [SerializeField] private Color slotIdleColor = new Color(0.55f, 0.55f, 0.58f, 1f);

        [Tooltip("可放入的牌拖到卡槽上方时的底色（红）")]
        [SerializeField] private Color slotHoverColor = new Color(0.9f, 0.2f, 0.16f, 1f);

        [Tooltip("不可放入的牌拖到卡槽上方时的底色（暗）")]
        [SerializeField] private Color slotRejectColor = new Color(0.22f, 0.22f, 0.24f, 1f);

        [Tooltip("卡槽里已经有卡时的底色")]
        [SerializeField] private Color slotFilledColor = new Color(0.88f, 0.76f, 0.5f, 1f);

        private ActionPanel _panel;
        private Transform _card;

        private TMP_Text _title;
        private TMP_Text _hint;
        private TMP_Text _message;
        private RectTransform _buttonRow;
        private Image _panelImage;
        private TMP_Text[] _labels = System.Array.Empty<TMP_Text>();
        private Image[] _buttonGraphics = System.Array.Empty<Image>();

        private Transform _slotTransform;
        private Material _slotMaterial;
        private Mesh _slotMesh;
        private Vector2 _slotSize;
        private bool _slotVisible;
        private bool _slotFilled;
        private bool _slotHover;
        private bool _slotHoverAccept;
        private TableConfig _slotConfig;

        public event System.Action SlotRemoveRequested;

        private void OnEnable()
        {
            EnsureRefs();
        }

        private void OnDestroy()
        {
            if (_slotTransform != null)
            {
                Destroy(_slotTransform.gameObject);
            }

            if (_slotMaterial != null)
            {
                Destroy(_slotMaterial);
            }

            if (_slotMesh != null)
            {
                Destroy(_slotMesh);
            }
        }

        // ── ICardPopup ──────────────────────────────────────────────────

        /// <summary>点中一张卡、面板刚显示时由 TableInteraction 调过来。</summary>
        public void ShowFor(Transform card)
        {
            _card = card;
            if (gameObject.activeInHierarchy && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }

            EnsureRefs();
            EnsureSlot();
            RefreshLabels();
            ApplyTextVisibility();
            ApplyHitArea();
            Reposition();
            if (_slotVisible)
            {
                UpdateSlotPose();
            }
        }

        /// <summary>取消选中：卡槽收起（面板的显隐由 ActionPanel 自己管）。</summary>
        public void Hide()
        {
            _card = null;
            SetSlot(false, false, null);
        }

        /// <summary>确认键两态：真正改颜色和可点性的是 ActionPanel（面板图就是按钮）。</summary>
        public void SetConfirmState(bool lit)
        {
            if (_panel == null)
            {
                _panel = GetComponent<ActionPanel>();
            }

            if (_panel != null)
            {
                _panel.SetConfirmState(lit);
            }
        }

        public void SetSlot(bool visible, bool filled, string cardName)
        {
            if (visible && _card != null)
            {
                EnsureSlot();
            }

            _slotFilled = filled;
            _slotVisible = visible;

            if (!visible)
            {
                _slotHover = false;
                _slotHoverAccept = false;
            }

            if (_slotTransform != null)
            {
                if (_slotTransform.gameObject.activeSelf != visible)
                {
                    _slotTransform.gameObject.SetActive(visible);
                }

                if (visible)
                {
                    UpdateSlotPose();
                }
            }

            RefreshSlotTint();
        }

        public void SetSlotHover(bool hover, bool acceptable)
        {
            acceptable = hover && acceptable;
            if (_slotHover == hover && _slotHoverAccept == acceptable)
            {
                return;
            }

            _slotHover = hover;
            _slotHoverAccept = acceptable;
            RefreshSlotTint();
        }

        public bool SlotContainsScreenPoint(Vector2 screenPoint)
        {
            if (_slotTransform == null || !_slotTransform.gameObject.activeInHierarchy)
            {
                return false;
            }

            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null)
            {
                return false;
            }

            var plane = new Plane(Vector3.up, _slotTransform.position);
            Ray ray = cam.ScreenPointToRay(screenPoint);
            if (!plane.Raycast(ray, out float enter))
            {
                return false;
            }

            Vector3 local = _slotTransform.InverseTransformPoint(ray.GetPoint(enter));
            return Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.z) <= 0.5f;
        }

        public bool TryGetSlotPose(out Vector3 position, out Quaternion rotation, out Vector2 size)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            size = Vector2.zero;

            if (_slotTransform == null || !_slotTransform.gameObject.activeInHierarchy)
            {
                return false;
            }

            position = _slotTransform.position;
            rotation = _slotTransform.rotation;
            size = _slotSize;
            return true;
        }

        // ── 每帧 ────────────────────────────────────────────────────────

        private void LateUpdate()
        {
            EnsureRefs();
            if (panelRoot == null || !panelRoot.gameObject.activeInHierarchy)
            {
                return;
            }

            // 按钮行每次 Show 都会重建，字号/颜色也由 ActionPanel 改，所以每帧兜一遍
            RefreshLabels();
            ApplyTextVisibility();
            ApplyHitArea();
            Reposition();

            if (_slotTransform != null && _slotTransform.gameObject.activeInHierarchy)
            {
                UpdateSlotPose();
                RefreshSlotTint();
            }
        }

        // ── 位置 ────────────────────────────────────────────────────────

        private void Reposition()
        {
            if (_card == null || panelRoot == null)
            {
                return;
            }

            var parent = panelRoot.parent as RectTransform;
            if (parent == null)
            {
                return;
            }

            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null)
            {
                return;
            }

            if (!TryGetCardScreenBounds(cam, _card, out Vector2 screenMin, out Vector2 screenMax))
            {
                return;
            }

            // 屏幕坐标 → 画布本地坐标（Overlay 画布，相机传 null）
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenMin, null, out Vector2 cardMin)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenMax, null, out Vector2 cardMax))
            {
                return;
            }

            Rect area = parent.rect;

            // 面板：卡牌矩形之外的下方（放不下就翻到正上方），右边与卡牌右边对齐
            PlacePanel(area, cardMin, cardMax);
        }

        private void PlacePanel(Rect area, Vector2 cardMin, Vector2 cardMax)
        {
            Vector2 size = panelRoot.sizeDelta;
            Vector3 scale = panelRoot.localScale;
            float width = Mathf.Abs(size.x * scale.x);
            float height = Mathf.Abs(size.y * scale.y);

            // 右边与卡牌右边对齐，再夹进屏幕
            float left = cardMax.x - width;
            left = Mathf.Min(left, area.xMax - screenMargin - width);
            left = Mathf.Max(left, area.xMin + screenMargin);

            // 默认挂在卡牌下方：面板上边缘压到卡牌下边缘之下 gap，整个面板落在卡牌矩形之外。
            // （bottom 是面板下边缘，所以要再减掉面板高度，否则面板会从卡牌底边往上长、压进卡牌里。）
            float bottom = cardMin.y - gap - height;
            if (bottom < area.yMin + screenMargin)
            {
                // 下方放不下：翻到卡牌正上方，面板下边缘贴着卡牌上边缘
                bottom = cardMax.y + gap;
            }

            bottom = Mathf.Clamp(bottom, area.yMin + screenMargin, area.yMax - screenMargin - height);

            // 统一成左下角定位，锚点和轴心都归零，之后只改 anchoredPosition
            NormalizeAnchors(panelRoot);

            var target = new Vector2(left - area.xMin, bottom - area.yMin);
            if ((panelRoot.anchoredPosition - target).sqrMagnitude > 0.01f)
            {
                panelRoot.anchoredPosition = target;
            }
        }

        private static void NormalizeAnchors(RectTransform rect)
        {
            if (rect.anchorMin != Vector2.zero || rect.anchorMax != Vector2.zero)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.zero;
            }

            if (rect.pivot != Vector2.zero)
            {
                rect.pivot = Vector2.zero;
            }
        }

        /// <summary>卡牌在屏幕上的包围盒（八个角投影，取并集）。</summary>
        private static bool TryGetCardScreenBounds(Camera cam, Transform card, out Vector2 min, out Vector2 max)
        {
            min = Vector2.zero;
            max = Vector2.zero;

            Renderer[] renderers = card.GetComponentsInChildren<Renderer>();
            bool found = false;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                Bounds bounds = renderer.bounds;
                Vector3 center = bounds.center;
                Vector3 extents = bounds.extents;

                for (int corner = 0; corner < 8; corner++)
                {
                    var point = new Vector3(
                        center.x + ((corner & 1) == 0 ? -extents.x : extents.x),
                        center.y + ((corner & 2) == 0 ? -extents.y : extents.y),
                        center.z + ((corner & 4) == 0 ? -extents.z : extents.z));

                    Vector3 screen = cam.WorldToScreenPoint(point);
                    if (screen.z <= 0f)
                    {
                        continue;
                    }

                    var current = new Vector2(screen.x, screen.y);
                    if (!found)
                    {
                        min = current;
                        max = current;
                        found = true;
                    }
                    else
                    {
                        min = Vector2.Min(min, current);
                        max = Vector2.Max(max, current);
                    }
                }
            }

            return found;
        }

        // ── 卡槽（桌面 3D 贴图） ─────────────────────────────────────────

        private void EnsureSlot()
        {
            if (_slotTransform != null || _card == null)
            {
                return;
            }

            Material template = FindTemplateMaterial(_card);
            Shader shader = template != null
                ? template.shader
                : Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                return;
            }

            _slotMaterial = template != null ? new Material(template) : new Material(shader);
            _slotMaterial.name = "M_ActionCardSlot";

            Texture texture = slotSprite != null ? slotSprite.texture : Texture2D.whiteTexture;
            if (_slotMaterial.HasProperty("_BaseMap"))
            {
                _slotMaterial.SetTexture("_BaseMap", texture);
            }
            else
            {
                _slotMaterial.mainTexture = texture;
            }

            if (_slotMaterial.HasProperty("_AlphaClip"))
            {
                _slotMaterial.SetFloat("_AlphaClip", 1f);
            }

            if (_slotMaterial.HasProperty("_Cutoff"))
            {
                _slotMaterial.SetFloat("_Cutoff", 0.08f);
            }

            if (_slotMaterial.HasProperty("_Surface"))
            {
                _slotMaterial.SetFloat("_Surface", 0f);
            }

            _slotMaterial.EnableKeyword("_ALPHATEST_ON");
            _slotMaterial.renderQueue = 2450;

            _slotMesh = BuildSlotMesh();
            var go = new GameObject("CardActionSlot");
            _slotTransform = go.transform;
            go.AddComponent<MeshFilter>().sharedMesh = _slotMesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _slotMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);

            RefreshSlotTint();
        }

        private static Material FindTemplateMaterial(Transform card)
        {
            if (card == null)
            {
                return null;
            }

            Renderer[] renderers = card.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || renderer.sharedMaterial == null)
                {
                    continue;
                }

                Material material = renderer.sharedMaterial;
                if (material.HasProperty("_BaseMap") || material.shader.name.Contains("Lit"))
                {
                    return material;
                }
            }

            return renderers.Length > 0 ? renderers[0].sharedMaterial : null;
        }

        private static Mesh BuildSlotMesh()
        {
            var mesh = new Mesh { name = "CardActionSlotMesh" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, -0.5f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 把槽摆在主卡的另一侧：卡牌中心在左半屏 → 槽在卡右侧，反之在左侧。
        /// 槽的高度 = 主卡未被选中时的高度；槽的朝向跟随主卡的水平朝向。
        /// </summary>
        private void UpdateSlotPose()
        {
            if (_slotTransform == null || _card == null)
            {
                return;
            }

            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null)
            {
                return;
            }

            BoxCollider box = _card.GetComponent<BoxCollider>();
            Vector3 scale = _card.lossyScale;
            float cardWidth = box != null
                ? Mathf.Abs(box.size.x * scale.x)
                : Mathf.Abs(scale.x) * 0.88f;
            float cardHeight = box != null
                ? Mathf.Abs(box.size.z * scale.z)
                : Mathf.Abs(scale.z);

            if (cardWidth <= 0.0001f || cardHeight <= 0.0001f)
            {
                return;
            }

            float aspect = 0.65f;
            if (slotSprite != null && slotSprite.rect.height > 0f)
            {
                aspect = slotSprite.rect.width / slotSprite.rect.height;
            }

            if (_slotConfig == null)
            {
                _slotConfig = FindAnyObjectByType<TableConfig>();
            }

            float currentSlotHeightFactor = _slotConfig != null ? _slotConfig.SlotHeightFactor : slotHeightFactor;
            float currentSlotWorldGap = _slotConfig != null ? _slotConfig.SlotWorldGap : slotWorldGap;

            float slotHeight = cardHeight * currentSlotHeightFactor;
            float slotWidth = slotHeight * aspect;
            _slotSize = new Vector2(slotWidth, slotHeight);

            // 槽的偏航角 = 主卡的水平朝向（忽略翻面带来的 X 轴 180°）
            Vector3 cardRight = _card.right;
            cardRight.y = 0f;
            float yaw = cardRight.sqrMagnitude > 1e-6f
                ? Mathf.Atan2(-cardRight.z, cardRight.x) * Mathf.Rad2Deg
                : 0f;
            Quaternion slotRotation = Quaternion.Euler(0f, yaw, 0f);

            // 高度与主卡未被选中时一致
            CardInteract interact = _card.GetComponent<CardInteract>();
            float restHeight = interact != null ? interact.RestHeight : _card.position.y;

            Vector3 rightDir = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up);
            if (rightDir.sqrMagnitude < 1e-6f)
            {
                rightDir = Vector3.right;
            }

            rightDir.Normalize();

            float cardHalf = HalfExtentAlong(rightDir, _card.rotation, cardWidth, cardHeight);
            float slotHalf = HalfExtentAlong(rightDir, slotRotation, slotWidth, slotHeight);

            float screenX = cam.WorldToScreenPoint(_card.position).x;
            float side = screenX < Screen.width * 0.5f ? 1f : -1f;

            Vector3 position = _card.position + rightDir * (side * (cardHalf + slotHalf + currentSlotWorldGap));
            position.y = restHeight;

            // 卡槽别被摆出桌面可用区域
            Bounds area = CardInteract.PlayArea;
            float halfX = HalfExtentAlong(Vector3.right, slotRotation, slotWidth, slotHeight);
            float halfZ = HalfExtentAlong(Vector3.forward, slotRotation, slotWidth, slotHeight);
            if (area.size.x < 90f)
            {
                float minX = area.min.x + halfX;
                float maxX = area.max.x - halfX;
                if (minX <= maxX)
                {
                    position.x = Mathf.Clamp(position.x, minX, maxX);
                }

                float minZ = area.min.z + halfZ;
                float maxZ = area.max.z - halfZ;
                if (minZ <= maxZ)
                {
                    position.z = Mathf.Clamp(position.z, minZ, maxZ);
                }
            }

            _slotTransform.SetPositionAndRotation(position, slotRotation);
            _slotTransform.localScale = new Vector3(slotWidth, 1f, slotHeight);
        }

        private static float HalfExtentAlong(Vector3 direction, Quaternion rotation, float width, float height)
        {
            Vector3 right = rotation * Vector3.right;
            Vector3 forward = rotation * Vector3.forward;
            float alongRight = Mathf.Abs(Vector3.Dot(direction, right));
            float alongForward = Mathf.Abs(Vector3.Dot(direction, forward));
            return (alongRight * width + alongForward * height) * 0.5f;
        }

        private void RefreshSlotTint()
        {
            if (_slotMaterial == null)
            {
                return;
            }

            Color idle = slotIdleColor;
            Color hover = slotHoverColor;
            Color reject = slotRejectColor;
            Color filled = slotFilledColor;

            if (_slotConfig == null)
            {
                _slotConfig = FindAnyObjectByType<TableConfig>();
            }

            if (_slotConfig != null)
            {
                idle = _slotConfig.SlotIdleColor;
                hover = _slotConfig.SlotHoverColor;
                reject = _slotConfig.SlotRejectColor;
                filled = _slotConfig.SlotFilledColor;
            }

            Color tint = _slotHover
                ? (_slotHoverAccept ? hover : reject)
                : (_slotFilled ? filled : idle);
            tint.a = 1f;

            if (_slotMaterial.HasProperty("_BaseColor"))
            {
                _slotMaterial.SetColor("_BaseColor", tint);
            }

            if (_slotMaterial.HasProperty("_EmissionColor"))
            {
                _slotMaterial.EnableKeyword("_EMISSION");
                Color emission = _slotHoverAccept ? tint * 0.35f : Color.black;
                emission.a = 1f;
                _slotMaterial.SetColor("_EmissionColor", emission);
            }
        }

        // ── 文字 ────────────────────────────────────────────────────────

        private void EnsureRefs()
        {
            if (panelRoot == null)
            {
                panelRoot = transform.Find("Panel") as RectTransform;
            }

            if (panelRoot == null)
            {
                return;
            }

            if (_title == null)
            {
                _title = FindText(panelRoot, "Title");
            }

            if (_hint == null)
            {
                _hint = FindText(panelRoot, "Hint");
            }

            if (_message == null)
            {
                _message = FindText(panelRoot, "Message");
            }

            if (_buttonRow == null)
            {
                _buttonRow = panelRoot.Find("Buttons") as RectTransform;
            }
        }

        private static TMP_Text FindText(RectTransform parent, string childName)
        {
            Transform child = parent.Find(childName);
            return child != null ? child.GetComponent<TMP_Text>() : null;
        }

        private void RefreshLabels()
        {
            if (_buttonRow == null)
            {
                return;
            }

            int count = _buttonRow.childCount;
            bool rebuild = _labels.Length != count;

            if (!rebuild)
            {
                for (int i = 0; i < _labels.Length; i++)
                {
                    if (_labels[i] == null)
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (!rebuild)
            {
                return;
            }

            var found = new System.Collections.Generic.List<TMP_Text>(count);
            var graphics = new System.Collections.Generic.List<Image>(count);
            for (int i = 0; i < count; i++)
            {
                Transform child = _buttonRow.GetChild(i);

                Image background = child.GetComponent<Image>();
                if (background != null)
                {
                    graphics.Add(background);
                }

                Transform label = child.Find("Label");
                if (label == null)
                {
                    continue;
                }

                TMP_Text text = label.GetComponent<TMP_Text>();
                if (text != null)
                {
                    found.Add(text);
                }
            }

            _labels = found.ToArray();
            _buttonGraphics = graphics.ToArray();
        }

        /// <summary>
        /// 只关 TMP 的渲染开关、不关 GameObject：
        /// ActionPanel 还会用 GetComponentInChildren 找这些文字改字号/颜色，关掉物体就找不到了。
        /// </summary>
        private void ApplyTextVisibility()
        {
            SetTextVisible(_title, !hideTitle);
            SetTextVisible(_hint, !hideHints);
            SetTextVisible(_message, !hideHints);

            for (int i = 0; i < _labels.Length; i++)
            {
                SetTextVisible(_labels[i], !hideActionLabels);
            }
        }

        private static void SetTextVisible(TMP_Text text, bool visible)
        {
            if (text == null || text.enabled == visible)
            {
                return;
            }

            text.enabled = visible;
        }

        // ── 可点区域 ────────────────────────────────────────────────────

        /// <summary>
        /// 文字一关，行动按钮就成了看不见的透明块，整块都能点，比看得见的图案大一圈。
        /// 所以只有一个行动时把点击权收到图案本身（Panel 的 Image）上，
        /// 行动按钮的 Image 关掉 raycast —— 可点范围 = 看得见的按钮图案。
        /// 真出现多个行动时反过来：图案让位、各自按钮接管，否则分不出点的是哪个。
        /// </summary>
        private void ApplyHitArea()
        {
            if (panelRoot == null)
            {
                return;
            }

            if (_panelImage == null)
            {
                _panelImage = panelRoot.GetComponent<Image>();
            }

            bool rowOwnsClicks = !iconIsTheButton || _buttonGraphics.Length > 1;
            SetRaycast(_panelImage, !rowOwnsClicks);

            for (int i = 0; i < _buttonGraphics.Length; i++)
            {
                Image background = _buttonGraphics[i];
                if (background == null)
                {
                    continue;
                }

                SetRaycast(background, rowOwnsClicks);

                Button button = background.GetComponent<Button>();
                if (button != null)
                {
                    Graphic target = rowOwnsClicks ? background : null;
                    if (button.targetGraphic != target)
                    {
                        button.targetGraphic = target;
                    }
                }
            }
        }

        private static void SetRaycast(Graphic graphic, bool on)
        {
            if (graphic != null && graphic.raycastTarget != on)
            {
                graphic.raycastTarget = on;
            }
        }
    }
}

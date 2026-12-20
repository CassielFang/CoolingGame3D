using System;
using System.Collections;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 笔记本：左侧透明晾晒层（绳 + 照片 + 线索条目），右侧从屏幕右边贴出的半本问题页。
    ///
    /// 左侧：
    /// - 细绳从屏幕左边一直拉到右边，卡面本身就是照片，直接用木夹挂在绳上，不再套胶片框；
    /// - 照片下面是该卡产出的线索条目（证据填空黑条）；
    /// - 按住左右拖动可查看后面的照片。
    ///
    /// 右侧（贴图左半本）：
    /// - 打开时从屏幕右侧滑入，关闭时滑出；
    /// - 每页问题按槽位列出“标签 + 黑色填空条”，填入后显示线索正文；
    /// - 线索拖到槽位，或先点线索再点槽位；点空槽清空；左右箭头翻页。
    /// </summary>
    public sealed class NotebookPanel : MonoBehaviour
    {
        private const string FirstClueDragHint = "拖拽左侧照片下的线索，到右侧填空";
        private const string DefaultHint = "把线索拖到右边的空里，或先点线索再点空。";
        private const string SelectedClueHint = "把线索拖到右边的空里，或再点一个空。";

        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private RectTransform clueStage;
        [SerializeField] private RectTransform clueList;
        [SerializeField] private RectTransform dock;
        [SerializeField] private Sprite bookDefaultSprite;
        [SerializeField] private RectTransform slotList;
        [SerializeField] private TMP_Text pageTitle;
        [SerializeField] private TMP_Text hint;
        [SerializeField] private TMP_Text emptyClueHint;
        [SerializeField] private TMP_Text emptySlotHint;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button prevPageButton;
        [SerializeField] private Button nextPageButton;

        [Header("文字样式")]
        [SerializeField] private TMP_FontAsset font;
        // 纸面/标签文字：黑色，保证在浅色书页底图上清晰；填框/线索条内的文字仍用浅色。
        [SerializeField] private Color ink = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Color selectedInk = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Color hintColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color captionColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private float hintFontSize = 14f;
        [SerializeField] private NotebookHintAlignment hintAlignment = NotebookHintAlignment.Left;
        [SerializeField] private Vector2 hintPosition = new Vector2(58f, 22f);
        [SerializeField] private float clueFontSize = 19.5f;
        [SerializeField] private float captionFontSize = 19.5f;
        [SerializeField] private float slotLabelFontSize = 24f;
        [SerializeField] private float slotFontSize = 19f;

        [Header("右侧半本滑出")]
        [SerializeField] private float slideOffset = 906f;
        [SerializeField] private float slideDuration = 0.34f;

        [Header("线索晾晒（左侧）")]
        [SerializeField] private ArtCatalog cardArtCatalog;
        [SerializeField] private Sprite pegSprite;
        [SerializeField] private Sprite clueEntrySprite;
        [SerializeField] private Texture2D ropeTexture;
        [SerializeField] private float clueGroupWidth = 262.6f;
        [SerializeField] private float clueCardHeight = 293.8f;
        [SerializeField] private float clueGroupGap = 44.2f;
        [SerializeField] private float clueSidePadding = 54.6f;
        [SerializeField] private float clueRopeY = 195f;
        [SerializeField] private float clueRopeHeight = 28.6f;
        [SerializeField] private float cluePhotoTop = 214.5f;
        [SerializeField] private float cluePegWidth = 52f;
        [SerializeField] private float cluePegHeight = 88.4f;
        [SerializeField] private float clueSlipGap = 7.8f;
        [SerializeField] private float clueSlipMinHeight = 57.2f;
        [SerializeField] private float clueSlipMaxHeight = 156f;
        [SerializeField] private float clueGroupTilt = 1.4f;
        [SerializeField] private float clueHoverLift = 2f;
        [SerializeField] private float clueSelectedLift = 4f;
        [SerializeField] private Color ropeTint = Color.white;
        [SerializeField] private Color clueEntryColor = new Color(0.78f, 0.78f, 0.78f, 1f);
        [SerializeField] private Color clueEntrySelectedColor = Color.white;
        [SerializeField] private Color clueEntryTextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color clueEntrySelectedTextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color clueCardPlaceholderColor = new Color(0.16f, 0.16f, 0.16f, 1f);

        [Header("问题页（右侧）")]
        [SerializeField] private Sprite slotFillSprite;
        [SerializeField] private Color slotFillColor = Color.white;
        [SerializeField] private Color slotFilledTextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color slotEmptyTextColor = new Color(0.92f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color slotLabelColor = new Color(0f, 0f, 0f, 1f);
        [SerializeField] private Vector2 slotEntrySize = new Vector2(590f, 74f);
        [SerializeField] private float slotRowGap = 12f;
        [SerializeField] private float slotLabelWidth = 118f;
        [SerializeField] private float slotBarHeight = 56f;

        private CaseSession _session;
        private int _pageIndex;
        private string _selectedClueId;
        private ScrollRect _clueScroll;
        private RectTransform _clueContent;
        private ClueScrollDragGuard _dragGuard;
        private bool _scrollHooked;
        private float _clueScrollNormalized;
        private Vector2 _dockHome;
        private Coroutine _slideRoutine;
        private ClueFlightEffect _flight;
        private readonly List<GameObject> _clueSpawned = new List<GameObject>();
        private readonly List<Button> _slotButtons = new List<Button>();
        private readonly List<GameObject> _slotRows = new List<GameObject>();
        private bool _hasCompletedFirstClueDrag;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public event Action Closed;

        /// <summary>
        /// TableConfig 调试入口：替换右侧半本底图，并调整底图在 Dock 内的 AnchoredPosition 和缩放。
        /// sprite 留空时恢复为预制体默认底图。
        /// </summary>
        public void ApplyBackgroundTuning(Sprite sprite, Vector2 anchoredPosition, Vector2 scale)
        {
            if (dock == null)
            {
                return;
            }

            Transform bookTransform = dock.Find("Book");
            if (bookTransform == null)
            {
                return;
            }

            if (bookTransform is RectTransform rect)
            {
                rect.anchoredPosition = anchoredPosition;
                rect.localScale = new Vector3(
                    Mathf.Max(0.01f, scale.x),
                    Mathf.Max(0.01f, scale.y),
                    1f);
            }

            Image image = bookTransform.GetComponent<Image>();
            if (image != null)
            {
                Sprite target = sprite != null ? sprite : bookDefaultSprite;
                if (target != null)
                {
                    image.sprite = target;
                }
            }
        }

        /// <summary>
        /// TableConfig 调试入口：调整提示文本的字号 / 对齐 / 位置。
        /// position 是提示文本对齐基准点相对屏幕左下角的偏移。
        /// </summary>
        public void ApplyHintTuning(float fontSize, NotebookHintAlignment alignment, Vector2 position)
        {
            hintFontSize = Mathf.Clamp(fontSize, 6f, 96f);
            hintAlignment = alignment;
            hintPosition = position;
            ApplyHintLayout();
        }

        private void ApplyHintLayout()
        {
            if (hint == null)
            {
                return;
            }

            hint.color = UiColors.Desaturate(hintColor);
            hint.enableAutoSizing = false;
            hint.fontSize = Mathf.Max(6f, hintFontSize);
            hint.alignment = hintAlignment switch
            {
                NotebookHintAlignment.Center => TextAlignmentOptions.Center,
                NotebookHintAlignment.Right => TextAlignmentOptions.Right,
                _ => TextAlignmentOptions.Left,
            };

            RectTransform rect = hint.rectTransform;
            if (rect == null)
            {
                return;
            }

            float pivotX = hintAlignment switch
            {
                NotebookHintAlignment.Center => 0.5f,
                NotebookHintAlignment.Right => 1f,
                _ => 0f,
            };
            rect.pivot = new Vector2(pivotX, 0f);
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, Mathf.Max(26f, hintFontSize + 12f));
            rect.anchoredPosition = hintPosition;
        }

        private void Awake()
        {
            if (dock != null) _dockHome = dock.anchoredPosition;
            ApplyHintLayout();
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (prevPageButton != null) prevPageButton.onClick.AddListener(() => ChangePage(-1));
            if (nextPageButton != null) nextPageButton.onClick.AddListener(() => ChangePage(1));

            // 点遮罩（笔记本范围外）也能收起
            Transform backdrop = transform.Find("Root/Backdrop");
            Image backdropImage = backdrop != null ? backdrop.GetComponent<Image>() : null;
            if (backdrop != null && backdropImage != null)
            {
                var backdropButton = backdrop.gameObject.GetComponent<Button>();
                if (backdropButton == null)
                {
                    backdropButton = backdrop.gameObject.AddComponent<Button>();
                }

                backdropButton.targetGraphic = backdropImage;
                backdropButton.transition = Selectable.Transition.None;
                backdropButton.onClick.AddListener(Close);
            }

            if (Application.isPlaying)
            {
                if (backdrop != null)
                {
                    backdrop.gameObject.SetActive(true);
                    if (backdropImage != null)
                    {
                        // 渐变底图的透明度由 sprite 自己决定，不要在这里覆盖成纯色。
                        backdropImage.color = Color.white;
                    }
                }

                HideImmediate();
            }
        }

        public void Bind(CaseSession session)
        {
            _session = session;
        }

        public void Open()
        {
            if (_session == null) return;

            bool wasOpen = root != null && root.gameObject.activeSelf;
            if (root != null) root.gameObject.SetActive(true);
            _pageIndex = Mathf.Clamp(_pageIndex, 0, Mathf.Max(0, _session.QuestionBook.Count - 1));
            Rebuild();

            if (dock == null)
            {
                return;
            }

            if (_slideRoutine != null)
            {
                StopCoroutine(_slideRoutine);
                _slideRoutine = null;
            }

            if (wasOpen || !Application.isPlaying)
            {
                dock.anchoredPosition = _dockHome;
                return;
            }

            _slideRoutine = StartCoroutine(SlideIn());
        }

        private IEnumerator SlideIn()
        {
            float duration = Mathf.Max(0.01f, slideDuration);
            float y = _dockHome.y;
            dock.anchoredPosition = new Vector2(_dockHome.x + slideOffset, y);
            float t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duration);
                float eased = 1f - Mathf.Pow(1f - k, 3f);
                dock.anchoredPosition = new Vector2(Mathf.LerpUnclamped(_dockHome.x + slideOffset, _dockHome.x, eased), y);
                yield return null;
            }

            dock.anchoredPosition = _dockHome;
            _slideRoutine = null;
        }

        public void Close()
        {
            if (root == null || !root.gameObject.activeSelf)
            {
                HideImmediate();
                return;
            }

            if (!Application.isPlaying)
            {
                HideImmediate();
                return;
            }

            if (dock == null)
            {
                HideImmediate();
                return;
            }

            if (_slideRoutine != null)
            {
                StopCoroutine(_slideRoutine);
                _slideRoutine = null;
            }

            _slideRoutine = StartCoroutine(SlideOut());
        }

        /// <summary>立刻合上笔记本（不播滑出动画）。完成问题页后流程自动推进时用。</summary>
        public void CloseImmediate()
        {
            if (root == null || !root.gameObject.activeSelf)
            {
                return;
            }

            HideImmediate();
        }

        private IEnumerator SlideOut()
        {
            float duration = Mathf.Max(0.01f, slideDuration * 0.8f);
            float y = _dockHome.y;
            Vector2 start = dock.anchoredPosition;
            Vector2 end = new Vector2(_dockHome.x + slideOffset, y);
            float t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duration);
                float eased = k * k * k;
                dock.anchoredPosition = Vector2.LerpUnclamped(start, end, eased);
                yield return null;
            }

            _slideRoutine = null;
            HideImmediate(fromSlide: true);
        }

        private void HideImmediate(bool fromSlide = false)
        {
            if (!fromSlide && _slideRoutine != null)
            {
                StopCoroutine(_slideRoutine);
                _slideRoutine = null;
            }

            if (root != null) root.gameObject.SetActive(false);
            if (dock != null) dock.anchoredPosition = _dockHome;
            _selectedClueId = null;
            Closed?.Invoke();
        }

        /// <summary>
        /// 合成结算时调用：让新产出的线索条目从卡牌所在屏幕位置飞到笔记本。
        /// 笔记本哪怕关着也能播放（特效在独立的顶层 Canvas 上）。
        /// </summary>
        public void PlayClueFlight(IReadOnlyList<ClueEntry> clues, Vector2 fromScreen, Vector2 toScreen)
        {
            if (clues == null || clues.Count == 0)
            {
                return;
            }

            if (_flight == null)
            {
                _flight = GetComponent<ClueFlightEffect>();
                if (_flight == null)
                {
                    _flight = gameObject.AddComponent<ClueFlightEffect>();
                }
            }

            _flight.Configure(clueEntrySprite, font, clueEntryTextColor);
            _flight.Play(clues, fromScreen, toScreen);
        }

        public void Toggle()
        {
            if (IsOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        private void ChangePage(int delta)
        {
            int count = _session != null ? _session.QuestionBook.Count : 0;
            if (count == 0)
            {
                return;
            }

            _pageIndex = (_pageIndex + delta + count) % count;
            Rebuild();
        }

        private void Rebuild()
        {
            RebuildClues();
            RebuildPage();
        }

        // ── 左页：晾片 ─────────────────────────────────────────────────────

        private void EnsureClueScroll()
        {
            if (clueList == null || _clueContent != null)
            {
                return;
            }

            _clueScroll = clueList.GetComponent<ScrollRect>();
            if (_clueScroll == null)
            {
                return;
            }

            _clueContent = _clueScroll.content;
            if (_clueContent == null)
            {
                return;
            }

            _dragGuard = clueList.GetComponent<ClueScrollDragGuard>();
            if (_dragGuard == null)
            {
                _dragGuard = clueList.gameObject.AddComponent<ClueScrollDragGuard>();
            }

            // 左页空白区域单击合上；拖动时 ScrollRect 会接管，不会触发点击。
            if (_clueScroll.viewport != null)
            {
                var blankClick = _clueScroll.viewport.GetComponent<ClueBlankAreaClick>();
                if (blankClick == null)
                {
                    blankClick = _clueScroll.viewport.gameObject.AddComponent<ClueBlankAreaClick>();
                }

                blankClick.Init(this);
            }

            if (!_scrollHooked)
            {
                _clueScroll.onValueChanged.AddListener(OnClueScrollChanged);
                _scrollHooked = true;
            }
        }

        private void OnClueScrollChanged(Vector2 value)
        {
            // 内容不够宽时会一直被压成 0，别覆盖掉记录的位置。
            if (_clueScroll != null && _clueContent != null)
            {
                RectTransform viewport = _clueScroll.viewport;
                float viewWidth = viewport != null ? viewport.rect.width : 0f;
                if (_clueContent.rect.width > viewWidth + 1f)
                {
                    _clueScrollNormalized = Mathf.Clamp01(value.x);
                }
            }
        }

        private void RebuildClues()
        {
            ClearClueSpawned();
            if (emptyClueHint != null)
            {
                emptyClueHint.gameObject.SetActive(true);
            }

            if (_session == null || clueList == null)
            {
                return;
            }

            EnsureClueScroll();
            if (_clueContent == null || _clueScroll == null)
            {
                return;
            }

            List<ClueGroup> groups = BuildClueGroups();
            RectTransform viewport = _clueScroll.viewport;
            float viewWidth = viewport != null ? Mathf.Max(1f, viewport.rect.width) : 648f;
            float groupWidth = Mathf.Max(120f, clueGroupWidth);
            float gap = Mathf.Max(4f, clueGroupGap);
            float padding = Mathf.Max(0f, clueSidePadding);
            float contentWidth = groups.Count == 0
                ? viewWidth
                : Mathf.Max(viewWidth, padding * 2f + groups.Count * groupWidth + (groups.Count - 1) * gap);

            _clueContent.sizeDelta = new Vector2(contentWidth, 0f);

            if (groups.Count > 0)
            {
                if (emptyClueHint != null)
                {
                    emptyClueHint.gameObject.SetActive(false);
                }

                CreateRope();

                float groupTop = Mathf.Max(0f, clueRopeY - clueRopeHeight * 0.5f - 10.4f);
                for (int i = 0; i < groups.Count; i++)
                {
                    float x = padding + i * (groupWidth + gap);
                    CreateClueGroup(_clueContent, groups[i], x, groupTop, groupWidth, i);
                }
            }

            // 恢复横向位置（重建会把 ScrollRect 的位置重置到最左）。
            float maxOffset = Mathf.Max(0f, contentWidth - viewWidth);
            float offset = Mathf.Clamp01(_clueScrollNormalized) * maxOffset;
            _clueContent.anchoredPosition = new Vector2(-offset, 0f);
            _clueScroll.horizontalNormalizedPosition = maxOffset > 0.5f ? offset / maxOffset : 0f;
        }

        private void ClearClueSpawned()
        {
            foreach (GameObject go in _clueSpawned)
            {
                if (go != null)
                {
                    Destroy(go);
                }
            }

            _clueSpawned.Clear();
        }

        private List<ClueGroup> BuildClueGroups()
        {
            var groups = new List<ClueGroup>();
            var byCard = new Dictionary<string, ClueGroup>(StringComparer.Ordinal);

            foreach (ClueEntry entry in _session.Notebook.Entries)
            {
                string cardId = string.IsNullOrEmpty(entry.SourceCardId) ? "" : entry.SourceCardId;
                if (!byCard.TryGetValue(cardId, out ClueGroup group))
                {
                    CardData card = FindCard(cardId);
                    group = new ClueGroup
                    {
                        CardId = cardId,
                        Card = card,
                        Title = card != null && !string.IsNullOrEmpty(card.DisplayName)
                            ? card.DisplayName
                            : (!string.IsNullOrEmpty(entry.SourceCardName) ? entry.SourceCardName : "其他线索")
                    };
                    byCard[cardId] = group;
                    groups.Add(group);
                }

                group.Entries.Add(entry);
            }

            groups.Sort((a, b) =>
            {
                int orderA = CardOrder(a.CardId);
                int orderB = CardOrder(b.CardId);
                if (orderA != orderB)
                {
                    return orderA.CompareTo(orderB);
                }

                return string.CompareOrdinal(a.Title, b.Title);
            });

            return groups;
        }

        private CardData FindCard(string cardId)
        {
            if (string.IsNullOrEmpty(cardId) || _session == null)
            {
                return null;
            }

            foreach (CardData card in _session.Bundle.Cards)
            {
                if (card != null && card.Id == cardId)
                {
                    return card;
                }
            }

            return null;
        }

        private int CardOrder(string cardId)
        {
            if (string.IsNullOrEmpty(cardId) || _session == null)
            {
                return int.MaxValue;
            }

            IReadOnlyList<CardData> cards = _session.Bundle.Cards;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] != null && cards[i].Id == cardId)
                {
                    return i;
                }
            }

            return int.MaxValue;
        }

        /// <summary>从屏幕左边一直拉到右边的绳子，固定在晾晒层上，不随照片区滚动。</summary>
        private void CreateRope()
        {
            float stageWidth = clueStage != null && clueStage.rect.width > 1f ? clueStage.rect.width : 1920f;
            float height = Mathf.Max(6f, clueRopeHeight);
            float y = -(clueRopeY - height * 0.5f);
            float u = ropeTexture != null && ropeTexture.width > 0 ? stageWidth / ropeTexture.width : 1f;

            RectTransform shadow = CreateRopeLayer("RopeShadow", stageWidth, height, y - 4f,
                new Color(0f, 0f, 0f, 0.5f), u, false);
            RectTransform rope = CreateRopeLayer("Rope", stageWidth, height, y, ropeTint, u, false);

            // 绳子压在滚动内容后面：照片和木夹都画在绳子之上，木夹才能视觉上夹住绳子。
            shadow.SetAsFirstSibling();
            rope.SetSiblingIndex(shadow.GetSiblingIndex() + 1);
        }

        private RectTransform CreateRopeLayer(
            string name, float width, float height, float y, Color color, float u, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            var rect = (RectTransform)go.transform;
            rect.SetParent(clueStage != null ? clueStage : _clueContent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(0f, y);

            var image = go.GetComponent<RawImage>();
            image.texture = ropeTexture;
            image.uvRect = new Rect(0f, 0f, u, 1f);
            image.color = ropeTexture != null ? color : new Color(color.r, color.g, color.b, color.a * 0.35f);
            image.raycastTarget = raycast;
            _clueSpawned.Add(go);
            return rect;
        }

        private void CreateClueGroup(
            RectTransform content, ClueGroup group, float x, float top, float width, int index)
        {
            var go = new GameObject(
                "ClueGroup_" + (string.IsNullOrEmpty(group.CardId) ? "Other" : group.CardId),
                typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(content, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, 700f);
            rect.anchoredPosition = new Vector2(x, -top);
            // 每张照片晾得歪一点，像真的夹在绳上
            float tilt = (Hash01(group.CardId + index) * 2f - 1f) * Mathf.Max(0f, clueGroupTilt);
            rect.localRotation = Quaternion.Euler(0f, 0f, tilt);
            _clueSpawned.Add(go);

            // 整组保护：组内空白不触发“点空白合上”，但仍可拖动滚动。
            var groupHitImage = go.AddComponent<Image>();
            groupHitImage.color = new Color(0f, 0f, 0f, 0f);
            groupHitImage.raycastTarget = true;
            go.AddComponent<ClueGroupHitBlocker>();

            float photoW = width;
            float photoH = Mathf.Max(60f, clueCardHeight);
            float photoTop = Mathf.Max(0f, cluePhotoTop - top);

            // 卡面本身就是照片：直接挂在绳上，不再套胶片外框或窗口底托。
            var photoGo = new GameObject("Photo", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            var photoRect = (RectTransform)photoGo.transform;
            photoRect.SetParent(rect, false);
            photoRect.anchorMin = new Vector2(0f, 1f);
            photoRect.anchorMax = new Vector2(0f, 1f);
            photoRect.pivot = new Vector2(0f, 1f);
            photoRect.sizeDelta = new Vector2(photoW, photoH);
            photoRect.anchoredPosition = new Vector2(0f, -photoTop);

            Texture2D face = group.Card != null && cardArtCatalog != null
                ? cardArtCatalog.FaceOf(group.Card.Id, _session != null ? _session.CurrentSceneId : null)
                : null;
            var faceImage = photoGo.GetComponent<RawImage>();
            faceImage.texture = face;
            faceImage.color = face != null ? Color.white : clueCardPlaceholderColor;
            faceImage.raycastTarget = false;

            if (face != null)
            {
                var photoShadow = photoGo.AddComponent<Shadow>();
                photoShadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
                photoShadow.effectDistance = new Vector2(4f, -6f);
                photoShadow.useGraphicAlpha = true;
            }

            // 木夹挂在绳子上，压在照片顶部
            var pegGo = new GameObject("Peg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var pegRect = (RectTransform)pegGo.transform;
            pegRect.SetParent(rect, false);
            pegRect.anchorMin = new Vector2(0f, 1f);
            pegRect.anchorMax = new Vector2(0f, 1f);
            pegRect.pivot = new Vector2(0f, 1f);
            pegRect.sizeDelta = new Vector2(cluePegWidth, cluePegHeight);
            pegRect.anchoredPosition = new Vector2((width - cluePegWidth) * 0.5f, 0f);
            var pegImage = pegGo.GetComponent<Image>();
            pegImage.sprite = pegSprite;
            pegImage.color = pegSprite != null ? Color.white : new Color(0.63f, 0.63f, 0.63f, 1f);
            pegImage.raycastTarget = false;

            float y = photoTop + photoH + 10.4f;
            string title = string.IsNullOrEmpty(group.Title) ? "其他线索" : group.Title;
            CreateText(rect, "CardName", title, captionFontSize, captionColor,
                TextAlignmentOptions.Top, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(width, 31.2f), new Vector2(0f, -y), false, true, 1);
            y += 31.2f + 6.5f;

            for (int i = 0; i < group.Entries.Count; i++)
            {
                float entryHeight = MeasureClueHeight(group.Entries[i].Text, width);
                CreateClueEntry(rect, group.Entries[i], new Vector2(0f, -y), width, entryHeight);
                y += entryHeight + clueSlipGap;
            }

            rect.sizeDelta = new Vector2(width, y + 24f);
        }

        private float MeasureClueHeight(string text, float width)
        {
            float innerWidth = Mathf.Max(52f, width - 44.2f);
            float preferred = clueFontSize * 1.35f;
            if (font != null)
            {
                // 用一个临时文本量真实行高，避免多行线索把纸条挤爆
                preferred = -1f;
            }

            if (font != null)
            {
                var probe = new GameObject("HeightProbe", typeof(RectTransform), typeof(TextMeshProUGUI));
                var probeRect = (RectTransform)probe.transform;
                probeRect.SetParent(transform, false);
                probeRect.sizeDelta = new Vector2(innerWidth, 1000f);
                var probeText = probe.GetComponent<TextMeshProUGUI>();
                probeText.font = font;
                probeText.fontSize = clueFontSize;
                probeText.textWrappingMode = TextWrappingModes.Normal;
                probeText.text = text;
                preferred = probeText.GetPreferredValues(text, innerWidth, 0f).y;
                Destroy(probe);
            }
            else if (!string.IsNullOrEmpty(text))
            {
                preferred = (Mathf.CeilToInt(text.Length / Mathf.Max(6f, innerWidth / clueFontSize)) + 1) * clueFontSize * 1.3f;
            }

            return Mathf.Clamp(preferred + 33.8f, clueSlipMinHeight, Mathf.Max(clueSlipMinHeight, clueSlipMaxHeight));
        }

        private Button CreateClueEntry(Transform parent, ClueEntry entry, Vector2 position, float width, float height)
        {
            bool selected = entry.Id == _selectedClueId;
            var go = new GameObject("Clue_" + entry.Id, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = position;

            var image = go.GetComponent<Image>();
            image.sprite = clueEntrySprite;
            image.type = clueEntrySprite != null && clueEntrySprite.border.sqrMagnitude > 0f
                ? Image.Type.Sliced
                : Image.Type.Simple;
            image.preserveAspect = false;
            image.color = selected ? clueEntrySelectedColor : clueEntryColor;
            image.raycastTarget = true;
            if (clueEntrySprite == null)
            {
                image.color = selected ? clueEntrySelectedColor : clueEntryColor;
            }

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.42f);
            shadow.effectDistance = new Vector2(2f, -3f);
            shadow.useGraphicAlpha = true;

            TMP_Text label = CreateText(rect, "Label", entry.Text, clueFontSize,
                selected ? clueEntrySelectedTextColor : clueEntryTextColor, TextAlignmentOptions.MidlineLeft,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(width - 44.2f, height - 10.4f), new Vector2(10.4f, 0f), selected, false, 0);
            label.margin = new Vector4(0f, 3.9f, 0f, 3.9f);
            if (font != null)
            {
                // 极长的线索缩小字号兜底
                float preferred = label.GetPreferredValues(entry.Text, width - 44.2f, 0f).y;
                if (preferred > height - 15.6f)
                {
                    label.enableAutoSizing = true;
                    label.fontSizeMin = clueFontSize * 0.6f;
                    label.fontSizeMax = clueFontSize;
                }
            }

            var button = go.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            var lift = go.AddComponent<ClueEntryLift>();
            lift.Init(selected, clueHoverLift, clueSelectedLift);

            string clueId = entry.Id;
            var drag = go.AddComponent<ClueEntryDrag>();
            drag.Init(clueId);

            button.onClick.AddListener(() => OnClueClicked(clueId));
            _clueSpawned.Add(go);
            return button;
        }

        private void OnClueClicked(string clueId)
        {
            if (_dragGuard != null && _dragGuard.IsDragging)
            {
                return;
            }

            _selectedClueId = _selectedClueId == clueId ? null : clueId;
            SetHint(_selectedClueId != null ? SelectedClueHint : DefaultHint);
            RebuildClues();
        }

        /// <summary>第一次把线索成功拖进右侧空格前，左下角始终显示固定教学提示。</summary>
        private void SetHint(string message)
        {
            if (hint == null)
            {
                return;
            }

            hint.color = UiColors.Desaturate(hintColor);
            hint.text = _hasCompletedFirstClueDrag ? message : FirstClueDragHint;
        }

        // ── 右页：问题页 ───────────────────────────────────────────────────

        private void RebuildPage()
        {
            ClearSlots();
            ShowEmptySlot(false, "");
            if (_session == null || _session.QuestionBook.Count == 0)
            {
                if (pageTitle != null)
                {
                    pageTitle.color = UiColors.Desaturate(ink);
                    pageTitle.text = "还没有问题页";
                }
                ShowEmptySlot(true, "还没有问题页。");
                return;
            }

            QuestionPageModel page = _session.QuestionBook.Pages[_pageIndex];
            if (pageTitle != null)
            {
                pageTitle.color = UiColors.Desaturate(ink);
                pageTitle.text = page.Title + "（" + (_pageIndex + 1) + "/" + _session.QuestionBook.Count + "）";
            }

            int index = 0;
            float rowPitch = slotEntrySize.y + slotRowGap;
            foreach (QuestionSlotState slot in page.Slots)
            {
                string filled = FilledText(slot);
                bool filledNow = slot.HoldsClue || !string.IsNullOrEmpty(slot.PlacedCardId);
                bool hasClue = slot.HoldsClue;

                var row = new GameObject("Slot_" + slot.Id, typeof(RectTransform));
                var rowRect = (RectTransform)row.transform;
                rowRect.SetParent(slotList, false);
                rowRect.anchorMin = new Vector2(0f, 1f);
                rowRect.anchorMax = new Vector2(0f, 1f);
                rowRect.pivot = new Vector2(0f, 1f);
                rowRect.sizeDelta = new Vector2(slotEntrySize.x, slotEntrySize.y);
                rowRect.anchoredPosition = new Vector2(0f, -index * rowPitch);

                string slotLabel = slot.Definition != null ? slot.Definition.Label : "";
                CreateText(rowRect, "Label", slotLabel, slotLabelFontSize, slotLabelColor,
                    TextAlignmentOptions.MidlineLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(slotLabelWidth - 6f, slotEntrySize.y - 18f), new Vector2(0f, -10f), true, false, 1, false);
                _slotRows.Add(row);

                float barX = slotLabelWidth;
                float barWidth = Mathf.Max(120f, slotEntrySize.x - slotLabelWidth);
                float barHeight = Mathf.Min(slotBarHeight, slotEntrySize.y - 14f);
                float barY = -(slotEntrySize.y - barHeight) * 0.5f - 2f;

                var barGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                var barRect = (RectTransform)barGo.transform;
                barRect.SetParent(rowRect, false);
                barRect.anchorMin = new Vector2(0f, 1f);
                barRect.anchorMax = new Vector2(0f, 1f);
                barRect.pivot = new Vector2(0f, 1f);
                barRect.sizeDelta = new Vector2(barWidth, barHeight);
                barRect.anchoredPosition = new Vector2(barX, barY);

                var barImage = barGo.GetComponent<Image>();
                barImage.sprite = slotFillSprite;
                barImage.type = slotFillSprite != null && slotFillSprite.border.sqrMagnitude > 0f
                    ? Image.Type.Sliced
                    : Image.Type.Simple;
                barImage.preserveAspect = false;
                barImage.color = slotFillSprite != null ? slotFillColor : new Color(0.11f, 0.11f, 0.11f, 0.95f);
                barImage.raycastTarget = true;
                if (slotFillSprite == null)
                {
                    // 没有底图时用颜色凑一个黑条
                    barImage.color = new Color(0.11f, 0.11f, 0.11f, 0.95f);
                }

                var button = barGo.AddComponent<Button>();
                button.targetGraphic = barImage;
                var colors = button.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.1f, 1.1f, 1.1f, 1f);
                colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
                colors.selectedColor = Color.white;
                colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
                colors.fadeDuration = 0.08f;
                button.colors = colors;

                TMP_Text label = CreateText(barRect, "Text", filled, slotFontSize,
                    filledNow ? slotFilledTextColor : slotEmptyTextColor,
                    TextAlignmentOptions.MidlineLeft,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(barWidth - 40f, barHeight - 6f),
                    new Vector2(4f, 0f), false, false, 0, false);
                label.enableAutoSizing = true;
                label.fontSizeMin = 10f;
                label.fontSizeMax = slotFontSize;
                label.overflowMode = TextOverflowModes.Ellipsis;

                string slotId = slot.Id;
                button.onClick.AddListener(() => OnSlotClicked(page, slotId));

                var drop = barGo.AddComponent<ClueDropSlot>();
                drop.Init(this, page.Id, slot.Id, label);

                _slotButtons.Add(button);
                index++;
            }

            if (page.Slots.Count == 0)
            {
                ShowEmptySlot(true, "这一页暂时没有要填的空。");
            }

            SetHint(DefaultHint);
        }

        private string FilledText(QuestionSlotState slot)
        {
            if (slot.HoldsClue)
            {
                ClueEntry entry = _session != null ? _session.Notebook.Find(slot.PlacedClueId) : null;
                return entry != null ? entry.Text : slot.PlacedClueId;
            }

            if (!string.IsNullOrEmpty(slot.PlacedCardId))
            {
                CardData card = FindCard(slot.PlacedCardId);
                return card != null && !string.IsNullOrEmpty(card.DisplayName) ? card.DisplayName : slot.PlacedCardId;
            }

            return "（空）";
        }

        private void ShowEmptySlot(bool visible, string text)
        {
            if (emptySlotHint == null)
            {
                return;
            }

            emptySlotHint.gameObject.SetActive(visible);
            if (visible)
            {
                emptySlotHint.color = UiColors.Desaturate(ink);
                emptySlotHint.text = text;
            }
        }

        /// <summary>
        /// 线索拖到槽位时调用：只有该槽位接受这条线索才真正填入。
        /// 由 ClueDropSlot 在 IDropHandler 里调用。
        /// </summary>
        public bool HandleClueDrop(string pageId, string slotId, ClueEntryDrag drag)
        {
            if (_session == null || drag == null)
            {
                return false;
            }

            QuestionPageModel page = _session.QuestionBook.Find(pageId);
            QuestionSlotState slot = page != null ? page.FindSlot(slotId) : null;
            if (slot == null)
            {
                return false;
            }

            if (!QuestionPageModel.IsClueCorrect(slot, drag.ClueId))
            {
                SetHint("这条线索对不上这个空。");
                return false;
            }

            if (!_session.PlaceClueAnswer(pageId, slotId, drag.ClueId))
            {
                SetHint("这个空已经填过了。");
                return false;
            }

            drag.CancelDrag();
            _selectedClueId = null;
            _hasCompletedFirstClueDrag = true;
            Rebuild();
            SetHint("填上了。");
            return true;
        }

        private void OnSlotClicked(QuestionPageModel page, string slotId)
        {
            if (_session == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(_selectedClueId))
            {
                QuestionSlotState slot = page != null ? page.FindSlot(slotId) : null;
                if (slot != null && QuestionPageModel.IsClueCorrect(slot, _selectedClueId))
                {
                    if (_session.PlaceClueAnswer(page.Id, slotId, _selectedClueId))
                    {
                        _selectedClueId = null;
                        Rebuild();
                        SetHint("填上了。");
                    }
                    else
                    {
                        SetHint("这个空已经填过了。");
                    }
                }
                else
                {
                    SetHint("这条线索对不上这个空。");
                }

                return;
            }

            _session.ClearAnswer(page.Id, slotId);
            Rebuild();
            SetHint("擦掉了。");
        }

        // ── 小工具 ──────────────────────────────────────────────────────────

        private Image CreateRectImage(
            Transform parent, string name, Sprite sprite, Color color,
            Vector2 anchor, Vector2 position, Vector2 size, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = color;
            image.raycastTarget = raycast;
            _clueSpawned.Add(go);
            return image;
        }

        private TMP_Text CreateText(
            Transform parent, string name, string content, float size, Color color,
            TextAlignmentOptions align, Vector2 anchor, Vector2 pivot, Vector2 rectSize,
            Vector2 offset, bool bold, bool shadow, int shadowLevel, bool trackAsClue = true)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = rectSize;
            rect.anchoredPosition = offset;

            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.color = UiColors.Desaturate(color);
            text.alignment = align;
            text.text = content ?? "";
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            if (bold)
            {
                text.fontStyle = FontStyles.Bold;
            }

            if (shadow)
            {
                var textShadow = go.AddComponent<Shadow>();
                textShadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
                textShadow.effectDistance = new Vector2(1.2f, -1.4f);
                textShadow.useGraphicAlpha = true;
            }

            if (trackAsClue)
            {
                _clueSpawned.Add(go);
            }

            return text;
        }

        private void ClearSlots()
        {
            foreach (GameObject row in _slotRows)
            {
                if (row != null)
                {
                    Destroy(row);
                }
            }

            // 兜底清掉没有进行表的旧按钮，避免重排后残留。
            foreach (Button button in _slotButtons)
            {
                if (button != null)
                {
                    Destroy(button.gameObject);
                }
            }

            _slotRows.Clear();
            _slotButtons.Clear();
        }

        private static float Hash01(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (!string.IsNullOrEmpty(text))
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        h ^= text[i];
                        h *= 16777619u;
                    }
                }

                return (h & 0xFFFFFFu) / 16777215f;
            }
        }

        private sealed class ClueGroup
        {
            public string CardId;
            public CardData Card;
            public string Title;
            public readonly List<ClueEntry> Entries = new List<ClueEntry>();
        }
    }
}

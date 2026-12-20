using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 线索条目的拖拽源：拖起时在根 Canvas 上生成一张跟随指针的“幽灵卡片”，
    /// 放下后由目标槽位的 <see cref="ClueDropSlot"/> 决定是否接收。
    /// 只负责拖动表现，对错判定和填格交给 NotebookPanel。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class ClueEntryDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        private RectTransform _rect;
        private Image _plate;
        private TMP_Text _label;
        private string _clueId;
        private GameObject _ghost;

        public string ClueId => _clueId;

        public void Init(string clueId)
        {
            _clueId = clueId;
            Cache();
        }

        private void Awake()
        {
            Cache();
        }

        private void Cache()
        {
            _rect = transform as RectTransform;
            _plate = GetComponent<Image>();
            _label = GetComponentInChildren<TMP_Text>(true);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _ghost != null)
            {
                return;
            }

            _ghost = BuildGhost();
            if (_ghost != null)
            {
                Follow(eventData);
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            Follow(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            CancelDrag();
        }

        private void OnDisable()
        {
            CancelDrag();
        }

        /// <summary>成功后立刻收起幽灵卡，避免槽位重建把卡片销毁后幽灵卡留在屏幕上。</summary>
        public void CancelDrag()
        {
            if (_ghost != null)
            {
                Destroy(_ghost);
                _ghost = null;
            }
        }

        private void Follow(PointerEventData eventData)
        {
            if (_ghost == null)
            {
                return;
            }

            Canvas root = _ghost.GetComponentInParent<Canvas>();
            if (root == null)
            {
                return;
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    (RectTransform)root.transform, eventData.position, root.worldCamera, out Vector2 local))
            {
                ((RectTransform)_ghost.transform).anchoredPosition = local;
            }
        }

        private GameObject BuildGhost()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null || _rect == null || _plate == null)
            {
                return null;
            }

            Canvas root = canvas.rootCanvas;
            var go = new GameObject(
                "ClueDragGhost",
                typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
            go.layer = gameObject.layer;

            var rt = (RectTransform)go.transform;
            rt.SetParent(root.transform, false);
            rt.SetAsLastSibling();
            rt.sizeDelta = _rect.rect.size;

            var image = go.GetComponent<Image>();
            image.sprite = _plate.sprite;
            image.color = _plate.color;
            image.type = _plate.type;
            image.preserveAspect = false;
            image.raycastTarget = false;

            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.25f);
            shadow.effectDistance = new Vector2(3f, -4f);
            shadow.useGraphicAlpha = true;

            var group = go.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            group.alpha = 0.98f;

            var textGo = new GameObject(
                "Label",
                typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var textRect = (RectTransform)textGo.transform;
            textRect.SetParent(rt, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(12f, 4f);
            textRect.offsetMax = new Vector2(-12f, -4f);

            var text = textGo.GetComponent<TextMeshProUGUI>();
            text.raycastTarget = false;
            if (_label != null)
            {
                text.font = _label.font;
                text.fontSize = _label.fontSize;
                text.color = UiColors.Desaturate(_label.color);
                text.alignment = _label.alignment;
                text.text = _label.text;
            }

            return go;
        }
    }
}

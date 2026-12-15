using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 挂在横向 ScrollRect 上：
    /// - 记录是否正在拖动，供 NotebookPanel 屏蔽“拖动结束时顺带选中线索”的误触；
    /// - 把鼠标滚轮转成横向滑动（ScrollRect 的滚轮默认只认竖向）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClueScrollDragGuard : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        [SerializeField] private float wheelStep = 90f;

        private ScrollRect _scroll;
        private bool _wasEnabled = true;

        public bool IsDragging { get; private set; }

        private void Awake()
        {
            _scroll = GetComponent<ScrollRect>();
        }

        private void OnEnable()
        {
            if (_scroll == null)
            {
                _scroll = GetComponent<ScrollRect>();
            }

            _wasEnabled = _scroll != null && _scroll.horizontal;
        }

        private void OnDisable()
        {
            IsDragging = false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                IsDragging = true;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            IsDragging = false;
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_scroll == null || !_scroll.horizontal || _scroll.vertical)
            {
                return;
            }

            RectTransform content = _scroll.content;
            RectTransform viewport = _scroll.viewport;
            if (content == null || viewport == null)
            {
                return;
            }

            float maxOffset = Mathf.Max(0f, content.rect.width - viewport.rect.width);
            if (maxOffset <= 0.5f)
            {
                return;
            }

            // 滚轮向上 = 看更靠前（左边）的内容，和竖向列表的手感一致。
            Vector2 pos = content.anchoredPosition;
            pos.x = Mathf.Clamp(pos.x + eventData.scrollDelta.y * wheelStep, -maxOffset, 0f);
            content.anchoredPosition = pos;
            _scroll.horizontalNormalizedPosition = Mathf.Clamp01(-pos.x / maxOffset);
        }
    }
}

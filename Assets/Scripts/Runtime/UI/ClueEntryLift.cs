using UnityEngine;
using UnityEngine.EventSystems;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 线索条目的“抬起”反馈：指针移入/按下/选中时，整块底板连同文字一起上浮。
    /// 由 NotebookPanel 在生成线索条目时挂上并初始化，不参与任何规则逻辑。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class ClueEntryLift : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler
    {
        private RectTransform _rect;
        private Vector2 _basePosition;
        private bool _selected;
        private float _hoverLift = 2f;
        private float _selectedLift = 5f;
        private float _targetLift;
        private float _currentLift;
        private bool _ready;

        /// <summary>由 NotebookPanel 在条目生成后调用。</summary>
        public void Init(bool selected, float hoverLift, float selectedLift)
        {
            _rect = transform as RectTransform;
            if (_rect == null)
            {
                return;
            }

            _basePosition = _rect.anchoredPosition;
            _selected = selected;
            _hoverLift = hoverLift;
            _selectedLift = selectedLift;
            _targetLift = selected ? _selectedLift : 0f;
            _currentLift = _targetLift;
            _rect.anchoredPosition = _basePosition + Vector2.up * _currentLift;
            _ready = true;
        }

        private void Awake()
        {
            _rect = transform as RectTransform;
        }

        private void Update()
        {
            if (!_ready || _rect == null)
            {
                return;
            }

            float t = 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime);
            _currentLift = Mathf.Lerp(_currentLift, _targetLift, t);
            _rect.anchoredPosition = _basePosition + Vector2.up * _currentLift;
        }

        private void OnDisable()
        {
            if (_rect == null || !_ready)
            {
                return;
            }

            _targetLift = _selected ? _selectedLift : 0f;
            _currentLift = _targetLift;
            _rect.anchoredPosition = _basePosition + Vector2.up * _currentLift;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!_ready) return;
            _targetLift = _selected ? _selectedLift + 2f : _hoverLift;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!_ready) return;
            _targetLift = _selected ? _selectedLift : 0f;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_ready) return;
            _targetLift = _selected ? _selectedLift + 4f : _hoverLift + 4f;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!_ready) return;
            _targetLift = _selected ? _selectedLift + 2f : _hoverLift;
        }
    }
}

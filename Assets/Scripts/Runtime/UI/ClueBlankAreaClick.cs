using UnityEngine;
using UnityEngine.EventSystems;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 挂在左页线索滚动区的 Viewport 上。
    /// 单击空白处（未拖动）时合上笔记本；拖动仍由 ScrollRect 处理，不会触发点击。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClueBlankAreaClick : MonoBehaviour, IPointerClickHandler
    {
        private NotebookPanel _panel;

        public void Init(NotebookPanel panel)
        {
            _panel = panel;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _panel?.Close();
        }
    }
}

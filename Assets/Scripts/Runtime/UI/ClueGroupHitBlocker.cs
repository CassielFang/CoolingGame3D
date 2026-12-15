using UnityEngine;
using UnityEngine.EventSystems;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 线索组（照片 + 卡片名称 + 线索条）的整组命中保护：
    /// 点击组内空白不会穿透到 Viewport 触发“点空白合上”，拖动则继续冒泡给 ScrollRect。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClueGroupHitBlocker : MonoBehaviour, IPointerClickHandler
    {
        public void OnPointerClick(PointerEventData eventData)
        {
            // 有意留空：组内不是“UI 之外的空白”。
        }
    }
}

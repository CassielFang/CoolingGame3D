using System;
using UnityEngine;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 贴在卡牌旁边的"确认键 + 卡槽"。
    ///
    /// 具体实现在 Assembly-CSharp（FocusTest.CardActionPopup）：它要读卡牌的屏幕包围盒、
    /// 要摆卡槽，那些代码放在 Focus 目录下，而 CoolingGame.Runtime 的 asmdef 不能反向引用
    /// Assembly-CSharp——所以由 Runtime 声明接口、上层去实现，运行时按接口找。
    /// </summary>
    public interface ICardPopup
    {
        /// <summary>点中一张卡：把确认键摆到这张卡旁边。</summary>
        void ShowFor(Transform card);

        /// <summary>取消选中：确认键和卡槽一起收起。</summary>
        void Hide();

        /// <summary>
        /// 确认键的两态。true = 亮起（当前能执行），false = 第二态（没有对应配方，点不动）。
        /// </summary>
        void SetConfirmState(bool lit);

        /// <summary>
        /// 卡槽。visible = 要不要露出来；filled = 里面已经有一张卡；cardName 是那张卡的名字。
        /// </summary>
        void SetSlot(bool visible, bool filled, string cardName);

        /// <summary>拖拽经过卡槽时的高亮。</summary>
        void SetSlotHover(bool hover);

        /// <summary>屏幕点是否落在卡槽上（用于拖放裁决和挡住穿透点击）。</summary>
        bool SlotContainsScreenPoint(Vector2 screenPoint);

        /// <summary>点了一下已填的卡槽：把那边的卡还回去。</summary>
        event Action SlotRemoveRequested;
    }
}

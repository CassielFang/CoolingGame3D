using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 问题页槽位的拖放目标。只把“哪条线索落到哪个槽”转交给 NotebookPanel，
    /// 由 NotebookPanel 校验 AcceptedClueIds 后再决定填不填。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClueDropSlot : MonoBehaviour, IDropHandler
    {
        private NotebookPanel _owner;
        private string _pageId;
        private string _slotId;
        private TMP_Text _label;
        private Coroutine _flash;

        public void Init(NotebookPanel owner, string pageId, string slotId, TMP_Text label)
        {
            _owner = owner;
            _pageId = pageId;
            _slotId = slotId;
            _label = label;
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (_owner == null || eventData.pointerDrag == null)
            {
                return;
            }

            ClueEntryDrag drag = eventData.pointerDrag.GetComponent<ClueEntryDrag>();
            if (drag == null)
            {
                return;
            }

            if (!_owner.HandleClueDrop(_pageId, _slotId, drag))
            {
                FlashWrong();
            }
        }

        /// <summary>拖错时槽位文字闪一下红，不改槽位状态。</summary>
        public void FlashWrong()
        {
            if (_label == null)
            {
                return;
            }

            if (_flash != null)
            {
                StopCoroutine(_flash);
            }

            _flash = StartCoroutine(FlashRoutine());
        }

        private IEnumerator FlashRoutine()
        {
            Color original = _label.color;
            _label.color = new Color(0.55f, 0.55f, 0.55f, 1f);
            yield return new WaitForSecondsRealtime(0.35f);
            if (_label != null)
            {
                _label.color = original;
            }

            _flash = null;
        }

        private void OnDisable()
        {
            if (_flash != null)
            {
                StopCoroutine(_flash);
                _flash = null;
            }
        }
    }
}

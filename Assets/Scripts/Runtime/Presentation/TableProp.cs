using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 桌角的常驻物件：合上的笔记本、报纸。
    /// 点一下打开对应界面，不参与卡牌拖拽。
    /// </summary>
    public sealed class TableProp : MonoBehaviour
    {
        public enum PropKind
        {
            Notebook,
            Newspaper,
        }

        [SerializeField] private PropKind kind = PropKind.Notebook;

        [Tooltip("报纸类物件用哪一份报纸（NewspaperId）；空则用当前触发的")]
        [SerializeField] private string newspaperId;

        public PropKind Kind => kind;

        public string NewspaperId => newspaperId;

        public void SetKind(PropKind value)
        {
            kind = value;
        }

        public void SetNewspaper(string id)
        {
            newspaperId = id;
        }
    }
}

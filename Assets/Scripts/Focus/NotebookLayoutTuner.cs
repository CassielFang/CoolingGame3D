using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 只负责右侧笔记本在屏幕上的位置，便于在 Inspector 里直接调。
    /// 挂在 Notebook 上；改 Position 即可，编辑模式和运行时都会生效。
    /// 不改 NotebookPanel 的翻页/填充逻辑。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class NotebookLayoutTuner : MonoBehaviour
    {
        [Tooltip("留空时自动取自身 RectTransform")]
        [SerializeField] private RectTransform notebook;

        [Tooltip("相对屏幕右侧的偏移（Canvas 单位）：X 越小越靠左，Y 0 为垂直居中")]
        [SerializeField] private Vector2 position = new Vector2(-20f, 0f);

        [SerializeField] private bool applyInEditMode = true;

        private void Awake()
        {
            Resolve();
            Apply();
        }

        private void OnEnable()
        {
            Resolve();
            Apply();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying && !applyInEditMode) return;
            Apply();
        }

        private void OnValidate()
        {
            // 笔记本根节点在场景里默认是关闭的，OnValidate 让编辑状态下也能直接看位置
            if (notebook == null) return;
            notebook.anchoredPosition = position;
        }

        [ContextMenu("应用笔记本位置")]
        public void Apply()
        {
            Resolve();
            if (notebook != null) notebook.anchoredPosition = position;
        }

        private void Resolve()
        {
            if (notebook == null) notebook = transform as RectTransform;
        }
    }
}

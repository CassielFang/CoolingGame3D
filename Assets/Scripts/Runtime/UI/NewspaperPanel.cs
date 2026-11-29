using CoolingGame.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 报纸：桌角的报纸物件点开后铺满屏幕，显示标题和正文。
    /// </summary>
    public sealed class NewspaperPanel : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text body;
        [SerializeField] private Button closeButton;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        private void Awake()
        {
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            if (Application.isPlaying)
            {
                // 编辑时 Backdrop 是淡的（免得挡 Scene 视图），运行时压暗桌面
                Transform backdrop = transform.Find("Root/Backdrop");
                if (backdrop != null)
                {
                    backdrop.gameObject.SetActive(true);
                    if (backdrop.TryGetComponent(out Image backdropImage))
                    {
                        backdropImage.color = new Color(0f, 0f, 0f, 0.55f);
                    }
                }

                Close();
            }
        }

        public void Open(NewspaperData data)
        {
            if (root == null || data == null)
            {
                return;
            }

            if (title != null) title.text = data.Title ?? "";
            if (body != null) body.text = data.Body ?? "";
            root.gameObject.SetActive(true);
        }

        public void Close()
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
            }
        }
    }
}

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

        private GameObject _alert;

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

        /// <summary>有新内容时在物件上方显示红色感叹号，打开后清除。</summary>
        public void SetAlert(bool on)
        {
            if (!on)
            {
                _alertPendingPop = false;
                if (_alert != null)
                {
                    _alert.SetActive(false);
                }

                return;
            }

            if (_alert == null)
            {
                Texture2D texture = Resources.Load<Texture2D>("UI/AlertIcon");
                if (texture == null)
                {
                    return;
                }

                Material alertMaterial = RuntimeMaterialTemplates.CreateUnlitTransparent();
                if (alertMaterial == null)
                {
                    return;
                }

                _alert = new GameObject("NewAlert", typeof(MeshFilter), typeof(MeshRenderer));
                _alert.transform.SetParent(transform, false);

                var meshFilter = _alert.GetComponent<MeshFilter>();
                var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                meshFilter.sharedMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);

                var renderer = _alert.GetComponent<MeshRenderer>();
                alertMaterial.SetTexture("_BaseMap", texture);
                alertMaterial.SetFloat("_Surface", 1f);
                alertMaterial.SetFloat("_Blend", 0f);
                alertMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                alertMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                alertMaterial.SetFloat("_ZWrite", 0f);
                alertMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                alertMaterial.renderQueue = 3010;
                renderer.sharedMaterial = alertMaterial;
            }

            // 摆在物件自身范围内（别伸出桌子边缘，那样会出画）
            bool alreadyVisible = _alert.activeSelf;
            _alert.transform.localPosition = new Vector3(-0.28f, 0.05f, 0.26f);
            _alert.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _alert.transform.localScale = new Vector3(0.1f, 0.1f, 1f);
            _alert.SetActive(true);

            // 已经在显示的不要再弹：TableInteraction 每帧都会拿最新状态调一次，
            // 每帧重播会把感叹号永远卡在起始的小尺寸上。
            if (alreadyVisible)
            {
                return;
            }

            PlayAlertPop();
        }

        /// <summary>
        /// 物件先被藏起来（没出场）、随后才放出来的情况：感叹号是在隐藏时挂上的，
        /// 显形瞬间补一次弹出；物件处于隐藏状态时协程起不来，先记下来。
        /// </summary>
        private void OnEnable()
        {
            if (_alert == null || !_alert.activeSelf || !_alertPendingPop)
            {
                return;
            }

            _alertPendingPop = false;
            PlayAlertPop();
        }

        private Coroutine _alertAnim;
        private bool _alertPendingPop;

        private void PlayAlertPop()
        {
            if (_alert == null)
            {
                return;
            }

            if (!isActiveAndEnabled)
            {
                // 起不了协程：先缩到起始大小，等 OnEnable 里再补。
                _alert.transform.localScale = new Vector3(0.04f, 0.04f, 1f);
                _alertPendingPop = true;
                return;
            }

            _alertPendingPop = false;

            // 弹出来（不要硬切）
            if (_alertAnim != null)
            {
                StopCoroutine(_alertAnim);
            }

            _alertAnim = StartCoroutine(PopIn(_alert.transform));
        }

        private System.Collections.IEnumerator PopIn(Transform target)
        {
            Vector3 full = new Vector3(0.1f, 0.1f, 1f);
            float t = 0f;
            while (t < 1f)
            {
                if (target == null)
                {
                    yield break;
                }

                t += Time.deltaTime / 0.18f;
                float eased = 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
                target.localScale = Vector3.Lerp(full * 0.4f, full * 1.08f, eased);
                yield return null;
            }

            if (target != null)
            {
                target.localScale = full;
            }
        }
    }
}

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

                _alert = new GameObject("NewAlert", typeof(MeshFilter), typeof(MeshRenderer));
                _alert.transform.SetParent(transform, false);

                var meshFilter = _alert.GetComponent<MeshFilter>();
                var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
                meshFilter.sharedMesh = temp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(temp);

                var renderer = _alert.GetComponent<MeshRenderer>();
                var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                material.SetTexture("_BaseMap", texture);
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = 3010;
                renderer.sharedMaterial = material;
            }

            // 浮在物件左上角一点，略朝相机（桌角物件本身是平躺的）
            _alert.transform.localPosition = new Vector3(-0.42f, 0.03f, 0.42f);
            _alert.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _alert.transform.localScale = new Vector3(0.1f, 0.1f, 1f);
            _alert.SetActive(true);

            // 弹出来（不要硬切）
            if (_alertAnim != null)
            {
                StopCoroutine(_alertAnim);
            }

            _alertAnim = StartCoroutine(PopIn(_alert.transform));
        }

        private Coroutine _alertAnim;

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

using CoolingGame.Core;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 把卡牌数据挂到它的 3D 物体上，并负责"只显示朝上的那一面"。
    ///
    /// 正面和背面是两块独立的挤出薄板（形状可以不同：正面是档案纸、背面是胶片框），
    /// 翻面动画转到 90° 时自动切换显示，看起来就是一张卡翻了个面。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardView : MonoBehaviour
    {
        [System.NonSerialized] private CardData _card;
        [System.NonSerialized] private GameObject _front;
        [System.NonSerialized] private GameObject _back;
        [System.NonSerialized] private bool _lastFaceUp;

        [System.NonSerialized] private GameObject _stamp;

        /// <summary>盖 [CHECKED] 印章（第一阶段"查看过的文件"用）。</summary>
        public void SetChecked(bool on)
        {
            if (!on)
            {
                if (_stamp != null)
                {
                    _stamp.SetActive(false);
                }

                return;
            }

            if (_stamp == null)
            {
                Texture2D texture = Resources.Load<Texture2D>("UI/CheckedStamp");
                if (texture == null)
                {
                    return;
                }

                _stamp = new GameObject("CheckedStamp", typeof(MeshFilter), typeof(MeshRenderer));
                _stamp.transform.SetParent(transform, false);

                var meshFilter = _stamp.GetComponent<MeshFilter>();
                meshFilter.sharedMesh = PrimitiveMesh();

                var renderer = _stamp.GetComponent<MeshRenderer>();
                var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                material.SetTexture("_BaseMap", texture);
                material.SetFloat("_Surface", 1f);              // Transparent
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = 3000;
                renderer.sharedMaterial = material;

                _stampAspect = texture.width / (float)Mathf.Max(1, texture.height);
            }

            // 贴在卡面正上方，尺寸约卡宽一半，倾斜一点更像盖章
            _stamp.transform.localPosition = new Vector3(0f, 0.006f, 0f);
            _stamp.transform.localRotation = Quaternion.Euler(90f, 0f, -12f);
            // 平面按贴图真实宽高比缩放，否则 3:1 的印章会被压成横条
            _stamp.transform.localScale = new Vector3(0.068f * _stampAspect, 0.068f, 1f);
            _stamp.SetActive(true);
        }

        [System.NonSerialized] private float _stampAspect = 3f;

        private static Mesh _quadMesh;

        private static Mesh PrimitiveMesh()
        {
            if (_quadMesh != null)
            {
                return _quadMesh;
            }

            var temp = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quadMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(temp);
            return _quadMesh;
        }

        public CardData Card => _card;

        public string CardId => _card != null ? _card.Id : null;

        public string DisplayName => _card != null ? _card.DisplayName : name;

        public CardCategory Category => _card != null ? _card.Category : CardCategory.Item;

        public bool IsLocation => _card != null && _card.Category == CardCategory.Location;

        public bool IsPerson => _card != null && _card.Category == CardCategory.Person;

        public bool IsItem => _card != null && _card.Category == CardCategory.Item;

        /// <summary>正面朝上（法线朝上）为 true。</summary>
        public bool IsFaceUp => Vector3.Dot(transform.up, Vector3.up) > 0f;

        /// <summary>当前真正显示的那一面（正面或背面）的渲染器，用于取贴图生成边缘光。</summary>
        public Renderer VisibleFaceRenderer
        {
            get
            {
                GameObject face = IsFaceUp ? _front : _back;
                return face != null ? face.GetComponent<Renderer>() : null;
            }
        }

        public void Bind(CardData card)
        {
            _card = card;
        }

        /// <summary>由 CardFactory 调用：登记正反两面。</summary>
        public void BindFaces(GameObject front, GameObject back)
        {
            _front = front;
            _back = back;
            RefreshFace();
        }

        /// <summary>按当前朝向立刻切换正反面（编辑模式也要用，Update 不跑）。</summary>
        public void RefreshFace()
        {
            Apply(IsFaceUp, force: true);
        }

        private void Update()
        {
            if (_front == null || _back == null)
            {
                return;
            }

            bool faceUp = IsFaceUp;
            if (faceUp != _lastFaceUp)
            {
                Apply(faceUp, force: false);
            }
        }

        private void Apply(bool faceUp, bool force)
        {
            if (!force && faceUp == _lastFaceUp)
            {
                return;
            }

            _lastFaceUp = faceUp;

            if (_front != null)
            {
                _front.SetActive(faceUp);
            }

            if (_back != null)
            {
                _back.SetActive(!faceUp);
            }
        }
    }
}

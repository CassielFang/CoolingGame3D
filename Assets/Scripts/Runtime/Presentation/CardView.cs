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

        public CardData Card => _card;

        public string CardId => _card != null ? _card.Id : null;

        public string DisplayName => _card != null ? _card.DisplayName : name;

        public CardCategory Category => _card != null ? _card.Category : CardCategory.Item;

        public bool IsLocation => _card != null && _card.Category == CardCategory.Location;

        public bool IsPerson => _card != null && _card.Category == CardCategory.Person;

        public bool IsItem => _card != null && _card.Category == CardCategory.Item;

        /// <summary>正面朝上（法线朝上）为 true。</summary>
        public bool IsFaceUp => Vector3.Dot(transform.up, Vector3.up) > 0f;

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

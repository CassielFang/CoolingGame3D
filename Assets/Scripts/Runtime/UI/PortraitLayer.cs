using System.Collections;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 人物立绘层：左右各一张，从屏幕外滑入、说话方亮、非说话方压暗。
    /// 节点来自 Prefab（可拖可缩），这里只负责换图和滑动。
    /// </summary>
    public sealed class PortraitLayer : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RawImage left;
        [SerializeField] private RawImage right;
        [SerializeField] private ArtCatalog artCatalog;

        [Header("节奏")]
        [SerializeField] private float slideDuration = 0.26f;
        [SerializeField] private Color dimmedColor = new Color(0.45f, 0.45f, 0.47f, 1f);

        [Tooltip("立绘高度（像素）。宽度按贴图宽高比自动算，不会拉伸")]
        [SerializeField] private float portraitHeight = 940f;

        private Coroutine _leftRoutine;
        private Coroutine _rightRoutine;

        private void Awake()
        {
            // 编辑模式保留可见（方便调位置），运行时先藏起来
            if (!Application.isPlaying)
            {
                return;
            }

            HideAll();
        }

        public void HideAll()
        {
            SetSide(left, null, false, true);
            SetSide(right, null, false, true);
        }

        /// <summary>按对白的一行更新左右立绘。</summary>
        public void ApplyLine(string leftKey, string rightKey, bool leftDimmed, bool rightDimmed)
        {
            Texture2D leftTexture = string.IsNullOrEmpty(leftKey) || artCatalog == null
                ? null
                : artCatalog.PortraitOf(leftKey);
            Texture2D rightTexture = string.IsNullOrEmpty(rightKey) || artCatalog == null
                ? null
                : artCatalog.PortraitOf(rightKey);

            SetSide(left, leftTexture, leftDimmed, false);
            SetSide(right, rightTexture, rightDimmed, false);
        }

        /// <summary>点人物卡时只把这一侧推出来（不播对白）。</summary>
        public void ShowSingle(Texture2D texture, bool leftSide)
        {
            if (leftSide)
            {
                SetSide(right, null, false, false);
            }
            else
            {
                SetSide(left, null, false, false);
            }

            SetSide(leftSide ? left : right, texture, false, false);
        }

        private void SetSide(RawImage target, Texture2D texture, bool dimmed, bool instant)
        {
            if (target == null)
            {
                return;
            }

            Coroutine routine = target == left ? _leftRoutine : _rightRoutine;
            if (routine != null)
            {
                StopCoroutine(routine);
            }

            if (texture == null)
            {
                target.texture = null;
                target.gameObject.SetActive(false);
                return;
            }

            target.texture = texture;
            target.gameObject.SetActive(true);

            // 按贴图真实宽高算宽度：高度固定，宽度 = 高度 × (宽/高)，
            // 不靠肉眼看比例，避免立绘被拉伸。
            float width = portraitHeight * texture.width / texture.height;
            target.rectTransform.sizeDelta = new Vector2(width, portraitHeight);

            // 立绘固定在桌子两侧，不再从屏幕外滑入——按效果图改成淡入
            Color targetColor = dimmed ? dimmedColor : Color.white;

            // 整层被关掉时（交谈视角会关它）不能启动协程，直接到位
            if (!gameObject.activeInHierarchy || !isActiveAndEnabled)
            {
                target.color = targetColor;
                return;
            }

            target.color = new Color(targetColor.r, targetColor.g, targetColor.b, 0f);
            Coroutine result = StartCoroutine(FadeIn(target, targetColor, instant));
            if (target == left)
            {
                _leftRoutine = result;
            }
            else
            {
                _rightRoutine = result;
            }
        }

        private IEnumerator FadeIn(RawImage target, Color targetColor, bool instant)
        {
            if (instant)
            {
                target.color = targetColor;
                yield break;
            }

            float t = 0f;
            while (t < 1f)
            {
                if (target == null)
                {
                    yield break;
                }

                t += Time.deltaTime / slideDuration;
                Color color = targetColor;
                color.a = Mathf.Clamp01(t);
                target.color = color;
                yield return null;
            }

            if (target != null)
            {
                target.color = targetColor;
            }
        }
    }
}

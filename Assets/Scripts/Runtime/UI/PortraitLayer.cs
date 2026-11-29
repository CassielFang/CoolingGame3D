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

            // 用 pivot 判断这一侧是从左边还是右边滑入
            float side = target.rectTransform.pivot.x > 0.5f ? 1f : -1f;
            float width = target.rectTransform.sizeDelta.x;
            Vector2 hidden = new Vector2(side * -width, target.rectTransform.anchoredPosition.y);
            Vector2 shown = new Vector2(0f, target.rectTransform.anchoredPosition.y);

            if (texture == null)
            {
                target.texture = null;
                target.gameObject.SetActive(false);
                target.rectTransform.anchoredPosition = hidden;
                return;
            }

            target.texture = texture;
            target.gameObject.SetActive(true);
            target.color = dimmed ? dimmedColor : Color.white;

            // 整层被关掉时（交谈视角会关它）不能启动协程，直接到位
            if (!gameObject.activeInHierarchy || !isActiveAndEnabled)
            {
                target.rectTransform.anchoredPosition = shown;
                return;
            }

            Coroutine result = StartCoroutine(Slide(target, hidden, shown, instant));
            if (target == left)
            {
                _leftRoutine = result;
            }
            else
            {
                _rightRoutine = result;
            }
        }

        private IEnumerator Slide(RawImage target, Vector2 from, Vector2 to, bool instant)
        {
            if (instant)
            {
                target.rectTransform.anchoredPosition = to;
                yield break;
            }

            if (Vector2.Distance(target.rectTransform.anchoredPosition, to) < 1f)
            {
                yield break;
            }

            Vector2 start = target.rectTransform.anchoredPosition;
            float t = 0f;
            while (t < 1f)
            {
                if (target == null)
                {
                    yield break;
                }

                t += Time.deltaTime / slideDuration;
                target.rectTransform.anchoredPosition = Vector2.Lerp(
                    start, to, 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f));
                yield return null;
            }

            if (target != null)
            {
                target.rectTransform.anchoredPosition = to;
            }
        }
    }
}

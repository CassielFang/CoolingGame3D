using System.Collections;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 人物立绘层：左右各一张，说话方亮、非说话方压暗。
    /// 出现 / 换人 / 退场都是“滑入滑出 + 渐显渐隐”同步进行（左侧从左边、右侧从右边）；
    /// 同一张立绘在连续对白里保持不动，不会每句都重播。
    /// 节点来自 Prefab（可拖可缩），这里只负责换图、亮度和滑动 / 淡入淡出。
    /// </summary>
    public sealed class PortraitLayer : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RawImage left;
        [SerializeField] private RawImage right;
        [SerializeField] private ArtCatalog artCatalog;

        [Header("节奏")]
        [Tooltip("完整滑入 / 滑出一次的时间（秒）。半路反向时按剩余距离缩短")]
        [SerializeField] private float slideDuration = 0.26f;

        [Tooltip("透明度在整段滑动的前百分之多少走完：1 = 与位移同时结束，0.6 = 先渐显/渐隐完再滑完")]
        [Range(0.1f, 1f)]
        [SerializeField] private float fadePortion = 1f;

        [Tooltip("滑出屏幕后再多推出去的距离（画布单位），确保完全看不见")]
        [SerializeField] private float offscreenMargin = 60f;

        [SerializeField] private Color dimmedColor = new Color(0.45f, 0.45f, 0.47f, 1f);

        [Tooltip("立绘高度（像素）。宽度按贴图宽高比自动算，不会拉伸")]
        [SerializeField] private float portraitHeight = 940f;

        // 逻辑上“该显示哪张图”（null = 该收起）。请求和它一致时只更新亮度。
        private Texture2D _leftDesired;
        private Texture2D _rightDesired;

        // 归位点。用 localPosition 记：换图改 sizeDelta 不会动它。
        private Vector3 _leftHome;
        private Vector3 _rightHome;

        private Coroutine _leftRoutine;
        private Coroutine _rightRoutine;

        private void Awake()
        {
            CaptureHome();

            // 编辑模式保留可见（方便调位置），运行时先藏起来
            if (!Application.isPlaying)
            {
                return;
            }

            HideAllInstant();
        }

        public void HideAll()
        {
            SetSide(left, null, false);
            SetSide(right, null, false);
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

            SetSide(left, leftTexture, leftDimmed);
            SetSide(right, rightTexture, rightDimmed);
        }

        /// <summary>点人物卡时只把这一侧推出来（不播对白）。</summary>
        public void ShowSingle(Texture2D texture, bool leftSide)
        {
            if (leftSide)
            {
                SetSide(right, null, false);
            }
            else
            {
                SetSide(left, null, false);
            }

            SetSide(leftSide ? left : right, texture, false);
        }

        private void SetSide(RawImage target, Texture2D texture, bool dimmed)
        {
            if (target == null)
            {
                return;
            }

            bool isLeft = target == left;
            Color color = dimmed ? dimmedColor : Color.white;
            Texture2D desired = isLeft ? _leftDesired : _rightDesired;

            // 目标没变（同一张图 / 都为空）：只更新亮度，
            // 正在进行的滑动 / 淡入淡出不打断，避免连续对白里立绘一直重播。
            if (desired == texture && target.gameObject.activeSelf == (texture != null))
            {
                Color current = target.color;
                target.color = new Color(color.r, color.g, color.b, current.a);
                return;
            }

            if (isLeft)
            {
                _leftDesired = texture;
            }
            else
            {
                _rightDesired = texture;
            }

            StopSide(isLeft);

            // 整层被关掉时（交谈视角会关它）或不在播放中，不能启动协程，直接到位
            if (!Application.isPlaying || !gameObject.activeInHierarchy || !isActiveAndEnabled)
            {
                ApplyInstant(target, texture, isLeft, color);
                return;
            }

            Coroutine routine = StartCoroutine(SlideRoutine(target, texture, isLeft, color));
            if (isLeft)
            {
                _leftRoutine = routine;
            }
            else
            {
                _rightRoutine = routine;
            }
        }

        /// <summary>换图 / 退场都走这里：旧图边滑边淡出，新图再从同一侧边滑边淡入。</summary>
        private IEnumerator SlideRoutine(RawImage target, Texture2D texture, bool isLeft, Color color)
        {
            if (texture == null)
            {
                if (target.gameObject.activeSelf)
                {
                    yield return SlideTo(target, OffscreenLocal(target, isLeft), isLeft, target.color, 0f);
                }

                target.texture = null;
                target.gameObject.SetActive(false);
                FinishSide(isLeft);
                yield break;
            }

            // 屏上还有别的图：先让它边滑出边淡出
            if (target.gameObject.activeSelf && target.texture != null && target.texture != texture)
            {
                yield return SlideTo(target, OffscreenLocal(target, isLeft), isLeft, target.color, 0f);
            }

            if (target.texture != texture)
            {
                ApplyTexture(target, texture, color);
                target.rectTransform.localPosition = OffscreenLocal(target, isLeft);
                SetAlpha(target, 0f);
                target.gameObject.SetActive(true);
            }
            else
            {
                // 同一张图但可能正滑到一半（比如上一步刚被要求退场）：滑回来、淡回来即可
                if (!target.gameObject.activeSelf)
                {
                    target.rectTransform.localPosition = OffscreenLocal(target, isLeft);
                    SetAlpha(target, 0f);
                    target.gameObject.SetActive(true);
                }
            }

            yield return SlideTo(target, Home(isLeft), isLeft, color, 1f);
            FinishSide(isLeft);
        }

        private IEnumerator SlideTo(RawImage target, Vector3 toLocal, bool isLeft, Color rgb, float toAlpha)
        {
            RectTransform rect = target.rectTransform;
            Vector3 fromLocal = rect.localPosition;
            float fromAlpha = target.color.a;

            float fullDistance = Mathf.Abs(Home(isLeft).x - OffscreenLocal(target, isLeft).x);
            float distance = Mathf.Abs(toLocal.x - fromLocal.x);
            if (distance < 0.5f)
            {
                rect.localPosition = toLocal;
                SetColor(target, rgb, toAlpha);
                yield break;
            }

            // 半路反向时按剩余距离缩短，免得短距离也慢慢挪
            float duration = Mathf.Max(
                0.06f,
                slideDuration * Mathf.Clamp01(distance / Mathf.Max(1f, fullDistance)));

            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (target == null)
                {
                    yield break;
                }

                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                float move = t * t * (3f - 2f * t);
                rect.localPosition = Vector3.LerpUnclamped(fromLocal, toLocal, move);

                // 透明度按 fadePortion 单独走一条曲线：默认与位移同时收尾
                float fade = Mathf.Clamp01(t / Mathf.Max(0.0001f, fadePortion));
                fade = fade * fade * (3f - 2f * fade);
                SetColor(target, rgb, Mathf.LerpUnclamped(fromAlpha, toAlpha, fade));

                yield return null;
            }

            if (target != null)
            {
                rect.localPosition = toLocal;
                SetColor(target, rgb, toAlpha);
            }
        }

        /// <summary>这一侧的屏幕外位置（父节点本地坐标）：左图整张在屏左外，右图整张在屏右外。</summary>
        private Vector3 OffscreenLocal(RawImage target, bool isLeft)
        {
            RectTransform rect = target.rectTransform;

            var portraitCorners = new Vector3[4];
            rect.GetWorldCorners(portraitCorners);

            var screenCorners = new Vector3[4];
            ((RectTransform)transform).GetWorldCorners(screenCorners);

            Vector3 world = rect.position;
            if (isLeft)
            {
                // 让立绘的右边缘退到屏幕左边缘之外
                world.x += (screenCorners[0].x - offscreenMargin) - portraitCorners[0].x;
            }
            else
            {
                // 让立绘的左边缘退到屏幕右边缘之外
                world.x += (screenCorners[2].x + offscreenMargin) - portraitCorners[2].x;
            }

            return rect.parent.InverseTransformPoint(world);
        }

        private void ApplyTexture(RawImage target, Texture2D texture, Color color)
        {
            target.texture = texture;

            // 按贴图真实宽高算宽度：高度固定，宽度 = 高度 × (宽/高)，
            // 不靠肉眼看比例，避免立绘被拉伸。
            float width = portraitHeight * texture.width / texture.height;
            target.rectTransform.sizeDelta = new Vector2(width, portraitHeight);
            SetColor(target, color, target.color.a);
        }

        private void ApplyInstant(RawImage target, Texture2D texture, bool isLeft, Color color)
        {
            if (texture == null)
            {
                target.texture = null;
                target.gameObject.SetActive(false);
                return;
            }

            ApplyTexture(target, texture, color);
            target.rectTransform.localPosition = Home(isLeft);
            SetAlpha(target, 1f);
        }

        private static void SetColor(RawImage target, Color rgb, float alpha)
        {
            target.color = new Color(rgb.r, rgb.g, rgb.b, alpha);
        }

        private static void SetAlpha(RawImage target, float alpha)
        {
            Color current = target.color;
            target.color = new Color(current.r, current.g, current.b, alpha);
        }

        private void HideAllInstant()
        {
            _leftDesired = null;
            _rightDesired = null;
            StopSide(true);
            StopSide(false);

            HideInstant(left, true);
            HideInstant(right, false);
        }

        private void HideInstant(RawImage target, bool isLeft)
        {
            if (target == null)
            {
                return;
            }

            target.texture = null;
            target.rectTransform.localPosition = Home(isLeft);
            target.gameObject.SetActive(false);
        }

        private void StopSide(bool isLeft)
        {
            Coroutine routine = isLeft ? _leftRoutine : _rightRoutine;
            if (routine != null)
            {
                StopCoroutine(routine);
            }

            FinishSide(isLeft);
        }

        private void FinishSide(bool isLeft)
        {
            if (isLeft)
            {
                _leftRoutine = null;
            }
            else
            {
                _rightRoutine = null;
            }
        }

        private void CaptureHome()
        {
            if (left != null)
            {
                _leftHome = left.rectTransform.localPosition;
            }

            if (right != null)
            {
                _rightHome = right.rectTransform.localPosition;
            }
        }

        private Vector3 Home(bool isLeft)
        {
            return isLeft ? _leftHome : _rightHome;
        }
    }
}

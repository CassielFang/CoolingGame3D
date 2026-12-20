using System.Collections;
using CoolingGame.Core;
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

        [Tooltip("暗色时立绘的亮度：0 = 全黑，1 = 和亮色一样。默认 0.45 保持原来的观感")]
        [Range(0f, 1f)]
        [SerializeField] private float dimBrightness = 0.45f;

        /// <summary>暗色 RGB：保留原来那一点冷色偏移（0.45 → 蓝 0.47）。</summary>
        private Color DimColor
        {
            get
            {
                float b = Mathf.Clamp01(dimBrightness);
                return new Color(b, b, Mathf.Min(1f, b * 1.045f), 1f);
            }
        }

        [Header("亮暗切换")]
        [Tooltip("亮暗切换时，立绘一边变色一边移向影子 / 移回原位所用的时长（秒）。只在立绘已就位、不是出入场时生效")]
        [SerializeField] private float dimShiftDuration = 0.35f;

        [Header("影子")]
        [Tooltip("影子相对立绘向屏幕外侧偏移的距离（Canvas 单位）。左侧立绘往左、右侧立绘往右；影子大小与立绘一致。暗色时立绘会朝影子移动")]
        [SerializeField] private float shadowOutwardDistance = 24f;

        [Tooltip("暗色时立绘与影子之间保留的距离（Canvas 单位）：0 = 完全压住影子；越大，暗色时露出的影子边越多。不会超过影子偏移距离")]
        [SerializeField] private float dimmedShadowGap = 8f;

        [Tooltip("影子颜色与浓淡（alpha）。会随立绘一起淡入淡出")]
        [SerializeField] private Color shadowColor = new Color(0f, 0f, 0f, 0.55f);

        [Tooltip("立绘高度（像素）。宽度按贴图宽高比自动算，不会拉伸")]
        [SerializeField] private float portraitHeight = 940f;

        // 逻辑上“该显示哪张图”（null = 该收起）。请求和它一致时只更新亮度。
        private Texture2D _leftDesired;
        private Texture2D _rightDesired;
        private DialogueImageLayout _leftDesiredLayout;
        private DialogueImageLayout _rightDesiredLayout;
        private VisualNovelImageProfile _leftDesiredProfile;
        private VisualNovelImageProfile _rightDesiredProfile;
        private LayoutState _leftAppliedLayout = LayoutState.Default;
        private LayoutState _rightAppliedLayout = LayoutState.Default;
        private VisualNovelImageProfile _leftAppliedProfile;
        private VisualNovelImageProfile _rightAppliedProfile;
        private Vector3 _leftBaseScale = Vector3.one;
        private Vector3 _rightBaseScale = Vector3.one;

        /// <summary>每张图的位置 / 大小 / 翻转微调。与 JSON 里的 DialogueImageLayout 一一对应。</summary>
        private struct LayoutState
        {
            public static readonly LayoutState Default = new LayoutState { Scale = 1f };

            public float X;
            public float Y;
            public float Scale;
            public bool FlipX;

            public static LayoutState From(DialogueImageLayout layout)
            {
                if (layout == null)
                {
                    return Default;
                }

                return new LayoutState
                {
                    X = layout.X,
                    Y = layout.Y,
                    Scale = layout.Scale > 0f ? layout.Scale : 1f,
                    FlipX = layout.FlipX,
                };
            }

            public bool SameAs(LayoutState other)
            {
                return Mathf.Approximately(X, other.X)
                    && Mathf.Approximately(Y, other.Y)
                    && Mathf.Approximately(Scale, other.Scale)
                    && FlipX == other.FlipX;
            }
        }

        // 桌面常驻的办案人阴影底线：对白 HideAll / 换人后都回到这里，直到玩家主动清空桌面。
        private Texture2D _deskTexture;
        private bool _deskFlipX;

        // 归位点。用 localPosition 记：换图改 sizeDelta 不会动它。
        private Vector3 _leftHome;
        private Vector3 _rightHome;

        private Coroutine _leftRoutine;
        private Coroutine _rightRoutine;

        // 正在播出入场滑动。StartCoroutine 会同步执行到第一个 yield，那时 _xxxRoutine 还没赋值，
        // 所以另用一个标记，让“影子跟着立绘走”的判断在滑动第一帧就成立。
        private bool _leftSliding;
        private bool _rightSliding;

        private Coroutine _leftDimRoutine;
        private Coroutine _rightDimRoutine;

        // 亮暗当前进度：0 = 亮、在归位点；1 = 暗、在影子位置
        private float _leftDim01;
        private float _rightDim01;
        private bool _leftDimmed;
        private bool _rightDimmed;

        // 已应用到 UGUI Shadow 组件上的值，用于发现 Inspector 里的手动调试
        private float _appliedShadowDistance = float.NaN;
        private Color _appliedShadowColor;

        // 已应用过的暗色亮度，用于发现 Inspector 里的手动调试
        private float _appliedDimBrightness = float.NaN;

        // 已应用过的暗色间隙，用于发现 Inspector 里的手动调试
        private float _appliedDimGap = float.NaN;

        private void Awake()
        {
            CaptureHome();

            // 编辑模式保留可见（方便调位置），运行时先藏起来
            if (!Application.isPlaying)
            {
                return;
            }

            ApplyShadowSettings();
            HideAllInstant();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            // 运行时改 Inspector 里的暗色亮度，立刻生效，方便手调
            if (!Mathf.Approximately(_appliedDimBrightness, dimBrightness))
            {
                _appliedDimBrightness = dimBrightness;
                RefreshDimColors();
            }

            // 运行时改 Inspector 里的暗色间隙，已就位的立绘立刻对齐
            if (!Mathf.Approximately(_appliedDimGap, dimmedShadowGap))
            {
                _appliedDimGap = dimmedShadowGap;
                AlignIfSettled(left, true);
                AlignIfSettled(right, false);
            }

            // 运行时改 Inspector 里的影子参数，立刻生效，方便手调
            if (!float.IsNaN(_appliedShadowDistance) &&
                Mathf.Approximately(_appliedShadowDistance, shadowOutwardDistance) &&
                _appliedShadowColor == shadowColor)
            {
                return;
            }

            ApplyShadowSettings();
        }

        public void HideAll()
        {
            _leftDesiredLayout = null;
            _rightDesiredLayout = null;
            _leftDesiredProfile = null;
            _rightDesiredProfile = null;

            // 有办案人基线时，对白/黑屏/插图这一层收起后回到左侧阴影；
            // 只有空桌 ClearDeskPortrait 才真正把基线清掉。
            if (_deskTexture != null)
            {
                SetSide(right, null, false);
                SetSide(left, _deskTexture, true);
                return;
            }

            SetSide(left, null, false);
            SetSide(right, null, false);
        }

        /// <summary>
        /// 办案人选中后常驻在左侧阴影里。之后对白让同一张图亮起时，会自然呈现“从阴影里出来”的效果；
        /// 对白/黑屏结束后 HideAll 又把这张图收回阴影。
        /// </summary>
        public void ShowDeskPortrait(Texture2D texture, bool flipX = false)
        {
            _deskTexture = texture;
            _deskFlipX = flipX;
            _leftDesiredLayout = null;
            _rightDesiredLayout = null;
            _leftDesiredProfile = null;
            _rightDesiredProfile = null;
            if (texture == null)
            {
                HideAll();
                return;
            }

            SetSide(right, null, false);
            SetSide(left, texture, true);
        }

        /// <summary>玩家点了空桌面：清掉常驻阴影，并收起当前立绘。</summary>
        public void ClearDeskPortrait()
        {
            _deskTexture = null;
            _deskFlipX = false;
            HideAll();
        }

        /// <summary>按对白的一行更新左右立绘。</summary>
        public void ApplyLine(
            string leftKey,
            string rightKey,
            bool leftDimmed,
            bool rightDimmed,
            DialogueImageLayout leftLayout = null,
            DialogueImageLayout rightLayout = null)
        {
            _leftDesiredLayout = leftLayout;
            _rightDesiredLayout = rightLayout;
            _leftDesiredProfile = VisualNovelImageProfiles.Find(leftKey);
            _rightDesiredProfile = VisualNovelImageProfiles.Find(rightKey);

            Texture2D leftTexture = string.IsNullOrEmpty(leftKey) || artCatalog == null
                ? null
                : artCatalog.PortraitOf(leftKey);
            Texture2D rightTexture = string.IsNullOrEmpty(rightKey) || artCatalog == null
                ? null
                : artCatalog.PortraitOf(rightKey);

            // 对白左位没人时，桌面办案人的阴影仍留在那里（不随对白消失）。
            if (leftTexture == null && _deskTexture != null)
            {
                leftTexture = _deskTexture;
                leftDimmed = true;
                _leftDesiredLayout = null;
                _leftDesiredProfile = null;
            }

            SetSide(left, leftTexture, leftDimmed);
            SetSide(right, rightTexture, rightDimmed);
        }

        /// <summary>点人物卡时只把这一侧推出来（不播对白）。</summary>
        public void ShowSingle(Texture2D texture, bool leftSide)
        {
            _leftDesiredLayout = null;
            _rightDesiredLayout = null;
            _leftDesiredProfile = null;
            _rightDesiredProfile = null;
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

        /// <summary>
        /// 点击普通人物卡（证人 / 嫌疑人）：没有办案人阴影时放左侧亮显；
        /// 已有办案人阴影时放右侧亮显，保证左侧阴影不消失。
        /// </summary>
        public void ShowCardPortrait(Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            _leftDesiredLayout = null;
            _rightDesiredLayout = null;
            _leftDesiredProfile = null;
            _rightDesiredProfile = null;
            if (_deskTexture == null)
            {
                ShowSingle(texture, leftSide: true);
                return;
            }

            SetSide(right, texture, false);
        }

        private void SetSide(RawImage target, Texture2D texture, bool dimmed)
        {
            if (target == null)
            {
                return;
            }

            bool isLeft = target == left;
            Color color = dimmed ? DimColor : Color.white;
            Texture2D desired = isLeft ? _leftDesired : _rightDesired;

            // 目标没变（同一张图 / 都为空）：只更新亮度。
            // 立绘已就位且不在出入场时，亮暗切换会播“移向影子 / 从影子回来”的动画；
            // 正在滑入、滑出时只换颜色，位置交给出入场动画，不打断。
            if (desired == texture && target.gameObject.activeSelf == (texture != null))
            {
                if (texture != null)
                {
                    if (ApplyLayoutIfNeeded(target, isLeft) && !IsSliding(isLeft))
                    {
                        StopDim(isLeft);
                        target.rectTransform.localPosition = Dimmed(isLeft) ? DimmedHome(isLeft) : Home(isLeft);
                        ApplyShadowTo(target, isLeft);
                    }

                    ApplyDim(target, isLeft, dimmed);
                }

                return;
            }

            SetDimmed(isLeft, dimmed);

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

            // 先打上“正在滑动”的标记：StartCoroutine 会同步执行到第一个 yield，
            // 那时 _leftRoutine / _rightRoutine 还没拿到返回值。
            if (isLeft)
            {
                _leftSliding = true;
            }
            else
            {
                _rightSliding = true;
            }

            Coroutine routine = StartCoroutine(SlideRoutine(target, texture, isLeft, color));

            // 距离极短时 SlideRoutine 可能已经同步跑完并 FinishSide 了，别留下一个永远非空的死协程
            if (isLeft)
            {
                _leftRoutine = _leftSliding ? routine : null;
            }
            else
            {
                _rightRoutine = _rightSliding ? routine : null;
            }
        }

        /// <summary>
        /// 亮暗切换：立绘已就位时，一边变色一边滑到影子处 / 滑回原位；
        /// 正在滑入滑出时只换颜色（效果只用于“已存在且没在消失”的切换）。
        /// </summary>
        private void ApplyDim(RawImage target, bool isLeft, bool dimmed)
        {
            if (Dimmed(isLeft) == dimmed)
            {
                return;
            }

            SetDimmed(isLeft, dimmed);

            if (IsSliding(isLeft))
            {
                ApplyColorOnly(target, isLeft);
                return;
            }

            if (!Application.isPlaying || !gameObject.activeInHierarchy || !isActiveAndEnabled)
            {
                ApplyDimInstant(target, isLeft);
                return;
            }

            StopDim(isLeft);
            SetDimRoutine(isLeft, StartCoroutine(DimRoutine(target, isLeft, dimmed)));
        }

        /// <summary>变色、位移同步走一条曲线：影子原地不动，立绘朝它靠拢 / 退回原位。</summary>
        private IEnumerator DimRoutine(RawImage target, bool isLeft, bool dimmed)
        {
            RectTransform rect = target.rectTransform;
            Vector3 fromPos = rect.localPosition;
            Color fromColor = target.color;
            Vector3 toPos = dimmed ? DimmedHome(isLeft) : Home(isLeft);
            Color toRgb = dimmed ? DimColor : Color.white;
            float from01 = Dim01(isLeft);
            float to01 = dimmed ? 1f : 0f;

            float duration = Mathf.Max(0.01f, dimShiftDuration);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                if (target == null)
                {
                    SetDimRoutine(isLeft, null);
                    yield break;
                }

                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float k = t * t * (3f - 2f * t);

                rect.localPosition = Vector3.LerpUnclamped(fromPos, toPos, k);

                Color rgb = new Color(
                    Mathf.LerpUnclamped(fromColor.r, toRgb.r, k),
                    Mathf.LerpUnclamped(fromColor.g, toRgb.g, k),
                    Mathf.LerpUnclamped(fromColor.b, toRgb.b, k));
                SetColor(target, rgb, fromColor.a);

                SetDim01(isLeft, Mathf.LerpUnclamped(from01, to01, k));
                ApplyShadowTo(target, isLeft);

                yield return null;
            }

            if (target != null)
            {
                rect.localPosition = toPos;
                SetColor(target, toRgb, fromColor.a);
                SetDim01(isLeft, to01);
                ApplyShadowTo(target, isLeft);
            }

            SetDimRoutine(isLeft, null);
        }

        private void ApplyDimInstant(RawImage target, bool isLeft)
        {
            bool dimmed = Dimmed(isLeft);
            SetDim01(isLeft, dimmed ? 1f : 0f);
            target.rectTransform.localPosition = dimmed ? DimmedHome(isLeft) : Home(isLeft);
            ApplyColorOnly(target, isLeft);
            ApplyShadowTo(target, isLeft);
        }

        /// <summary>只改 RGB、保留当前 alpha（和原来的暗色处理一致）。</summary>
        private void ApplyColorOnly(RawImage target, bool isLeft)
        {
            Color color = Dimmed(isLeft) ? DimColor : Color.white;
            target.color = new Color(color.r, color.g, color.b, target.color.a);
        }

        /// <summary>亮度被改后，把已就位、没在播动画的立绘立刻换成新的暗色。</summary>
        private void RefreshDimColors()
        {
            if (left != null && !IsSliding(true) && !IsDimShifting(true))
            {
                ApplyColorOnly(left, true);
            }

            if (right != null && !IsSliding(false) && !IsDimShifting(false))
            {
                ApplyColorOnly(right, false);
            }
        }

        /// <summary>暗色时立绘应该待的位置：归位点朝影子方向偏移，并保留 dimmedShadowGap 的间隙。</summary>
        private Vector3 DimmedHome(bool isLeft)
        {
            RawImage target = isLeft ? left : right;
            if (target == null)
            {
                return Home(isLeft);
            }

            RectTransform rect = target.rectTransform;
            float offsetDistance = DimmedOffsetDistance();
            Vector3 localOffset = new Vector3(isLeft ? -offsetDistance : offsetDistance, 0f, 0f);
            return Home(isLeft) + ParentOffset(target, localOffset);
        }

        /// <summary>把「图形本地空间」的偏移换算到父节点空间（会经过图形的旋转 / 缩放）。</summary>
        private static Vector3 ParentOffset(RawImage target, Vector3 localOffset)
        {
            RectTransform rect = target.rectTransform;
            Vector3 worldOffset = rect.TransformVector(localOffset);
            return rect.parent != null ? rect.parent.InverseTransformVector(worldOffset) : worldOffset;
        }

        /// <summary>暗色时立绘朝影子方向移动的距离 = 影子偏移 - 保留的间隙（间隙可调，0 表示压住影子）。</summary>
        private float DimmedOffsetDistance()
        {
            float gap = Mathf.Clamp(dimmedShadowGap, 0f, shadowOutwardDistance);
            return shadowOutwardDistance - gap;
        }

        /// <summary>运行中调了影子距离时，让已就位（完全亮 / 完全暗）的立绘立即对齐新位置。</summary>
        private void AlignIfSettled(RawImage target, bool isLeft)
        {
            if (target == null || IsSliding(isLeft) || IsDimShifting(isLeft))
            {
                return;
            }

            if (!target.gameObject.activeSelf || target.texture == null)
            {
                return;
            }

            float dim01 = Dim01(isLeft);
            if (Mathf.Approximately(dim01, 1f))
            {
                target.rectTransform.localPosition = DimmedHome(isLeft);
            }
            else if (Mathf.Approximately(dim01, 0f))
            {
                target.rectTransform.localPosition = Home(isLeft);
            }
            else
            {
                return;
            }

            // 位置变了，影子要重新钉回锚点
            ApplyShadowTo(target, isLeft);
        }

        private bool Dimmed(bool isLeft)
        {
            return isLeft ? _leftDimmed : _rightDimmed;
        }

        private void SetDimmed(bool isLeft, bool value)
        {
            if (isLeft)
            {
                _leftDimmed = value;
            }
            else
            {
                _rightDimmed = value;
            }
        }

        private float Dim01(bool isLeft)
        {
            return isLeft ? _leftDim01 : _rightDim01;
        }

        private void SetDim01(bool isLeft, float value)
        {
            if (isLeft)
            {
                _leftDim01 = value;
            }
            else
            {
                _rightDim01 = value;
            }
        }

        private bool IsSliding(bool isLeft)
        {
            if (isLeft)
            {
                return _leftSliding || _leftRoutine != null;
            }

            return _rightSliding || _rightRoutine != null;
        }

        private bool IsDimShifting(bool isLeft)
        {
            return (isLeft ? _leftDimRoutine : _rightDimRoutine) != null;
        }

        private void SetDimRoutine(bool isLeft, Coroutine routine)
        {
            if (isLeft)
            {
                _leftDimRoutine = routine;
            }
            else
            {
                _rightDimRoutine = routine;
            }
        }

        private void StopDim(bool isLeft)
        {
            Coroutine routine = isLeft ? _leftDimRoutine : _rightDimRoutine;
            if (routine != null)
            {
                StopCoroutine(routine);
            }

            SetDimRoutine(isLeft, null);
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
                SetDim01(isLeft, 0f);
                SetDimmed(isLeft, false);
                FinishSide(isLeft);
                yield break;
            }

            // 屏上还有别的图：先让它边滑出边淡出
            if (target.gameObject.activeSelf && target.texture != null && target.texture != texture)
            {
                yield return SlideTo(target, OffscreenLocal(target, isLeft), isLeft, target.color, 0f);
            }

            // 入场/退场的目标点跟着亮暗走：暗色立绘停在影子位置，亮色停在归位点
            bool dimmed = Dimmed(isLeft);
            Vector3 resting = dimmed ? DimmedHome(isLeft) : Home(isLeft);
            float resting01 = dimmed ? 1f : 0f;

            if (target.texture != texture)
            {
                ApplyTexture(target, texture, color);
                target.rectTransform.localPosition = OffscreenLocal(target, isLeft);
                SetAlpha(target, 0f);
                target.gameObject.SetActive(true);
                SetDim01(isLeft, resting01);
                ApplyShadowTo(target, isLeft);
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

                SetDim01(isLeft, resting01);
                ApplyShadowTo(target, isLeft);
            }

            yield return SlideTo(target, resting, isLeft, color, 1f);
            FinishSide(isLeft);

            // 落位后把影子重新钉回锚点（滑动中是贴着立绘走的，两者在落位点相等，这里只是兜底）
            ApplyShadowTo(target, isLeft);
            ApplyColorOnly(target, isLeft);

            // 滑动途中亮暗被切换过：此时立绘已就位，补一段位移到正确位置（不打断入场动画）
            float target01 = Dimmed(isLeft) ? 1f : 0f;
            if (!Mathf.Approximately(Dim01(isLeft), target01))
            {
                if (Application.isPlaying && gameObject.activeInHierarchy && isActiveAndEnabled)
                {
                    StopDim(isLeft);
                    SetDimRoutine(isLeft, StartCoroutine(DimRoutine(target, isLeft, Dimmed(isLeft))));
                }
                else
                {
                    ApplyDimInstant(target, isLeft);
                }
            }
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

            // 高度固定，宽度按裁剪后的真实宽高比计算，避免立绘被拉伸。
            VisualNovelImageProfile profile = target == left ? _leftDesiredProfile : _rightDesiredProfile;
            float width = portraitHeight * VisualNovelImageProfiles.CropAspect(profile, texture);
            target.rectTransform.sizeDelta = new Vector2(width, portraitHeight);
            ApplyLayout(target, target == left);
            SetColor(target, color, target.color.a);
        }

        private void ApplyLayout(RawImage target, bool isLeft)
        {
            if (target == null)
            {
                return;
            }

            LayoutState layout = LayoutState.From(isLeft ? _leftDesiredLayout : _rightDesiredLayout);
            VisualNovelImageProfile profile = isLeft ? _leftDesiredProfile : _rightDesiredProfile;
            Vector3 baseScale = isLeft ? _leftBaseScale : _rightBaseScale;
            target.rectTransform.localScale = baseScale * layout.Scale * VisualNovelImageProfiles.Scale(profile);
            bool flipX = layout.FlipX;
            if (isLeft
                && _leftDesiredLayout == null
                && _leftDesiredProfile == null
                && _deskTexture != null
                && target.texture == _deskTexture)
            {
                flipX = flipX || _deskFlipX;
            }

            target.uvRect = VisualNovelImageProfiles.UvRect(profile, flipX);

            if (isLeft)
            {
                _leftAppliedLayout = layout;
                _leftAppliedProfile = profile;
            }
            else
            {
                _rightAppliedLayout = layout;
                _rightAppliedProfile = profile;
            }
        }

        private bool ApplyLayoutIfNeeded(RawImage target, bool isLeft)
        {
            LayoutState wanted = LayoutState.From(isLeft ? _leftDesiredLayout : _rightDesiredLayout);
            LayoutState applied = isLeft ? _leftAppliedLayout : _rightAppliedLayout;
            VisualNovelImageProfile profile = isLeft ? _leftDesiredProfile : _rightDesiredProfile;
            VisualNovelImageProfile appliedProfile = isLeft ? _leftAppliedProfile : _rightAppliedProfile;
            if (wanted.SameAs(applied) && profile == appliedProfile)
            {
                return false;
            }

            if (target.texture != null)
            {
                float width = portraitHeight * VisualNovelImageProfiles.CropAspect(profile, target.texture);
                target.rectTransform.sizeDelta = new Vector2(width, portraitHeight);
            }

            ApplyLayout(target, isLeft);
            return true;
        }

        private void ApplyInstant(RawImage target, Texture2D texture, bool isLeft, Color color)
        {
            if (texture == null)
            {
                target.texture = null;
                target.gameObject.SetActive(false);
                SetDim01(isLeft, 0f);
                SetDimmed(isLeft, false);
                return;
            }

            bool dimmed = Dimmed(isLeft);
            ApplyTexture(target, texture, color);
            target.rectTransform.localPosition = dimmed ? DimmedHome(isLeft) : Home(isLeft);
            SetAlpha(target, 1f);
            SetDim01(isLeft, dimmed ? 1f : 0f);
            ApplyShadowTo(target, isLeft);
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
            SetDim01(isLeft, 0f);
            SetDimmed(isLeft, false);
        }

        private void StopSide(bool isLeft)
        {
            StopDim(isLeft);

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
                _leftSliding = false;
            }
            else
            {
                _rightRoutine = null;
                _rightSliding = false;
            }
        }

        /// <summary>影子 = 给每侧 RawImage 挂一个 UGUI Shadow，复制同一份网格（大小天然一致）。</summary>
        private void ApplyShadowSettings()
        {
            _appliedShadowDistance = shadowOutwardDistance;
            _appliedShadowColor = shadowColor;

            ApplyShadowTo(left, true);
            ApplyShadowTo(right, false);

            // 运行时改了影子距离 / 暗色间隙：已就位的立绘立即对齐
            AlignIfSettled(left, true);
            AlignIfSettled(right, false);
        }

        private void ApplyShadowTo(RawImage target, bool isLeft)
        {
            if (target == null)
            {
                return;
            }

            Shadow shadow = target.GetComponent<Shadow>();
            if (shadow == null)
            {
                shadow = target.gameObject.AddComponent<Shadow>();
            }

            // 影子锚定在“归位点再往外 shadowOutwardDistance”处：就位后立绘怎么动，影子都钉着不动；
            // 只有出入场滑动时影子才跟着立绘走（否则会停在屏幕外算出一个巨大的偏移，被 UGUI 钳到 ±600）。
            shadow.effectColor = shadowColor;
            shadow.useGraphicAlpha = true;
            shadow.effectDistance = new Vector2(ShadowOffsetDistance(target, isLeft), 0f);
        }

        /// <summary>
        /// 影子相对立绘的水平本地偏移（带符号，左图向外为负）。
        /// 就位时 = 锚点 - 立绘当前位置（影子不动）；出入场滑动时按落地状态贴着立绘走，落位时正好等于锚点偏移，不会跳。
        /// </summary>
        private float ShadowOffsetDistance(RawImage target, bool isLeft)
        {
            float sign = isLeft ? -1f : 1f;

            if (IsSliding(isLeft))
            {
                float attached = Dimmed(isLeft)
                    ? shadowOutwardDistance - DimmedOffsetDistance()
                    : shadowOutwardDistance;
                return sign * attached;
            }

            Vector3 anchor = Home(isLeft) + ParentOffset(target, new Vector3(sign * shadowOutwardDistance, 0f, 0f));
            Vector3 deltaParent = anchor - target.rectTransform.localPosition;
            Transform parent = target.rectTransform.parent;
            Vector3 deltaWorld = parent != null ? parent.TransformVector(deltaParent) : deltaParent;
            Vector3 deltaLocal = target.rectTransform.InverseTransformVector(deltaWorld);
            return deltaLocal.x;
        }

        private void CaptureHome()
        {
            if (left != null)
            {
                _leftHome = left.rectTransform.localPosition;
                _leftBaseScale = left.rectTransform.localScale;
            }

            if (right != null)
            {
                _rightHome = right.rectTransform.localPosition;
                _rightBaseScale = right.rectTransform.localScale;
            }
        }

        private Vector3 Home(bool isLeft)
        {
            Vector3 home = isLeft ? _leftHome : _rightHome;
            LayoutState layout = LayoutState.From(isLeft ? _leftDesiredLayout : _rightDesiredLayout);
            VisualNovelImageProfile profile = isLeft ? _leftDesiredProfile : _rightDesiredProfile;
            home.x += layout.X;
            home.y += layout.Y;
            if (profile != null)
            {
                home.x += profile.AnchorX;
                home.y += profile.AnchorY;
            }

            // 负裁剪给裁剪框增加透明空位：RawImage 只承载可见内容，
            // 内容在裁剪框内的位置由 offset 体现；空位会随缩放一起变化。
            RawImage target = isLeft ? left : right;
            Texture2D texture = target != null ? target.texture as Texture2D : null;
            if (profile != null && texture != null)
            {
                float contentHeight = portraitHeight * layout.Scale * VisualNovelImageProfiles.Scale(profile);
                Vector4 padding = VisualNovelImageProfiles.Padding(profile, texture, contentHeight);
                if (isLeft)
                {
                    home.x += padding.x;
                }
                else
                {
                    home.x -= padding.y;
                }
                home.y += padding.w;
            }

            return home;
        }
    }
}

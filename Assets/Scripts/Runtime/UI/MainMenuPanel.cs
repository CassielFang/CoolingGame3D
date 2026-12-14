using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 启动主菜单：封面 +「按任意键进入」。
    /// 全部运行时生成，不依赖 Prefab，避免和主策的 UI 预制体互相覆盖。
    /// 封面期间右下角不出现任何游戏内按钮（退出/重开由 GameControls 负责，进入游戏后才显示）。
    /// </summary>
    public sealed class MainMenuPanel : MonoBehaviour
    {
        [Tooltip("封面图（留空则从 Resources/UI/MenuBackground 读）")]
        [SerializeField] private Sprite background;

        /// <summary>
        /// 封面是否还挡在游戏前面。桌面主控据此忽略输入，
        /// 免得「按任意键进入」的那一下顺带触发了游戏里的快捷键（比如 N 打开笔记本）。
        /// </summary>
        public static bool IsCoverVisible { get; private set; }

        private GameObject _canvasRoot;
        private bool _entered;
        private bool _armed;
        private GameObject _deskObject;
        private GameObject _cardsObject;
        private GameControls _gameControls;

        private void Start()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            // 先记住桌面/卡牌的引用，避免进出菜单时 Find 不到
            _deskObject = GameObject.Find("Desk");
            _cardsObject = GameObject.Find("Cards");
            _gameControls = GetComponent<GameControls>();

            IsCoverVisible = true;
            SetGameVisible(false);
            Build();

            // 游戏内的右下角按钮（退出/重开）在封面上不显示，进入后再出现
            if (_gameControls != null)
            {
                _gameControls.SetVisible(false);
            }
        }

        private void Update()
        {
            if (_entered || !Application.isPlaying)
            {
                return;
            }

            // 第一帧先"上膛"：避免进入 Play 模式时残留的按键状态直接把封面跳过
            if (!_armed)
            {
                _armed = true;
                return;
            }

            if (AnyStartPressed())
            {
                EnterGame();
            }
        }

        /// <summary>
        /// 键盘任意键、鼠标点击、手机触屏按下，任一即可开始。
        /// </summary>
        private static bool AnyStartPressed()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.wasPressedThisFrame)
            {
                return true;
            }

            // Pointer 在桌面上是鼠标、在手机上通常是第一根手指；再显式查一次触屏，兼容同时存在鼠标和触屏的设备
            Pointer pointer = Pointer.current;
            if (pointer != null && pointer.press.wasPressedThisFrame)
            {
                return true;
            }

            Touchscreen touchscreen = Touchscreen.current;
            return touchscreen != null && touchscreen.primaryTouch.press.wasPressedThisFrame;
        }

        private void Build()
        {
            var canvasGo = new GameObject("MainMenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 封面背景（铺满）
            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(canvasGo.transform, false);
            var bgRect = bg.GetComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.offsetMin = Vector2.zero;
            bgRect.offsetMax = Vector2.zero;
            var bgImage = bg.GetComponent<Image>();
            bgImage.sprite = background != null ? background : LoadBackground();
            bgImage.color = new Color(0.82f, 0.82f, 0.82f, 1f);
            bgImage.preserveAspect = false;
            bgImage.raycastTarget = false;

            // 暗角压暗，方便读字
            var dim = new GameObject("Dim", typeof(RectTransform), typeof(Image));
            dim.transform.SetParent(canvasGo.transform, false);
            var dimRect = dim.GetComponent<RectTransform>();
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = Vector2.zero;
            dimRect.offsetMax = Vector2.zero;
            var dimImage = dim.GetComponent<Image>();
            dimImage.color = new Color(0.02f, 0.02f, 0.03f, 0.45f);
            dimImage.raycastTarget = false;

            // 封面期间吞掉所有点击：下面的游戏 UI / 右下角按钮不会误触
            var blocker = new GameObject("ClickBlocker", typeof(RectTransform), typeof(Image));
            blocker.transform.SetParent(canvasGo.transform, false);
            var blockerRect = blocker.GetComponent<RectTransform>();
            blockerRect.anchorMin = Vector2.zero;
            blockerRect.anchorMax = Vector2.one;
            blockerRect.offsetMin = Vector2.zero;
            blockerRect.offsetMax = Vector2.zero;
            var blockerImage = blocker.GetComponent<Image>();
            blockerImage.color = new Color(0f, 0f, 0f, 0f);
            blockerImage.raycastTarget = true;

            // 标题
            MakeText(canvasGo.transform, "迷 城 双 探", 96f, new Vector2(0f, 220f), new Color(0.93f, 0.90f, 0.82f, 1f));
            MakeText(canvasGo.transform, "THE TWIN DETECTIVES", 28f, new Vector2(0f, 140f), new Color(0.72f, 0.68f, 0.6f, 1f));

            // 进入提示：屏幕中下，反复淡入 -> 停留 -> 淡出
            GameObject hint = MakeText(canvasGo.transform, "按 任 意 键 进 入", 30f, Vector2.zero, new Color(0.78f, 0.74f, 0.66f, 1f));
            var hintRect = hint.GetComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0.5f, 0f);
            hintRect.anchorMax = new Vector2(0.5f, 0f);
            hintRect.pivot = new Vector2(0.5f, 0.5f);
            hintRect.anchoredPosition = new Vector2(0f, 150f);

            var hintGroup = hint.AddComponent<CanvasGroup>();
            hintGroup.alpha = 0f;
            var pulse = hint.AddComponent<HintPulse>();
            pulse.Configure(fadeIn: 0.35f, hold: 0.6f, fadeOut: 0.35f);

            _canvasRoot = canvasGo;
        }

        private static Sprite LoadBackground()
        {
            var texture = Resources.Load<Texture2D>("UI/MenuBackground");
            if (texture == null)
            {
                return null;
            }

            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        }

        private GameObject MakeText(Transform parent, string content, float size, Vector2 position, Color color)
        {
            var go = new GameObject("Text_" + content, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(900f, 140f);
            rect.anchoredPosition = position;

            var text = go.GetComponent<Text>();
            text.text = content;
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = (int)size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = color;
            text.raycastTarget = false;

            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.6f);
            outline.effectDistance = new Vector2(2f, -2f);
            return go;
        }

        /// <summary>
        /// 测试面板专用：跳过封面直接进入游戏。
        /// 只在测试面板跳转到某个进度点后调用，正式流程仍然是「按任意键进入」。
        /// </summary>
        public void SkipCover()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            EnterGame();
        }

        private void EnterGame()
        {
            if (_entered)
            {
                return;
            }

            _entered = true;
            IsCoverVisible = false;

            if (_canvasRoot != null)
            {
                Destroy(_canvasRoot);
            }

            if (_gameControls != null)
            {
                _gameControls.SetVisible(true);
            }

            SetGameVisible(true);
        }

        private void OnDestroy()
        {
            // 场景被卸载/重载时如果还没进入游戏，别把"封面还在"的状态留给下一次开局
            if (!_entered)
            {
                IsCoverVisible = false;
            }
        }

        private void SetGameVisible(bool visible)
        {
            if (_deskObject != null)
            {
                _deskObject.SetActive(visible);
            }

            if (_cardsObject != null)
            {
                _cardsObject.SetActive(visible);
            }
        }

        /// <summary>
        /// 封面提示文字的循环淡入/停留/淡出。挂在提示文字自己身上，随封面一起销毁。
        /// </summary>
        private sealed class HintPulse : MonoBehaviour
        {
            private CanvasGroup _group;
            private float _fadeIn = 0.35f;
            private float _hold = 0.6f;
            private float _fadeOut = 0.35f;
            private float _time;

            public void Configure(float fadeIn, float hold, float fadeOut)
            {
                _fadeIn = Mathf.Max(0.01f, fadeIn);
                _hold = Mathf.Max(0f, hold);
                _fadeOut = Mathf.Max(0.01f, fadeOut);
            }

            private void Awake()
            {
                _group = GetComponent<CanvasGroup>();
            }

            private void Update()
            {
                if (_group == null)
                {
                    return;
                }

                _time += Time.unscaledDeltaTime;
                float total = _fadeIn + _hold + _fadeOut;
                float t = Mathf.Repeat(_time, total);

                float alpha;
                if (t < _fadeIn)
                {
                    alpha = t / _fadeIn;
                }
                else if (t < _fadeIn + _hold)
                {
                    alpha = 1f;
                }
                else
                {
                    alpha = 1f - (t - _fadeIn - _hold) / _fadeOut;
                }

                _group.alpha = Mathf.Clamp01(alpha);
            }
        }
    }
}

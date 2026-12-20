using System;
using System.Collections;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Data;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 逐句剧情：底部对话框 + 左右立绘 + 打字机 + 点击继续。
    ///
    /// 所有节点来自 Prefab（可拖可缩），脚本只填内容。
    /// </summary>
    public sealed class DialogueOverlay : MonoBehaviour
    {
        [Header("Prefab 引用")]
        [SerializeField] private RectTransform root;
        [SerializeField] private Image scrim;
        [SerializeField] private Sprite chapterBackground;
        [SerializeField] private RawImage illustration;
        [SerializeField] private RectTransform box;
        [SerializeField] private TMP_Text centerText;
        [SerializeField] private TMP_Text speaker;
        [SerializeField] private TMP_Text text;
        [SerializeField] private TMP_Text hint;
        [SerializeField] private PortraitLayer portraits;
        [SerializeField] private ArtCatalog artCatalog;

        [Header("节奏")]
        [SerializeField] private float typeSpeed = 0.028f;
        [SerializeField] private float illustrationHeight = 620f;

        [Header("黑屏文字节奏")]
        [Tooltip("黑屏出现后，等待多久才开始淡入文字（秒）")]
        [SerializeField] private float blackScreenTextDelay = 0.35f;
        [Tooltip("黑屏文字淡入/淡出的时长（秒）")]
        [SerializeField] private float blackScreenTextFade = 0.25f;

        [Header("推进输入")]
        [Tooltip("鼠标按住多久后开始自动快速推进（秒）")]
        [SerializeField] private float holdToAdvanceDelay = 0.35f;
        [Tooltip("长按快进时每次推进的间隔（秒）")]
        [SerializeField] private float holdToAdvanceInterval = 0.07f;

        private DialogueScript _script;
        private int _index;
        private Coroutine _typing;
        private bool _typingNow;
        private GameObject _noiseRoot;
        private Coroutine _blackScreenRoutine;
        private bool _canAdvance;
        private bool _isBlackScreenLine;
        private Color _centerTextBaseColor = Color.white;
        private bool _centerTextBaseColorCached;
        private Vector2 _illustrationHome;
        private Vector3 _illustrationBaseScale = Vector3.one;
        private bool _dialogueBoxStyleApplied;
        private Sprite _dialogueBoxCustomSprite;
        private bool _holdActive;
        private float _holdElapsed;
        private float _holdRepeatTimer;

        public bool IsPlaying { get; private set; }

        /// <summary>黑屏/章首用的静态背景（结局滚动字幕复用同一张图，不再额外叠颗粒）。</summary>
        public Sprite ChapterBackground => chapterBackground;

        public event Action Finished;

        private void Awake()
        {
            // 立绘层是另一个独立 Prefab，运行时找一下
            if (portraits == null)
            {
                portraits = FindAnyObjectByType<PortraitLayer>(FindObjectsInactive.Include);
            }

            // 黑幕上盖一层胶片颗粒：主策要"转场黑幕不纯黑、带颗粒"
            // 章首/时间地点黑幕改用 chapterBackground 时，这一层会被隐藏。
            if (scrim != null)
            {
                Transform noise = scrim.transform.Find("Noise");
                if (noise == null)
                {
                    var noiseGo = new GameObject("Noise", typeof(RectTransform), typeof(RawImage), typeof(FilmNoise));
                    var noiseRect = (RectTransform)noiseGo.transform;
                    noiseRect.SetParent(scrim.transform, false);
                    noiseRect.anchorMin = Vector2.zero;
                    noiseRect.anchorMax = Vector2.one;
                    noiseRect.offsetMin = Vector2.zero;
                    noiseRect.offsetMax = Vector2.zero;
                    noise = noiseGo.transform;
                }

                _noiseRoot = noise.gameObject;
            }

            DesaturateTextColors();
            CacheCenterTextColor();

            if (illustration != null)
            {
                _illustrationHome = illustration.rectTransform.anchoredPosition;
                _illustrationBaseScale = illustration.rectTransform.localScale;
            }

            // 编辑模式保持可见（方便在 Scene 里调），运行时才隐藏
            if (Application.isPlaying)
            {
                // 编辑时 Scrim 是半透明的（免得挡住 Scene 视图），运行时恢复成实心黑幕
                if (scrim != null)
                {
                    scrim.color = new Color(0.05f, 0.05f, 0.055f, 0.92f);
                }

                HideAll();
            }
        }

        public void Play(DialogueScript script)
        {
            if (script == null || script.Lines == null || script.Lines.Count == 0)
            {
                return;
            }

            StopBlackScreenRoutine();
            _script = script;
            _index = 0;
            _canAdvance = false;
            IsPlaying = true;
            ResetAdvanceHold();
            ClearUISelection();
            if (root != null) root.gameObject.SetActive(true);
            ShowLine(_index);
        }

        private void Update()
        {
            if (!IsPlaying || _script == null)
            {
                ResetAdvanceHold();
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null
                && (keyboard.spaceKey.wasPressedThisFrame
                    || keyboard.enterKey.wasPressedThisFrame
                    || keyboard.numpadEnterKey.wasPressedThisFrame))
            {
                Advance();
            }

            Mouse mouse = Mouse.current;
            if (mouse == null)
            {
                ResetAdvanceHold();
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                Advance();
                _holdActive = true;
                _holdElapsed = 0f;
                _holdRepeatTimer = 0f;
                return;
            }

            if (!_holdActive || !mouse.leftButton.isPressed)
            {
                ResetAdvanceHold();
                return;
            }

            _holdElapsed += Time.unscaledDeltaTime;
            if (_holdElapsed < Mathf.Max(0f, holdToAdvanceDelay))
            {
                return;
            }

            _holdRepeatTimer += Time.unscaledDeltaTime;
            float interval = Mathf.Max(0.01f, holdToAdvanceInterval);
            if (_holdRepeatTimer < interval)
            {
                return;
            }

            _holdRepeatTimer -= interval;
            Advance();
        }

        private void ResetAdvanceHold()
        {
            _holdActive = false;
            _holdElapsed = 0f;
            _holdRepeatTimer = 0f;
        }

        private static void ClearUISelection()
        {
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private void DesaturateTextColors()
        {
            if (centerText != null) centerText.color = UiColors.Desaturate(centerText.color);
            if (speaker != null) speaker.color = UiColors.Desaturate(speaker.color);
            if (text != null) text.color = UiColors.Desaturate(text.color);
            if (hint != null) hint.color = UiColors.Desaturate(hint.color);
        }

        /// <summary>点击 / 空格：没打完就先打完，打完了就下一句。</summary>
        public void Advance()
        {
            if (!IsPlaying || !_canAdvance)
            {
                return;
            }

            if (_typingNow)
            {
                FinishTyping();
                return;
            }

            // 黑屏：先让文字淡出，淡出完成后才移除黑屏并进入下一句。
            if (_isBlackScreenLine)
            {
                _canAdvance = false;
                _blackScreenRoutine = StartCoroutine(BlackScreenExitRoutine());
                return;
            }

            AdvanceToNextLine();
        }

        private void AdvanceToNextLine()
        {
            _index++;
            if (_script == null || _index >= _script.Lines.Count)
            {
                Stop();
                return;
            }

            ShowLine(_index);
        }

        private void Stop()
        {
            StopBlackScreenRoutine();
            if (_typing != null)
            {
                StopCoroutine(_typing);
                _typing = null;
            }
            _typingNow = false;
            _canAdvance = false;
            IsPlaying = false;
            ResetAdvanceHold();
            _script = null;
            HideAll();
            if (portraits != null) portraits.HideAll();
            Finished?.Invoke();
        }

        private void ShowLine(int index)
        {
            DialogueLine line = _script.Lines[index];

            StopBlackScreenRoutine();
            if (_typing != null)
            {
                StopCoroutine(_typing);
                _typing = null;
            }
            _typingNow = false;

            _isBlackScreenLine = line.Kind == DialogueLineKind.BlackScreen;
            _canAdvance = !_isBlackScreenLine;

            SetActive(scrim, false);
            SetActive(centerText, false);
            SetActive(illustration, false);
            SetActive(box, false);

            switch (line.Kind)
            {
                case DialogueLineKind.BlackScreen:
                    // 黑屏先出现，文字从透明开始，等 blackScreenTextDelay 后再淡入。
                    SetCenterTextAlpha(0f);
                    SetActive(scrim, true);
                    ShowChapterBackground(true);
                    if (centerText != null) centerText.text = line.Text ?? "";
                    SetActive(centerText, true);
                    if (portraits != null) portraits.HideAll();
                    _blackScreenRoutine = StartCoroutine(BlackScreenIntroRoutine());
                    break;

                case DialogueLineKind.Image:
                    SetActive(scrim, true);
                    ShowChapterBackground(false);
                    SetActive(illustration, true);
                    ShowIllustration(line.ImageArtKey, line.ImageLayout);
                    if (portraits != null) portraits.HideAll();
                    break;

                default:
                    ApplyDialogueBoxStyle();
                    SetActive(box, true);
                    if (speaker != null)
                    {
                        speaker.text = line.Speaker ?? "";
                        speaker.gameObject.SetActive(!string.IsNullOrEmpty(line.Speaker));
                    }

                    if (portraits != null)
                    {
                        portraits.ApplyLine(
                            line.LeftArtKey,
                            line.RightArtKey,
                            line.LeftDimmed,
                            line.RightDimmed,
                            line.LeftLayout,
                            line.RightLayout);
                    }

                    if (!string.IsNullOrEmpty(line.ImageArtKey) && line.ImageArtKey != "游戏桌面")
                    {
                        SetActive(illustration, true);
                        ShowIllustration(line.ImageArtKey, line.ImageLayout);
                    }

                    StartTyping(line.Text ?? "");
                    break;
            }
        }

        /// <summary>
        /// 黑屏：等待 delay 后文字淡入；淡入完成后才允许点击继续。
        /// </summary>
        private IEnumerator BlackScreenIntroRoutine()
        {
            _canAdvance = false;
            SetCenterTextAlpha(0f);

            if (blackScreenTextDelay > 0f)
            {
                yield return new WaitForSeconds(blackScreenTextDelay);
            }

            yield return FadeCenterText(0f, 1f, blackScreenTextFade);

            if (_script == null || !IsPlaying || !_isBlackScreenLine)
            {
                _blackScreenRoutine = null;
                yield break;
            }

            SetCenterTextAlpha(1f);
            _canAdvance = true;
            _blackScreenRoutine = null;
        }

        /// <summary>
        /// 黑屏点击继续：文字淡出，淡出完成后才移除黑屏并进入下一句。
        /// </summary>
        private IEnumerator BlackScreenExitRoutine()
        {
            yield return FadeCenterText(1f, 0f, blackScreenTextFade);

            SetActive(centerText, false);
            SetActive(scrim, false);
            _blackScreenRoutine = null;
            _isBlackScreenLine = false;
            AdvanceToNextLine();
        }

        private IEnumerator FadeCenterText(float fromAlpha, float toAlpha, float duration)
        {
            if (centerText == null)
            {
                yield break;
            }

            if (duration <= 0f)
            {
                SetCenterTextAlpha(toAlpha);
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                SetCenterTextAlpha(Mathf.Lerp(fromAlpha, toAlpha, Mathf.Clamp01(elapsed / duration)));
                yield return null;
            }

            SetCenterTextAlpha(toAlpha);
        }

        private void SetCenterTextAlpha(float alpha)
        {
            if (centerText == null)
            {
                return;
            }

            CacheCenterTextColor();
            Color color = _centerTextBaseColor;
            color.a = Mathf.Clamp01(alpha);
            centerText.color = color;
        }

        private void CacheCenterTextColor()
        {
            if (_centerTextBaseColorCached || centerText == null)
            {
                return;
            }

            _centerTextBaseColor = centerText.color;
            _centerTextBaseColorCached = true;
        }

        private void StopBlackScreenRoutine()
        {
            if (_blackScreenRoutine == null)
            {
                return;
            }

            StopCoroutine(_blackScreenRoutine);
            _blackScreenRoutine = null;
        }

        /// <summary>
        /// 黑幕背景：有 chapterBackground 时用章首背景图并关掉胶片颗粒；
        /// 否则退回原来的深色黑幕 + 颗粒。
        /// </summary>
        private void ShowChapterBackground(bool show)
        {
            if (scrim == null)
            {
                return;
            }

            if (show && chapterBackground != null)
            {
                scrim.sprite = chapterBackground;
                scrim.color = new Color(0.95f, 0.95f, 0.95f, 1f);
                scrim.type = Image.Type.Simple;
                scrim.preserveAspect = false;
            }
            else
            {
                scrim.sprite = null;
                scrim.color = new Color(0.05f, 0.05f, 0.055f, 0.92f);
            }

            if (_noiseRoot != null)
            {
                _noiseRoot.SetActive(!show || chapterBackground == null);
            }
        }

        /// <summary>
        /// 应用 case.json 里的全局对话框样式（只应用一次）。
        /// 没配置时保持 prefab 原样：底部向上淡出的暗色渐变、1920×1440、居中。
        /// </summary>
        private void ApplyDialogueBoxStyle()
        {
            if (_dialogueBoxStyleApplied || box == null)
            {
                return;
            }

            _dialogueBoxStyleApplied = true;
            DialogueBoxStyle style = new DialogueBoxStyle();
            try
            {
                CaseBundle bundle = CaseContent.Load();
                if (bundle != null && bundle.Case != null && bundle.Case.DialogueBox != null)
                {
                    style = bundle.Case.DialogueBox;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("读取对话框样式失败，使用默认样式：" + exception.Message);
            }

            RectTransform parentRect = box.parent as RectTransform;
            float canvasWidth = parentRect != null ? Mathf.Max(1f, parentRect.rect.width) : 1920f;
            float width = Mathf.Clamp(style.Width, 200f, 2560f);
            float height = Mathf.Clamp(style.Height, 120f, 1800f);
            string alignment = string.IsNullOrEmpty(style.Alignment) ? "Center" : style.Alignment;

            box.anchorMin = new Vector2(0f, 0f);
            box.anchorMax = new Vector2(0f, 0f);
            if (alignment == "Left")
            {
                box.pivot = new Vector2(0f, 0f);
                box.anchoredPosition = new Vector2(0f, 0f);
            }
            else if (alignment == "Right")
            {
                box.pivot = new Vector2(1f, 0f);
                box.anchoredPosition = new Vector2(canvasWidth, 0f);
            }
            else
            {
                box.pivot = new Vector2(0.5f, 0f);
                box.anchoredPosition = new Vector2(canvasWidth * 0.5f, 0f);
            }
            box.sizeDelta = new Vector2(width, height);

            Image boxImage = box.GetComponent<Image>();
            if (boxImage != null)
            {
                Color color = boxImage.color;
                color.a = Mathf.Clamp01(style.Opacity);
                boxImage.color = color;
                if (!string.IsNullOrEmpty(style.BackgroundArtKey) && artCatalog != null)
                {
                    Texture2D texture = artCatalog.DialogueBoxOf(style.BackgroundArtKey);
                    if (texture != null)
                    {
                        if (_dialogueBoxCustomSprite != null)
                        {
                            Destroy(_dialogueBoxCustomSprite);
                        }
                        _dialogueBoxCustomSprite = Sprite.Create(
                            texture,
                            new Rect(0f, 0f, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f),
                            100f);
                        boxImage.sprite = _dialogueBoxCustomSprite;
                        boxImage.type = Image.Type.Simple;
                        boxImage.preserveAspect = false;
                    }
                }
            }

            float boxLeft = alignment == "Left"
                ? 0f
                : alignment == "Right"
                    ? canvasWidth - width
                    : (canvasWidth - width) * 0.5f;
            float boxRight = boxLeft + width;

            if (text != null)
            {
                RectTransform textRect = text.rectTransform;
                float textWidth = Mathf.Clamp(width - 120f, 200f, 1260f);
                float textCenter = Mathf.Clamp(
                    boxLeft + width * 0.5f,
                    textWidth * 0.5f,
                    canvasWidth - textWidth * 0.5f);
                textRect.anchorMin = new Vector2(0f, 0f);
                textRect.anchorMax = new Vector2(0f, 0f);
                textRect.pivot = new Vector2(0.5f, 1f);
                textRect.sizeDelta = new Vector2(textWidth, 80f);
                textRect.anchoredPosition = new Vector2(textCenter, 140f);
            }

            if (speaker != null)
            {
                RectTransform speakerRect = speaker.rectTransform;
                float speakerX = Mathf.Min(280f, Mathf.Max(20f, width * (280f / 1920f)));
                speakerX = Mathf.Clamp(boxLeft + speakerX, 10f, boxRight - 10f);
                speakerRect.anchorMin = new Vector2(0f, 0f);
                speakerRect.anchorMax = new Vector2(0f, 0f);
                speakerRect.pivot = new Vector2(0f, 1f);
                speakerRect.anchoredPosition = new Vector2(speakerX, 185f);
            }
        }

        private void ShowIllustration(string artKey, DialogueImageLayout layout = null)
        {
            Texture2D texture = artCatalog != null ? artCatalog.BackgroundOf(artKey) : null;
            if (texture == null || illustration == null)
            {
                SetActive(illustration, false);
                return;
            }

            illustration.texture = texture;
            VisualNovelImageProfile profile = VisualNovelImageProfiles.Find(artKey);
            float aspect = VisualNovelImageProfiles.CropAspect(profile, texture);
            float frameScale = layout != null && layout.Scale > 0f ? layout.Scale : 1f;
            float height = illustrationHeight * frameScale * VisualNovelImageProfiles.Scale(profile);
            illustration.rectTransform.sizeDelta = new Vector2(height * aspect, height);
            Vector2 anchor = VisualNovelImageProfiles.Anchor(profile);
            Vector4 padding = VisualNovelImageProfiles.Padding(profile, texture, height);
            Vector2 paddingOffset = new Vector2(
                (padding.x - padding.y) * 0.5f,
                (padding.w - padding.z) * 0.5f);
            illustration.rectTransform.anchoredPosition = _illustrationHome + new Vector2(
                (layout != null ? layout.X : 0f) + anchor.x,
                (layout != null ? layout.Y : 0f) + anchor.y) + paddingOffset;
            illustration.rectTransform.localScale = _illustrationBaseScale;
            illustration.uvRect = VisualNovelImageProfiles.UvRect(profile, layout != null && layout.FlipX);
        }

        private void StartTyping(string full)
        {
            if (_typing != null)
            {
                StopCoroutine(_typing);
            }

            if (text == null)
            {
                return;
            }

            text.text = full;
            text.maxVisibleCharacters = 0;
            _typingNow = true;
            _typing = StartCoroutine(TypeRoutine(full.Length));
        }

        private IEnumerator TypeRoutine(int total)
        {
            while (text != null && text.maxVisibleCharacters < total)
            {
                text.maxVisibleCharacters++;
                yield return new WaitForSeconds(typeSpeed);
            }

            _typingNow = false;
            _typing = null;
        }

        private void FinishTyping()
        {
            if (_typing != null)
            {
                StopCoroutine(_typing);
                _typing = null;
            }

            if (text != null)
            {
                text.maxVisibleCharacters = text.text.Length;
            }

            _typingNow = false;
        }

        private static void SetActive(Component target, bool value)
        {
            if (target != null)
            {
                target.gameObject.SetActive(value);
            }
        }

        private void HideAll()
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
            }
        }
    }
}

using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 重建笔记本 UI：左半本贴图从屏幕右侧滑出，问题页只占右半本；
    /// 左屏是透明暗房晾片区，不铺面板底图，绳子横贯屏幕从左边拉出。
    /// 生成 Assets/Prefabs/UI/NotebookUI.prefab，并替换已打开场景里的 NotebookUI 实例。
    /// </summary>
    public static class NotebookUIBuilder
    {
        private const string PrefabPath = "Assets/Prefabs/UI/NotebookUI.prefab";
        private const string FontPath = "Assets/Art/Fonts/ChillHuoFangSongBold SDF.asset";
        private const string CatalogPath = "Assets/Art/ArtCatalog.asset";
        private const string NotebookSpritePath = "Assets/Art/UI/一半笔记本.png";
        private const string FillSpritePath = "Assets/Art/UI/证据填空.png";
        private const string ArrowLeftPath = "Assets/Art/Test/UI/NotebookArrowLeft.png";
        private const string ArrowRightPath = "Assets/Art/Test/UI/NotebookArrowRight.png";
        private const string RopePath = "Assets/Art/Test/UI/Notebook/RopeTile.png";
        private const string PegPath = "Assets/Art/Test/UI/Notebook/Peg.png";
        private const string BackdropGradientPath = "Assets/Art/UI/NotebookBackdropGradient.png";
        private const string CloseIconPath = "Assets/Resources/UI/Newspaper/Close.png";

        private const float DockWidth = 906f;

        // 纸面/标签文字：黑色，保证在浅色书页底图上清晰；填框/线索条内的文字仍用浅色。
        private static readonly Color Ink = new Color(0f, 0f, 0f, 1f);
        private static readonly Color Cream = new Color(0.92f, 0.92f, 0.92f, 1f);
        private static readonly Color CreamDim = new Color(0.92f, 0.92f, 0.92f, 1f);

        [MenuItem("Tools/UI/重建笔记本预制体（半本滑入版）", false, 21)]
        public static void BuildAndApply()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[NotebookUI] 请先退出 Play Mode 再重建预制体。");
                return;
            }

            GameObject prefab = BuildPrefabOnly();
            if (prefab == null)
            {
                return;
            }

            ReplaceInOpenScenes(prefab);
            AssetDatabase.SaveAssets();
            Debug.Log("[NotebookUI] 已重建预制体并替换场景实例。");
        }

        /// <summary>只重建预制体，不碰场景（给旧的一键生成工具复用）。</summary>
        public static GameObject BuildPrefabOnly()
        {
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            ArtCatalog catalog = AssetDatabase.LoadAssetAtPath<ArtCatalog>(CatalogPath);
            Sprite notebookSprite = LoadSprite(NotebookSpritePath, false);
            Sprite fillSprite = LoadSprite(FillSpritePath, false, new Vector4(16f, 6f, 8f, 6f));
            Sprite arrowLeft = LoadSprite(ArrowLeftPath, false);
            Sprite arrowRight = LoadSprite(ArrowRightPath, false);
            Sprite ropeSprite = LoadSprite(RopePath, true);
            Sprite pegSprite = LoadSprite(PegPath, false);
            Sprite backdropGradient = LoadSprite(BackdropGradientPath, false);
            Sprite closeIcon = LoadSprite(CloseIconPath, false);

            if (font == null || notebookSprite == null || backdropGradient == null || closeIcon == null)
            {
                Debug.LogError("[NotebookUI] 缺字体、半本贴图或 UI 素材：" + FontPath + " / "
                    + NotebookSpritePath + " / " + BackdropGradientPath + " / " + CloseIconPath);
                return null;
            }

            Texture2D ropeTexture = ropeSprite != null ? ropeSprite.texture : AssetDatabase.LoadAssetAtPath<Texture2D>(RopePath);

            var canvasGo = new GameObject(
                "NotebookUI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            RectTransform root = CreateEmpty("Root", canvasGo.transform);
            StretchFill(root);

            // 遮罩：从上到下的暗色→透明渐变，既让笔记本和桌面分开，又不压暗下方线索区。
            // 同时点击右半本之外仍可收起笔记本。
            Image backdrop = CreateImage("Backdrop", root, backdropGradient, Color.white);
            StretchFill(backdrop.rectTransform);
            backdrop.raycastTarget = true;
            var backdropButton = backdrop.gameObject.AddComponent<Button>();
            backdropButton.targetGraphic = backdrop;
            backdropButton.transition = Selectable.Transition.None;

            // ── 左屏：透明晾片区（没有面板衬底）──────────────────────────
            RectTransform clueStage = CreateEmpty("ClueStage", root);
            StretchFill(clueStage);

            // 横向滚动区：只占屏幕左侧 DockWidth 以外的区域，滚轮由 DragGuard 转横向。
            RectTransform clueScroll = CreateEmpty("ClueScroll", clueStage);
            clueScroll.anchorMin = new Vector2(0f, 0f);
            clueScroll.anchorMax = new Vector2(0f, 1f);
            clueScroll.pivot = new Vector2(0f, 0.5f);
            clueScroll.anchoredPosition = Vector2.zero;
            clueScroll.sizeDelta = new Vector2(1920f - DockWidth, 0f);
            var scroll = clueScroll.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.elasticity = 0.12f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.12f;
            scroll.scrollSensitivity = 40f;

            RectTransform viewport = CreateEmpty("Viewport", clueScroll);
            StretchFill(viewport);
            var viewportImage = viewport.gameObject.AddComponent<Image>();
            viewportImage.color = new Color(0f, 0f, 0f, 0.001f);
            viewportImage.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();

            RectTransform content = CreateEmpty("Content", viewport);
            content.anchorMin = new Vector2(0f, 0f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 0.5f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(1920f - DockWidth, 0f);

            scroll.viewport = viewport;
            scroll.content = content;

            TextMeshProUGUI clueTitle = CreateTmp("ClueTitle", clueStage, "线索", font, 30f, Cream,
                TextAlignmentOptions.Left, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(220f, 42f), new Vector2(38f, -24f), true);
            AddTextShadow(clueTitle, 0.85f, 1.6f);

            TextMeshProUGUI dragTip = CreateTmp("DragTip", clueStage, "按住左右拖动查看", font, 14f, CreamDim,
                TextAlignmentOptions.Right, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(300f, 24f), new Vector2(1920f - DockWidth - 34f, -38f), false);
            dragTip.textWrappingMode = TextWrappingModes.NoWrap;
            AddTextShadow(dragTip, 0.8f, 1.3f);

            TextMeshProUGUI emptyClue = CreateTmp("EmptyClueHint", clueStage,
                "还没有线索\n调查桌上的卡片，线索会晾在这里。", font, 20f, CreamDim,
                TextAlignmentOptions.Center, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(520f, 90f), new Vector2((1920f - DockWidth) * 0.5f, 0f), false);
            AddTextShadow(emptyClue, 0.85f, 1.4f);

            TextMeshProUGUI hint = CreateTmp("Hint", clueStage,
                "拖拽左侧照片下的线索，到右侧填空", font, 14f, CreamDim,
                TextAlignmentOptions.Left, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(930f, 26f), new Vector2(58f, 22f), false);
            hint.textWrappingMode = TextWrappingModes.NoWrap;
            hint.overflowMode = TextOverflowModes.Ellipsis;
            hint.enableAutoSizing = false;
            hint.fontSizeMin = 10f;
            hint.fontSizeMax = 14f;
            AddTextShadow(hint, 0.8f, 1.2f);

            // ── 右半本：从屏幕右侧滑出的半本笔记本 ─────────────────────
            RectTransform dock = CreateEmpty("Dock", root);
            dock.anchorMin = new Vector2(1f, 0f);
            dock.anchorMax = new Vector2(1f, 1f);
            dock.pivot = new Vector2(1f, 0.5f);
            dock.sizeDelta = new Vector2(DockWidth, 0f);
            dock.anchoredPosition = Vector2.zero;

            Image book = CreateImage("Book", dock, notebookSprite, Color.white);
            StretchFill(book.rectTransform);
            book.preserveAspect = false;
            book.raycastTarget = true;
            var bookShadow = book.gameObject.AddComponent<Shadow>();
            bookShadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            bookShadow.effectDistance = new Vector2(-12f, -2f);
            bookShadow.useGraphicAlpha = true;

            // 问题页安全区：避开书脊、封皮、回形针和边缘胶带
            RectTransform questionPage = CreateEmpty("QuestionPage", dock);
            questionPage.anchorMin = Vector2.zero;
            questionPage.anchorMax = Vector2.one;
            questionPage.offsetMin = new Vector2(62f, 50f);
            questionPage.offsetMax = new Vector2(-88f, -76f);

            TextMeshProUGUI pageTitle = CreateTmp("PageTitle", questionPage, "问题页", font, 30f, Ink,
                TextAlignmentOptions.Center, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(600f, 44f), new Vector2(0f, -32f), true);
            pageTitle.textWrappingMode = TextWrappingModes.NoWrap;
            pageTitle.overflowMode = TextOverflowModes.Ellipsis;
            pageTitle.enableAutoSizing = true;
            pageTitle.fontSizeMin = 20f;
            pageTitle.fontSizeMax = 30f;

            RectTransform slotList = CreateEmpty("SlotList", questionPage);
            Place(slotList, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(590f, 660f), new Vector2(0f, -96f));

            TextMeshProUGUI emptySlot = CreateTmp("EmptySlotHint", questionPage, "这一页暂时没有要填的空。", font, 22f,
                Ink, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(500f, 100f), new Vector2(0f, -30f), false);
            emptySlot.gameObject.SetActive(false);

            Button prev = CreateIconButton("Prev", questionPage, arrowLeft, new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(66f, 66f), new Vector2(-96f, 66f));
            Button next = CreateIconButton("Next", questionPage, arrowRight, new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0.5f), new Vector2(66f, 66f), new Vector2(96f, 66f));

            // 关闭按钮：换成 × 图标，放在笔记本左上角（画面的上端）。
            Button close = CreateIconButton("Close", dock, closeIcon, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(80f, 80f), new Vector2(14f, -10f));

            // ── 把引用绑到 NotebookPanel ────────────────────────────────
            var panel = canvasGo.AddComponent<NotebookPanel>();
            var so = new SerializedObject(panel);
            SetObj(so, "root", root);
            SetObj(so, "clueStage", clueStage);
            SetObj(so, "clueList", clueScroll);
            SetObj(so, "dock", dock);
            SetObj(so, "bookDefaultSprite", notebookSprite);
            SetObj(so, "slotList", slotList);
            SetObj(so, "pageTitle", pageTitle);
            SetObj(so, "hint", hint);
            SetObj(so, "emptyClueHint", emptyClue);
            SetObj(so, "emptySlotHint", emptySlot);
            SetObj(so, "closeButton", close);
            SetObj(so, "prevPageButton", prev);
            SetObj(so, "nextPageButton", next);
            SetObj(so, "font", font);
            SetObj(so, "cardArtCatalog", catalog);
            SetObj(so, "pegSprite", pegSprite);
            SetObj(so, "clueEntrySprite", fillSprite);
            SetObj(so, "ropeTexture", ropeTexture);
            SetObj(so, "slotFillSprite", fillSprite);
            SetFloat(so, "slideOffset", DockWidth);
            SetFloat(so, "slideDuration", 0.34f);
            SetFloat(so, "clueRopeY", 195f);
            SetFloat(so, "clueRopeHeight", 28.6f);
            SetFloat(so, "cluePhotoTop", 214.5f);
            SetFloat(so, "clueCardHeight", 293.8f);
            SetFloat(so, "clueGroupWidth", 262.6f);
            SetFloat(so, "clueGroupGap", 44.2f);
            SetFloat(so, "clueSidePadding", 54.6f);
            SetFloat(so, "cluePegWidth", 52f);
            SetFloat(so, "cluePegHeight", 88.4f);
            SetFloat(so, "clueSlipGap", 7.8f);
            SetFloat(so, "clueSlipMinHeight", 57.2f);
            SetFloat(so, "clueSlipMaxHeight", 156f);
            SetFloat(so, "clueFontSize", 19.5f);
            SetFloat(so, "captionFontSize", 19.5f);
            SetFloat(so, "hintFontSize", 14f);
            SetVector2(so, "hintPosition", new Vector2(58f, 22f));
            SerializedProperty hintAlignment = so.FindProperty("hintAlignment");
            if (hintAlignment != null)
            {
                hintAlignment.enumValueIndex = (int)NotebookHintAlignment.Left;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(canvasGo, PrefabPath);
            Object.DestroyImmediate(canvasGo);
            if (prefab == null)
            {
                Debug.LogError("[NotebookUI] 预制体保存失败：" + PrefabPath);
            }

            return prefab;
        }

        private static void ReplaceInOpenScenes(GameObject prefab)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                {
                    continue;
                }

                GameObject[] roots = scene.GetRootGameObjects();
                int replaced = 0;
                foreach (GameObject root in roots)
                {
                    if (root.name != "NotebookUI" || root.GetComponent<NotebookPanel>() == null)
                    {
                        continue;
                    }

                    Object.DestroyImmediate(root);
                    GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    instance.name = "NotebookUI";
                    replaced++;
                }

                if (replaced > 0)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (!string.IsNullOrEmpty(scene.path))
                    {
                        EditorSceneManager.SaveScene(scene);
                    }

                    Debug.Log("[NotebookUI] 场景 " + scene.path + " 替换了 " + replaced + " 个 NotebookUI。");
                }
            }
        }

        // ── 构建小工具 ──────────────────────────────────────────────────

        private static Sprite LoadSprite(string path, bool repeat, Vector4? border = null)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                bool changed = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    changed = true;
                }

                if (importer.spriteImportMode != SpriteImportMode.Single)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                    changed = true;
                }

                if (!importer.alphaIsTransparency)
                {
                    importer.alphaIsTransparency = true;
                    changed = true;
                }

                if (importer.mipmapEnabled)
                {
                    importer.mipmapEnabled = false;
                    changed = true;
                }

                TextureWrapMode wrap = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                if (importer.wrapMode != wrap)
                {
                    importer.wrapMode = wrap;
                    changed = true;
                }

                if (importer.filterMode != FilterMode.Bilinear)
                {
                    importer.filterMode = FilterMode.Bilinear;
                    changed = true;
                }

                if (border.HasValue)
                {
                    var settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    if (settings.spriteBorder != border.Value)
                    {
                        settings.spriteBorder = border.Value;
                        importer.SetTextureSettings(settings);
                        changed = true;
                    }
                }

                if (changed)
                {
                    importer.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static RectTransform CreateEmpty(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static Image CreateImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = color;
            return image;
        }

        private static TextMeshProUGUI CreateTmp(
            string name, Transform parent, string text, TMP_FontAsset font, float size, Color color,
            TextAlignmentOptions align, Vector2 anchor, Vector2 pivot, Vector2 rectSize, Vector2 pos, bool bold)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            Place(rect, anchor, pivot, rectSize, pos);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.text = text;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            if (bold)
            {
                tmp.fontStyle = FontStyles.Bold;
            }

            return tmp;
        }

        private static Button CreateIconButton(
            string name, Transform parent, Sprite icon, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 pos)
        {
            Image image = CreateImage(name, parent, icon, Color.white);
            image.preserveAspect = true;
            image.raycastTarget = true;
            Place(image.rectTransform, anchor, pivot, size, pos);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.45f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            return button;
        }

        private static Button CreateTextButton(
            string name, Transform parent, string label, TMP_FontAsset font, float fontSize,
            Color background, Color labelColor, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 pos)
        {
            Image image = CreateImage(name, parent, null, background);
            image.raycastTarget = true;
            Place(image.rectTransform, anchor, pivot, size, pos);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
            colors.pressedColor = new Color(0.79f, 0.79f, 0.79f, 1f);
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            TextMeshProUGUI tmp = CreateTmp("Label", image.transform, label, font, fontSize, labelColor,
                TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                size, Vector2.zero, false);
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            return button;
        }

        private static void AddTextShadow(TMP_Text text, float alpha, float offset)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, alpha);
            shadow.effectDistance = new Vector2(offset * 0.7f, -offset);
            shadow.useGraphicAlpha = true;
        }

        private static void StretchFill(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 pos)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = pos;
        }

        private static void SetObj(SerializedObject so, string property, Object value)
        {
            SerializedProperty prop = so.FindProperty(property);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
            else
            {
                Debug.LogWarning("[NotebookUI] NotebookPanel 缺少字段：" + property);
            }
        }

        private static void SetFloat(SerializedObject so, string property, float value)
        {
            SerializedProperty prop = so.FindProperty(property);
            if (prop != null)
            {
                prop.floatValue = value;
            }
            else
            {
                Debug.LogWarning("[NotebookUI] NotebookPanel 缺少字段：" + property);
            }
        }

        private static void SetVector2(SerializedObject so, string property, Vector2 value)
        {
            SerializedProperty prop = so.FindProperty(property);
            if (prop != null)
            {
                prop.vector2Value = value;
            }
            else
            {
                Debug.LogWarning("[NotebookUI] NotebookPanel 缺少字段：" + property);
            }
        }
    }
}

using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace CoolingGame.EditorTools
{
    /// <summary>
    /// 把 UI 拆成四个独立 Prefab：立绘 / 操作条 / 剧情 / 笔记本。
    /// 每个自带 Canvas 和排序号，编辑时互不影响。
    /// </summary>
    public static class UiPrefabBuilder
    {
        private const string Folder = "Assets/Prefabs/UI";
        private const string FontPath = "Assets/Art/Fonts/ChillHuoFangSongBold SDF.asset";
        private const string CatalogPath = "Assets/Art/ArtCatalog.asset";

        [MenuItem("Tools/UI/生成四个独立 UI 预制体", false, 20)]
        public static void BuildSeparatePrefabs()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            var catalog = AssetDatabase.LoadAssetAtPath<ArtCatalog>(CatalogPath);
            if (font == null || catalog == null)
            {
                Debug.LogError("[UI] 缺字体或美术目录");
                return;
            }

            EnsureFolder(Folder);
            BuildPortrait(catalog);
            BuildActionPanel(font, catalog);
            BuildDialogue(font, catalog);
            BuildNotebook(font, catalog);
            BuildNewspaper(font, catalog);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[UI] 四个 UI 预制体已生成到 " + Folder);
        }

        [MenuItem("Tools/UI/在场景里摆好 UI（含 EventSystem）", false, 22)]
        public static void PlaceUiInScene()
        {
            // 旧的合并版清掉
            var old = GameObject.Find("GameUI");
            if (old != null)
            {
                Object.DestroyImmediate(old);
            }

            // 关键：没有 EventSystem，所有按钮都不响应
            if (Object.FindAnyObjectByType<EventSystem>() == null)
            {
                var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                Debug.Log("[UI] 已创建 EventSystem");
            }

            foreach (string name in new[] { "PortraitLayer", "ActionPanelUI", "DialogueUI", "NotebookUI" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/" + name + ".prefab");
                if (prefab == null)
                {
                    Debug.LogWarning("[UI] 缺预制体：" + name);
                    continue;
                }

                var existing = GameObject.Find(name);
                if (existing != null)
                {
                    Object.DestroyImmediate(existing);
                }

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                instance.name = name;
            }

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        }

        // ────────────────────────────────────────────────────────────────

        private static Canvas CreateCanvas(string name, int order)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        private static void Save(GameObject root, string name)
        {
            PrefabUtility.SaveAsPrefabAsset(root, Folder + "/" + name + ".prefab");
            Object.DestroyImmediate(root);
        }

        // ① 立绘 ─────────────────────────────────────────────────────────

        private static void BuildPortrait(ArtCatalog catalog)
        {
            Canvas canvas = CreateCanvas("PortraitLayer", 15);

            RawImage left = RawImage("Left", canvas.transform, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(0f, 40f), new Vector2(620f, 880f));
            RawImage right = RawImage("Right", canvas.transform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 40f), new Vector2(620f, 880f));

            var layer = canvas.gameObject.AddComponent<PortraitLayer>();
            Bind(layer, ("left", left), ("right", right), ("artCatalog", catalog));

            Save(canvas.gameObject, "PortraitLayer");
        }

        // ② 操作条 ───────────────────────────────────────────────────────

        private static void BuildActionPanel(TMP_FontAsset font, ArtCatalog catalog)
        {
            Canvas canvas = CreateCanvas("ActionPanelUI", 20);

            RectTransform panel = Panel("Panel", canvas.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(900f, 900f / 3.2031f), new Vector2(0f, 22f));
            var bg = panel.gameObject.AddComponent<Image>();
            bg.sprite = catalog.ActionPanelSprite;
            bg.type = Image.Type.Simple;
            bg.preserveAspect = false;
            bg.raycastTarget = false;

            TMP_Text title = Text("Title", panel, "案件档案", font, 36f, new Color(0.15f, 0.13f, 0.1f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(640f, 44f), new Vector2(196f, -36f), true);
            TMP_Text hint = Text("Hint", panel, "", font, 19f, new Color(0.33f, 0.3f, 0.26f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(640f, 26f), new Vector2(196f, -80f), false);
            RectTransform buttons = Panel("Buttons", panel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(560f, 44f), new Vector2(196f, -114f));
            RectTransform slots = Panel("Slots", panel, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(560f, 104f), new Vector2(196f, -168f));
            TMP_Text message = Text("Message", panel, "", font, 18f, new Color(0.52f, 0.16f, 0.12f, 1f),
                TextAlignmentOptions.BottomLeft, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(520f, 26f), new Vector2(196f, 22f), false);
            Button confirm = Button("Confirm", panel, "确认", font, 26f, new Color(0.45f, 0.3f, 0.06f, 1f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(84f, 40f), new Vector2(-28f, -112f));
            Button cancel = Button("Cancel", panel, "取消", font, 24f, new Color(0.45f, 0.43f, 0.4f, 1f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(76f, 40f), new Vector2(-114f, -112f));

            var ap = canvas.gameObject.AddComponent<ActionPanel>();
            Bind(ap,
                ("root", panel), ("title", title), ("hint", hint), ("message", message),
                ("buttonRow", buttons), ("slotRow", slots), ("confirm", confirm), ("cancel", cancel),
                ("font", font), ("slotSprite", catalog.CardSlotSprite));

            Save(canvas.gameObject, "ActionPanelUI");
        }

        // ③ 剧情 ─────────────────────────────────────────────────────────

        private static void BuildDialogue(TMP_FontAsset font, ArtCatalog catalog)
        {
            Canvas canvas = CreateCanvas("DialogueUI", 30);
            RectTransform root = Stretch("Root", canvas.transform);

            // 编辑态：极淡且关闭，免得挡住 Scene 视图；运行时脚本会恢复成实心黑幕
            Image scrim = StretchImage("Scrim", root, new Color(0.05f, 0.05f, 0.055f, 0.18f));
            scrim.gameObject.SetActive(false);
            TMP_Text centerText = Text("CenterText", root, "", font, 34f, new Color(0.9f, 0.88f, 0.84f, 1f),
                TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(1400f, 200f), Vector2.zero, true);
            RawImage illustration = RawImage("Illustration", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(900f, 600f));
            illustration.gameObject.SetActive(false);

            RectTransform box = Panel("DialogueBox", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(1520f, 1520f / 9.5022f), new Vector2(0f, 36f));
            var boxImage = box.gameObject.AddComponent<Image>();
            boxImage.sprite = catalog.DialogueBoxSprite;
            boxImage.type = Image.Type.Sliced;
            boxImage.preserveAspect = false;
            boxImage.raycastTarget = false;

            TMP_Text speaker = Text("Speaker", box, "", font, 28f, new Color(0.93f, 0.88f, 0.78f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(420f, 36f), new Vector2(56f, -34f), true);
            TMP_Text lineText = Text("Text", box, "", font, 27f, new Color(0.88f, 0.86f, 0.82f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(1060f, 80f), new Vector2(56f, -66f), false);

            var dialogue = canvas.gameObject.AddComponent<DialogueOverlay>();
            Bind(dialogue,
                ("root", root), ("scrim", scrim), ("illustration", illustration), ("box", box),
                ("centerText", centerText), ("speaker", speaker), ("text", lineText),
                ("artCatalog", catalog));

            Save(canvas.gameObject, "DialogueUI");
        }

        // ④ 笔记本 ───────────────────────────────────────────────────────

        private static void BuildNotebook(TMP_FontAsset font, ArtCatalog catalog)
        {
            Canvas canvas = CreateCanvas("NotebookUI", 25);
            RectTransform root = Stretch("Root", canvas.transform);

            Image backdrop = StretchImage("Backdrop", root, new Color(0f, 0f, 0f, 0.15f));
            backdrop.gameObject.SetActive(false);
            backdrop.raycastTarget = true;

            RectTransform book = Panel("Notebook", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(1320f, 1320f / 1.4953f), Vector2.zero);
            var bookImage = book.gameObject.AddComponent<Image>();
            bookImage.sprite = catalog.NotebookSprite;
            bookImage.type = Image.Type.Simple;
            bookImage.preserveAspect = false;
            bookImage.raycastTarget = false;
            bookImage.color = new Color(1f, 1f, 1f, 0.35f);

            RectTransform clueList = Panel("ClueList", book, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(560f, 700f), new Vector2(84f, -110f));
            RectTransform slotList = Panel("SlotList", book, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(520f, 560f), new Vector2(760f, -170f));

            TMP_Text pageTitle = Text("PageTitle", book, "问题页", font, 26f, new Color(0.2f, 0.18f, 0.15f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(480f, 36f), new Vector2(760f, -110f), true);
            TMP_Text hint = Text("Hint", book, "", font, 18f, new Color(0.35f, 0.32f, 0.28f, 1f),
                TextAlignmentOptions.BottomLeft, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(1100f, 28f), new Vector2(84f, 34f), false);

            Button close = Button("Close", book, "合上", font, 22f, new Color(0.3f, 0.25f, 0.2f, 1f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(90f, 40f), new Vector2(-40f, -34f));
            Button prev = Button("Prev", book, "<", font, 26f, new Color(0.3f, 0.25f, 0.2f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(56f, 44f), new Vector2(760f, 40f));
            Button next = Button("Next", book, ">", font, 26f, new Color(0.3f, 0.25f, 0.2f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(56f, 44f), new Vector2(1230f, 40f));

            var panel = canvas.gameObject.AddComponent<NotebookPanel>();
            Bind(panel,
                ("root", root), ("clueList", clueList), ("slotList", slotList),
                ("pageTitle", pageTitle), ("hint", hint), ("closeButton", close),
                ("prevPageButton", prev), ("nextPageButton", next), ("font", font));

            Save(canvas.gameObject, "NotebookUI");
        }

        // ⑤ 报纸 ─────────────────────────────────────────────────────────

        private static void BuildNewspaper(TMP_FontAsset font, ArtCatalog catalog)
        {
            Canvas canvas = CreateCanvas("NewspaperUI", 22);
            RectTransform root = Stretch("Root", canvas.transform);

            Image backdrop = StretchImage("Backdrop", root, new Color(0f, 0f, 0f, 0.15f));
            backdrop.raycastTarget = true;

            float ratio = catalog.NewspaperSprite != null && catalog.NewspaperSprite.rect.height > 0
                ? catalog.NewspaperSprite.rect.width / catalog.NewspaperSprite.rect.height
                : 1.487f;
            RectTransform paper = Panel("Paper", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(1400f, 1400f / ratio), Vector2.zero);
            var paperImage = paper.gameObject.AddComponent<Image>();
            paperImage.sprite = catalog.NewspaperSprite;
            paperImage.type = Image.Type.Simple;
            paperImage.preserveAspect = false;
            paperImage.raycastTarget = false;

            TMP_Text title = Text("Title", paper, "标题", font, 40f, new Color(0.12f, 0.11f, 0.1f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(1150f, 120f), new Vector2(90f, -110f), true);
            TMP_Text body = Text("Body", paper, "", font, 24f, new Color(0.16f, 0.15f, 0.14f, 1f),
                TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(1150f, 620f), new Vector2(90f, -260f), false);
            Button close = Button("Close", paper, "收起", font, 22f, new Color(0.3f, 0.25f, 0.2f, 1f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(90f, 40f), new Vector2(-40f, -30f));

            var panel = canvas.gameObject.AddComponent<CoolingGame.Runtime.UI.NewspaperPanel>();
            Bind(panel,
                ("root", root), ("title", title), ("body", body), ("closeButton", close));

            Save(canvas.gameObject, "NewspaperUI");
        }

        // ⑥ 桌角物件（合上的笔记本 / 报纸）────────────────────────────────

        [MenuItem("Tools/UI/在场景里摆桌角物件", false, 23)]
        public static void BuildTableProps()
        {
            CreateProp("NotebookProp", "Assets/Art/Cards/笔记本.png",
                new Vector3(1.28f, 0.012f, 0.52f), new Vector2(0.24f, 0.26f),
                CoolingGame.Runtime.Presentation.TableProp.PropKind.Notebook, "");
            CreateProp("NewspaperProp", "Assets/Art/Cards/报纸道具.png",
                new Vector3(1.28f, 0.012f, -0.42f), new Vector2(0.30f, 0.34f),
                CoolingGame.Runtime.Presentation.TableProp.PropKind.Newspaper, "");

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        }

        private static void CreateProp(string name, string texturePath, Vector3 position, Vector2 size,
            CoolingGame.Runtime.Presentation.TableProp.PropKind kind, string newspaperId)
        {
            var existing = GameObject.Find(name);
            if (existing != null)
            {
                Object.DestroyImmediate(existing);
            }

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
            if (texture == null)
            {
                Debug.LogWarning("[UI] 缺贴图：" + texturePath);
                return;
            }

            string materialPath = "Assets/Materials/M_Prop_" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null || material.shader.name != "Universal Render Pipeline/Lit")
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                material = new Material(lit);
                material.SetTexture("_BaseMap", texture);
                material.SetFloat("_Smoothness", 0.15f);
                material.SetFloat("_AlphaClip", 1f);
                material.SetFloat("_Cutoff", 0.5f);
                material.EnableKeyword("_ALPHATEST_ON");
                material.renderQueue = 2450;
                AssetDatabase.CreateAsset(material, materialPath);
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.position = position;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);

            go.GetComponent<MeshRenderer>().sharedMaterial = material;

            var prop = go.AddComponent<CoolingGame.Runtime.Presentation.TableProp>();
            prop.SetKind(kind);
            prop.SetNewspaper(newspaperId);
        }

        // ────────────────────────────────────────────────────────────────

        private static RectTransform Stretch(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static RectTransform Panel(string name, Transform parent, Vector2 anchor, Vector2 pivot,
            Vector2 size, Vector2 offset)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = offset;
            return rect;
        }

        private static RawImage RawImage(string name, Transform parent, Vector2 anchor, Vector2 pivot,
            Vector2 offset, Vector2 size)
        {
            RectTransform rect = Panel(name, parent, anchor, pivot, size, offset);
            var image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        private static Image StretchImage(string name, Transform parent, Color color)
        {
            RectTransform rect = Stretch(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Text(string name, Transform parent, string content, TMP_FontAsset font,
            float size, Color color, TextAlignmentOptions align, Vector2 anchor, Vector2 pivot,
            Vector2 rectSize, Vector2 offset, bool bold)
        {
            RectTransform rect = Panel(name, parent, anchor, pivot, rectSize, offset);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.text = content;
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = align;
            text.raycastTarget = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            if (bold)
            {
                text.fontStyle = FontStyles.Bold;
            }

            var shadow = rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
            shadow.effectDistance = new Vector2(1.4f, -1.4f);
            shadow.useGraphicAlpha = true;
            return text;
        }

        private static Button Button(string name, Transform parent, string label, TMP_FontAsset font,
            float fontSize, Color labelColor, Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 offset)
        {
            RectTransform rect = Panel(name, parent, anchor, pivot, size, offset);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            TMP_Text text = Text("Label", rect, label, font, fontSize, labelColor,
                TextAlignmentOptions.Center, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                size, Vector2.zero, true);
            text.raycastTarget = false;
            return button;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }

        private static void Bind(Object target, params (string field, Object value)[] pairs)
        {
            var so = new SerializedObject(target);
            foreach ((string field, Object value) in pairs)
            {
                SerializedProperty property = so.FindProperty(field);
                if (property == null)
                {
                    Debug.LogWarning("[UI] 字段不存在：" + target.GetType().Name + "." + field);
                    continue;
                }

                property.objectReferenceValue = value;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}

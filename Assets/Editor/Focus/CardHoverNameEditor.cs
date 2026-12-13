using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;
using FocusTest;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// CardHoverName 的自定义 Inspector：保留默认面板，额外提供"保存当前参数"按钮。
    /// Play 模式下参数只在运行时生效，点按钮会暂存到 EditorPrefs，
    /// 退出 Play（无论是否重载域）自动写回场景里的同名对象并保存场景。
    /// </summary>
    [CustomEditor(typeof(CardHoverName))]
    public sealed class CardHoverNameEditor : UnityEditor.Editor
    {
        private const string PendingListKey = "Focus.CardHoverName.PendingList";
        private const string PendingJsonPrefix = "Focus.CardHoverName.PendingJson.";
        private const string PendingPathPrefix = "Focus.CardHoverName.PendingPath.";

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space(6f);
            if (Application.isPlaying)
            {
                EditorGUILayout.HelpBox(
                    "当前在 Play 模式：修改后点下面的按钮会暂存参数，退出 Play 时自动写回场景并保存。",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "编辑模式：点下面的按钮会把当前参数写回场景并保存场景文件。",
                    MessageType.Info);
            }

            string label = Application.isPlaying ? "保存当前参数到场景（退出 Play 后写回）" : "保存当前参数到场景";
            if (GUILayout.Button(label, GUILayout.Height(30f)))
            {
                SaveCurrent();
            }
        }

        private void SaveCurrent()
        {
            var hover = target as CardHoverName;
            if (hover == null)
            {
                return;
            }

            Scene scene = hover.gameObject.scene;
            string scenePath = scene.path;
            if (string.IsNullOrEmpty(scenePath))
            {
                Debug.LogWarning("[CardHoverNameEditor] 当前对象不在已保存的场景里，无法保存。");
                return;
            }

            if (Application.isPlaying)
            {
                string hierarchy = HierarchyPath(hover.transform);
                string json = EditorJsonUtility.ToJson(hover, true);
                EditorPrefs.SetString(PendingJsonPrefix + scenePath, json);
                EditorPrefs.SetString(PendingPathPrefix + scenePath, hierarchy);
                AddPendingScene(scenePath);
                Debug.Log($"[CardHoverNameEditor] Play 模式参数已暂存，退出 Play 后写回：{scenePath} / {hierarchy}");
                return;
            }

            EditorUtility.SetDirty(hover);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            Debug.Log(saved
                ? $"[CardHoverNameEditor] 已保存参数到场景：{scenePath}"
                : $"[CardHoverNameEditor] 保存场景失败：{scenePath}");
        }

        private static string HierarchyPath(Transform transform)
        {
            var parts = new List<string>();
            Transform current = transform;
            while (current != null)
            {
                parts.Add(current.name);
                current = current.parent;
            }

            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void AddPendingScene(string scenePath)
        {
            string raw = EditorPrefs.GetString(PendingListKey, string.Empty);
            var scenes = new List<string>(raw.Split(new[] { '|' }, System.StringSplitOptions.RemoveEmptyEntries));
            if (!scenes.Contains(scenePath))
            {
                scenes.Add(scenePath);
                EditorPrefs.SetString(PendingListKey, string.Join("|", scenes));
            }
        }
    }

    /// <summary>
    /// 检查有没有待写回的参数，有就写回场景对象并保存场景。
    /// 触发时机：域重载后、以及退出 Play 进入编辑模式时。
    /// 项目开着 Enter Play Mode Options（DisableDomainReload），退出 Play 不会重载域，
    /// 所以必须额外订阅 playModeStateChanged，不能只靠静态构造。
    /// </summary>
    [InitializeOnLoad]
    internal static class CardHoverNamePendingSave
    {
        private const string PendingListKey = "Focus.CardHoverName.PendingList";
        private const string PendingJsonPrefix = "Focus.CardHoverName.PendingJson.";
        private const string PendingPathPrefix = "Focus.CardHoverName.PendingPath.";

        private static bool _retrySubscribed;

        static CardHoverNamePendingSave()
        {
            EditorApplication.delayCall += TryApplyPending;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            // 退出 Play 后，场景数据先由 Unity 还原，再在下一帧写回我们的暂存值。
            if (change == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.delayCall += TryApplyPending;
            }
        }

        private static void TryApplyPending()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isPlaying)
            {
                return;
            }

            string raw = EditorPrefs.GetString(PendingListKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }

            string[] scenes = raw.Split('|');
            var remaining = new List<string>();
            foreach (string scenePath in scenes)
            {
                if (string.IsNullOrEmpty(scenePath))
                {
                    continue;
                }

                if (!TryApplyToScene(scenePath))
                {
                    remaining.Add(scenePath);
                }
            }

            if (remaining.Count > 0)
            {
                EditorPrefs.SetString(PendingListKey, string.Join("|", remaining));
                // 目标场景没打开时先留着，等场景打开后由 update 轮询补写。
                if (!_retrySubscribed)
                {
                    _retrySubscribed = true;
                    EditorApplication.update += RetryTick;
                }
            }
            else
            {
                EditorPrefs.DeleteKey(PendingListKey);
                if (_retrySubscribed)
                {
                    _retrySubscribed = false;
                    EditorApplication.update -= RetryTick;
                }
            }
        }

        private static void RetryTick()
        {
            if (string.IsNullOrEmpty(EditorPrefs.GetString(PendingListKey, string.Empty)))
            {
                _retrySubscribed = false;
                EditorApplication.update -= RetryTick;
                return;
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isPlaying)
            {
                return;
            }

            TryApplyPending();
        }

        private static bool TryApplyToScene(string scenePath)
        {
            string json = EditorPrefs.GetString(PendingJsonPrefix + scenePath, string.Empty);
            string hierarchy = EditorPrefs.GetString(PendingPathPrefix + scenePath, string.Empty);
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(hierarchy))
            {
                return true; // 数据不全，直接丢弃这条，避免卡住
            }

            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogWarning($"[CardHoverNameEditor] 场景未打开，暂不写回：{scenePath}");
                return false;
            }

            GameObject go = GameObject.Find(hierarchy);
            CardHoverName hover = go != null ? go.GetComponent<CardHoverName>() : null;
            if (hover == null)
            {
                // 对象被改名或挪了层级时，退化为在目标场景里找任意一个 CardHoverName。
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    hover = root.GetComponentInChildren<CardHoverName>(true);
                    if (hover != null)
                    {
                        break;
                    }
                }
            }

            if (hover == null)
            {
                Debug.LogWarning($"[CardHoverNameEditor] 在场景里找不到对象：{hierarchy}");
                return true;
            }

            Undo.RecordObject(hover, "Apply CardHoverName Play Settings");
            EditorJsonUtility.FromJsonOverwrite(json, hover);
            EditorUtility.SetDirty(hover);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            // Inspector 当前显示的是退出 Play 时还原出来的旧值，强制重绘一次。
            InternalEditorUtility.RepaintAllViews();

            EditorPrefs.DeleteKey(PendingJsonPrefix + scenePath);
            EditorPrefs.DeleteKey(PendingPathPrefix + scenePath);
            Debug.Log($"[CardHoverNameEditor] 已把 Play 模式参数写回场景并保存：{scenePath} / {hover.name}");
            return true;
        }
    }
}

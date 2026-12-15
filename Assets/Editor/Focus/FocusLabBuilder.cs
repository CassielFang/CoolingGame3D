using System.IO;
using CoolingGame.Runtime.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

namespace FocusTest.EditorTools
{
    /// <summary>
    /// 生成 Assets/Scenes/FocusLab.unity：只放相机、EventSystem、NotebookUI 预制体和测试宿主，
    /// 不加载 Main 场景，避免正式流程的开场封面、报纸、交谈视角干扰笔记本调试。
    /// </summary>
    public static class FocusLabBuilder
    {
        private const string ScenePath = "Assets/Scenes/FocusLab.unity";
        private const string PrefabPath = "Assets/Prefabs/UI/NotebookUI.prefab";

        [MenuItem("Focus/生成 NotebookLab 测试场景")]
        public static void Build()
        {
            if (!Application.isPlaying)
            {
                AssetDatabase.Refresh();
            }

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError("[FocusLab] 找不到 NotebookUI 预制体：" + PrefabPath);
                return;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraGo = new GameObject("Lab Camera");
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.075f, 0.07f, 1f);
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.transform.position = new Vector3(0f, 0f, -10f);

            var eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<InputSystemUIInputModule>();

            GameObject notebookUi = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            notebookUi.name = "NotebookUI";
            notebookUi.SetActive(true);

            var labGo = new GameObject("NotebookLab");
            FocusNotebookLab lab = labGo.AddComponent<FocusNotebookLab>();
            var so = new SerializedObject(lab);
            so.FindProperty("panel").objectReferenceValue = notebookUi.GetComponent<NotebookPanel>();
            so.FindProperty("seedAllClues").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();

            string directory = Path.GetDirectoryName(ScenePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();
            Debug.Log("[FocusLab] 已生成测试场景：" + ScenePath);
        }

        public static void Open()
        {
            if (Application.isPlaying)
            {
                return;
            }

            if (!File.Exists(ScenePath))
            {
                Build();
            }

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }
    }
}

#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 用独立的 EditorWindow 选择遮罩贴图。
    /// 原生对象选择器（Object Picker）的事件只会稳定地送到 EditorWindow 自己的 OnGUI，
    /// 送到 Play Mode 里运行中的 MonoBehaviour OnGUI 时经常收不到，所以这里单独开一个辅助窗口。
    /// 窗口内同时提供原生 Object Picker 和标准的 ObjectField 两种选法。
    /// </summary>
    public sealed class ProjectionMaskPickerWindow : EditorWindow
    {
        private static ProjectionMaskPickerWindow _instance;

        private string _targetLabel;
        private Texture2D _texture;
        private UnityEngine.Object _owner;
        private Action<Texture2D> _onPicked;
        private string _appliedNote = "还没有选择新的贴图。";
        private bool _openNativePickerOnFirstGui;
        private int _pickerControlId;

        public static void Open(string targetLabel, Texture2D current, UnityEngine.Object owner, Action<Texture2D> onPicked)
        {
            if (_instance != null)
            {
                _instance.Close();
            }

            ProjectionMaskPickerWindow window = CreateInstance<ProjectionMaskPickerWindow>();
            window._targetLabel = string.IsNullOrEmpty(targetLabel) ? "遮挡板" : targetLabel;
            window._texture = current;
            window._owner = owner;
            window._onPicked = onPicked;
            window._openNativePickerOnFirstGui = true;
            window.titleContent = new GUIContent("选择投影遮罩");
            window.minSize = new Vector2(420f, 250f);
            window.maxSize = new Vector2(680f, 460f);
            _instance = window;
            window.ShowUtility();
            window.Focus();
        }

        private void OnGUI()
        {
            if (_owner == null)
            {
                Close();
                return;
            }

            if (_openNativePickerOnFirstGui)
            {
                _openNativePickerOnFirstGui = false;
                OpenNativePicker();
            }

            HandleNativePickerEvent();

            EditorGUILayout.LabelField("目标遮挡板", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_targetLabel, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(6f);

            EditorGUILayout.HelpBox(
                "点击下面的按钮打开 Unity 的图片选择窗口。选中贴图后会立即应用到这个遮挡板，不需要再点确认。\n" +
                "也可以直接在下面的贴图框里指定或更换贴图。",
                MessageType.Info);

            if (GUILayout.Button("打开 Unity 图片选择窗口…", GUILayout.Height(30f)))
            {
                OpenNativePicker();
            }

            EditorGUI.BeginChangeCheck();
            Texture2D selected = (Texture2D)EditorGUILayout.ObjectField(
                "遮罩贴图", _texture, typeof(Texture2D), false, GUILayout.Height(22f));
            if (EditorGUI.EndChangeCheck() && selected != null)
            {
                ApplyPicked(selected);
            }

            EditorGUILayout.Space(8f);

            if (_texture != null)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.BeginVertical(GUILayout.Width(112f));
                GUILayout.Box(_texture, GUILayout.Width(104f), GUILayout.Height(104f));
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical();
                EditorGUILayout.LabelField(_texture.name, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(_texture.width + " × " + _texture.height, EditorStyles.miniLabel);
                EditorGUILayout.LabelField(_appliedNote, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
            }
            else
            {
                EditorGUILayout.LabelField("当前没有遮罩贴图。", EditorStyles.miniLabel);
            }

            GUILayout.FlexibleSpace();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("关闭", GUILayout.Height(26f)))
            {
                Close();
            }

            if (GUILayout.Button("重新打开 Unity 图片选择窗口…", GUILayout.Height(26f)))
            {
                OpenNativePicker();
            }

            EditorGUILayout.EndHorizontal();
        }

        private void OpenNativePicker()
        {
            _pickerControlId = GUIUtility.GetControlID(FocusType.Passive);
            EditorGUIUtility.ShowObjectPicker<Texture2D>(_texture, false, "t:Texture2D", _pickerControlId);
        }

        private void HandleNativePickerEvent()
        {
            Event currentEvent = Event.current;
            if (currentEvent == null || currentEvent.type != EventType.ExecuteCommand)
            {
                return;
            }

            if (currentEvent.commandName != "ObjectSelectorUpdated" &&
                currentEvent.commandName != "ObjectSelectorClosed")
            {
                return;
            }

            if (EditorGUIUtility.GetObjectPickerControlID() != _pickerControlId)
            {
                return;
            }

            Texture2D picked = EditorGUIUtility.GetObjectPickerObject() as Texture2D;
            if (picked != null)
            {
                ApplyPicked(picked);
            }

            if (currentEvent.commandName == "ObjectSelectorClosed")
            {
                _pickerControlId = 0;
            }

            currentEvent.Use();
            Repaint();
        }

        private void ApplyPicked(Texture2D picked)
        {
            if (picked == null)
            {
                return;
            }

            _texture = picked;
            _appliedNote = "已应用：" + picked.name + "。可以继续选择另一张贴图。";
            if (_onPicked != null)
            {
                _onPicked(picked);
            }

            Repaint();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }

            _onPicked = null;
            _owner = null;
        }
    }
}
#endif

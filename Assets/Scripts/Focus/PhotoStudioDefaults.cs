using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 「照片工坊」的原始设定：默认胶片背景与照片窗口（画幅范围）。
    ///
    /// 这个资产只被读取，不会被工具写回。画幅页里的「复原默认」会从这里取值覆盖当前 Profile；
    /// 想改变默认值，只能直接编辑这个资产（默认位于 Assets/Data/PhotoStudioDefaults.asset）。
    /// </summary>
    [CreateAssetMenu(menuName = "Focus/Photo Studio Defaults", fileName = "PhotoStudioDefaults")]
    public sealed class PhotoStudioDefaults : ScriptableObject
    {
        [Header("默认胶片 / 底板")]
        [Tooltip("默认的胶片框、纸卡、票据底图。输出图尺寸就等于这张贴图的尺寸。")]
        public Texture2D frame;

        [Tooltip("照片窗口（像素，左下原点）。宽或高填 0 表示自动检测底图中间的白色区域。")]
        public Rect windowRect = new Rect(0f, 0f, 0f, 0f);
    }
}

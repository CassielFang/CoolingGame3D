using System;
using System.Collections.Generic;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 地点场景投影（真实打光 + 场景外剪影板）的数据资产。
    ///
    /// 每个地点保存一盏独立的投影光、若干块竖直剪影板：板子悬在游戏镜头之外，
    /// 由投影光把遮罩形状投影到桌面与桌面物件上；KeyLight 只负责正常的桌面照明。
    /// </summary>
    [CreateAssetMenu(menuName = "FocusTest/Scene Projection Profile", fileName = "SceneProjectionProfile")]
    public sealed class SceneProjectionProfile : ScriptableObject
    {
        public const float DefaultBoardHeight = 1.15f;
        public const int CurrentLayoutVersion = 2;

        [HideInInspector]
        [Tooltip("旧版桌面贴图阴影配置的版本号为 0，编辑器会据此重建为剪影板配置")]
        public int LayoutVersion;

        /// <summary>投影光的光源类型：聚光灯、点光源、平行光。</summary>
        public enum ProjectionLightKind
        {
            [InspectorName("聚光灯")]
            Spot = 0,

            [InspectorName("点光源")]
            Point = 1,

            [InspectorName("平行光")]
            Directional = 2
        }

        [Serializable]
        public sealed class Layer
        {
            [Tooltip("调试用名字，会显示在运行时生成的剪影板节点上")]
            public string Label = "";

            [Tooltip("剪影遮罩或透明抠图")]
            public Texture2D Mask;

            [Tooltip("true = 用 Mask 的 alpha 作为挡光区域（透明发光抠图）；false = 用灰度")]
            public bool UseAlpha;

            [Tooltip("仅灰度遮罩：true = 白色挡光（窗框/百叶花纹），false = 黑色剪影挡光（物件）")]
            public bool WhiteIsOpaque = true;

            [Range(0.01f, 0.99f)]
            [Tooltip("灰度值 / alpha 高于此值的像素参与挡光")]
            public float Cutoff = 0.5f;

            [Tooltip("剪影板中心。x = 桌面横向，y = 离桌高度，z = 桌面纵向（屏幕上方为正），单位米")]
            public Vector3 BoardPosition = new Vector3(-1.6f, DefaultBoardHeight, 1.2f);

            [Tooltip("剪影板的宽、高（米）。板子保持竖直，底边必须离开桌面")]
            public Vector2 BoardSize = new Vector2(0.6f, 0.6f);

            [Range(-90f, 90f)]
            [Tooltip("绕竖轴旋转剪影板，用来调整遮罩相对光路的朝向；0 表示板面正对投影光")]
            public float YawOffsetDegrees;

            [Tooltip("摆位工作室里暂时隐藏此层。隐藏的层不参与投影，也不会被应用到游戏的投影导演渲染")]
            public bool Hidden;
        }

        [Serializable]
        public sealed class SceneConfig
        {
            [Tooltip("scenes.json 里的场景 ID")]
            public string SceneId = "";

            public string DisplayName = "";

            [Tooltip("该地点的投影资产目录（Project 视图可查看）。可留空，编辑器会按地点自动生成")]
            public string AssetFolder = "";

            [Header("投影光（独立光源，不改 KeyLight）")]
            [Tooltip("投影光类型：聚光灯（默认）/ 点光源 / 平行光。平行光只用光位→瞄准点的方向")]
            public ProjectionLightKind LightKind = ProjectionLightKind.Spot;

            [Tooltip("投影光在桌面世界坐标系中的位置（x 右、y 高、z 画面上方），建议在镜头左上角外")]
            public Vector3 LightPosition = new Vector3(-2.6f, 3f, 2.2f);

            [Tooltip("投影光瞄准的桌面点（世界坐标）。光线从这个点斜着照向桌面")]
            public Vector3 LightTarget = new Vector3(0f, 0f, 0.05f);

            [Tooltip("投影光颜色，按地点保存，用来体现不同地点的环境气氛")]
            public Color LightColor = new Color(1f, 0.93f, 0.82f, 1f);

            [Range(0f, 12f)]
            [Tooltip("投影光强度；投影光负责影子，正常照明仍由 KeyLight 完成")]
            public float LightIntensity = 10f;

            [Range(1f, 15f)]
            [Tooltip("投影光照射范围")]
            public float LightRange = 9f;

            [Range(5f, 179f)]
            [Tooltip("投影光聚光外角；越小阴影贴图越集中、边缘越清晰")]
            public float SpotAngle = 60f;

            [Range(1f, 179f)]
            [Tooltip("投影光聚光内角")]
            public float InnerSpotAngle = 36f;

            [Range(0f, 1f)]
            [Tooltip("投影阴影强度")]
            public float ShadowStrength = 0.9f;

            [Header("剪影板")]
            public List<Layer> Layers = new List<Layer>();
        }

        [Header("引用")]
        [Tooltip("SceneProjectionCutout.shader 创建的剪影板材质；运行时为每层复制一份再换遮罩")]
        public Material CutoutMaterial;

        [Header("地点")]
        public List<SceneConfig> Scenes = new List<SceneConfig>();

        public SceneConfig FindScene(string sceneId)
        {
            if (string.IsNullOrEmpty(sceneId))
            {
                return null;
            }

            for (int i = 0; i < Scenes.Count; i++)
            {
                SceneConfig scene = Scenes[i];
                if (scene != null && scene.SceneId == sceneId)
                {
                    return scene;
                }
            }

            return null;
        }
    }
}

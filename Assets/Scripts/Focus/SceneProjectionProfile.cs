using System;
using System.Collections.Generic;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 地点场景投影（桌面影子）的数据资产。
    ///
    /// 每层影子都定义成「希望打在桌面上的位置 / 尺寸 / 旋转 / 离桌高度」，
    /// 运行时再根据 KeyLight 的位置反推遮挡物应该放在哪里，因此不需要在场景里
    /// 手工摆隐藏 Quad。改一个地点的投影只需要改这个资产。
    /// </summary>
    [CreateAssetMenu(menuName = "FocusTest/Scene Projection Profile", fileName = "SceneProjectionProfile")]
    public sealed class SceneProjectionProfile : ScriptableObject
    {
        [Serializable]
        public sealed class Layer
        {
            [Tooltip("调试用名字，会显示在运行时生成的遮挡物节点上")]
            public string Label = "";

            [Tooltip("Gobo 遮罩或透明抠图")]
            public Texture2D Mask;

            [Tooltip("true = 用 Mask 的 alpha 作为挡光区域（透明发光抠图）；false = 用灰度")]
            public bool UseAlpha;

            [Tooltip("仅灰度遮罩：true = 白色挡光（窗框/百叶花纹），false = 黑色剪影挡光（物件）")]
            public bool WhiteIsOpaque = true;

            [Range(0.01f, 0.99f)]
            [Tooltip("灰度值 / alpha 高于此值的像素参与挡光")]
            public float Cutoff = 0.5f;

            [Tooltip("投影在桌面上的中心位置。x = 桌面横向，y = 桌面纵向（屏幕上方为正）")]
            public Vector2 TablePosition = Vector2.zero;

            [Tooltip("投影在桌面上的宽高（桌面世界单位）")]
            public Vector2 TableSize = new Vector2(0.6f, 0.6f);

            [Range(-180f, 180f)]
            public float RotationDegrees;

            [Range(0.05f, 1.4f)]
            [Tooltip("遮挡物离桌面的高度。越高影子越虚、遮挡物本身越小；太低会贴到卡牌")]
            public float Height = 0.56f;

            [Tooltip("摆位工作室里暂时隐藏此层。隐藏的层不参与投影，也不会被应用到游戏的投影导演渲染")]
            public bool Hidden;
        }

        [Serializable]
        public sealed class SceneConfig
        {
            [Tooltip("scenes.json 里的场景 ID")]
            public string SceneId = "";

            public string DisplayName = "";

            [Tooltip("左上角投影辅光颜色。辅光只负责让暗角里的影子清晰起来")]
            public Color CornerLightColor = new Color(1f, 1f, 1f, 1f);

            [Range(0f, 4f)]
            [Tooltip("左上角投影辅光强度；0 表示该地点不启用辅光")]
            public float CornerLightIntensity = 0.55f;

            public List<Layer> Layers = new List<Layer>();
        }

        [Header("引用")]
        [Tooltip("由 SceneProjectionCaster.shader 创建的材质；运行时为每层复制一份再换贴图")]
        public Material CasterMaterial;

        [Tooltip("接影面高度。桌面顶面约 0.012，卡牌静止高度也在此附近")]
        public float ReceiverHeight = 0.012f;

        [Header("左上角投影辅光")]
        [Tooltip("角落在偏暗的木纹上时，单靠主光遮挡的明暗差太小。开启后会在左上角加一盏窄聚光，专门照亮影子所在的小块桌面。")]
        public bool UseCornerLight = true;

        [Tooltip("辅光在桌面上的照射中心；范围保持在屏幕左上角")]
        public Vector2 CornerLightTablePosition = new Vector2(-1.08f, 0.52f);

        [Range(0.2f, 4f)]
        public float CornerLightHeight = 1.6f;

        [Range(1f, 6f)]
        public float CornerLightRange = 2.8f;

        [Range(20f, 120f)]
        [Tooltip("外锥角；边缘柔和衰减到画面中央之前")]
        public float CornerLightSpotAngle = 56f;

        [Range(0f, 120f)]
        [Tooltip("内锥角；高亮区域只覆盖左上角聚影区")]
        public float CornerLightInnerSpotAngle = 34f;

        [Range(0f, 1f)]
        public float CornerLightShadowStrength = 0.92f;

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

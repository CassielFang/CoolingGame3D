using System;
using System.Collections.Generic;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 地点场景投影（桌面影子）的数据资产。
    ///
    /// 每层影子都定义成「桌面上的位置 / 尺寸 / 旋转 / 离桌高度」。
    /// 运行时直接用遮罩在桌面上叠加一层乘法阴影，不再生成遮挡物，
    /// 也不再需要额外投影灯；主光的强度、锥角、距离和颜色会实时影响影子深浅。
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
            [Tooltip("原遮挡物的离桌高度。现在只参与计算影子边缘的虚化程度：越高边缘越软")]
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

            public List<Layer> Layers = new List<Layer>();
        }

        [Header("引用")]
        [Tooltip("SceneProjectionShadow.shader 创建的阴影叠加材质；运行时为每层复制一份再换遮罩")]
        public Material ShadowMaterial;

        [Tooltip("影子所在的桌面高度。桌面顶面为 0，卡牌静止时中心约 0.012，贴图放在桌面之上、卡牌之下")]
        public float ReceiverHeight = 0.012f;

        [Header("阴影外观（全局）")]
        [Range(0f, 1f)]
        [Tooltip("被主光照亮的区域里，影子最多压暗多少")]
        public float ShadowStrength = 0.82f;

        [Range(0f, 1f)]
        [Tooltip("投影边缘的半影宽度。0 = 硬边，越大越虚；较高的层会在此基础上再软一些")]
        public float ShadowSoftness = 0.3f;

        [Range(0f, 2f)]
        [Tooltip("影子跟着主光强弱变化的程度。0 = 恒定深影子，1 = 主光越弱影子越淡，2 = 更快吃满")]
        public float ShadowLightResponse = 1f;

        [Range(0.1f, 8f)]
        [Tooltip("主光强度 / 颜色达到这个参考值时，被照到的影子吃满深度。调小会让暗处的影子也明显")]
        public float KeyLightReferenceIntensity = 4f;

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

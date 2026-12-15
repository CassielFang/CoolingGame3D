using UnityEngine;

namespace CoolingGame.Runtime.Art
{
    /// <summary>
    /// 卡牌"怎么渲染"。卡是**按贴图 alpha 挤出的薄板**：形状就是图里那张纸/那个胶片框，
    /// 有厚度、有真实轮廓，灯光下能投出对应的影子。
    ///
    /// 正面用卡面图挤出，背面用胶片卡背挤出（两张图分开摆，翻面时各自朝上）。
    /// </summary>
    [CreateAssetMenu(menuName = "CoolingGame/卡牌外观", fileName = "CardVisualProfile")]
    public sealed class CardVisualProfile : ScriptableObject
    {
        [Header("卡片尺寸（世界单位）")]
        [Range(0.05f, 1f)] public float CardWidth = 0.26f;

        [Tooltip("高度兜底值。有卡背贴图时，实际高度会按卡背贴图的宽高比自动换算，避免拉伸变形")]
        [Range(0.05f, 1f)] public float CardHeight = 0.30f;

        [Tooltip("单面薄板的厚度（正反两张叠起来是两倍）")]
        [Range(0.001f, 0.02f)] public float Thickness = 0.003f;

        [Tooltip("碰撞体厚度，比视觉厚度大一点，薄片才不会和桌面互穿")]
        [Range(0.004f, 0.04f)] public float ColliderThickness = 0.01f;

        [Header("网格精度（越大边缘越圆，顶点也越多）")]
        [Range(8, 128)] public int GridWidth = 52;
        [Range(8, 128)] public int GridHeight = 58;

        [Tooltip("alpha 低于这个值的像素视为镂空")]
        [Range(0.05f, 0.95f)] public float AlphaCutoff = 0.5f;

        [Header("材质")]
        public Material FaceMaterial;
        public Material BackMaterial;

        [Tooltip("卡背贴图。留空则退回 FrameTexture，再退回 ArtCatalog 的默认卡背")]
        public Texture2D BackTexture;

        [Tooltip("没有卡面素材时生成占位卡面用的胶片边框（不再当卡背用）")]
        public Texture2D FrameTexture;

        [Header("物理")]
        public float Mass = 0.02f;
        public PhysicsMaterial SurfacePhysics;

        /// <summary>
        /// 卡牌在游戏里的实际宽高：宽度取 CardWidth，高度按卡背贴图的宽高比换算。
        /// 所有卡牌共用同一张卡背，所以整个牌堆/网格/高亮都用同一个尺寸。
        /// 卡背缺失时退回 CardWidth × CardHeight。
        /// </summary>
        public Vector2 ResolveCardSize(Texture2D backTexture)
        {
            float width = Mathf.Max(0.01f, CardWidth);
            if (backTexture == null || backTexture.width <= 0 || backTexture.height <= 0)
            {
                return new Vector2(width, Mathf.Max(0.01f, CardHeight));
            }

            return new Vector2(width, width * backTexture.height / backTexture.width);
        }

        /// <summary>
        /// 把贴图等比放进一个矩形框里，返回不超出框的最大尺寸（不拉伸、可能留空）。
        /// 贴图为空时直接返回整个框。
        /// </summary>
        public static Vector2 FitTextureSize(Texture2D texture, float boxWidth, float boxHeight)
        {
            boxWidth = Mathf.Max(0.0001f, boxWidth);
            boxHeight = Mathf.Max(0.0001f, boxHeight);
            if (texture == null || texture.width <= 0 || texture.height <= 0)
            {
                return new Vector2(boxWidth, boxHeight);
            }

            float textureAspect = texture.width / (float)texture.height;
            float boxAspect = boxWidth / boxHeight;
            if (textureAspect > boxAspect)
            {
                return new Vector2(boxWidth, boxWidth / textureAspect);
            }

            return new Vector2(boxHeight * textureAspect, boxHeight);
        }
    }
}

using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// 「照片工坊」的全部可调参数。放在 Assets/Data/PhotoStudioProfile.asset。
    ///
    /// 拍摄链路：道具贴图 → 按 alpha 挤出薄片 → 临时拍摄台（桌面 + 灯光 + 透视相机）
    /// → 渲染到 2x 超采样 RT → 合成进胶片框 → 黑白 + 颗粒 + 暗角。
    /// 这里的每个字段都直接对应链路中的一步，改完在「照片工坊」窗口点『拍摄预览』即可看到结果。
    /// </summary>
    [CreateAssetMenu(menuName = "Focus/Photo Studio Profile", fileName = "PhotoStudioProfile")]
    public sealed class PhotoStudioProfile : ScriptableObject
    {
        [Header("镜头")]
        [Tooltip("等效焦距（毫米，按全画幅 24mm 高换算）。越大透视越平。")]
        public float focalLength = 50f;

        [Tooltip("相机俯角。90 = 正上方垂直俯拍，越小越能看到道具侧面。")]
        [Range(0f, 90f)]
        public float elevation = 62f;

        [Tooltip("相机方位角。0 = 从桌子正前方看，正值向左偏。")]
        [Range(-180f, 180f)]
        public float azimuth = 22f;

        [Tooltip("相机滚转，模拟手持的轻微歪斜。")]
        [Range(-15f, 15f)]
        public float roll = -2f;

        [Tooltip("道具占整张照片窗口的比例（0.72 约等于留一圈边）。")]
        [Range(0.4f, 0.98f)]
        public float fill = 0.72f;

        [Header("道具")]
        [Tooltip("道具基准高度（米）。宽度按贴图纵横比自动算。")]
        public float propHeight = 0.26f;

        [Tooltip("道具整体缩放倍率。1 = 基准大小，大于 1 放大、小于 1 缩小；构图 fill 会跟着自动重新取景。")]
        [Range(0.2f, 4f)]
        public float propScale = 1f;

        [Tooltip("剪影挤出的厚度（米）。0.003 约等于一张硬卡。")]
        [Range(0.0005f, 0.02f)]
        public float propThickness = 0.003f;

        [Tooltip("挤出网格横向采样数。0 = 跟随贴图宽度（推荐）；手动填最小值 16。")]
        [Range(0, 512)]
        public int gridWidth = 0;

        [Tooltip("挤出网格纵向采样数。0 = 跟随贴图高度（推荐）。")]
        [Range(0, 512)]
        public int gridHeight = 0;

        [Tooltip("alpha 转实心的阈值。0.5 适合有抗锯齿边缘的贴图；调低会让贴图外侧的半透明灰边也被算进轮廓，边缘容易毛糙。")]
        [Range(0.2f, 0.8f)]
        public float alphaCutoff = 0.5f;

        [Tooltip("道具转角（度）：绕桌面竖直轴转动，只改变道具在桌面上的朝向，永远不会扎进桌面。")]
        [Range(-180f, 180f)]
        public float propYaw = 0f;

        [Tooltip("道具在桌面上的偏移（米）：X 左右、Y 前后，始终贴着桌面。")]
        public Vector2 propOffset = Vector2.zero;

        [Header("拍摄台")]
        [Tooltip("拍摄台绕 Y 轴旋转（度）。台面和道具一起转，机位与灯光不动，因此影子方向会跟着变。")]
        [Range(-180f, 180f)]
        public float stageRotation = 0f;

        [Tooltip("机位整体偏移（米）：相机、灯光、道具一起平移，台面不动。取景和打光不变，只把背景换成桌面上另一块区域。X 左右、Y 前后。")]
        public Vector2 framingOffset = Vector2.zero;

        [Tooltip("台面材质。默认用场景同一张木桌 M_Desk。")]
        public Material groundMaterial;

        [Tooltip("台面平面边长（米）。要盖满画面，1.6 足够。")]
        public float groundSize = 1.6f;

        [Tooltip("相机清屏色（画面外不会被看到，出问题时可据此判断渲染失败）。")]
        public Color clearColor = new Color(0.015f, 0.015f, 0.018f);

        [Tooltip("环境光。太亮会把阴影洗掉，0.04 左右即可。")]
        public Color ambientColor = new Color(0.04f, 0.04f, 0.045f);

        [Header("灯光")]
        public Color keyColor = new Color(1f, 0.96f, 0.9f);

        [Tooltip("主光强度（URP 物理单位，距离越远越暗）。")]
        public float keyIntensity = 1.8f;

        [Tooltip("主光相对道具中心的偏移（米），决定影子方向。")]
        public Vector3 keyOffset = new Vector3(-0.45f, 0.55f, -0.2f);

        [Range(20f, 170f)]
        public float keySpotAngle = 100f;

        [Tooltip("补光强度，避免暗部死黑。")]
        public float fillIntensity = 0.3f;

        public Vector3 fillOffset = new Vector3(0.55f, 0.3f, 0.5f);

        [Header("胶片")]
        [Tooltip("胶片框贴图（640x720，中间一块白色曝光窗）。默认 胶片卡背.png。")]
        public Texture2D filmFrame;

        [Tooltip("照片窗口矩形（像素，左下原点）。宽或高为 0 时自动检测中间的白色区域。")]
        public Rect windowRect = new Rect(0f, 0f, 0f, 0f);

        [Tooltip("输出目录，放在 Assets/Art 下。")]
        public string outputFolder = "Assets/Art/Test/Photos";

        [Header("成像")]
        [Range(0.2f, 3f)]
        public float exposure = 1f;

        [Range(0.5f, 2f)]
        public float contrast = 1.15f;

        [Range(0f, 0.4f)]
        public float grain = 0.08f;

        [Range(0f, 1f)]
        public float vignette = 0.4f;

        [Tooltip("黑白档案风格。关掉则保留道具本身的颜色。")]
        public bool blackAndWhite = true;

        [Tooltip("黑位抬升，让暗部像旧照片一样发灰。")]
        [Range(0f, 0.4f)]
        public float blackLift = 0.015f;

        private void OnValidate()
        {
            // 老版本资产没有 propScale 字段，反序列化会得到 0；这里拉回 1，避免道具被缩没。
            if (propScale <= 0f)
            {
                propScale = 1f;
            }
        }
    }
}

using UnityEngine;

/// <summary>
/// 桌面场景的统一配置。挂在场景根节点的一个空物体上，
/// 所有可调参数都在 Inspector 里，改完立刻生效（编辑模式也能看到）。
///
/// 设计取舍：不用独立的设置资产、也不用编辑器窗口。
/// 一个组件放在场景里，打开场景就能看到所有旋钮，
/// 和 Unity 的常规工作流一致。
/// </summary>
[DisallowMultipleComponent]
public class TableConfig : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private Light keyLight;
    [SerializeField] private Camera sceneCamera;

    [Header("主光")]
    [SerializeField] private Color lightColor = new Color(1f, 0.84f, 0.62f, 1f);
    [SerializeField, Range(0f, 12f)] private float lightIntensity = 3f;
    [SerializeField, Range(0.5f, 12f)] private float lightRange = 4f;
    [SerializeField, Range(0f, 1f)] private float shadowStrength = 1f;
    [SerializeField, Range(0f, 179f)] private float spotAngle = 85f;
    [SerializeField, Range(0f, 179f)] private float innerSpotAngle = 40f;

    [Header("闪烁")]
    [SerializeField] private bool flickerEnabled = true;
    [SerializeField, Range(0f, 3f)] private float flickerAmount = 0.3f;
    [SerializeField, Range(0.1f, 10f)] private float flickerSpeed = 2.5f;
    [SerializeField, Range(0f, 1f)] private float jitterAmount = 0.08f;

    [Header("环境")]
    [SerializeField] private Color ambientColor = new Color(0.38f, 0.35f, 0.32f, 1f);
    [SerializeField] private Color cameraBackground = new Color(0.03f, 0.03f, 0.03f, 1f);

    [Header("卡牌手感")]
    [SerializeField, Range(0.01f, 0.3f)] private float hoverHeight = 0.06f;
    [SerializeField, Range(1f, 60f)] private float followSpeed = 20f;
    [SerializeField, Range(0.005f, 0.05f)] private float liftClearance = 0.006f;
    [SerializeField, Range(0.05f, 1f)] private float flipDuration = 0.22f;

    /// <summary>Inspector 里改任何值都会调用，编辑模式下也能立刻看到效果。</summary>
    private void OnValidate()
    {
        Apply();
    }

    private void Awake()
    {
        Apply();
    }

    /// <summary>把当前配置推给场景里的灯、环境和所有卡牌。</summary>
    public void Apply()
    {
        ResolveRefs();
        ApplyLighting();
        ApplyEnvironment();
        ApplyCards();
    }

    private void ResolveRefs()
    {
        if (keyLight == null)
        {
            GameObject go = GameObject.Find("KeyLight");
            if (go != null)
            {
                keyLight = go.GetComponent<Light>();
            }
        }

        if (sceneCamera == null)
        {
            sceneCamera = Camera.main;
        }
    }

    private void ApplyLighting()
    {
        if (keyLight == null)
        {
            return;
        }

        keyLight.color = lightColor;
        keyLight.range = lightRange;
        keyLight.shadowStrength = shadowStrength;

        if (keyLight.type == LightType.Spot)
        {
            keyLight.spotAngle = spotAngle;
            keyLight.innerSpotAngle = innerSpotAngle;
        }

        // "主光 → 强度"就是基准亮度：闪烁开的时候 LampFlicker 在这个值上波动，
        // 关掉的时候直接用它。之前把两者拆成两个参数，
        // 导致闪烁开着时调"主光强度"完全没反应。
        keyLight.intensity = lightIntensity;

        var flicker = keyLight.GetComponent<LampFlicker>();
        if (flicker != null)
        {
            flicker.Configure(
                flickerEnabled, lightIntensity, flickerAmount, flickerSpeed, jitterAmount);
        }
    }

    private void ApplyEnvironment()
    {
        RenderSettings.ambientLight = ambientColor;

        if (sceneCamera != null)
        {
            sceneCamera.backgroundColor = cameraBackground;
        }
    }

    private void ApplyCards()
    {
        foreach (CardInteract card in FindObjectsByType<CardInteract>(FindObjectsInactive.Include))
        {
            card.ApplyConfig(hoverHeight, followSpeed, liftClearance, flipDuration);
        }
    }
}

using UnityEngine;

/// <summary>
/// 台灯闪烁：用 Perlin 噪声轻微调制亮度，模仿煤气灯/老式钨丝灯的呼吸感。
///
/// 挂在任意带 <see cref="Light"/> 的物体上即可。Inspector 里可以调：
///   - Base Intensity：平均亮度（会覆盖 Light 上的 Intensity）
///   - Flicker Amount：波动幅度，0 就是完全稳定
///   - Flicker Speed：闪烁快慢
///
/// 用 Perlin 噪声而不是 Random，是为了让波动**连续**——随机跳变会像坏掉的灯，
/// 噪声才有"火苗被风轻轻吹动"的感觉。
/// </summary>
[RequireComponent(typeof(Light))]
public class LampFlicker : MonoBehaviour
{
    [Tooltip("平均亮度。Light.intensity 会被这个值接管。")]
    [SerializeField] private float baseIntensity = 4.2f;

    [Tooltip("波动幅度（亮度单位）。0 = 完全不闪。")]
    [SerializeField] private float flickerAmount = 0.3f;

    [Tooltip("闪烁速度。值越大越快。")]
    [SerializeField] private float flickerSpeed = 2.5f;

    [Tooltip("额外叠一层高频抖动，模拟火苗细碎的颤栗。")]
    [SerializeField] private float jitterAmount = 0.08f;

    [Tooltip("总开关。关掉时灯保持 Base Intensity 不闪。")]
    [SerializeField] private bool flickerEnabled = true;

    private Light _light;
    private float _seed;

    /// <summary>
    /// 由场景里的 <see cref="TableConfig"/> 调用，一次性配置所有闪烁参数。
    /// </summary>
    public void Configure(
        bool enabled,
        float baseIntensityValue,
        float amount,
        float speed,
        float jitter)
    {
        flickerEnabled = enabled;
        baseIntensity = baseIntensityValue;
        flickerAmount = amount;
        flickerSpeed = speed;
        jitterAmount = jitter;

        if (_light != null && !flickerEnabled)
        {
            _light.intensity = baseIntensity;
        }
    }

    private void Awake()
    {
        _light = GetComponent<Light>();
        // 每盏灯用不同的相位，几盏灯才不会同步闪
        _seed = Random.value * 100f;
    }

    private void OnEnable()
    {
        if (_light != null)
        {
            _light.intensity = baseIntensity;
        }
    }

    private void Update()
    {
        if (!flickerEnabled)
        {
            return;
        }

        float t = Time.time * flickerSpeed;

        // 主波动：慢速噪声，形成明暗呼吸
        float slow = Mathf.PerlinNoise(_seed, t) - 0.5f;

        // 细碎抖动：更快的噪声，幅度小
        float fast = Mathf.PerlinNoise(_seed + 37f, t * 4.5f) - 0.5f;

        float offset = slow * 2f * flickerAmount + fast * 2f * jitterAmount;
        _light.intensity = baseIntensity + offset;
    }

    /// <summary>供外部（比如停电事件）临时改写平均亮度。</summary>
    public void SetBaseIntensity(float value)
    {
        baseIntensity = value;
    }
}

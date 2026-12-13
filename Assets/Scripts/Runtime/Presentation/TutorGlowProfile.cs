using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 教学光晕的可复用预设。编辑器的 TableConfig 按钮会把当前参数写进
    /// Assets/Data/TutorGlowProfile.asset；TableConfig 在 Awake 时自动加载。
    /// </summary>
    [CreateAssetMenu(menuName = "CoolingGame/教学光晕预设", fileName = "TutorGlowProfile")]
    public sealed class TutorGlowProfile : ScriptableObject
    {
        [SerializeField] private TutorGlowSettings settings = TutorGlowSettings.Default;

        public TutorGlowSettings Settings
        {
            get => settings;
            set => settings = value.Clamped();
        }
    }
}

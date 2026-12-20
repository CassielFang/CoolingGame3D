using System;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 场景投影切换动画的接口。运行时程序集不能直接引用编辑器/焦点测试程序集（FocusTest），
    /// 由场景里的 SceneProjectionDirector 实现，TableInteraction 通过接口驱动切场景动画。
    /// </summary>
    public interface ISceneProjectionTransition
    {
        bool IsTransitioning { get; }

        /// <summary>
        /// 播放切场景投影动画：旧投影光移到远处 → 移去旧投影 → onMidpoint → 新地点遮罩 →
        /// 新投影光从远处回到光位 → onCompleted。动画结束时保证调用 onCompleted。
        /// </summary>
        void PlaySceneTransition(string toSceneId, Action onMidpoint, Action onCompleted);
    }
}

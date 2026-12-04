using System;

namespace CoolingGame.Core
{
    /// <summary>卡牌当前在哪儿。3D 桌面只有 Board；Hand 留给发牌区/手牌。</summary>
    public enum CardZone
    {
        Hand,
        Board,

        /// <summary>已被配方消耗（第一章是 I00/I01/I02 这些"文件夹"）。</summary>
        Consumed,
    }

    /// <summary>一张卡在本局里的状态。定义（CardData）只读，这里全是可变状态。</summary>
    public sealed class CardState
    {
        public CardState(CardData definition, CardZone zone, bool isFaceUp)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            Zone = zone;
            IsFaceUp = isFaceUp;
        }

        public CardData Definition { get; }

        public string Id => Definition.Id;

        public CardZone Zone { get; internal set; }

        /// <summary>正面朝上 = 玩家已经翻开过。</summary>
        public bool IsFaceUp { get; internal set; }

        /// <summary>「新卡」标记：刚到手、还没翻开的才亮。</summary>
        public bool IsNew { get; internal set; }

        /// <summary>
        /// 临时收起：切到别的地点时，非跨场景卡会暂时离开桌面，
        /// 回到警局再放回来。和「被配方消耗」不是一回事。
        /// </summary>
        public bool IsParked { get; internal set; }

        /// <summary>这张卡是在哪个场景拿到的。现场人物卡就属于那个现场。</summary>
        public string AcquiredSceneId { get; internal set; }

        /// <summary>能被拖 / 能被点 / 能当附加卡：正面朝上且未被消耗。</summary>
        public bool IsUsable => IsFaceUp && Zone != CardZone.Consumed;

        public override string ToString()
        {
            return Id + "(" + Zone + (IsFaceUp ? ",up" : ",down") + ")";
        }
    }
}

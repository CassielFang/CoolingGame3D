using System;
using System.Collections.Generic;
using CoolingGame.Core;
using UnityEngine;

namespace CoolingGame.Runtime.Art
{
    /// <summary>
    /// 美术目录：把数据里的 ID / ArtKey 映射到实际贴图。
    ///
    /// 为什么要有它：cards.json 的 ArtKey 目前是空的，图也存在 GameArt 里没进 Unity。
    /// 与其在代码里写 `if (card.Id == "I00") ...`，不如让人在 Inspector 里拖图。
    /// 菜单「Tools/美术/按卡名自动填充目录」可以先生成一版，再手工改。
    /// </summary>
    [CreateAssetMenu(menuName = "CoolingGame/美术目录", fileName = "ArtCatalog")]
    public sealed class ArtCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class CardArt
        {
            [Tooltip("cards.json 里的 Id，例如 I00 / P06 / S04")]
            public string CardId;

            [Tooltip("卡面贴图。留空 = 用分类兜底形状")]
            public Texture2D Face;

            [Tooltip("这张卡专属的卡背。留空 = 用默认卡背")]
            public Texture2D Back;
        }

        [Serializable]
        public sealed class LocationFaceArt
        {
            [Tooltip("地点卡的 Id，例如 S00 / S02")]
            public string CardId;

            [Tooltip("玩家当前所在的场景 Id；在这个场景里查看这张地点卡时使用下面的正面")]
            public string FromSceneId;

            [Tooltip("该场景下的卡面贴图")]
            public Texture2D Face;
        }

        [Serializable]
        public sealed class KeyedArt
        {
            [Tooltip("dialogues.json 里的 ArtKey，例如 char/mp01_default")]
            public string Key;

            public Texture2D Texture;
        }

        [Header("兜底")]
        [Tooltip("所有卡的默认卡背；某类型没单独设置卡背时也用它")]
        public Texture2D DefaultCardBack;

        [Header("分类卡背（留空 = 用默认卡背）")]
        [Tooltip("物品卡的背面")]
        public Texture2D ItemCardBack;

        [Tooltip("地点卡的背面")]
        public Texture2D LocationCardBack;

        [Tooltip("人物卡的背面")]
        public Texture2D PersonCardBack;

        [Tooltip("没有卡面图时用的统一形状（按 alpha 挤出）")]
        public Texture2D FallbackCardShape;

        public Texture2D FallbackLocationShape;
        public Texture2D FallbackItemShape;
        public Texture2D FallbackPersonShape;

        [Header("卡面")]
        public List<CardArt> Cards = new List<CardArt>();

        [Header("地点卡按当前场景覆盖的正面")]
        public List<LocationFaceArt> LocationFaces = new List<LocationFaceArt>();

        [Header("立绘 / 插图（dialogues.json 的 ArtKey）")]
        public List<KeyedArt> Portraits = new List<KeyedArt>();

        [Header("桌面背景 / 报纸插图")]
        public List<KeyedArt> Backgrounds = new List<KeyedArt>();

        [Header("视觉小说对话框底图（case.json 的 BackgroundArtKey）")]
        public List<KeyedArt> DialogueBoxes = new List<KeyedArt>();

        [Header("UI 素材")]
        [Tooltip("底部操作面板的底图")]
        public Sprite ActionPanelSprite;

        [Tooltip("附加卡槽的底图")]
        public Sprite CardSlotSprite;

        [Tooltip("剧情对话框")]
        public Sprite DialogueBoxSprite;

        [Tooltip("笔记本（左右两页）")]
        public Sprite NotebookSprite;

        [Tooltip("报纸背景")]
        public Sprite NewspaperSprite;

        [Header("结局滚动字幕装饰素材")]
        [Tooltip("顺序：0 胶片卡背、1 车票、2 裁布刀、3 信、4 文件夹")]
        public Texture2D[] CreditsDecorTextures;

        public CardArt FindCard(string cardId)
        {
            if (string.IsNullOrEmpty(cardId))
            {
                return null;
            }

            for (int i = 0; i < Cards.Count; i++)
            {
                if (Cards[i] != null && Cards[i].CardId == cardId)
                {
                    return Cards[i];
                }
            }

            return null;
        }

        /// <summary>卡面贴图；没有就返回 null（调用方再走分类兜底）。</summary>
        public Texture2D FaceOf(string cardId)
        {
            CardArt art = FindCard(cardId);
            return art != null ? art.Face : null;
        }

        /// <summary>
        /// 按当前场景取卡面：地点卡可以先按 (卡Id, 当前场景Id) 找专属正面（例如同一张
        /// 警察局返程牌，从沙龙出发和从俱乐部出发显示不同车票），找不到再回退普通卡面。
        /// </summary>
        public Texture2D FaceOf(string cardId, string currentSceneId)
        {
            if (!string.IsNullOrEmpty(cardId) && !string.IsNullOrEmpty(currentSceneId))
            {
                for (int i = 0; i < LocationFaces.Count; i++)
                {
                    LocationFaceArt entry = LocationFaces[i];
                    if (entry != null && entry.CardId == cardId
                        && entry.FromSceneId == currentSceneId && entry.Face != null)
                    {
                        return entry.Face;
                    }
                }
            }

            return FaceOf(cardId);
        }

        public Texture2D BackOf(string cardId)
        {
            CardArt art = FindCard(cardId);
            return art != null && art.Back != null ? art.Back : DefaultCardBack;
        }

        /// <summary>按卡牌类型取单独设置的卡背；没设置返回 null（调用方回退默认卡背）。</summary>
        public Texture2D CategoryBackOf(CardCategory category)
        {
            switch (category)
            {
                case CardCategory.Item:
                    return ItemCardBack;
                case CardCategory.Location:
                    return LocationCardBack;
                case CardCategory.Person:
                    return PersonCardBack;
                default:
                    return null;
            }
        }

        public Texture2D PortraitOf(string artKey)
        {
            Texture2D portrait = FindKeyed(Portraits, artKey);
            if (portrait != null) return portrait;

            // 对白使用人物编号，现有立绘按剪影编号登记。优先保留以后单独配置的立绘。
            switch (artKey)
            {
                case "char/p08_default": // 监牢中的塞德里克
                    return PortraitOf("char/p01_default");
                case "char/p01_default":
                    return FindKeyed(Portraits, "char/sp01_default");
                case "char/p02_default":
                    return FindKeyed(Portraits, "char/sp02_default");
                default:
                    return null;
            }
        }

        public Texture2D BackgroundOf(string artKey)
        {
            return FindKeyed(Backgrounds, artKey);
        }

        public Texture2D DialogueBoxOf(string artKey)
        {
            return FindKeyed(DialogueBoxes, artKey);
        }

        private static Texture2D FindKeyed(List<KeyedArt> list, string key)
        {
            if (string.IsNullOrEmpty(key) || list == null)
            {
                return null;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].Key == key && list[i].Texture != null)
                {
                    return list[i].Texture;
                }
            }

            return null;
        }
    }
}

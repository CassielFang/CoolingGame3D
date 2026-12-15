using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Data;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 把数据里的卡"摆"到桌上。只管生成与布局，不管规则。
    ///
    /// 布局参数全部在 Inspector 里：散落区域、列数、抖动、旋转上限、种子。
    /// 改完点 Inspector 上的「铺开本章全部卡」就能看效果（Editor 工具在同一文件下方）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CardSpawner : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private ArtCatalog artCatalog;
        [SerializeField] private CardVisualProfile visualProfile;

        [Tooltip("生成的卡挂在这个节点下。留空 = 挂在自身下")]
        [SerializeField] private Transform cardRoot;

        [Header("散落区域（XZ 平面，相对本物体）")]
        [Tooltip("整片卡阵的中心")]
        [SerializeField] private Vector2 areaCenter = Vector2.zero;

        [Tooltip("每行几张。行数按总数自动算")]
        [SerializeField, Min(1)] private int columns = 6;

        [Tooltip("格子比最大的卡再大多少（1.0 = 紧贴）")]
        [SerializeField, Range(1f, 3f)] private float cellSpacing = 1.12f;

        [Tooltip("位置随机偏移 (米)")]
        [SerializeField, Min(0f)] private float positionJitter = 0.012f;

        [Tooltip("角度随机范围 (±度)")]
        [SerializeField, Range(0f, 45f)] private float maxRotation = 7f;

        [Header("摆放")]
        [Tooltip("卡牌中心的 Y。桌面顶面在 0 时用 0.01 左右")]
        [SerializeField] private float restHeight = 0.01f;

        [Tooltip("同帧生成的卡之间留的竖直间隙，防止共面 z-fighting")]
        [SerializeField] private float stackGap = 0.0004f;

        [SerializeField] private int seed = 20251129;

        [Header("运行时")]
        [Tooltip("进 Play 就按 case.json 的 StartingCardIds 发开局手牌")]
        [SerializeField] private bool spawnOnStart = true;

        [Tooltip("新卡是否正面朝上。开局手牌正面朝上，后续产出的卡应该背面朝上")]
        [SerializeField] private bool spawnFaceUp = true;

        private readonly List<CardView> _spawned = new List<CardView>();

        /// <summary>统一缩放从场景里的 TableConfig 取；没挂就按 1 倍处理。</summary>
        private TableConfig _tableConfig;

        public IReadOnlyList<CardView> Spawned => _spawned;

        public ArtCatalog ArtCatalog => artCatalog;

        public CardVisualProfile VisualProfile => visualProfile;

        public Transform CardRoot => cardRoot != null ? cardRoot : transform;

        private void Start()
        {
            if (spawnOnStart && Application.isPlaying)
            {
                SpawnStartingCards();
            }
        }

        /// <summary>按给定顺序铺开一组卡，返回生成结果。</summary>
        public List<CardView> SpawnCards(IReadOnlyList<CardData> cards)
        {
            var result = new List<CardView>();
            if (cards == null || cards.Count == 0)
            {
                return result;
            }

            var random = new System.Random(seed);
            int count = cards.Count;

            // 所有卡共用同一个胶片框，格子就按框的真实渲染尺寸算（高度随卡背贴图比例）
            Vector2 cardSize = CardFactory.ResolveCardSize(artCatalog, visualProfile);
            float cellWidth = Mathf.Max(0.01f, cardSize.x * cellSpacing);
            float cellHeight = Mathf.Max(0.01f, cardSize.y * cellSpacing);

            // 统一缩放只在 TableConfig 上调，这里取现成的值
            float cardScale = ResolveCardScale();

            for (int i = 0; i < count; i++)
            {
                CardData card = cards[i];
                if (card == null)
                {
                    continue;
                }

                Vector3 position = SlotPosition(i, count, cellWidth, cellHeight, random);
                Quaternion rotation = Quaternion.Euler(
                    0f,
                    (float)(random.NextDouble() * 2.0 - 1.0) * maxRotation,
                    0f);

                CardView view = CardFactory.Create(
                    card, artCatalog, visualProfile, CardRoot, position, rotation, spawnFaceUp);

                view.transform.localScale = Vector3.one * cardScale;

                _spawned.Add(view);
                result.Add(view);
            }

            return result;
        }

        /// <summary>开局手牌（case.json 的 StartingCardIds）。</summary>
        public List<CardView> SpawnStartingCards()
        {
            CaseBundle bundle = CaseContent.Load();
            var cards = new List<CardData>();

            foreach (string id in bundle.Case.StartingCardIds)
            {
                CardData card = bundle.FindCard(id);
                if (card != null)
                {
                    cards.Add(card);
                }
            }

            return SpawnCards(cards);
        }

        /// <summary>
        /// 统一缩放在 TableConfig 上调（场景里的 Config 物体）。
        /// 场景没挂 TableConfig 就当 1 倍，不影响原来的默认表现。
        /// </summary>
        private float ResolveCardScale()
        {
            if (_tableConfig == null)
            {
                _tableConfig = FindAnyObjectByType<TableConfig>(FindObjectsInactive.Include);
            }

            return _tableConfig != null ? _tableConfig.CardScale : 1f;
        }

        /// <summary>
        /// 本章全部卡（调试 / 美术验收用）。有卡面图的排前面，
        /// 用兜底形状的排后面，方便一眼看出还缺哪些图。
        /// </summary>
        public List<CardView> SpawnAllCards()
        {
            CaseBundle bundle = CaseContent.Load();
            var withArt = new List<CardData>();
            var withoutArt = new List<CardData>();

            foreach (CardData card in bundle.Cards)
            {
                if (artCatalog != null && artCatalog.FaceOf(card.Id) != null)
                {
                    withArt.Add(card);
                }
                else
                {
                    withoutArt.Add(card);
                }
            }

            withArt.AddRange(withoutArt);
            return SpawnCards(withArt);
        }

        /// <summary>删掉本组件生成过的卡（不会碰手工摆的）。</summary>
        public void ClearSpawned()
        {
            foreach (CardView view in _spawned)
            {
                if (view == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    Destroy(view.gameObject);
                }
                else
                {
                    DestroyImmediate(view.gameObject);
                }
            }

            _spawned.Clear();
        }

        private Vector3 SlotPosition(int index, int count, float cellWidth, float cellHeight, System.Random random)
        {
            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)columns));
            int row = index / columns;
            int column = index % columns;
            int inRow = Mathf.Min(columns, count - row * columns);

            float x = areaCenter.x + (column - (inRow - 1) * 0.5f) * cellWidth;
            float z = areaCenter.y + ((rows - 1) * 0.5f - row) * cellHeight;

            float jx = (float)(random.NextDouble() * 2.0 - 1.0) * positionJitter;
            float jz = (float)(random.NextDouble() * 2.0 - 1.0) * positionJitter;

            return new Vector3(x + jx, restHeight + index * stackGap, z + jz);
        }
    }
}

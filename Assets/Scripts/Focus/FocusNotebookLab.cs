using CoolingGame.Core;
using CoolingGame.Runtime.Data;
using CoolingGame.Runtime.UI;
using UnityEngine;

namespace FocusTest
{
    /// <summary>
    /// FocusLab 测试场景专用：构造一局带全部线索与问题页的会话并打开笔记本，
    /// 用来检查左页晾晒布局、横向拖动和右页填空，不依赖正式游戏流程。
    /// </summary>
    public sealed class FocusNotebookLab : MonoBehaviour
    {
        [SerializeField] private NotebookPanel panel;
        [SerializeField] private bool seedAllClues = true;

        private void Start()
        {
            if (panel == null) panel = FindAnyObjectByType<NotebookPanel>(FindObjectsInactive.Include);
            if (panel == null)
            {
                Debug.LogError("[FocusLab] 场景里没有 NotebookPanel。");
                return;
            }

            CaseContent.ClearCache();
            CaseBundle bundle = CaseContent.Load();
            var session = new CaseSession(bundle);
            session.Start();
            foreach (QuestionPageData page in bundle.QuestionPages)
            {
                session.QuestionBook.Add(page);
            }

            if (seedAllClues)
            {
                foreach (ClueData clue in bundle.Clues)
                {
                    if (session.Notebook.Contains(clue.Id)) continue;

                    string cardId = null;
                    foreach (RecipeData recipe in bundle.RecipesProducingClue(clue.Id))
                    {
                        cardId = recipe.PrimaryCardId;
                        if (string.IsNullOrEmpty(cardId) && recipe.RequiredContextCardIds.Count > 0)
                        {
                            cardId = recipe.RequiredContextCardIds[0];
                        }
                        if (!string.IsNullOrEmpty(cardId)) break;
                    }

                    if (string.IsNullOrEmpty(cardId))
                    {
                        foreach (CardData card in bundle.Cards)
                        {
                            if (card.ClueId == clue.Id)
                            {
                                cardId = card.Id;
                                break;
                            }
                        }
                    }

                    string cardName = string.IsNullOrEmpty(cardId)
                        ? "其他线索"
                        : bundle.DisplayNameOf(cardId);
                    session.Notebook.AddClue(clue, cardId ?? "", cardName);
                }
            }

            panel.gameObject.SetActive(true);
            panel.Bind(session);
            panel.Open();

            Debug.Log("[FocusLab] clues=" + session.Notebook.Count
                + " pages=" + session.QuestionBook.Count
                + " open=" + panel.IsOpen);
        }
    }
}

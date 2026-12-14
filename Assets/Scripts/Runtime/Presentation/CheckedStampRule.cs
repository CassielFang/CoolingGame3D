using System.Collections.Generic;
using CoolingGame.Core;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// [CHECKED] 印章的判定：这张卡在「当前阶段」里作为主卡牌的配方，是不是全都真的做过一次。
    ///
    /// 只做判定、不碰物体：卡牌刚出现时、对应的视觉小说播完之后由
    /// <see cref="TableInteraction"/> 调一次，结果交给 <see cref="CardView.SetChecked"/>。
    /// </summary>
    public static class CheckedStampRule
    {
        /// <summary>
        /// 至少有一条「主卡是 cardId、RequiredCaseStage 等于 caseStage」的配方，并且这些配方
        /// 全部 HasBeenUsed。
        ///
        /// 不特判 <see cref="CaseStage.None"/>：它也是枚举里的一个正常取值（结案后没有阶段），
        /// 照常参与比较；没有配方命中时返回 false，免得"一条都没匹配到"被当成"全都查完了"。
        /// </summary>
        public static bool IsFullyChecked(
            IReadOnlyList<RecipeData> recipes, string cardId, CaseStage caseStage)
        {
            if (recipes == null || string.IsNullOrEmpty(cardId))
            {
                return false;
            }

            bool any = false;
            for (int i = 0; i < recipes.Count; i++)
            {
                RecipeData recipe = recipes[i];
                if (recipe == null
                    || recipe.PrimaryCardId != cardId
                    || recipe.RequiredCaseStage != caseStage)
                {
                    continue;
                }

                any = true;
                if (!recipe.HasBeenUsed)
                {
                    return false;
                }
            }

            return any;
        }
    }
}

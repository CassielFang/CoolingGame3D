using CoolingGame.Core;
using UnityEngine;

namespace CoolingGame.Runtime.Data
{
    /// <summary>
    /// 从 Resources 读取案件 JSON。运行时（含打包后）走这条路；
    /// Editor / 测试可以直接用 <see cref="CaseJsonLoader.LoadFromDirectory"/>。
    ///
    /// 目录约定位：Assets/Resources/Cases/&lt;案件&gt;/
    /// </summary>
    public static class CaseContent
    {
        public const string Chapter1Folder = "Cases/Chapter1";

        private static CaseBundle _cached;
        private static string _cachedFolder;

        /// <summary>读取并缓存。传不同 folder 会换缓存。</summary>
        public static CaseBundle Load(string folder = Chapter1Folder)
        {
            if (_cached != null && _cachedFolder == folder)
            {
                return _cached;
            }

            string Read(string name)
            {
                string path = folder + "/" + name;
                var asset = Resources.Load<TextAsset>(path);
                if (asset == null)
                {
                    throw new System.IO.FileNotFoundException(
                        "Resources 里找不到案件文件：" + path + ".json");
                }

                return asset.text;
            }

            CaseBundle bundle = CaseJsonLoader.LoadFromText(
                Read("case"), Read("cards"), Read("clues"), Read("scenes"), Read("detectives"),
                Read("dialogues"), Read("newspapers"), Read("recipes"), Read("questionPages"),
                Read("flow"));

            _cached = bundle;
            _cachedFolder = folder;
            return bundle;
        }

        /// <summary>丢掉缓存（改了 JSON 后重新加载用）。</summary>
        public static void ClearCache()
        {
            _cached = null;
            _cachedFolder = null;
        }
    }
}

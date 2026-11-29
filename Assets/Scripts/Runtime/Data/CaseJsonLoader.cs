using System;
using System.Collections.Generic;
using System.IO;
using CoolingGame.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace CoolingGame.Runtime.Data
{
    /// <summary>
    /// 把《数据契约.md》规定的 9 个 JSON 解析成 <see cref="CaseBundle"/>。
    ///
    /// 只做反序列化，不做校验：校验是 <see cref="CaseBundle.Validate"/> 的事，
    /// 这样 Editor 工具、测试、运行时三条路径共用同一份校验逻辑。
    ///
    /// 契约硬约定（§3.1 / §9）：
    /// - 字段名 PascalCase，与 C# 字段逐字一致；
    /// - 枚举是字符串，用 StringEnumConverter；
    /// - 未知字段视为错误（MissingMemberHandling.Error），防止两边漂移；
    /// - 列表永远输出 []，不输出 null。
    /// </summary>
    public static class CaseJsonLoader
    {
        /// <summary>一个案件目录里应有的全部文件（不含扩展名）。</summary>
        public static readonly string[] FileNames =
        {
            "case", "cards", "clues", "scenes", "detectives",
            "dialogues", "newspapers", "recipes", "questionPages", "flow",
        };

        public static JsonSerializerSettings Settings()
        {
            return new JsonSerializerSettings
            {
                Converters = { new StringEnumConverter() },
                MissingMemberHandling = MissingMemberHandling.Error,
                NullValueHandling = NullValueHandling.Include,
                DateParseHandling = DateParseHandling.None,
                Formatting = Formatting.None,
            };
        }

        /// <summary>从内存中的 JSON 文本组装。</summary>
        public static CaseBundle LoadFromText(
            string caseJson,
            string cardsJson,
            string cluesJson,
            string scenesJson,
            string detectivesJson,
            string dialoguesJson,
            string newspapersJson,
            string recipesJson,
            string questionPagesJson,
            string flowJson)
        {
            JsonSerializerSettings settings = Settings();

            var bundle = new CaseBundle
            {
                Case = Parse<CaseMeta>(caseJson, "case.json", settings) ?? new CaseMeta(),
                Cards = Parse<List<CardData>>(cardsJson, "cards.json", settings) ?? new List<CardData>(),
                Clues = Parse<List<ClueData>>(cluesJson, "clues.json", settings) ?? new List<ClueData>(),
                Scenes = Parse<List<SceneData>>(scenesJson, "scenes.json", settings) ?? new List<SceneData>(),
                Detectives = Parse<List<DetectiveData>>(detectivesJson, "detectives.json", settings) ?? new List<DetectiveData>(),
                Dialogues = Parse<List<DialogueScript>>(dialoguesJson, "dialogues.json", settings) ?? new List<DialogueScript>(),
                Newspapers = Parse<List<NewspaperData>>(newspapersJson, "newspapers.json", settings) ?? new List<NewspaperData>(),
                Recipes = Parse<List<RecipeData>>(recipesJson, "recipes.json", settings) ?? new List<RecipeData>(),
                QuestionPages = Parse<List<QuestionPageData>>(questionPagesJson, "questionPages.json", settings) ?? new List<QuestionPageData>(),
                Flow = Parse<FlowData>(flowJson, "flow.json", settings) ?? new FlowData(),
            };

            bundle.Invalidate();
            return bundle;
        }

        /// <summary>从磁盘目录读取（Editor / 测试用；打包后请用 <see cref="CaseContent"/>）。</summary>
        public static CaseBundle LoadFromDirectory(string directory)
        {
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException("案件目录不存在：" + directory);
            }

            string Read(string name)
            {
                string path = Path.Combine(directory, name + ".json");
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException("缺少案件文件：" + path, path);
                }

                return File.ReadAllText(path);
            }

            return LoadFromText(
                Read("case"), Read("cards"), Read("clues"), Read("scenes"), Read("detectives"),
                Read("dialogues"), Read("newspapers"), Read("recipes"), Read("questionPages"),
                Read("flow"));
        }

        /// <summary>把目录下每个文件单独读成 name → text，供需要逐文件报错的调用方使用。</summary>
        public static Dictionary<string, string> ReadFiles(string directory)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in FileNames)
            {
                string path = Path.Combine(directory, name + ".json");
                if (File.Exists(path))
                {
                    map[name] = File.ReadAllText(path);
                }
            }

            return map;
        }

        private static T Parse<T>(string json, string sourceName, JsonSerializerSettings settings)
        {
            if (json == null)
            {
                return default;
            }

            try
            {
                return JsonConvert.DeserializeObject<T>(json, settings);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    sourceName + " 解析失败：" + ex.Message, ex);
            }
        }
    }
}

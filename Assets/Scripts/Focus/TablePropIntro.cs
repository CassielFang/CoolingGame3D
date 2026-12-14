using System.Collections;
using System.Collections.Generic;
using CoolingGame.Core;
using CoolingGame.Runtime.Presentation;
using CoolingGame.Runtime.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FocusTest
{
    /// <summary>
    /// 桌角物件（报纸、笔记本）的出场演出。
    ///
    /// 两条独立的触发线：
    ///  - 笔记本：第一条线索入册时滑入；
    ///  - 报纸：第一篇报纸触发时滑入。
    /// 两件各自计时，不会一起冒出来。参数全在 TableConfig 的「桌面物件出场」组里，
    /// 菜单 Tools/策划/游戏设置（Config）里能直接调，起点位置和轨迹也在那里调。
    ///
    /// 为什么不挂在场景里的某个物体上：被藏的是两个场景根物体本身，
    /// 物件 SetActive(false) 之后它自己的协程会停，所以宿主要一直活着。
    /// 这里在进 Play 和每次重开场景时自动补建一个宿主，因此不需要往场景里加任何东西。
    ///
    /// 只在“物件真能点开”的场景里生效（要求有 TableInteraction 和 NotebookPanel）：
    /// 纯桌面试炼场景（如 FocusLab）里物件保持原样，不会被藏起来再也放不出来。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TablePropIntro : MonoBehaviour
    {
        /// <summary>等 CaseSession 的最长时间：拿不到就当没有桌面逻辑，把物件放回去。</summary>
        private const float SessionWaitSeconds = 3f;

        private static readonly Color NotebookPathColor = new Color(0.35f, 0.9f, 1f);
        private static readonly Color NewspaperPathColor = new Color(1f, 0.72f, 0.25f);

        private TableConfig _config;
        private TableInteraction _interaction;
        private NotebookPanel _notebookPanel;
        private TalkView _talkView;
        private CaseSession _session;

        private readonly List<TableProp> _props = new List<TableProp>();
        private readonly List<Vector3> _restPositions = new List<Vector3>();
        private readonly List<Coroutine> _routines = new List<Coroutine>();
        private readonly List<bool> _requested = new List<bool>();
        private readonly List<bool> _sliding = new List<bool>();
        private readonly List<bool> _revealed = new List<bool>();

        private float _waited;

        /// <summary>
        /// 每次进 Play、以及运行中每换一次场景，都保证有一个宿主活着。
        /// 场景里没有桌面物件（或已经有宿主）就直接不做，别的测试场景不受影响。
        ///
        /// 注意 RuntimeInitializeOnLoadMethod 一个进程里只跑一次（进 Play 时），
        /// 而「重新开始」是运行中 LoadScene 重载场景，不会再调它一遍，
        /// 所以这里额外挂 sceneLoaded：否则重开以后没人负责藏物件，两件会一直杵在桌上。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            EnsureHost();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureHost();
        }

        private static void EnsureHost()
        {
            if (FindAnyObjectByType<TablePropIntro>(FindObjectsInactive.Include) != null)
            {
                return;
            }

            if (FindAnyObjectByType<TableProp>(FindObjectsInactive.Include) == null)
            {
                return;
            }

            var host = new GameObject("[TablePropIntro]");
            host.AddComponent<TablePropIntro>();
        }

        /// <summary>编辑器调试用：把某一件重新藏起来，再播一遍它的出场。</summary>
        public void Replay(TableProp.PropKind kind)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            for (int i = 0; i < _props.Count; i++)
            {
                TableProp prop = _props[i];
                if (prop == null || prop.Kind != kind)
                {
                    continue;
                }

                if (_routines[i] != null)
                {
                    StopCoroutine(_routines[i]);
                    _routines[i] = null;
                }

                prop.transform.position = _restPositions[i];
                prop.gameObject.SetActive(false);

                _requested[i] = true;
                _sliding[i] = false;
                _revealed[i] = false;
            }
        }

        private void Awake()
        {
            _config = FindAnyObjectByType<TableConfig>(FindObjectsInactive.Include);
            _interaction = FindAnyObjectByType<TableInteraction>(FindObjectsInactive.Include);
            _notebookPanel = FindAnyObjectByType<NotebookPanel>(FindObjectsInactive.Include);
            _talkView = FindAnyObjectByType<TalkView>(FindObjectsInactive.Include);

            // 配置里关掉（或这个场景不是真正的桌面场景）就什么都不做，物件保持原样。
            if (_config == null || !_config.PropIntroEnabled
                || _interaction == null || _notebookPanel == null)
            {
                Destroy(gameObject);
                return;
            }

            GatherProps();
            if (_props.Count == 0)
            {
                Destroy(gameObject);
                return;
            }

            for (int i = 0; i < _props.Count; i++)
            {
                _restPositions[i] = _props[i].transform.position;
                _props[i].gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (_session == null)
            {
                if (_interaction == null)
                {
                    RestoreAll();
                    Destroy(gameObject);
                    return;
                }

                _session = _interaction.Session;
                if (_session == null)
                {
                    _waited += Time.unscaledDeltaTime;
                    if (_waited > SessionWaitSeconds)
                    {
                        RestoreAll();
                        Destroy(gameObject);
                    }

                    return;
                }

                Subscribe(_session);
            }

            // 交谈视角会盯着桌子对面，这时候滑进来会穿帮：等回到桌面再出场。
            if (_talkView != null && _talkView.IsActive)
            {
                return;
            }

            for (int i = 0; i < _props.Count; i++)
            {
                if (_requested[i] && !_sliding[i])
                {
                    _sliding[i] = true;
                    _routines[i] = StartCoroutine(SlideProp(i));
                }
            }
        }

        /// <summary>
        /// 出场之前，物件只要被别人翻开（进出交谈视角会把整批物件 SetActive(true)）
        /// 就在本帧末尾重新藏起来，画面看不到闪一下。
        /// </summary>
        private void LateUpdate()
        {
            for (int i = 0; i < _props.Count; i++)
            {
                if (_revealed[i] || _props[i] == null)
                {
                    continue;
                }

                if (_props[i].gameObject.activeSelf)
                {
                    _props[i].gameObject.SetActive(false);
                }
            }
        }

        /// <summary>打开 TableConfig 里的调试开关后，在 Scene 视图画出起点、终点和滑入轨迹。</summary>
        private void OnDrawGizmos()
        {
            if (_config == null || !_config.PropIntroShowPath)
            {
                return;
            }

            for (int i = 0; i < _props.Count; i++)
            {
                if (_props[i] == null)
                {
                    continue;
                }

                Vector3 rest = i < _restPositions.Count ? _restPositions[i] : _props[i].transform.position;
                DrawIntroPath(_config, _props[i], rest);
            }
        }

        /// <summary>画一件物件的滑入轨迹（编辑器和运行时共用，编辑器侧靠 [DrawGizmo] 调）。</summary>
        public static void DrawIntroPath(TableConfig config, TableProp prop, Vector3 rest)
        {
            if (config == null || prop == null)
            {
                return;
            }

            Vector3 from = config.ResolvePropIntroStart(prop.Kind, rest);
            Gizmos.color = prop.Kind == TableProp.PropKind.Notebook ? NotebookPathColor : NewspaperPathColor;
            Gizmos.DrawLine(from, rest);
            Gizmos.DrawWireSphere(from, 0.07f);
            Gizmos.DrawWireSphere(rest, 0.03f);
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        /// <summary>按“笔记本先、报纸后”的顺序记下物件，顺序稳定。</summary>
        private void GatherProps()
        {
            _props.Clear();
            _restPositions.Clear();
            _routines.Clear();
            _requested.Clear();
            _sliding.Clear();
            _revealed.Clear();

            TableProp[] found = FindObjectsByType<TableProp>(FindObjectsInactive.Include);
            System.Array.Sort(found, (a, b) => a.Kind.CompareTo(b.Kind));
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] == null)
                {
                    continue;
                }

                _props.Add(found[i]);
                _restPositions.Add(found[i].transform.position);
                _routines.Add(null);
                _requested.Add(false);
                _sliding.Add(false);
                _revealed.Add(false);
            }
        }

        private void Subscribe(CaseSession session)
        {
            session.ClueRecorded += OnClueRecorded;
            session.NewspaperTriggered += OnNewspaperTriggered;

            // 订阅之前笔记本里就已经有线索（存档 / 调试直接塞进来），补播。
            if (session.Notebook.Count > 0)
            {
                Request(TableProp.PropKind.Notebook);
            }
        }

        private void Unsubscribe()
        {
            if (_session == null)
            {
                return;
            }

            _session.ClueRecorded -= OnClueRecorded;
            _session.NewspaperTriggered -= OnNewspaperTriggered;
        }

        private void OnClueRecorded(ClueEntry entry)
        {
            Request(TableProp.PropKind.Notebook);
        }

        private void OnNewspaperTriggered(string newspaperId)
        {
            Request(TableProp.PropKind.Newspaper);
        }

        /// <summary>标记某一件该出场了，实际动效在 Update 里挑一个不在交谈中的时机开始。</summary>
        private void Request(TableProp.PropKind kind)
        {
            for (int i = 0; i < _props.Count; i++)
            {
                if (_props[i] != null && _props[i].Kind == kind)
                {
                    _requested[i] = true;
                }
            }
        }

        private IEnumerator SlideProp(int index)
        {
            TableProp prop = _props[index];
            Vector3 rest = _restPositions[index];

            if (prop == null)
            {
                _routines[index] = null;
                yield break;
            }

            float delay = _config.PropIntroDelay;
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
            }

            // 延迟期间可能刚好开了对话（交谈视角会把物件整批翻开），等它结束。
            while (_talkView != null && _talkView.IsActive)
            {
                yield return null;
            }

            if (prop == null)
            {
                _routines[index] = null;
                yield break;
            }

            Vector3 from = _config.ResolvePropIntroStart(prop.Kind, rest);

            // 先摆到画外再显形，避免在桌面原位闪一帧。
            prop.transform.position = from;
            prop.gameObject.SetActive(true);
            _revealed[index] = true;

            float duration = _config.PropIntroDuration;
            AnimationCurve curve = _config.PropIntroCurve;

            float t = 0f;
            while (t < 1f)
            {
                if (prop == null)
                {
                    _routines[index] = null;
                    yield break;
                }

                t += Time.deltaTime / duration;
                float k = curve != null ? curve.Evaluate(Mathf.Clamp01(t)) : Mathf.Clamp01(t);
                prop.transform.position = Vector3.LerpUnclamped(from, rest, k);
                yield return null;
            }

            if (prop != null)
            {
                prop.transform.position = rest;
            }

            _routines[index] = null;
        }

        /// <summary>兜底：没等到会话就把物件原位放回去，别让玩家永远看不到它们。</summary>
        private void RestoreAll()
        {
            for (int i = 0; i < _props.Count; i++)
            {
                _revealed[i] = true;

                if (_props[i] == null)
                {
                    continue;
                }

                _props[i].transform.position = _restPositions[i];
                _props[i].gameObject.SetActive(true);
            }
        }
    }
}

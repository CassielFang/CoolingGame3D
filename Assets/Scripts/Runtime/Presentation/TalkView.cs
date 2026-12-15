using System.Collections;
using CoolingGame.Runtime.Art;
using UnityEngine;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 交谈视角：镜头从俯视桌子转到"坐在桌边"，桌子后面立起一个竖直平面当立绘。
    ///
    /// 立绘是场景里的 3D Quad（不是 UI），这样它才真正"站在桌子后面"，
    /// 跟着相机透视，和桌子有正确的前后关系。
    /// </summary>
    public sealed class TalkView : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Light keyLight;

        [Header("视角（相对桌面原点）")]
        [Tooltip("交谈时相机的位置：桌子这一侧、人坐着的高度")]
        [SerializeField] private Vector3 talkCameraPosition = new Vector3(0f, 1.08f, -1.15f);
        [Tooltip("交谈时相机看向的点：桌子对面")]
        [SerializeField] private Vector3 talkLookAt = new Vector3(0f, 0.45f, 0.5f);

        [Header("对面立绘（3D 平面）")]
        [Tooltip("立绘底部中点在桌面后沿的位置")]
        [SerializeField] private Vector3 portraitPosition = new Vector3(0f, 0.08f, 0.72f);
        [Tooltip("立绘高度（米）。1.6 约等于真人坐在桌边的高度")]
        [SerializeField] private float portraitHeight = 1.55f;

        [Header("氛围")]
        [Tooltip("交谈时的背景色。不能纯黑——人物剪影是黑的，纯黑背景里会和背景糊在一起")]
        [SerializeField] private Color talkBackground = new Color(0.09f, 0.09f, 0.10f, 1f);
        [SerializeField] private float talkLightIntensity = 0.55f;
        [SerializeField] private float transitionDuration = 0.55f;

        private Vector3 _savedCameraPosition;
        private Quaternion _savedCameraRotation;
        private Color _savedBackground;
        private float _savedLightIntensity;
        private Color _savedAmbient;

        private GameObject _portraitRoot;
        private Material _portraitMaterial;
        private GameObject _backdropRoot;
        private Material _backdropMaterial;
        private Coroutine _routine;
        private bool _active;

        public bool IsActive => _active;

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (keyLight == null)
            {
                var keyGo = GameObject.Find("KeyLight");
                if (keyGo != null) keyLight = keyGo.GetComponent<Light>();
            }
        }

        /// <summary>进入交谈视角，artKey 形如 char/mp01_default。catalog 由调用方传入。</summary>
        public void Enter(string artKey, ArtCatalog catalog = null)
        {
            if (_active || targetCamera == null)
            {
                return;
            }

            Texture2D texture = catalog != null ? catalog.PortraitOf(artKey) : null;
            if (texture == null)
            {
                Debug.LogWarning("[交谈] 找不到立绘：" + artKey);
                return;
            }

            _active = true;

            // 交谈视角盯着桌子对面，桌角的笔记本/报纸会入画穿帮，先收起来
            foreach (var prop in FindObjectsByType<TableProp>(FindObjectsInactive.Include))
            {
                prop.gameObject.SetActive(false);
            }

            _savedCameraPosition = targetCamera.transform.position;
            _savedCameraRotation = targetCamera.transform.rotation;
            _savedBackground = targetCamera.backgroundColor;
            _savedLightIntensity = keyLight != null ? keyLight.intensity : 1f;
            _savedAmbient = RenderSettings.ambientLight;

            // 场景背景是从俯视桌面切到"坐在桌边"时真正拉开的空间，
            // 没有对应地点背景图时退回纯色氛围。
            TableEnvironment environment = FindAnyObjectByType<TableEnvironment>(FindObjectsInactive.Include);
            Texture2D backdrop = environment != null && catalog != null
                ? catalog.BackgroundOf("scene/" + environment.CurrentSceneId)
                : null;
            ShowBackdrop(backdrop);
            ShowPortrait(texture);

            if (_routine != null) StopCoroutine(_routine);
            _routine = StartCoroutine(Transition(true));
        }

        public void Exit()
        {
            if (!_active)
            {
                return;
            }

            _active = false;
            if (_routine != null) StopCoroutine(_routine);
            _routine = StartCoroutine(Transition(false));
        }

        private IEnumerator Transition(bool entering)
        {
            Vector3 fromPos = targetCamera.transform.position;
            Quaternion fromRot = targetCamera.transform.rotation;
            Color fromBg = targetCamera.backgroundColor;
            float fromLight = keyLight != null ? keyLight.intensity : 1f;
            Color fromAmbient = RenderSettings.ambientLight;

            Vector3 toPos = entering ? talkCameraPosition : _savedCameraPosition;
            Quaternion toRot = entering
                ? Quaternion.LookRotation(talkLookAt - talkCameraPosition)
                : _savedCameraRotation;
            Color toBg = entering ? talkBackground : _savedBackground;
            float toLight = entering ? talkLightIntensity : _savedLightIntensity;
            Color toAmbient = entering ? _savedAmbient * 0.22f : _savedAmbient;

            float t = 0f;
            while (t < 1f)
            {
                t += Time.deltaTime / Mathf.Max(0.05f, transitionDuration);
                float eased = Mathf.SmoothStep(0f, 1f, t);

                targetCamera.transform.position = Vector3.Lerp(fromPos, toPos, eased);
                targetCamera.transform.rotation = Quaternion.Slerp(fromRot, toRot, eased);
                targetCamera.backgroundColor = Color.Lerp(fromBg, toBg, eased);
                RenderSettings.ambientLight = Color.Lerp(fromAmbient, toAmbient, eased);

                if (keyLight != null)
                {
                    keyLight.intensity = Mathf.Lerp(fromLight, toLight, eased);
                }

                yield return null;
            }

            targetCamera.transform.position = toPos;
            targetCamera.transform.rotation = toRot;
            targetCamera.backgroundColor = toBg;
            RenderSettings.ambientLight = toAmbient;
            if (keyLight != null) keyLight.intensity = toLight;

            if (!entering)
            {
                HidePortrait();
                HideBackdrop();

                // 交谈结束，桌角物件放回去
                foreach (var prop in FindObjectsByType<TableProp>(FindObjectsInactive.Include))
                {
                    prop.gameObject.SetActive(true);
                }
            }

            _routine = null;
        }

        private void ShowPortrait(Texture2D texture)
        {
            if (_portraitRoot == null)
            {
                _portraitRoot = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _portraitRoot.name = "TalkPortrait";
                _portraitRoot.transform.SetParent(transform, false);

                // 不要碰撞
                var collider = _portraitRoot.GetComponent<Collider>();
                if (collider != null)
                {
                    Destroy(collider);
                }

                // Unlit + AlphaClip：立绘的实体部分写深度，桌子才能挡住它的下半身
                // （纯透明混合 ZWrite=0 会让立绘盖在桌子上）
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");

                if (shader == null)
                {
                    // 构建版里 URP Unlit 有可能被 strip 掉（Shader.Find 返回 null）。
                    // 退一步用 Lit —— 卡面用的就是它，一定在包里；再加自发光，
                    // 免得交谈时灯被压暗之后立绘变成一片黑。
                    shader = Shader.Find("Universal Render Pipeline/Lit");
                    Debug.LogWarning("[交谈] URP Unlit 找不到，改用 Lit");
                }

                if (shader == null)
                {
                    Debug.LogError("[交谈] 找不到可用 shader，立绘无法显示");
                    return;
                }

                _portraitMaterial = new Material(shader);
                _portraitMaterial.SetFloat("_Surface", 0f);      // Opaque
                _portraitMaterial.SetFloat("_Blend", 0f);
                _portraitMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                _portraitMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                _portraitMaterial.SetFloat("_ZWrite", 1f);
                _portraitMaterial.SetFloat("_AlphaClip", 1f);
                _portraitMaterial.SetFloat("_Cutoff", 0.5f);
                _portraitMaterial.EnableKeyword("_ALPHATEST_ON");
                _portraitMaterial.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _portraitMaterial.EnableKeyword("_EMISSION");
                _portraitMaterial.SetColor("_EmissionColor", new Color(0.9f, 0.88f, 0.84f, 1f));
                _portraitMaterial.renderQueue = 2450;

                var renderer = _portraitRoot.GetComponent<Renderer>();
                renderer.sharedMaterial = _portraitMaterial;
            }

            if (_portraitMaterial == null)
            {
                Debug.LogError("[交谈] 立绘材质没建起来，跳过显示");
                return;
            }

            float aspect = texture.width / (float)Mathf.Max(1, texture.height);
            _portraitMaterial.SetTexture("_BaseMap", texture);

            // Quad 中心在几何中心：底部贴 portraitPosition，所以中心抬高一半
            _portraitRoot.transform.position = new Vector3(
                portraitPosition.x,
                portraitPosition.y + portraitHeight * 0.5f,
                portraitPosition.z);

            // Unity 的 Quad 法线朝 -z，相机在 -z 一侧看过来，保持 identity 就是正面
            _portraitRoot.transform.rotation = Quaternion.identity;
            _portraitRoot.transform.localScale = new Vector3(portraitHeight * aspect, portraitHeight, 1f);

            _portraitRoot.SetActive(true);
        }

        private void HidePortrait()
        {
            if (_portraitRoot != null)
            {
                _portraitRoot.SetActive(false);
            }
        }

        private void LateUpdate()
        {
            if (_backdropRoot == null || !_backdropRoot.activeSelf || targetCamera == null)
            {
                return;
            }

            // 背景板是相机的子物体，始终垂直于视线、在立绘和桌子后面。
            // 交谈镜头目前是正交相机，所以不能按 FOV 算；两种投影都兜住。
            const float distance = 8f;
            float height = targetCamera.orthographic
                ? targetCamera.orthographicSize * 2f
                : 2f * distance * Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float width = height * Mathf.Max(0.1f, targetCamera.aspect);
            _backdropRoot.transform.localPosition = new Vector3(0f, 0f, distance);
            _backdropRoot.transform.localRotation = Quaternion.identity;
            _backdropRoot.transform.localScale = new Vector3(width, height, 1f);
        }

        private void ShowBackdrop(Texture2D texture)
        {
            if (texture == null)
            {
                HideBackdrop();
                return;
            }

            if (_backdropRoot == null)
            {
                _backdropRoot = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _backdropRoot.name = "TalkBackdrop";
                _backdropRoot.transform.SetParent(targetCamera.transform, false);
                _backdropRoot.layer = 2;

                var collider = _backdropRoot.GetComponent<Collider>();
                if (collider != null)
                {
                    Destroy(collider);
                }

                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null)
                {
                    shader = Shader.Find("Universal Render Pipeline/Lit");
                }

                if (shader == null)
                {
                    Debug.LogError("[交谈] 找不到可用 shader，背景板无法显示");
                    return;
                }

                _backdropMaterial = new Material(shader);
                _backdropMaterial.SetFloat("_Surface", 0f);
                _backdropMaterial.SetFloat("_Blend", 0f);
                _backdropMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                _backdropMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
                _backdropMaterial.SetFloat("_ZWrite", 1f);
                _backdropMaterial.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _backdropMaterial.EnableKeyword("_EMISSION");
                _backdropMaterial.SetColor("_EmissionColor", Color.black);
                _backdropMaterial.renderQueue = 2000;

                var renderer = _backdropRoot.GetComponent<Renderer>();
                renderer.sharedMaterial = _backdropMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            if (_backdropMaterial == null)
            {
                return;
            }

            _backdropMaterial.SetTexture("_BaseMap", texture);
            if (_backdropMaterial.HasProperty("_BaseColor"))
            {
                // 压暗一点，别抢对面人物和对话字。
                _backdropMaterial.SetColor("_BaseColor", new Color(0.58f, 0.58f, 0.60f, 1f));
            }

            _backdropRoot.SetActive(true);
            LateUpdate();
        }

        private void HideBackdrop()
        {
            if (_backdropRoot != null)
            {
                _backdropRoot.SetActive(false);
            }
        }
    }
}

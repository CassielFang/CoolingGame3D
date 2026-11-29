using UnityEngine;
using UnityEngine.UI;

namespace CoolingGame.Runtime.UI
{
    /// <summary>
    /// 老电影颗粒：贴在黑幕上的一层随机噪点，每次刷新换一个偏移，
    /// 让转场黑幕不是一块死灰，而是像胶片在跑。
    /// 贴图运行时生成（256×256），不占资产。
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public sealed class FilmNoise : MonoBehaviour
    {
        [Tooltip("每秒换几次颗粒。胶片是 24 帧，这里可以更低")]
        [SerializeField, Range(1f, 30f)] private float refreshRate = 12f;

        [Tooltip("颗粒透明度")]
        [SerializeField, Range(0f, 0.5f)] private float opacity = 0.16f;

        [Tooltip("平铺次数（横/纵）。数值越大颗粒越小")]
        [SerializeField] private Vector2 tiles = new Vector2(7f, 4f);

        private RawImage _image;
        private float _timer;

        private void Awake()
        {
            _image = GetComponent<RawImage>();
            _image.texture = GetNoiseTexture();
            _image.color = new Color(1f, 1f, 1f, opacity);
            _image.raycastTarget = false;
            Refresh();
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            float interval = 1f / Mathf.Max(1f, refreshRate);
            if (_timer < interval)
            {
                return;
            }

            _timer = 0f;
            Refresh();
        }

        private void Refresh()
        {
            float x = Random.value * 0.5f;
            float y = Random.value * 0.5f;
            _image.uvRect = new Rect(x, y, tiles.x, tiles.y);
        }

        private static Texture2D _noise;

        private static Texture2D GetNoiseTexture()
        {
            if (_noise != null)
            {
                return _noise;
            }

            const int size = 256;
            _noise = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "FilmNoise",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point,
            };

            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte v = (byte)Random.Range(0, 256);
                pixels[i] = new Color32(v, v, v, 255);
            }

            _noise.SetPixels32(pixels);
            _noise.Apply(false, true);
            return _noise;
        }
    }
}

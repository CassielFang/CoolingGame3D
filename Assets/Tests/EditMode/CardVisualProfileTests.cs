using CoolingGame.Runtime.Art;
using CoolingGame.Runtime.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace CoolingGame.Tests
{
    /// <summary>
    /// 卡牌导入自定义贴图后必须保持图片比例，不能被硬拉伸到固定的 0.26×0.30。
    /// </summary>
    public class CardVisualProfileTests
    {
        [Test]
        public void ResolveCardSize_UsesBackTextureAspect()
        {
            CardVisualProfile profile = ScriptableObject.CreateInstance<CardVisualProfile>();
            var back = new Texture2D(450, 600);
            try
            {
                profile.CardWidth = 0.26f;
                profile.CardHeight = 0.30f;

                Vector2 size = profile.ResolveCardSize(back);

                Assert.That(size.x, Is.EqualTo(0.26f).Within(0.0001f));
                Assert.That(size.y, Is.EqualTo(0.26f * 600f / 450f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(back);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ResolveCardSize_FallsBackWhenBackTextureMissing()
        {
            CardVisualProfile profile = ScriptableObject.CreateInstance<CardVisualProfile>();
            try
            {
                profile.CardWidth = 0.26f;
                profile.CardHeight = 0.30f;

                Vector2 size = profile.ResolveCardSize(null);

                Assert.That(size.x, Is.EqualTo(0.26f).Within(0.0001f));
                Assert.That(size.y, Is.EqualTo(0.30f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void FitTextureSize_KeepsAspectInsideBox()
        {
            var wide = new Texture2D(800, 400);
            var tall = new Texture2D(300, 600);
            try
            {
                Vector2 wideSize = CardVisualProfile.FitTextureSize(wide, 0.26f, 0.30f);
                Assert.That(wideSize.x, Is.EqualTo(0.26f).Within(0.0001f));
                Assert.That(wideSize.y, Is.EqualTo(0.13f).Within(0.0001f));

                Vector2 tallSize = CardVisualProfile.FitTextureSize(tall, 0.26f, 0.30f);
                Assert.That(tallSize.x, Is.EqualTo(0.15f).Within(0.0001f));
                Assert.That(tallSize.y, Is.EqualTo(0.30f).Within(0.0001f));
            }
            finally
            {
                Object.DestroyImmediate(wide);
                Object.DestroyImmediate(tall);
            }
        }

        [Test]
        public void CardMeshBuilder_PreservesAspectWhenRequested()
        {
            var texture = new Texture2D(2, 1);
            Mesh mesh = null;
            try
            {
                texture.SetPixels(new[]
                {
                    Color.white, Color.white,
                });
                texture.Apply();

                mesh = CardMeshBuilder.Build(
                    texture, 0.26f, 0.30f, 0.003f, 2, 2, 0.5f,
                    smoothSilhouette: false, preserveAspect: true);

                Assert.That(mesh.bounds.size.x, Is.EqualTo(0.26f).Within(0.001f));
                Assert.That(mesh.bounds.size.z, Is.EqualTo(0.13f).Within(0.001f));
            }
            finally
            {
                if (mesh != null)
                {
                    Object.DestroyImmediate(mesh);
                }

                Object.DestroyImmediate(texture);
            }
        }
    }
}

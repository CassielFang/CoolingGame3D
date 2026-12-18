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
        public void Pick_UsesVisibleFaceAndLetsHolesExposeLowerCard()
        {
            var art = ScriptableObject.CreateInstance<ArtCatalog>();
            var profile = ScriptableObject.CreateInstance<CardVisualProfile>();
            var template = new Material(Shader.Find("Sprites/Default"));
            var full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var cutout = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var root = new GameObject("CardPickTest");
            try
            {
                full.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                cutout.SetPixels(new[] { Color.clear, Color.white, Color.white, Color.white });
                full.Apply();
                cutout.Apply();
                profile.FaceMaterial = profile.BackMaterial = template;
                profile.BackTexture = full;
                art.Cards.Add(new ArtCatalog.CardArt { CardId = "lower", Face = full });
                art.Cards.Add(new ArtCatalog.CardArt { CardId = "upper", Face = cutout });
                var center = new Vector3(50f, 20f, 50f);
                CardView Create(string id, float lift) => CardFactory.Create(
                    new CoolingGame.Core.CardData { Id = id, DisplayName = id }, art, profile,
                    root.transform, center + Vector3.up * lift, Quaternion.identity);
                var lower = Create("lower", 0);
                var upper = Create("upper", .03f);
                var hole = new Ray(center + new Vector3(-.06f, 1f, -.06f), Vector3.down);
                var paper = new Ray(center + new Vector3(.06f, 1f, -.06f), Vector3.down);
                Physics.SyncTransforms();
                Assert.AreSame(lower, CardView.Pick(hole, 2f));
                Assert.AreSame(upper, CardView.Pick(paper, 2f));
                upper.transform.rotation = Quaternion.Euler(180, 0, 0);
                upper.RefreshFace();
                Physics.SyncTransforms();
                Assert.AreSame(upper, CardView.Pick(hole, 2f));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(template);
                Object.DestroyImmediate(full);
                Object.DestroyImmediate(cutout);
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(art);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CardMeshBuilder_Rgba32MatchesConvertedPixels(bool smooth)
        {
            var direct = new Texture2D(5, 4, TextureFormat.RGBA32, true);
            var converted = new Texture2D(5, 4, TextureFormat.ARGB32, true);
            Mesh a = null, b = null;
            try
            {
                var pixels = new Color32[20];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32(17, 99, 221, (byte)((i * 73) % 256));
                direct.SetPixels32(pixels);
                converted.SetPixels32(pixels);
                direct.Apply();
                converted.Apply();
                a = CardMeshBuilder.Build(direct, .26f, .30f, .003f, 15, 12, .5f, smooth);
                b = CardMeshBuilder.Build(converted, .26f, .30f, .003f, 15, 12, .5f, smooth);
                Assert.That(a.vertexCount, Is.Positive);
                CollectionAssert.AreEqual(b.vertices, a.vertices);
                CollectionAssert.AreEqual(b.triangles, a.triangles);
                CollectionAssert.AreEqual(b.normals, a.normals);
                CollectionAssert.AreEqual(b.uv, a.uv);
            }
            finally
            {
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
                Object.DestroyImmediate(direct);
                Object.DestroyImmediate(converted);
            }
        }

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

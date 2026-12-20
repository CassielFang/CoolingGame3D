using System;
using CoolingGame.Core;
using CoolingGame.Runtime.Art;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoolingGame.Runtime.Presentation
{
    /// <summary>
    /// 按数据生成一张卡：正面是**按卡面图 alpha 挤出的薄板**，背面是按胶片卡背挤出的薄板。
    ///
    /// 为什么不用矩形面片：卡面图（旧档案纸、胶片框）本身带 alpha 轮廓，
    /// 挤出后才有真实的纸边、厚齿孔和对应的影子。矩形板看着又硬又平。
    ///
    /// 这里不决定"谁上桌、什么时候上"——那是发牌流程的事。
    /// </summary>
    public static class CardFactory
    {
        /// <summary>造一张卡。<paramref name="faceUp"/> = false 时背面朝上。</summary>
        public static CardView Create(
            CardData card,
            ArtCatalog art,
            CardVisualProfile profile,
            Transform parent,
            Vector3 position,
            Quaternion rotation,
            bool faceUp = true,
            TMPro.TMP_FontAsset faceFont = null,
            string currentSceneId = null)
        {
            if (card == null)
            {
                throw new ArgumentNullException(nameof(card));
            }

            if (profile == null || profile.FaceMaterial == null || profile.BackMaterial == null)
            {
                throw new InvalidOperationException("CardVisualProfile 没配齐正反面材质");
            }

            Texture2D backTexture = ResolveBackTexture(art, profile, card);
            Texture2D faceTexture = ResolveFaceTexture(
                card, art, profile, faceFont, currentSceneId, backTexture);
            string frontFaceKey = ResolveFaceKey(card, art, currentSceneId);

            if (faceTexture == null || backTexture == null)
            {
                throw new InvalidOperationException(
                    "卡 " + card.Id + " 找不到卡面/卡背贴图。检查 ArtCatalog 与 CardVisualProfile.FrameTexture。");
            }

            EnsureReadable(faceTexture);
            EnsureReadable(backTexture);

            // 卡牌实际宽高按卡背贴图比例确定；正反面网格都按自身贴图比例等比放进这个框里，
            // 不再把任意比例的贴图硬拉到 CardWidth × CardHeight 上。
            Vector2 cardSize = profile.ResolveCardSize(backTexture);

            var go = new GameObject("Card_" + card.Id + "_" + Sanitize(card.DisplayName));
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);

            var view = go.AddComponent<CardView>();
            view.Bind(card);

            // 正面板：贴在卡的中层偏上
            Mesh faceMesh = CardMeshBuilder.Build(
                faceTexture, cardSize.x, cardSize.y, profile.Thickness, out var frontMask,
                profile.GridWidth, profile.GridHeight, profile.AlphaCutoff, preserveAspect: true);
            faceMesh.name = "CardFront_" + card.Id;

            Material frontMaterial = MakeMaterial("M_CardFront_" + card.Id, faceTexture, profile.FaceMaterial);
            GameObject front = CreateQuad(go.transform, "Front", faceMesh, frontMaterial,
                new Vector3(0f, profile.Thickness * 0.5f, 0f), Quaternion.identity);

            // 背面板：同一尺寸，绕横轴翻 180°，贴在下面
            Mesh backMesh = CardMeshBuilder.Build(
                backTexture, cardSize.x, cardSize.y, profile.Thickness, out var backMask,
                profile.GridWidth, profile.GridHeight, profile.AlphaCutoff, preserveAspect: true);
            backMesh.name = "CardBack_" + card.Id;

            Material backMaterial = MakeMaterial("M_CardBack_" + card.Id, backTexture, profile.BackMaterial);
            GameObject back = CreateQuad(go.transform, "Back", backMesh, backMaterial,
                new Vector3(0f, -profile.Thickness * 0.5f, 0f), Quaternion.Euler(180f, 0f, 0f));

            view.OwnFaceResources(faceMesh, frontMaterial, backMesh, backMaterial, frontFaceKey);
            view.BindFaces(front, back, frontMask, backMask);

            var body = go.AddComponent<Rigidbody>();
            body.mass = profile.Mass;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            // 卡平放在桌上，不需要物理翻滚：发牌落地时被邻卡碰一下就会翻面
            body.constraints = RigidbodyConstraints.FreezeRotation;

            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(cardSize.x, profile.ColliderThickness, cardSize.y);
            if (profile.SurfacePhysics != null)
            {
                box.sharedMaterial = profile.SurfacePhysics;
            }

            // 最后加 CardInteract：它的 [RequireComponent] 会确认 Rigidbody/Collider 已就位
            go.AddComponent<CardInteract>();

            if (!faceUp)
            {
                go.transform.rotation = rotation * Quaternion.Euler(180f, 0f, 0f);
            }

            // 编辑模式没有 Update，这里按最终朝向定一次正反面
            view.RefreshFace();

            return view;
        }

        /// <summary>
        /// 当前场景对应的正面贴图。优先取 ArtCatalog 的 (卡Id, 当前场景Id) 覆盖，
        /// 再退回普通卡面；都没有时生成带卡名的占位卡面，最后才退回背面。
        /// </summary>
        public static Texture2D ResolveFaceTexture(
            CardData card,
            ArtCatalog art,
            CardVisualProfile profile,
            TMPro.TMP_FontAsset faceFont = null,
            string currentSceneId = null,
            Texture2D fallbackBack = null)
        {
            if (card == null)
            {
                return fallbackBack;
            }

            Texture2D faceTexture = art != null ? art.FaceOf(card.Id, currentSceneId) : null;
            if (faceTexture == null)
            {
                // 没有卡面素材：用同一个胶片框 + 卡名文字生成占位，
                // 不要拿卡背充数（那样正面看起来就是一块白的）。
                try
                {
                    Texture2D frame = profile != null ? profile.FrameTexture : null;
                    faceTexture = CardFaceGenerator.Make(card, faceFont, frame);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[卡面] 生成文字卡面失败（" + card.Id + "）：" + exception.Message);
                    faceTexture = null;
                }
            }

            if (faceTexture == null)
            {
                faceTexture = fallbackBack != null
                    ? fallbackBack
                    : ResolveBackTexture(art, profile, card);
            }

            return faceTexture;
        }

        private static string ResolveFaceKey(CardData card, ArtCatalog art, string currentSceneId)
        {
            Texture2D face = art != null && card != null ? art.FaceOf(card.Id, currentSceneId) : null;
            if (face != null)
            {
                return "art:" + face.GetEntityId();
            }

            return "placeholder:" + (card != null ? card.Id : "");
        }

        /// <summary>
        /// 按新的当前场景刷新一张已有卡牌的正面。贴图没变时直接跳过，
        /// 所以 S00 这张“回警局”牌可以在不同出发地换成不同的车票正面。
        /// </summary>
        public static void ApplyFace(
            CardView view,
            CardData card,
            ArtCatalog art,
            CardVisualProfile profile,
            TMPro.TMP_FontAsset faceFont = null,
            string currentSceneId = null)
        {
            if (view == null || card == null || profile == null)
            {
                return;
            }

            string faceKey = ResolveFaceKey(card, art, currentSceneId);
            if (view.FrontFaceKey == faceKey)
            {
                return;
            }

            Texture2D backTexture = ResolveBackTexture(art, profile, card);
            Texture2D faceTexture = ResolveFaceTexture(
                card, art, profile, faceFont, currentSceneId, backTexture);
            if (faceTexture == null || backTexture == null)
            {
                return;
            }

            EnsureReadable(faceTexture);
            Vector2 cardSize = profile.ResolveCardSize(backTexture);

            Mesh faceMesh = CardMeshBuilder.Build(
                faceTexture, cardSize.x, cardSize.y, profile.Thickness, out var frontMask,
                profile.GridWidth, profile.GridHeight, profile.AlphaCutoff, preserveAspect: true);
            faceMesh.name = "CardFront_" + card.Id;

            Material frontMaterial = MakeMaterial("M_CardFront_" + card.Id, faceTexture, profile.FaceMaterial);
            view.ReplaceFrontFace(faceMesh, frontMaterial, frontMask, faceKey);
        }

        private static GameObject CreateQuad(
            Transform parent, string name, Mesh mesh, Material material, Vector3 localPosition, Quaternion localRotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return go;
        }

        /// <summary>
        /// 所有卡牌共用的实际宽高（卡背比例自适应）。摆牌、网格、高亮和发牌提示都读这个，
        /// 保证它们和 CardFactory 生成的卡牌尺寸一致。
        /// </summary>
        public static Vector2 ResolveCardSize(ArtCatalog art, CardVisualProfile profile)
        {
            if (profile == null)
            {
                return new Vector2(0.26f, 0.30f);
            }

            return profile.ResolveCardSize(ResolveBackTexture(art, profile));
        }

        /// <summary>
        /// 按卡牌类型取卡背尺寸。类型卡背没有配置时保持原来的全局卡背逻辑，
        /// 这样没配分类卡背时网格和现有行为完全一致。
        /// </summary>
        public static Vector2 ResolveCardSize(
            ArtCatalog art, CardVisualProfile profile, CardCategory category)
        {
            if (profile == null)
            {
                return new Vector2(0.26f, 0.30f);
            }

            return profile.ResolveCardSize(ResolveBackTexture(art, profile, category));
        }

        /// <summary>
        /// 一张卡实际使用的卡背：单卡专属卡背 → 类型卡背 → 全局通用卡背。
        /// </summary>
        public static Texture2D ResolveBackTexture(
            ArtCatalog art, CardVisualProfile profile, CardData card)
        {
            if (art != null && card != null)
            {
                ArtCatalog.CardArt entry = art.FindCard(card.Id);
                if (entry != null && entry.Back != null)
                {
                    return entry.Back;
                }

                Texture2D categoryBack = art.CategoryBackOf(card.Category);
                if (categoryBack != null)
                {
                    return categoryBack;
                }
            }

            return ResolveBackTexture(art, profile);
        }

        /// <summary>按类型取卡背；类型卡背为空时回退全局卡背。</summary>
        public static Texture2D ResolveBackTexture(
            ArtCatalog art, CardVisualProfile profile, CardCategory category)
        {
            if (art != null)
            {
                Texture2D categoryBack = art.CategoryBackOf(category);
                if (categoryBack != null)
                {
                    return categoryBack;
                }
            }

            return ResolveBackTexture(art, profile);
        }

        public static Texture2D ResolveBackTexture(ArtCatalog art, CardVisualProfile profile)
        {
            if (profile != null && profile.BackTexture != null)
            {
                return profile.BackTexture;
            }

            if (profile != null && profile.FrameTexture != null)
            {
                return profile.FrameTexture;
            }

            if (art != null && art.DefaultCardBack != null)
            {
                return art.DefaultCardBack;
            }

            return null;
        }

        public static Material MakeMaterial(string name, Texture2D texture, Material template)
        {
            if (template == null)
            {
                throw new InvalidOperationException("材质模板为空，没法生成 " + name);
            }

            var material = new Material(template) { name = name };

            if (material.HasProperty("_BaseMap"))
            {
                material.SetTexture("_BaseMap", texture);
            }

            if (material.HasProperty("_MainTex"))
            {
                material.SetTexture("_MainTex", texture);
            }

            return material;
        }

        private static void EnsureReadable(Texture2D texture)
        {
            if (texture != null && !texture.isReadable)
            {
                throw new InvalidOperationException(
                    "贴图 " + texture.name + " 没有开 Read/Write，CardMeshBuilder 读不到 alpha。"
                    + "用菜单 Tools/美术/重新应用导入设置 修一遍。");
            }
        }

        private static string Sanitize(string value)
        {
            return string.IsNullOrEmpty(value)
                ? "Unnamed"
                : value.Replace('/', '_').Replace('\\', '_').Replace(':', '_');
        }
    }
}

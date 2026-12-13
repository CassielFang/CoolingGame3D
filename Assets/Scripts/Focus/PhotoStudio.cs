using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FocusTest
{
    /// <summary>
    /// 「照片工坊」的拍摄核心：把一张带 alpha 的道具贴图拍成一张胶片照片。
    ///
    /// 流程：
    /// 1. 临时搭一个 HideAndDontSave 的拍摄台（桌面 + 主光/补光 + 透视相机），放在场景外很远处；
    /// 2. 用 CardMeshBuilder 把道具按 alpha 挤出成有厚度的剪影，平放在台面上；
    /// 3. 相机按 Profile 的焦距/俯角/方位/构图渲染到 2x 超采样 RT；
    /// 4. 交给 PhotoFilmCompositor 合成进胶片框，做黑白 / 颗粒 / 暗角；
    /// 5. 拆掉整个拍摄台，返回成片贴图。
    ///
    /// 不写场景、不碰 FocusLab 里已有的灯光和后处理，所以在任何场景、任何时刻拍出来都一样。
    /// </summary>
    public static class PhotoStudio
    {
        public const string DefaultFramePath = "Assets/Art/Cards/胶片卡背.png";
        public const string DefaultGroundMaterialPath = "Assets/Materials/M_Desk.mat";
        public const int SuperSample = 3;
        public const int MaxGridSize = 512;

        private const float StageHeight = -200f;
        private const float SensorHeight = 24f;
        private const string LitShaderName = "Universal Render Pipeline/Lit";

        /// <summary>拍一张，返回 640x720 的成片。调用方用 Release 释放。</summary>
        public static Texture2D Shoot(PhotoStudioProfile profile, Texture2D prop)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (prop == null) throw new ArgumentNullException(nameof(prop));

            Texture2D frame = profile.filmFrame;
            if (frame == null)
            {
                throw new InvalidOperationException("PhotoStudioProfile 没有指定 filmFrame（胶片框贴图）。");
            }

            RectInt window = PhotoFilmCompositor.ResolveWindow(profile, frame);
            if (window.width < 8 || window.height < 8)
            {
                throw new InvalidOperationException("无法在胶片框里找到白色窗口，请在 Profile 的 windowRect 里手动填写窗口矩形。");
            }

            int photoHeight = Mathf.Max(16, window.height * SuperSample);
            int photoWidth = Mathf.Max(16, Mathf.RoundToInt(photoHeight * (window.width / (float)window.height)));

            Texture2D readable = EnsureReadable(prop);
            Texture2D photo = null;
            try
            {
                photo = RenderProp(profile, readable, photoWidth, photoHeight);
                return PhotoFilmCompositor.Compose(profile, frame, photo, window);
            }
            finally
            {
                Release(photo);
                if (readable != prop)
                {
                    Release(readable);
                }
            }
        }

        /// <summary>贴图不可读时（例如导入设置没开 Read/Write），拷一份可读的出来。</summary>
        public static Texture2D EnsureReadable(Texture2D source)
        {
            if (source == null || source.isReadable)
            {
                return source;
            }

            int width = source.width;
            int height = source.height;

            RenderTexture previous = RenderTexture.active;
            RenderTexture temporary = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(source, temporary);
                RenderTexture.active = temporary;

                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                copy.name = source.name + " (Readable)";
                copy.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                copy.Apply(false, false);
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
            }
        }

        /// <summary>释放由本工具创建的临时贴图。</summary>
        public static void Release(Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(texture);
            }
            else
            {
                Object.DestroyImmediate(texture);
            }
        }

        private static Texture2D RenderProp(PhotoStudioProfile profile, Texture2D texture, int width, int height)
        {
            float textureAspect = texture.width / (float)Mathf.Max(1, texture.height);

            // 取景永远按「基准尺寸」算，道具缩放只改实际网格大小：
            // 这样 1 = 按 fill 构图，放大就是把道具在画面里放大（可以出框），缩小就是留更多桌面。
            float baseHeight = Mathf.Max(0.01f, profile.propHeight);
            float baseWidth = baseHeight * textureAspect;

            float scale = profile.propScale > 0.001f ? Mathf.Clamp(profile.propScale, 0.05f, 8f) : 1f;
            float propHeight = baseHeight * scale;
            float propWidth = baseWidth * scale;
            float thickness = Mathf.Max(0.0005f, profile.propThickness);

            float verticalFov = 2f * Mathf.Atan(SensorHeight / (2f * Mathf.Max(1f, profile.focalLength))) * Mathf.Rad2Deg;
            float tanHalf = Mathf.Tan(verticalFov * 0.5f * Mathf.Deg2Rad);
            float aspect = width / (float)height;
            float fill = Mathf.Clamp(profile.fill, 0.2f, 0.98f);

            // 让基准尺寸的道具在画面里至少占到 fill（宽、高都满足），再按最紧的那一边定相机距离。
            float distance = Mathf.Max(
                baseHeight * 0.5f / (fill * tanHalf),
                baseWidth * 0.5f / (fill * tanHalf * aspect));
            distance += thickness;

            GameObject stage = null;
            Mesh mesh = null;
            Material propMaterial = null;
            Material groundMaterial = null;
            bool ownsGroundMaterial = false;
            RenderTexture target = null;

            AmbientMode previousAmbientMode = RenderSettings.ambientMode;
            Color previousAmbientLight = RenderSettings.ambientLight;
            float previousAmbientIntensity = RenderSettings.ambientIntensity;
            bool previousFog = RenderSettings.fog;

            try
            {
                stage = new GameObject("~PhotoStudioStage");
                stage.hideFlags = HideFlags.HideAndDontSave;
                stage.transform.position = new Vector3(0f, StageHeight, 0f);
                Transform root = stage.transform;

                // ── 拍摄台（可绕 Y 旋转：台面和道具一起转，机位与灯光不动）──
                GameObject turntableObject = new GameObject("Turntable");
                turntableObject.hideFlags = HideFlags.HideAndDontSave;
                turntableObject.transform.SetParent(root, false);
                turntableObject.transform.localRotation = Quaternion.Euler(0f, profile.stageRotation, 0f);
                Transform turntable = turntableObject.transform;

                // ── 台面 ────────────────────────────────────────────────
                GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "Ground";
                ground.hideFlags = HideFlags.HideAndDontSave;
                ground.transform.SetParent(turntable, false);
                ground.transform.localScale = new Vector3(profile.groundSize / 10f, 1f, profile.groundSize / 10f);

                if (profile.groundMaterial != null)
                {
                    groundMaterial = profile.groundMaterial;
                }
                else
                {
                    groundMaterial = CreateLitMaterial(new Color(0.16f, 0.15f, 0.14f), 0.1f);
                    ownsGroundMaterial = true;
                }

                ground.GetComponent<MeshRenderer>().sharedMaterial = groundMaterial;

                // ── 道具（剪影挤出）────────────────────────────────────
                // 网格精度直接决定剪影边缘的台阶大小：0 表示跟随贴图分辨率，
                // 这样一格≈一个贴图像素，在最终照片里不到一个像素，边缘不会是台阶。
                int gridW = profile.gridWidth > 0
                    ? profile.gridWidth
                    : Mathf.Min(Mathf.RoundToInt(texture.width * 1.5f), MaxGridSize);
                int gridH = profile.gridHeight > 0
                    ? profile.gridHeight
                    : Mathf.Min(Mathf.RoundToInt(texture.height * 1.5f), MaxGridSize);

                mesh = CardMeshBuilder.Build(
                    texture,
                    propWidth,
                    propHeight,
                    thickness,
                    Mathf.Max(8, gridW),
                    Mathf.Max(8, gridH),
                    Mathf.Clamp(profile.alphaCutoff, 0.2f, 0.8f),
                    true);

                // 机位整体平移：相机、灯光、道具一起动，台面不动。
                // 于是取景和打光完全不变，只有背景（桌面纹理的那一块）换位置。
                Vector3 framingShift = new Vector3(profile.framingOffset.x, 0f, profile.framingOffset.y);

                GameObject prop = new GameObject("Prop");
                prop.hideFlags = HideFlags.HideAndDontSave;
                prop.transform.SetParent(turntable, false);

                // 道具平贴在桌面上：只绕竖直轴转朝向，永远不可能扎进桌面
                Vector3 propLocalShift = Quaternion.Inverse(turntableObject.transform.rotation) * framingShift;
                prop.transform.localPosition =
                    new Vector3(profile.propOffset.x, 0.0002f, profile.propOffset.y) + propLocalShift;
                prop.transform.localRotation = Quaternion.Euler(0f, profile.propYaw, 0f);

                // 网格往上抬半个厚度，让底面正好贴桌面
                GameObject propMesh = new GameObject("Mesh");
                propMesh.hideFlags = HideFlags.HideAndDontSave;
                propMesh.transform.SetParent(prop.transform, false);
                propMesh.transform.localPosition = new Vector3(0f, thickness * 0.5f, 0f);

                var filter = propMesh.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;

                propMaterial = CreateLitMaterial(Color.white, 0.12f);
                propMaterial.mainTexture = texture;

                var renderer = propMesh.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = propMaterial;

                // ── 相机 ────────────────────────────────────────────────
                Vector3 lookTarget = new Vector3(0f, thickness * 0.5f, 0f) + framingShift;
                float elevation = profile.elevation * Mathf.Deg2Rad;
                float azimuth = profile.azimuth * Mathf.Deg2Rad;
                Vector3 direction = new Vector3(
                    Mathf.Sin(azimuth) * Mathf.Cos(elevation),
                    Mathf.Sin(elevation),
                    Mathf.Cos(azimuth) * Mathf.Cos(elevation));
                Vector3 cameraPosition = lookTarget + direction * distance;

                GameObject cameraObject = new GameObject("Camera");
                cameraObject.hideFlags = HideFlags.HideAndDontSave;
                cameraObject.transform.SetParent(root, false);
                cameraObject.transform.localPosition = cameraPosition;
                cameraObject.transform.localRotation = Quaternion.LookRotation(lookTarget - cameraPosition, Vector3.up);
                cameraObject.transform.localRotation = Quaternion.AngleAxis(profile.roll, cameraObject.transform.forward) * cameraObject.transform.localRotation;

                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = profile.clearColor;
                camera.orthographic = false;
                camera.fieldOfView = verticalFov;
                camera.aspect = aspect;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 20f;
                camera.allowHDR = false;
                camera.allowMSAA = false;

                // ── 灯光 ────────────────────────────────────────────────
                GameObject keyObject = new GameObject("KeyLight");
                keyObject.hideFlags = HideFlags.HideAndDontSave;
                keyObject.transform.SetParent(root, false);
                keyObject.transform.localPosition = profile.keyOffset + framingShift;
                keyObject.transform.localRotation =
                    Quaternion.LookRotation(lookTarget - (profile.keyOffset + framingShift), Vector3.up);

                var key = keyObject.AddComponent<Light>();
                key.type = LightType.Spot;
                key.color = profile.keyColor;
                key.intensity = Mathf.Max(0f, profile.keyIntensity);
                key.range = 4f;
                key.spotAngle = Mathf.Clamp(profile.keySpotAngle, 20f, 170f);
                key.innerSpotAngle = key.spotAngle * 0.6f;
                key.shadows = LightShadows.Soft;
                key.shadowStrength = 0.85f;

                GameObject fillObject = new GameObject("FillLight");
                fillObject.hideFlags = HideFlags.HideAndDontSave;
                fillObject.transform.SetParent(root, false);
                fillObject.transform.localPosition = profile.fillOffset + framingShift;

                var fillLight = fillObject.AddComponent<Light>();
                fillLight.type = LightType.Point;
                fillLight.color = new Color(0.75f, 0.8f, 0.9f);
                fillLight.intensity = Mathf.Max(0f, profile.fillIntensity);
                fillLight.range = 3f;
                fillLight.shadows = LightShadows.None;

                // ── 渲染 ────────────────────────────────────────────────
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = profile.ambientColor;
                RenderSettings.ambientIntensity = 1f;
                RenderSettings.fog = false;

                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                target.name = "~PhotoStudioTarget";
                target.wrapMode = TextureWrapMode.Clamp;
                target.Create();

                camera.targetTexture = target;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;

                var photo = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                photo.name = "PhotoStudio_Photo";
                photo.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                photo.Apply(false, false);

                RenderTexture.active = previous;
                camera.targetTexture = null;
                return photo;
            }
            finally
            {
                RenderSettings.ambientMode = previousAmbientMode;
                RenderSettings.ambientLight = previousAmbientLight;
                RenderSettings.ambientIntensity = previousAmbientIntensity;
                RenderSettings.fog = previousFog;

                if (target != null)
                {
                    target.Release();
                    Object.DestroyImmediate(target);
                }

                if (stage != null)
                {
                    Object.DestroyImmediate(stage);
                }

                if (mesh != null)
                {
                    Object.DestroyImmediate(mesh);
                }

                if (propMaterial != null)
                {
                    Object.DestroyImmediate(propMaterial);
                }

                if (ownsGroundMaterial && groundMaterial != null)
                {
                    Object.DestroyImmediate(groundMaterial);
                }
            }
        }

        private static Material CreateLitMaterial(Color baseColor, float smoothness)
        {
            Shader shader = Shader.Find(LitShaderName);
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            var material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                name = "~PhotoStudioMaterial"
            };

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", baseColor);
            }
            else if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", baseColor);
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", smoothness);
            }

            return material;
        }
    }
}

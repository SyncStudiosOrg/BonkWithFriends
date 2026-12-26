using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Megabonk.BonkWithFriends.UI.Party
{
    // Draws the HUD's sprites once at runtime, so nothing has to be in the asset bundle. Rounded
    // shapes are 9-sliced, CornerMultiplier sets the radius.
    internal static class PartyHudSprites
    {
        private const int Size = 64;
        private const float Radius = 16f;

        private static Sprite _rounded;
        private static Sprite _ring;
        private static Sprite _shadow;
        private static Sprite _arrow;

        internal static Sprite Rounded => _rounded ? _rounded : _rounded = Create(RoundedAlpha, 20);
        internal static Sprite Ring => _ring ? _ring : _ring = Create(RingAlpha, 20);
        internal static Sprite Shadow => _shadow ? _shadow : _shadow = Create(ShadowAlpha, 30);
        internal static Sprite Arrow => _arrow ? _arrow : _arrow = Create(ArrowAlpha, 0);
        internal static Sprite Mic => _mic ? _mic : _mic = Create(MicAlpha, 0);

        private static Sprite _mic;

        // Value for Image.pixelsPerUnitMultiplier to get this corner radius.
        internal static float CornerMultiplier(float radius) => Radius / Mathf.Max(0.5f, radius);

        private delegate float AlphaAt(float x, float y);

        // Sprite.Create is stripped and throws. Call Unity 2023.2's binding directly, with the
        // borders for 9-slicing.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CreateSpriteInjected(IntPtr texture, ref Rect rect, ref Vector2 pivot,
            float pixelsPerUnit, uint extrude, SpriteMeshType meshType, ref Vector4 border,
            byte generateFallbackPhysicsShape, IntPtr secondaryTextures);

        private static CreateSpriteInjected _createSprite;

        private static Sprite Create(AlphaAt alphaAt, int border)
        {
            var pixels = new Il2CppStructArray<Color32>(Size * Size);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alphaAt(x + 0.5f, y + 0.5f)) * 255f);
                    pixels[y * Size + x] = new Color32(255, 255, 255, a);
                }
            }

            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            try
            {
                _createSprite ??= IL2CPP.ResolveICall<CreateSpriteInjected>("UnityEngine.Sprite::CreateSprite_Injected");
                var rect = new Rect(0, 0, Size, Size);
                var pivot = new Vector2(0.5f, 0.5f);
                var borders = new Vector4(border, border, border, border);
                // Takes the native object pointer and returns a GC handle. Neither is the wrapper's
                // Pointer.
                var handle = _createSprite(Object.MarshalledUnityObject.Marshal(texture), ref rect, ref pivot,
                    100f, 0, SpriteMeshType.FullRect, ref borders, 0, IntPtr.Zero);
                var sprite = UnityEngine.Bindings.Unmarshal.UnmarshalUnityObject<Sprite>(handle);
                if (!sprite) throw new InvalidOperationException("Unity failed to create a party HUD sprite.");
                sprite.hideFlags = HideFlags.HideAndDontSave;
                return sprite;
            }
            catch
            {
                Object.Destroy(texture);
                throw;
            }
        }

        // Distance to a rounded square, inset from the texture's edge.
        private static float RoundedDistance(float x, float y, float inset, float radius)
        {
            float half = Size * 0.5f - inset;
            float qx = Mathf.Abs(x - Size * 0.5f) - (half - radius);
            float qy = Mathf.Abs(y - Size * 0.5f) - (half - radius);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        private static float RoundedAlpha(float x, float y) => 0.5f - RoundedDistance(x, y, 1f, Radius);

        private static float RingAlpha(float x, float y)
        {
            float d = RoundedDistance(x, y, 1f, Radius);
            const float thickness = 3f;
            return Mathf.Min(0.5f - d, 0.5f + d + thickness);
        }

        private static float ShadowAlpha(float x, float y)
        {
            float d = RoundedDistance(x, y, 12f, 12f);
            float t = Mathf.Clamp01(1f - (d + 2f) / 12f);
            return t * t * 0.9f;
        }

        private static float ArrowAlpha(float x, float y)
        {
            var p = new Vector2(x - Size * 0.5f, y - Size * 0.5f) / (Size * 0.5f);
            float outer = Edge(p, new Vector2(0f, 0.85f), new Vector2(0.75f, -0.75f), new Vector2(-0.75f, -0.75f));
            float notch = Edge(p, new Vector2(0f, -0.25f), new Vector2(0.75f, -0.80f), new Vector2(-0.75f, -0.80f));
            return Mathf.Min(outer, 1f - notch);
        }

        // Microphone, coordinates from -1 to 1.
        private static float MicAlpha(float x, float y)
        {
            var p = new Vector2(x - Size * 0.5f, y - Size * 0.5f) / (Size * 0.5f);
            float px = 2f / Size; // one pixel in these units

            float capsule = Box(p - new Vector2(0f, 0.22f), new Vector2(0.27f, 0.5f), 0.27f);

            float ringDist = Mathf.Abs((p - new Vector2(0f, 0.12f)).magnitude - 0.55f) - 0.09f;
            float holder = p.y < 0.12f ? ringDist : 1f;

            float stem = Box(p - new Vector2(0f, -0.62f), new Vector2(0.08f, 0.16f), 0f);
            float stand = Box(p - new Vector2(0f, -0.8f), new Vector2(0.36f, 0.08f), 0.06f);

            float d = Mathf.Min(Mathf.Min(capsule, holder), Mathf.Min(stem, stand));
            return Mathf.Clamp01(0.5f - d / px);
        }

        // Distance to a rounded box around the origin.
        private static float Box(Vector2 p, Vector2 half, float radius)
        {
            float qx = Mathf.Abs(p.x) - (half.x - radius);
            float qy = Mathf.Abs(p.y) - (half.y - radius);
            return new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        private static float Edge(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d = Mathf.Min(Side(p, a, b), Mathf.Min(Side(p, b, c), Side(p, c, a)));
            return Mathf.Clamp01(0.5f + d * Size * 0.5f);
        }

        private static float Side(Vector2 p, Vector2 a, Vector2 b)
        {
            var edge = b - a;
            var normal = new Vector2(-edge.y, edge.x).normalized;
            return Vector2.Dot(p - a, -normal);
        }
    }
}

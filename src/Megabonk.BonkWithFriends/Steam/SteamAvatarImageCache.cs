using Megabonk.BonkWithFriends.Steam;
using Megabonk.BonkWithFriends;
﻿using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;


using Steamworks;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEngine;

namespace Megabonk.BonkWithFriends.Steam;

[RegisterTypeInIl2Cpp]
public class SteamAvatarImageCache : MonoBehaviour {
    internal const int SmallAvatarWidthAndHeight = 32;
    internal const int MediumAvatarWidthAndHeight = 64;
    internal const int LargeAvatarWidthAndHeight = 184;

    internal static SteamAvatarImageCache Instance { get; private set; }

    private CSteamID _currentSteamUserId;

    private ConcurrentQueue<AvatarImageTextureRequest> _avatarImageTextureRequests;

    private ConcurrentDictionary<CSteamID, Texture2D> _smallAvatarImageTextures;
    private ConcurrentDictionary<CSteamID, Texture2D> _mediumAvatarImageTextures;
    private ConcurrentDictionary<CSteamID, Texture2D> _largeAvatarImageTextures;

    private ConcurrentDictionary<Texture2D, Sprite> _smallAvatarImageSprites;
    private ConcurrentDictionary<Texture2D, Sprite> _mediumAvatarImageSprites;
    private ConcurrentDictionary<Texture2D, Sprite> _largeAvatarImageSprites;

    public SteamAvatarImageCache(IntPtr intPtr) : base(intPtr) { }

    public SteamAvatarImageCache() : base(ClassInjector.DerivedConstructorPointer<SteamAvatarImageCache>()) => ClassInjector.DerivedConstructorBody(this);

    private void Awake() {
        if (Instance is not null) {
            DestroyImmediate(Instance);
            return;
        }

        _currentSteamUserId = LocalSteamIdentity.UserId;

        _avatarImageTextureRequests = new ConcurrentQueue<AvatarImageTextureRequest>();

        _smallAvatarImageTextures = new ConcurrentDictionary<CSteamID, Texture2D>();
        _mediumAvatarImageTextures = new ConcurrentDictionary<CSteamID, Texture2D>();
        _largeAvatarImageTextures = new ConcurrentDictionary<CSteamID, Texture2D>();

        _smallAvatarImageSprites = new ConcurrentDictionary<Texture2D, Sprite>();
        _mediumAvatarImageSprites = new ConcurrentDictionary<Texture2D, Sprite>();
        _largeAvatarImageSprites = new ConcurrentDictionary<Texture2D, Sprite>();

        Instance = this;
    }

    private void Start() {
        SubscribeToCallbacksAndCallResults();
    }

    private void SubscribeToCallbacksAndCallResults() {
        SteamFriendsImpl.OnAvatarImageLoaded += OnAvatarImageLoaded;
        SteamFriendsImpl.OnPersonaStateChangeAvatar += OnPersonaStateChangeAvatar;
    }

    private void OnAvatarImageLoaded(CSteamID steamUserId, int imageHandle, int width, int height) {
        var steamAvatarImageSize = GetAvatarImageSizeFromWidthAndHeight(width);
        Task.Run(() => GetRawAvatarImageBytesAndEnqueueForConversion(steamUserId, steamAvatarImageSize, imageHandle));
    }

    private SteamAvatarImageSize GetAvatarImageSizeFromWidthAndHeight(int widthAndHeight) {
        return widthAndHeight switch {
            SmallAvatarWidthAndHeight => SteamAvatarImageSize.Small,
            MediumAvatarWidthAndHeight => SteamAvatarImageSize.Medium,
            LargeAvatarWidthAndHeight => SteamAvatarImageSize.Large,
            _ => SteamAvatarImageSize.None,
        };
    }

    private void OnPersonaStateChangeAvatar(CSteamID steamUserId) {
        RequestAvatarImageTexture(steamUserId, SteamAvatarImageSize.Small);
        RequestAvatarImageTexture(steamUserId, SteamAvatarImageSize.Medium);
        RequestAvatarImageTexture(steamUserId, SteamAvatarImageSize.Large);
    }

    private void RequestAvatarImageTexture(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize) {
        if (steamUserId != _currentSteamUserId) {
            if (SteamFriends.RequestUserInformation(steamUserId, false)) {
                return;
            }
        }

        int avatarImageHandle = -2;
        switch (steamAvatarImageSize) {
            case SteamAvatarImageSize.None:
                return;
            case SteamAvatarImageSize.Small:
                avatarImageHandle = SteamFriends.GetSmallFriendAvatar(steamUserId);
                break;
            case SteamAvatarImageSize.Medium:
                avatarImageHandle = SteamFriends.GetMediumFriendAvatar(steamUserId);
                break;
            case SteamAvatarImageSize.Large:
                avatarImageHandle = SteamFriends.GetLargeFriendAvatar(steamUserId);
                break;
        }

        if (avatarImageHandle == -2) {
            return;
        } else if (avatarImageHandle == -1) {
            // Not loaded yet, OnAvatarImageLoaded will tell us
        } else if (avatarImageHandle == 0) {
            // No avatar set
            var widthAndHeight = GetWidthOrHeightForAvatarImageSize(steamAvatarImageSize);
            var emptyByteArray = Array.Empty<byte>();
            var avatarImageTextureRequest = new AvatarImageTextureRequest(steamUserId, steamAvatarImageSize, widthAndHeight, widthAndHeight, emptyByteArray);
            _avatarImageTextureRequests.Enqueue(avatarImageTextureRequest);
        } else if (avatarImageHandle > 0) {
            Task.Run(() => GetRawAvatarImageBytesAndEnqueueForConversion(steamUserId, steamAvatarImageSize, avatarImageHandle));
        }
    }

    private int GetWidthOrHeightForAvatarImageSize(SteamAvatarImageSize steamAvatarImageSize) {
        return steamAvatarImageSize switch {
            SteamAvatarImageSize.Small => SmallAvatarWidthAndHeight,
            SteamAvatarImageSize.Medium => MediumAvatarWidthAndHeight,
            SteamAvatarImageSize.Large => LargeAvatarWidthAndHeight,
            _ => 0,
        };
    }

    private async ValueTask GetRawAvatarImageBytesAndEnqueueForConversion(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, int avatarImageHandle) {
        if (SteamUtils.GetImageSize(avatarImageHandle, out uint width, out uint height)) {
            int widthAsInt = (int)width;
            int heightAsInt = (int)height;

            var colorDepthInBytes = 4;
            var bufferSize = width * height * colorDepthInBytes;
            var buffer = new byte[bufferSize];

            if (SteamUtils.GetImageRGBA(avatarImageHandle, buffer, buffer.Length)) {
                var avatarImageTextureRequest = new AvatarImageTextureRequest(steamUserId, steamAvatarImageSize, widthAsInt, heightAsInt, buffer);
                _avatarImageTextureRequests.Enqueue(avatarImageTextureRequest);
            }
        }
    }

    internal delegate void OnAvatarImageSpriteLoadedDelegate(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, Sprite avatarImageSprite);
    internal delegate void OnAvatarImageTextureLoadedDelegate(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, Texture2D avatarImageTexture);
    internal event OnAvatarImageSpriteLoadedDelegate OnAvatarImageSpriteLoaded;
    internal event OnAvatarImageTextureLoadedDelegate OnAvatarImageTextureLoaded;

    private void Update() {
        if (_avatarImageTextureRequests is { Count: > 0 }) {
            if (_avatarImageTextureRequests.TryDequeue(out var avatarImageTextureRequest)) {
                if (avatarImageTextureRequest.RawImage != null) {
                    Texture2D texture2d = null;
                    if (avatarImageTextureRequest.RawImage.Length == 0) {
                        texture2d = GetBlackTexture(avatarImageTextureRequest.Width, avatarImageTextureRequest.Height);
                    } else {
                        texture2d = GetTextureFromRawImageData(avatarImageTextureRequest.Width, avatarImageTextureRequest.Height, avatarImageTextureRequest.RawImage);
                        switch (avatarImageTextureRequest.AvatarImageSize) {
                            case SteamAvatarImageSize.Small:
                                _smallAvatarImageTextures[avatarImageTextureRequest.UserId] = texture2d;
                                break;
                            case SteamAvatarImageSize.Medium:
                                _mediumAvatarImageTextures[avatarImageTextureRequest.UserId] = texture2d;
                                break;
                            case SteamAvatarImageSize.Large:
                                _largeAvatarImageTextures[avatarImageTextureRequest.UserId] = texture2d;
                                break;
                        }
                    }

                    if (texture2d != null)
                        OnAvatarImageTextureLoaded?.Invoke(avatarImageTextureRequest.UserId, avatarImageTextureRequest.AvatarImageSize, texture2d);
                }
            }
        }
    }

    private void CacheTextureAsSprite(Texture2D texture, SteamAvatarImageSize steamAvatarImageSize, CSteamID steamUserId) {
        if (texture == null)
            return;

        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), texture.width);
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        switch (steamAvatarImageSize) {
            case SteamAvatarImageSize.Small:
                _smallAvatarImageSprites[texture] = sprite;
                break;
            case SteamAvatarImageSize.Medium:
                _mediumAvatarImageSprites[texture] = sprite;
                break;
            case SteamAvatarImageSize.Large:
                _largeAvatarImageSprites[texture] = sprite;
                break;
            default:
                break;
        }

        if (sprite != null)
            OnAvatarImageSpriteLoaded?.Invoke(steamUserId, steamAvatarImageSize, sprite);
    }

    private static Texture2D GetBlackTexture(int width, int height) {
        var texture2d = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture2d.hideFlags = HideFlags.DontUnloadUnusedAsset;
        texture2d.filterMode = FilterMode.Trilinear;
        texture2d.anisoLevel = 16;
        var colors = new Color32[width * height];
        for (int i = 0; i < colors.Length; i++) {
            colors[i] = new Color32(0, 0, 0, 255);
        }
        texture2d.SetPixels32(colors);
        texture2d.Apply();
        return texture2d;
    }

    [HideFromIl2Cpp]
    private static Texture2D GetTextureFromRawImageData(int width, int height, byte[] rawImageData) {
        var texture2d = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture2d.hideFlags = HideFlags.DontUnloadUnusedAsset;
        texture2d.filterMode = FilterMode.Trilinear;
        texture2d.anisoLevel = 16;
        var colors = new Color32[rawImageData.Length / 4];
        for (int y = 0; y < height; y++) {
            int heightScan = height - 1 - y;
            for (int x = 0; x < width; x++) {
                int widthScan = (y * width + x) * 4;
                colors[heightScan * width + x] = new Color32(rawImageData[widthScan], rawImageData[widthScan + 1], rawImageData[widthScan + 2], rawImageData[widthScan + 3]);
            }
        }
        texture2d.SetPixels32(colors);
        texture2d.Apply();
        return texture2d;
    }

    [HideFromIl2Cpp]
    internal bool TryGetAvatarImageTexture(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, out Texture2D avatarImageTexture) {
        if (steamUserId == CSteamID.Nil) {
            avatarImageTexture = null;
            return false;
        }

        switch (steamAvatarImageSize) {
            case SteamAvatarImageSize.Small:
                if (_smallAvatarImageTextures.TryGetValue(steamUserId, out avatarImageTexture)) {
                    return true;
                } else {
                    avatarImageTexture = null;
                    RequestAvatarImageTexture(steamUserId, steamAvatarImageSize);
                    return false;
                }
            case SteamAvatarImageSize.Medium:
                if (_mediumAvatarImageTextures.TryGetValue(steamUserId, out avatarImageTexture)) {
                    return true;
                } else {
                    avatarImageTexture = null;
                    RequestAvatarImageTexture(steamUserId, steamAvatarImageSize);
                    return false;
                }
            case SteamAvatarImageSize.Large:
                if (_largeAvatarImageTextures.TryGetValue(steamUserId, out avatarImageTexture)) {
                    return true;
                } else {
                    avatarImageTexture = null;
                    RequestAvatarImageTexture(steamUserId, steamAvatarImageSize);
                    return false;
                }
            default:
                avatarImageTexture = null;
                return false;
        }
    }

    internal bool TryGetAvatarImageSprite(CSteamID steamUserId, SteamAvatarImageSize steamAvatarImageSize, out Sprite avatarImageSprite) {
        if (steamUserId == CSteamID.Nil) {
            avatarImageSprite = null;
            return false;
        }

        switch (steamAvatarImageSize) {
            case SteamAvatarImageSize.Small:
                if (TryGetAvatarImageTexture(steamUserId, steamAvatarImageSize, out var smallAvatarImageTexture)) {
                    if (_smallAvatarImageSprites.TryGetValue(smallAvatarImageTexture, out avatarImageSprite)) {
                        return true;
                    }
                }
                break;
            case SteamAvatarImageSize.Medium:
                if (TryGetAvatarImageTexture(steamUserId, steamAvatarImageSize, out var mediumAvatarImageTexture)) {
                    if (_mediumAvatarImageSprites.TryGetValue(mediumAvatarImageTexture, out avatarImageSprite)) {
                        return true;
                    }
                }
                break;
            case SteamAvatarImageSize.Large:
                if (TryGetAvatarImageTexture(steamUserId, steamAvatarImageSize, out var largeAvatarImageTexture)) {
                    if (_largeAvatarImageSprites.TryGetValue(largeAvatarImageTexture, out avatarImageSprite)) {
                        return true;
                    }
                }
                break;
        }

        avatarImageSprite = null;
        return false;
    }

    private void OnDestroy() {
        UnsubscribeFromCallbacksAndCallResults();

        _avatarImageTextureRequests.Clear();

        _smallAvatarImageTextures.Clear();
        _mediumAvatarImageTextures.Clear();
        _largeAvatarImageTextures.Clear();

        _smallAvatarImageSprites.Clear();
        _mediumAvatarImageSprites.Clear();
        _largeAvatarImageSprites.Clear();
    }

    private void UnsubscribeFromCallbacksAndCallResults() {
        SteamFriendsImpl.OnAvatarImageLoaded -= OnAvatarImageLoaded;
        SteamFriendsImpl.OnPersonaStateChangeAvatar -= OnPersonaStateChangeAvatar;
    }

    private class AvatarImageTextureRequest {
        internal CSteamID UserId { get; private set; }
        internal SteamAvatarImageSize AvatarImageSize { get; private set; }
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal byte[] RawImage { get; private set; }

        internal AvatarImageTextureRequest(CSteamID userId, SteamAvatarImageSize avatarImageSize, int width, int height, byte[] rawImage) {
            UserId = userId;
            AvatarImageSize = avatarImageSize;
            Width = width;
            Height = height;
            RawImage = rawImage;
        }
    }
}

internal enum SteamAvatarImageSize {
    None = -1,
    Small = 0,
    Medium = 1,
    Large = 2
}
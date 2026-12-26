using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Resources;

internal static class ResourceManager {
    private const string ResourceNamespace = "Megabonk.BonkWithFriends.Resources";
    private const string CustomUiAssetBundleResourceName = $"{ResourceNamespace}.bonkwithfriends.bwf";
    private const string CustomUiAssetBundleManifestResourceName = $"{ResourceNamespace}.bonkwithfriends.bwf.manifest";

    internal static byte[] CustomUiAssetBundleBytes;
    internal static byte[] CustomUiAssetBundleManifestBytes;

    static ResourceManager() {
        var currentAssembly = Assembly.GetExecutingAssembly();
        using var customUiAssetBundleResourceStream = currentAssembly.GetManifestResourceStream(CustomUiAssetBundleResourceName);
        using var customUiAssetBundleResourceStreamReader = new BinaryReader(customUiAssetBundleResourceStream);
        CustomUiAssetBundleBytes = customUiAssetBundleResourceStreamReader.ReadBytes((int)customUiAssetBundleResourceStream.Length);

        ModLogger.Msg($"Loaded Custom UI Asset Bundle, size: {CustomUiAssetBundleBytes.Length} bytes");

        using var customUiAssetBundleManifestResourceStream = currentAssembly.GetManifestResourceStream(CustomUiAssetBundleManifestResourceName);
        using var customUiAssetBundleManifestResourceStreamReader = new BinaryReader(customUiAssetBundleManifestResourceStream);
        CustomUiAssetBundleManifestBytes = customUiAssetBundleManifestResourceStreamReader.ReadBytes((int)customUiAssetBundleManifestResourceStream.Length);

        ModLogger.Msg($"Loaded Custom UI Asset Bundle Manifest, size: {CustomUiAssetBundleManifestBytes.Length} bytes");
    }
}

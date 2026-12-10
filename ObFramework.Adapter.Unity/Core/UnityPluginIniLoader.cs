using System.IO;
using ObFramework.Core.Plugins.Ini;
using UnityEngine;

namespace ObFramework.Adapter.Unity.Core
{
    public static class UnityPluginIniLoader
    {
        public const string DefaultResourcePath = "ObFramework/plugins.ini";

        public static PluginIniRuntime Load(string resourcePath = DefaultResourcePath)
        {
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null)
                throw new FileNotFoundException($"Plugin config asset not found at Resources/{resourcePath}.txt. Run 'ob plugin' to generate it.");

            string text = asset.text;
            Resources.UnloadAsset(asset);
            return new PluginIniRuntime(text);
        }
    }
}
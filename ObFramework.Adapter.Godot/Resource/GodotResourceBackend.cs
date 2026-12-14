using ObFramework.Plugins.Core.Shared.Resource;

namespace ObFramework.Adapter.Godot.Resource
{
    /// <summary>
    /// Builds the engine-neutral resource plugin on top of the Godot asset adapter. Engine plugin
    /// assemblies call this so they never name Godot native handle types themselves.
    /// </summary>
    public static class GodotResourceBackend
    {
        public static ResourcePlugin Create() => ResourcePlugin.Create(new GodotAssetAdapter());
    }
}

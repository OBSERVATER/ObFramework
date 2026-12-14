using ObFramework.Plugins.Core.Shared.Resource;

namespace ObFramework.Adapter.UnrealSharp.Resource
{
    /// <summary>
    /// Builds the engine-neutral resource plugin on top of the UnrealSharp asset adapter. Engine
    /// plugin assemblies call this so they never name Unreal native handle types themselves.
    /// </summary>
    public static class UnrealResourceBackend
    {
        public static ResourcePlugin Create() => ResourcePlugin.Create(new UnrealAssetAdapter());
    }
}

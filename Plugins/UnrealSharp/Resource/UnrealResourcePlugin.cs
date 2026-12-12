using ObFramework.Adapter.UnrealSharp.Resource;
using ObFramework.Integrated.Resource;

namespace ObFramework.Plugins.UnrealSharp.Resource
{
    /// <summary>UnrealSharp resource plugin entry point; the native backend comes from the adapter.</summary>
    public sealed class UnrealResourcePlugin : ResourcePlugin
    {
        public UnrealResourcePlugin() : base(UnrealResourceBackend.Create())
        {
        }
    }
}

using ObFramework.Adapter.Godot.Resource;
using ObFramework.Plugins.Core.Shared.Resource;

namespace ObFramework.Plugins.Godot.Resource
{
    /// <summary>Godot resource plugin entry point; the native backend comes from the Godot adapter.</summary>
    public sealed class GodotResourcePlugin : ResourcePlugin
    {
        public GodotResourcePlugin() : base(GodotResourceBackend.Create())
        {
        }
    }
}

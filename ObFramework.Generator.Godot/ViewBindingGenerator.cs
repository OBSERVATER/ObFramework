using Microsoft.CodeAnalysis;
using ObFramework.Generator.Binding;

namespace ObFramework.Generator.Godot
{
    [Generator]
    public sealed class ViewBindingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            ViewBindingPipeline.Initialize(context);
    }
}

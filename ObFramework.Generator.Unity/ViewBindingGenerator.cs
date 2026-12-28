using Microsoft.CodeAnalysis;
using ObFramework.Generator.Binding;

namespace ObFramework.Generator.Unity
{
    [Generator]
    public sealed class ViewBindingGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            ViewBindingPipeline.Initialize(context);
    }
}

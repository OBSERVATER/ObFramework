using Microsoft.CodeAnalysis;
using ObFramework.Generator.Binding;

namespace ObFramework.Generator.UnrealSharp
{
    [Generator]
    public sealed class UIComponentEventGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            UIComponentEventPipeline.Initialize(context);
    }
}

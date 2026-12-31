using Microsoft.CodeAnalysis;
using ObFramework.Generator.Binding;

namespace ObFramework.Generator.Unity
{
    [Generator]
    public sealed class UIComponentEventGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            UIComponentEventPipeline.Initialize(context);
    }
}

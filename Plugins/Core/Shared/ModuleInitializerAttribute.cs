#if NETSTANDARD2_1
// MessagePack emits a module initializer for the generated save formatter. Supply
// its fallback attribute locally so friend assemblies targeting modern .NET see
// only the runtime attribute when compiling generated code (e.g. UnrealSharp).
namespace Microsoft.CodeAnalysis
{
    [Embedded]
    internal sealed class EmbeddedAttribute : System.Attribute { }
}

namespace System.Runtime.CompilerServices
{
    [Microsoft.CodeAnalysis.Embedded]
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute { }
}
#endif

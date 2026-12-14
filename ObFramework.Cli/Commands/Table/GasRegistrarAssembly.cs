using System.Reflection;
using System.Runtime.Loader;
using Newtonsoft.Json.Linq;
using ObFramework.Cli.Commands.Config;
using ObFramework.Plugins.Core.GAS.Config;

namespace ObFramework.Cli.Commands.Table;

internal sealed class GasRegistrarAssembly(string path) : AssemblyLoadContext(isCollectible: true), IDisposable
{
    private readonly AssemblyDependencyResolver _resolver = new(path);
    private readonly string _directory = Path.GetDirectoryName(path)!;

    internal IGASConfigRegistrar CreateRegistrar()
    {
        try
        {
            var types = LoadFromAssemblyPath(path).GetExportedTypes().Where(type =>
                type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } &&
                typeof(IGASConfigRegistrar).IsAssignableFrom(type)).ToArray();
            if (types.Length != 1 || types[0].GetConstructor(Type.EmptyTypes) == null)
                throw new SetupConfigException("The GAS registration assembly must export one concrete IGASConfigRegistrar with a public parameterless constructor.");
            return (IGASConfigRegistrar)Activator.CreateInstance(types[0])!;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or ReflectionTypeLoadException
            or TargetInvocationException or TypeLoadException)
        {
            throw new SetupConfigException($"Cannot load GAS registration assembly '{path}': {(ex.InnerException ?? ex).Message}", ex);
        }
    }

    protected override Assembly? Load(AssemblyName name)
    {
        var framework = typeof(IGASConfigRegistrar).Assembly;
        if (name.Name == framework.GetName().Name)
            return framework;
        var json = typeof(JObject).Assembly;
        if (name.Name == json.GetName().Name)
            return json;
        var dependency = _resolver.ResolveAssemblyToPath(name);
        if (dependency != null)
            return LoadFromAssemblyPath(dependency);
        var sibling = Path.Combine(_directory, name.Name + ".dll");
        return File.Exists(sibling) ? LoadFromAssemblyPath(sibling) : null;
    }

    public void Dispose() => Unload();
}

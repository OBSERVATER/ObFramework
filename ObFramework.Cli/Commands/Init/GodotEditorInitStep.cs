using ObFramework.Cli.Deployment;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init;

internal sealed class GodotEditorInitStep : IPipelineStep<InitContext>
{
    public StepResult Execute(ref InitContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var result = EditorPackageInstaller.Run(context.Root, context.Engine, "init", context.PackageVersion,
            status: context.SkipPackages ? null : true);
        Console.WriteLine($"Init: {result}");
        return StepResult.Continue;
    }
}

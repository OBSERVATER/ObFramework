using ObFramework.Cli.Deployment;
using ObFramework.Cli.Unity;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init
{
    internal sealed class UnityEditorInitStep : IPipelineStep<InitContext>
    {
        public StepResult Execute(ref InitContext context)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var source = EmbeddedDeployableFileSource.CreateDefault();
            var plan = DeploymentManifest.LoadEmbeddedPlan();
            var result = UnityAnalyzers.Deploy(context.Root, new UnityEditorDeployer(source, plan));
            Console.WriteLine($"Init: Unity analyzers {result.Summary}");
            foreach (var warning in result.Warnings)
                Console.WriteLine($"Init: warning: {warning}");
            var editor = EditorPackageInstaller.Run(context.Root, context.Engine, "init", context.PackageVersion,
                status: context.SkipPackages ? null : true);
            Console.WriteLine($"Init: {editor}");
            return StepResult.Continue;
        }
    }
}

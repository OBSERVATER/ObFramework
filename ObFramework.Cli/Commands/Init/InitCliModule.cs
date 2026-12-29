using ObFramework.Cli.Core;
using ObFramework.Cli.Commands.Plugin;
using ObFramework.Utility.Enums;
using ObFramework.Utility.Pipeline;

namespace ObFramework.Cli.Commands.Init
{
    internal static class InitCliModule
    {
        public static void Register(CliModule cli) => cli.InjectCommand<InitCommand>("init");

        public static Pipeline<InitContext> CreatePipeline(EEngineKind engine)
        {
            var builder = new PipelineBuilder<InitContext>().Add(new SetupInitStep());
            if (engine != EEngineKind.Any)
                builder.Add(new PluginInitStep());
            if (engine == EEngineKind.Unity)
            {
                builder.Add(new UnityPackagesInitStep());
                builder.Add(new UnityEditorInitStep());
            }
            if (engine == EEngineKind.UnrealSharp)
                builder.Add(new UnrealInitStep());

            if (engine == EEngineKind.Godot)
            {
                builder.Add(new GodotTestInitStep());
                builder.Add(new GodotEditorInitStep());
            }
            builder.Add(new LubanInstallStep());
            return builder.Build();
        }

        // UnrealSharp compiles the launcher during init, so generate the registry first.
        private sealed class PluginInitStep : IPipelineStep<InitContext>
        {
            public StepResult Execute(ref InitContext context)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var project = PluginContext.Resolve(context.SetupFile);
                if (project.Engine != context.Engine)
                    throw new InvalidOperationException($"Detected plugin engine {project.Engine}, expected {context.Engine}.");
                PluginCommand.RunSync(project);
                return StepResult.Continue;
            }
        }
    }
}

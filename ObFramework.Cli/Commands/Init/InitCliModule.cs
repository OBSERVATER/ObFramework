using ObFramework.Cli.Core;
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
            if (engine == EEngineKind.Unity)
            {
                builder.Add(new UnityPackagesInitStep());
                builder.Add(new UnityEditorInitStep());
            }
            if (engine == EEngineKind.UnrealSharp)
                builder.Add(new UnrealInitStep());

            if (engine == EEngineKind.Godot)
            {
                builder.Add(new GodotEditorInitStep());
                builder.Add(new GodotTestInitStep());
            }
            builder.Add(new LubanInstallStep());
            return builder.Build();
        }
    }
}

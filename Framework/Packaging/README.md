# ObFramework

This package includes the engine-independent .NET Standard 2.1 runtime and the
core Roslyn source generator. Built-in plugins are available in
`ObFramework.Plugins.Core`.

For an engine project, install the CLI from your NuGet feed and run
`ob init --help` to choose the engine and project directory.

```sh
dotnet tool install --global ObFramework.Cli
ob init --help
```

See the [getting started guide](https://github.com/OBSERVATER/ObFramework.Docs/blob/main/docs/getting-started.md)
and [project map](https://github.com/OBSERVATER/ObFramework.Docs/blob/main/docs/architecture.md).

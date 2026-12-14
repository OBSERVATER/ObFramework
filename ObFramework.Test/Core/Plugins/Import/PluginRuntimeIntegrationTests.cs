using ObFramework.Core;
using ObFramework.Core.Plugins;
using ObFramework.Core.Plugins.Ini;

namespace ObFramework.Test.Core.Plugins.Import;

[TestFixture]
public sealed class PluginRuntimeIntegrationTests
{
    private sealed class FakeCorePlugin : IPlugin
    {
        private readonly List<string> _log;
        public bool Registered { get; private set; }

        public FakeCorePlugin(List<string> log) => _log = log;

        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            _log.Add("init:core");
            return Task.CompletedTask;
        }

        public Task StopAsync(IPluginContext plugins)
        {
            _log.Add("stop:core");
            return Task.CompletedTask;
        }
    }

    private sealed class FakeConfigurablePlugin : IPlugin, IPluginCanConfig
    {
        private readonly List<string> _log;
        public bool Registered { get; private set; }
        public string MinLevel { get; private set; } = "Info";
        public int MaxRetry { get; private set; } = 3;

        public FakeConfigurablePlugin(List<string> log) => _log = log;

        public void Configure(IReadOnlyDictionary<string, string> content)
        {
            if (content.TryGetValue("MinLevel", out var level))
                MinLevel = level;
            if (content.TryGetValue("MaxRetry", out var retry) && int.TryParse(retry, out var parsed))
                MaxRetry = parsed;
        }

        public Task InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            Assert.That(plugins.Get<FakeCorePlugin>(), Is.Not.Null);
            _log.Add($"init:diag:{MinLevel}:{MaxRetry}");
            return Task.CompletedTask;
        }

        public Task StopAsync(IPluginContext plugins)
        {
            _log.Add("stop:diag");
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task RuntimeIni_SkipsDisabled_AppliesConfig_AndRunsLifecycleInOrder()
    {
        const string ini = """
            [Meta]
            SchemaVersion=1

            [Plugin:fake.core]
            Enabled=true

            [Plugin:fake.disabled]
            Enabled=false

            [Plugin:fake.diag]
            Enabled=true
            Config.MinLevel=Error
            Config.MaxRetry=9
            """;

        var runtime = new PluginIniRuntime(ini);
        var log = new List<string>();
        var plugins = new List<IPlugin>();

        FakeCorePlugin? core = null;
        if (runtime.IsEnabled("fake.core"))
        {
            core = new FakeCorePlugin(log);
            plugins.Add(runtime.Configure("fake.core", core));
        }

        if (runtime.IsEnabled("fake.disabled"))
            Assert.Fail("Disabled plugin should not be instantiated.");

        FakeConfigurablePlugin? diag = null;
        if (runtime.IsEnabled("fake.diag"))
        {
            diag = new FakeConfigurablePlugin(log);
            plugins.Add(runtime.Configure("fake.diag", diag));
        }

        var host = new PluginHost(plugins.ToArray());
        await host.StartAsync(CancellationToken.None);
        await host.StopAsync();

        Assert.That(core, Is.Not.Null);
        Assert.That(core!.Registered, Is.True);
        Assert.That(diag, Is.Not.Null);
        Assert.That(diag!.Registered, Is.True);
        Assert.That(diag.MinLevel, Is.EqualTo("Error"));
        Assert.That(diag.MaxRetry, Is.EqualTo(9));
        Assert.That(log, Is.EqualTo(new[]
        {
            "init:core",
            "init:diag:Error:9",
            "stop:diag",
            "stop:core"
        }));
    }
}
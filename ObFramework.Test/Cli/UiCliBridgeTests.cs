using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ObFramework.Cli.Commands.Ui;
using ObFramework.Cli.Core;
using ObFramework.Cli.Deployment;
using ObFramework.Cli.Unity;
using ObFramework.Editor.Status;
using ObFramework.Plugins.Communication;
using ObFramework.Utility.Enums;

namespace ObFramework.Test.Cli;

[TestFixture]
[NonParallelizable]
public sealed class UiCliBridgeTests
{
    private string _root = null!;

    [SetUp]
    public void Create() => _root = Directory.CreateTempSubdirectory("ob-ui-cli-").FullName;

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(
        string workDir, IReadOnlyDictionary<string, string?>? env, params string[] args)
        => await RunCliWithStdinAsync(workDir, env, null, args);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliWithStdinAsync(
        string workDir, IReadOnlyDictionary<string, string?>? env, string? stdin, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            StandardInputEncoding = stdin != null ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false) : null,
            RedirectStandardInput = stdin != null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(typeof(CliModule).Assembly.Location);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["OB_ENABLE_UI"] = null;
        start.Environment["OB_PROJECT_ROOT"] = null;
        if (env != null)
        {
            foreach (var (k, v) in env)
                start.Environment[k] = v;
        }
        using var child = Process.Start(start)!;
        if (stdin != null)
        {
            try
            {
                await child.StandardInput.WriteAsync(stdin);
                child.StandardInput.Close();
            }
            catch (IOException) { }
        }
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        return (child.ExitCode, await stdout, await stderr);
    }

    private static string GetRepoFile(string part1, string part2, [CallerFilePath] string sourceFile = "")
    {
        var repoRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "..", ".."));
        return Path.Combine(repoRoot, part1, part2);
    }

    private static JsonElement ParseJson(string text) => JsonSerializer.Deserialize<JsonElement>(text.Trim());

    [Test]
    public void CliCoreDoesNotReferenceUiPlugins()
    {
        var cliAssembly = typeof(CliModule).Assembly;
        var referenced = cliAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.That(referenced, Does.Not.Contain("ObFramework.Plugins.Unity"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Plugins.Godot"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Plugins.UnrealSharp"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Adapter.Unity"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Adapter.Godot"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Adapter.UnrealSharp"));
        Assert.That(referenced, Does.Not.Contain("ObFramework.Editor.Core"));

        var coreDir = GetRepoFile("ObFramework.Cli", "Core");
        foreach (var file in Directory.EnumerateFiles(coreDir, "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.That(text, Does.Not.Contain("ObFramework.Plugins.UI"));
            Assert.That(text, Does.Not.Contain("Commands.Ui"));
            Assert.That(text, Does.Not.Contain("UiCommand"));
            Assert.That(text, Does.Not.Contain("UICliModule"));
        }

    }

    [Test]
    public async Task ActivationFollowsProjectConfigFirstThenEnvSwitchAndDefaultsOff()
    {
        File.WriteAllText(Path.Combine(_root, "project.godot"), "");

        // 1. Bare no-runtime Godot project defaults OFF.
        var def = await RunCliAsync(_root, null, "ui", "inspect");
        Assert.That(def.ExitCode, Is.Not.Zero);
        Assert.That(def.Stderr, Does.Contain(UICliModule.EnableEnvVar).And.Contain(UICliModule.PluginId));

        // Spectre.Console can style command names even when CI redirects stdout.
        static string PlainHelp(string output) => Regex.Replace(output, @"\x1B\[[0-9;:]*m", "");

        var helpOff = await RunCliAsync(_root, null, "--help");
        Assert.That(helpOff.ExitCode, Is.EqualTo(0));
        Assert.That(PlainHelp(helpOff.Stdout), Does.Not.Match(@"(?m)^\s*ui\s"));

        // 2. Explicit OB_ENABLE_UI=1 enables module on no-runtime project.
        var envOn = new Dictionary<string, string?> { [UICliModule.EnableEnvVar] = "1" };
        var helpOn = await RunCliAsync(_root, envOn, "--help");
        Assert.That(helpOn.ExitCode, Is.EqualTo(0));
        Assert.That(PlainHelp(helpOn.Stdout), Does.Match(@"(?m)^\s*ui\s"));

        var offlineEnv = await RunCliAsync(_root, envOn, "ui", "inspect", "--json");
        Assert.That(offlineEnv.ExitCode, Is.EqualTo(2));
        Assert.That(ParseJson(offlineEnv.Stdout).GetProperty("error").GetString(), Is.EqualTo("not_running"));

        // 3. Project plugins.ini Enabled=true auto-enables without OB_ENABLE_UI.
        var iniPath = Path.Combine(_root, "ObFramework", "plugins.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(iniPath)!);
        File.WriteAllText(iniPath, "[Meta]\nSchemaVersion=1\n\n[Plugin:obf.ui]\nEnabled=true\n");
        var iniOn = await RunCliAsync(_root, null, "ui", "inspect", "--json");
        Assert.That(iniOn.ExitCode, Is.EqualTo(2));
        Assert.That(ParseJson(iniOn.Stdout).GetProperty("error").GetString(), Is.EqualTo("not_running"));

        // 4. Project plugins.ini Enabled=false overrides OB_ENABLE_UI=1.
        File.WriteAllText(iniPath, "[Meta]\nSchemaVersion=1\n\n[Plugin:obf.ui]\nEnabled=false\n");
        var iniOff = await RunCliAsync(_root, envOn, "ui", "inspect");
        Assert.That(iniOff.ExitCode, Is.Not.Zero);
        Assert.That(iniOff.Stderr, Does.Contain("project config disables"));

        // 5. setup.json disabledBuiltins overrides both plugins.ini and OB_ENABLE_UI=1.
        File.WriteAllText(iniPath, "[Meta]\nSchemaVersion=1\n\n[Plugin:obf.ui]\nEnabled=true\n");
        File.WriteAllText(Path.Combine(_root, "setup.json"),
            JsonSerializer.Serialize(new
            {
                root = _root,
                modules = new { plugins = new { disabledBuiltins = new[] { "obf.ui" } } }
            }));
        var setupOff = await RunCliAsync(_root, envOn, "ui", "inspect");
        Assert.That(setupOff.ExitCode, Is.Not.Zero);
        Assert.That(setupOff.Stderr, Does.Contain("project config disables"));

        // 6. Explicit --project on a clean subdirectory must NOT inherit parent setup.json.
        var childDir = Directory.CreateDirectory(Path.Combine(_root, "IsolatedSub")).FullName;
        File.WriteAllText(Path.Combine(childDir, "project.godot"), "");
        var isolatedEnvOn = await RunCliAsync(_root, envOn, "ui", "inspect", "--project", childDir, "--json");
        Assert.That(isolatedEnvOn.ExitCode, Is.EqualTo(2));
        Assert.That(ParseJson(isolatedEnvOn.Stdout).GetProperty("error").GetString(), Is.EqualTo("not_running"));

        var nested = await RunCliAsync(childDir, envOn, "ui", "inspect", "--json");
        Assert.That(nested.ExitCode, Is.EqualTo(2), "Nested engine project must ignore parent setup.json");

        // 7. Unexplicit cwd inside a standalone Godot project subdirectory discovers parent plugins.ini.
        var standalone = Directory.CreateTempSubdirectory("ob-ui-standalone-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(standalone, "project.godot"), "");
            var sub = Directory.CreateDirectory(Path.Combine(standalone, "UI")).FullName;
            var sIni = Path.Combine(standalone, "ObFramework", "plugins.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(sIni)!);
            File.WriteAllText(sIni, "[Meta]\nSchemaVersion=1\n\n[Plugin:obf.ui]\nEnabled=true\n");
            var subAutoOn = await RunCliAsync(sub, null, "ui", "inspect", "--json");
            Assert.That(subAutoOn.ExitCode, Is.EqualTo(2));
            Assert.That(ParseJson(subAutoOn.Stdout).GetProperty("error").GetString(), Is.EqualTo("not_running"));

            // 8. Malformed plugins.ini fails closed even when OB_ENABLE_UI=1.
            File.WriteAllText(sIni, "[Plugin:obf.ui]\nEnabled=maybe\n");
            var badIni = await RunCliAsync(standalone, envOn, "ui", "inspect");
            Assert.That(badIni.ExitCode, Is.Not.Zero);
            Assert.That(badIni.Stderr, Does.Contain("project config disables"));
        }
        finally
        {
            Directory.Delete(standalone, recursive: true);
        }
    }

    [Test]
    public async Task WriteRequestsEnforceSingleUseChallengeReplayProtectionAndProofBeforeConsume()
    {
        int writes = 0;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var host = new EditorStatusHost(_root, "godot", () => "idle", (instance, handlers) =>
        {
            var bridge = new EditorUiBridgeHost(instance, (action, _, _) =>
            {
                if (action == "bind") writes++;
                return Task.FromResult(new EditorUiOperationResult(true, string.Empty,
                    $$"""{"action":"{{action}}","writes":{{writes}}}"""));
            }, TimeSpan.FromSeconds(10), () => now);
            bridge.Attach(handlers);
        });

        using var conn = new CommunicationConnection(host.Instance.Port, TimeSpan.FromSeconds(5));
        var client = new EditorUiBridgeClient(host.Instance, conn);

        // Missing challenge on write must be rejected without running handler.
        var noChallengeReq = new UiCommandRequest
        {
            Project = host.Instance.Project,
            Session = host.Instance.Session,
            Version = host.Instance.Version,
            Nonce = EditorInstance.RandomValue(),
            Challenge = string.Empty,
            Action = "bind",
            PayloadJson = "{}",
        };
        noChallengeReq.Proof = host.Instance.SignUi("ui-req", noChallengeReq.Nonce, "", "bind",
            EditorUiProtocol.HashText("{}"));
        var noChallengeReply = await conn.Call<UiCommandRequest, UiCommandReply>(noChallengeReq);
        Assert.That(noChallengeReply.Ok, Is.False);
        Assert.That(noChallengeReply.ErrorCode, Is.EqualTo("replay_rejected"));
        Assert.That(writes, Is.EqualTo(0));

        // Bad proof carrying a valid challenge must NOT burn that challenge.
        var validChallenge = await client.RequestChallengeAsync();
        var forged = EditorUiProtocol.CreateCommandRequest(host.Instance, "bind", "{}", validChallenge);
        forged.PayloadJson = """{"tampered":true}""";
        await Assert.ThrowsAsync<InvalidOperationException>(() => conn.Call<UiCommandRequest, UiCommandReply>(forged));
        Assert.That(writes, Is.EqualTo(0));

        // Legitimate request consumes challenge once; exact replay fails with replay_rejected.
        var legitimate = EditorUiProtocol.CreateCommandRequest(host.Instance, "bind", "{}", validChallenge);
        var firstReply = await conn.Call<UiCommandRequest, UiCommandReply>(legitimate);
        Assert.That(EditorUiProtocol.VerifyCommandReply(host.Instance, legitimate, firstReply), Is.True);
        Assert.That(firstReply.Ok, Is.True);
        Assert.That(writes, Is.EqualTo(1));

        var replayReply = await conn.Call<UiCommandRequest, UiCommandReply>(legitimate);
        Assert.That(replayReply.Ok, Is.False);
        Assert.That(replayReply.ErrorCode, Is.EqualTo("replay_rejected"));
        Assert.That(writes, Is.EqualTo(1));

        // Expired challenge is rejected.
        var expiring = await client.RequestChallengeAsync();
        now = now.AddSeconds(11);
        var expiredReply = await client.SendAsync("generate", "{}", expiring);
        Assert.That(expiredReply.Ok, Is.False);
        Assert.That(expiredReply.ErrorCode, Is.EqualTo("replay_rejected"));

        // Evicted challenge fails closed (never allows replay).
        var oldest = await client.RequestChallengeAsync();
        for (int i = 0; i < EditorUiProtocol.MaxPendingChallenges; i++)
            await client.RequestChallengeAsync();
        var evictedReply = await client.SendAsync("bind", "{}", oldest);
        Assert.That(evictedReply.Ok, Is.False);
        Assert.That(evictedReply.ErrorCode, Is.EqualTo("replay_rejected"));
        Assert.That(writes, Is.EqualTo(1));
    }

    [Test]
    public async Task CliCompletesLoopOverIpcAndReportsValidationConflictAndUnsupportedEngine()
    {
        string currentHash = "hash-0";
        string? lastBindingMember = null;
        string? lastFormat = null;
        bool failValidation = false;

        using (var host = new EditorStatusHost(_root, "godot", () => "idle", (instance, handlers) =>
        {
            var bridge = new EditorUiBridgeHost(instance, (action, payload, _) =>
            {
                var doc = JsonNode.Parse(payload) as JsonObject ?? new JsonObject();
                if (action == "inspect")
                {
                    return Task.FromResult(new EditorUiOperationResult(true, string.Empty,
                        JsonSerializer.Serialize(new
                        {
                            scenePath = "res://Test.tscn",
                            windowPath = ".",
                            hasMetadata = lastBindingMember != null,
                            configHash = currentHash,
                            config = new { bindings = lastBindingMember == null ? Array.Empty<object>() : new[] { new { nodePath = "Title", memberName = lastBindingMember } } },
                            nodes = new[] { new { nodePath = "Title", controlType = "Label", bound = lastBindingMember != null } },
                        })));
                }
                if (action == "bind")
                {
                    var expected = doc["expectedConfigHash"]?.GetValue<string>();
                    if (expected != currentHash)
                        return Task.FromResult(new EditorUiOperationResult(false, "conflict", """{"message":"stale hash"}"""));
                    if (doc["scenePath"]?.GetValue<string>() != "res://Test.tscn" || doc["windowPath"]?.GetValue<string>() != ".")
                        throw new InvalidOperationException("Write must target the inspected window.");
                    if (failValidation)
                        return Task.FromResult(new EditorUiOperationResult(false, "validation_failed", """{"message":"missing node","diagnostics":[{"severity":"Error","code":"OBFD105","target":"Title","message":"missing"}]}"""));
                    var op = (doc["operations"] as JsonArray)?[0] as JsonObject;
                    lastFormat = op?["format"]?.GetValue<string>();
                    lastBindingMember = op?["memberName"]?.GetValue<string>();
                    currentHash = "hash-1";
                    return Task.FromResult(new EditorUiOperationResult(true, string.Empty,
                        JsonSerializer.Serialize(new { scenePath = "res://Test.tscn", windowPath = ".", applied = true, saved = true, configHash = currentHash })));
                }
                if (action == "generate")
                {
                    return Task.FromResult(new EditorUiOperationResult(true, string.Empty,
                        """{"scenePath":"res://Test.tscn","windowPath":".","writtenCount":4,"keptCount":0,"configHash":"hash-1"}"""));
                }
                if (action != "validate")
                    throw new InvalidOperationException($"Unexpected UI action: {action}");
                return Task.FromResult(new EditorUiOperationResult(true, string.Empty,
                    """{"scenePath":"res://Test.tscn","windowPath":".","warningCount":0,"diagnostics":[],"configHash":"hash-1"}"""));
            });
            bridge.Attach(handlers);
        }))
        {
            var secret = host.Instance.Secret;
            var env = new Dictionary<string, string?> { [UICliModule.EnableEnvVar] = "1" };

            var inspect = await RunCliAsync(_root, env, "ui", "inspect", "--project", _root, "--json");
            Assert.That(inspect.ExitCode, Is.EqualTo(0));
            Assert.That(inspect.Stdout + inspect.Stderr, Does.Not.Contain(secret));
            Assert.That(ParseJson(inspect.Stdout).GetProperty("configHash").GetString(), Is.EqualTo("hash-0"));

            var specDir = _root;
            var conflictSpec = Path.Combine(specDir, "conflict.json");
            File.WriteAllText(conflictSpec, """{"expectedConfigHash":"wrong","operations":[{"op":"add","nodePath":"Title","memberName":"Title"}]}""");
            var conflict = await RunCliAsync(_root, env, "ui", "bind", "--project", _root,
                "--spec", conflictSpec, "--json");
            Assert.That(conflict.ExitCode, Is.EqualTo(7));
            Assert.That(ParseJson(conflict.Stdout).GetProperty("error").GetString(), Is.EqualTo("conflict"));

            // Differently-cased ExpectedConfigHash must NOT be silently overwritten with current hash.
            var pascalConflict = Path.Combine(specDir, "conflict-pascal.json");
            File.WriteAllText(pascalConflict, """{"ExpectedConfigHash":"wrong","operations":[{"op":"add","nodePath":"Title","memberName":"Title"}]}""");
            var conflictPascal = await RunCliAsync(_root, env, "ui", "bind", "--project", _root,
                "--spec", pascalConflict, "--json");
            Assert.That(conflictPascal.ExitCode, Is.EqualTo(7));
            Assert.That(ParseJson(conflictPascal.Stdout).GetProperty("error").GetString(), Is.EqualTo("conflict"));

            // Duplicate differently-cased keys and wrong value types must return exit code 1.
            var badTypes = await RunCliWithStdinAsync(_root, env, """{"scenePath":123}""",
                "ui", "bind", "--project", _root, "--spec=-", "--json");
            Assert.That(badTypes.ExitCode, Is.EqualTo(1));
            Assert.That(ParseJson(badTypes.Stdout).GetProperty("error").GetString(), Is.EqualTo("invalid_arguments"));

            var dupCase = await RunCliWithStdinAsync(_root, env, """{"expectedConfigHash":"a","ExpectedConfigHash":"b"}""",
                "ui", "bind", "--project", _root, "--spec=-", "--json");
            Assert.That(dupCase.ExitCode, Is.EqualTo(1));

            var tooLarge = new string('x', EditorUiProtocol.MaxPayloadChars + 16);
            var overLimit = await RunCliWithStdinAsync(_root, env,
                JsonSerializer.Serialize(new { context = new { @namespace = tooLarge } }),
                "ui", "bind", "--project", _root, "--spec=-", "--json");
            Assert.That(overLimit.ExitCode, Is.EqualTo(1));
            Assert.That(ParseJson(overLimit.Stdout).GetProperty("error").GetString(), Is.EqualTo("invalid_arguments"));

            // Valid stdin spec (including UTF-8 BOM and non-ASCII text) works identically to file spec.
            var bindFromStdin = await RunCliWithStdinAsync(_root, env,
                "\uFEFF" + """{"operations":[{"op":"add","nodePath":"Title","memberName":"Title","format":"标题: {0}"}]}""",
                "ui", "bind", "--project", _root, "--spec=-", "--json");
            Assert.That(bindFromStdin.ExitCode, Is.EqualTo(0));
            Assert.That(lastBindingMember, Is.EqualTo("Title"));
            Assert.That(lastFormat, Is.EqualTo("标题: {0}"));
            lastBindingMember = null;
            currentHash = "hash-0";

            var bindSpec = Path.Combine(specDir, "bind.json");
            File.WriteAllText(bindSpec, """{"operations":[{"op":"add","nodePath":"Title","memberName":"Title"}]}""");

            failValidation = true;
            var invalid = await RunCliAsync(_root, env, "ui", "bind", "--project", _root,
                "--spec", bindSpec, "--json");
            Assert.That(invalid.ExitCode, Is.EqualTo(8), $"stdout={invalid.Stdout} stderr={invalid.Stderr}");
            Assert.That(ParseJson(invalid.Stdout).GetProperty("error").GetString(), Is.EqualTo("validation_failed"));
            Assert.That(lastBindingMember, Is.Null);

            failValidation = false;
            var bind = await RunCliAsync(_root, env, "ui", "bind", "--project", _root,
                "--spec", bindSpec, "--json");
            Assert.That(bind.ExitCode, Is.EqualTo(0));
            Assert.That(bind.Stdout + bind.Stderr, Does.Not.Contain(secret));
            Assert.That(lastBindingMember, Is.EqualTo("Title"));

            var genSpec = Path.Combine(specDir, "gen.json");
            File.WriteAllText(genSpec, """{"expectedConfigHash":"hash-1"}""");
            var generate = await RunCliAsync(_root, env, "ui", "generate", "--project", _root,
                "--spec", genSpec, "--json");
            Assert.That(generate.ExitCode, Is.EqualTo(0));
            Assert.That(ParseJson(generate.Stdout).GetProperty("writtenCount").GetInt32(), Is.EqualTo(4));

            var validate = await RunCliAsync(_root, env, "ui", "validate", "--project", _root, "--json");
            Assert.That(validate.ExitCode, Is.EqualTo(0));

            var badArg = await RunCliAsync(_root, env, "ui", "bind", "--project", _root, "--json");
            Assert.That(badArg.ExitCode, Is.EqualTo(1));
            var badInspect = await RunCliAsync(_root, env, "ui", "inspect", "--project", _root, "--spec", bindSpec, "--json");
            Assert.That(badInspect.ExitCode, Is.EqualTo(1));
        }

        // Editor without UI bridge routes (e.g. Unity today) fails cleanly with exit code 9.
        using (var statusOnly = new EditorStatusHost(_root, "unity", () => "idle"))
        {
            var unsupported = await RunCliAsync(_root,
                new Dictionary<string, string?> { [UICliModule.EnableEnvVar] = "1" },
                "ui", "inspect", "--project", _root, "--json");
            Assert.That(unsupported.ExitCode, Is.EqualTo(9));
            Assert.That(ParseJson(unsupported.Stdout).GetProperty("error").GetString(), Is.EqualTo("unsupported_engine"));
        }
    }

    [Test]
    public void NoRuntimeGodotInstallDisablesUiBridgeThroughUnmodifiedInstaller()
    {
        File.WriteAllText(Path.Combine(_root, "project.godot"), "");
        var version = UnityPackageInstaller.DefaultVersion;
        var cache = Directory.CreateDirectory(Path.Combine(_root, ".obf", "editor-packages"));
        using (var zip = ZipFile.Open(Path.Combine(cache.FullName, $"ObFramework.Editor.Godot.{version}.zip"), ZipArchiveMode.Create))
        {
            void Add(string path, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
            Add("editor.json", $$"""{"engine":"Godot","version":"{{version}}"}""");
            Add("addons/obf/plugin.cfg", $"[plugin]\nversion=\"{version}\"\nscript=\"ObfGodotEditor.cs\"\n");
            Add("addons/obf/ObfGodotEditor.cs", "#if TOOLS\nclass ObfGodotEditor {}\n#endif\n");
            Add("addons/obf/ObfEditorStatus.cs", "#if TOOLS\nclass EditorStatusHost {}\nclass EditorUiBridgeHost {}\n#endif\n");
            Add("addons/obf/ObfGodotUiBridge.cs", "#if TOOLS\nclass GodotUiControlResolver {}\n#endif\n");
            foreach (string type in new[] { "EditorNaming", "UIRegistryEmitter", "UIRegistryResolvedEntry", "UISetupPaths" })
                Add($"addons/obf/Core/{type}.cs", $"#if TOOLS\nclass {type} {{}}\n#endif\n");
            Add("obf-ui.example.json", "{}");
        }

        EditorPackageInstaller.Run(_root, EEngineKind.Godot, "install", status: false);
        var status = File.ReadAllText(Path.Combine(_root, "addons", "obf", "ObfEditorStatus.cs"));
        Assert.That(status, Does.Not.Contain("EditorStatusHost").And.Not.Contain("EditorUiBridgeHost"));
        Assert.That(File.ReadAllText(Path.Combine(_root, "addons", "obf", "ObfGodotEditor.cs")),
            Does.StartWith("#define OBF_NO_EDITOR_STATUS"));
        Assert.That(File.ReadAllText(Path.Combine(_root, "addons", "obf", "ObfGodotUiBridge.cs")),
            Does.Contain("GodotUiControlResolver").And.Not.Contain("EditorUiBridgeHost"));
    }
}

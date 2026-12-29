using System.Diagnostics;
using System.Text.Json;
using ObFramework.Cli.Core;
using ObFramework.Editor.Status;

namespace ObFramework.Test.Cli;

[TestFixture]
[NonParallelizable]
public sealed class EditorStatusTests
{
    private string _root = null!;
    private string Records => EditorInstance.DirectoryPath(_root);

    [SetUp]
    public void Create() => _root = Directory.CreateTempSubdirectory("ob editor ").FullName;

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, recursive: true);

    private static async Task<JsonElement> Status(string root, int expected, string? session = null, string? secret = null)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            ArgumentList = { typeof(CliModule).Assembly.Location, "editor", "status", "--json", "--project", root }
        };
        if (session != null)
        {
            start.ArgumentList.Add("--session");
            start.ArgumentList.Add(session);
        }
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        var text = (await stdout).Trim();
        var diagnostics = await stderr;
        if (secret != null)
            Assert.That((text + diagnostics).Contains(secret, StringComparison.Ordinal), Is.False, "Credential in command output.");
        Assert.That(diagnostics.Length, Is.Zero);
        Assert.That(child.ExitCode, Is.EqualTo(expected));
        var json = JsonSerializer.Deserialize<JsonElement>(text);
        Assert.That(json.GetProperty("ok").GetBoolean(), Is.EqualTo(expected == 0));
        Assert.That(json.EnumerateObject().Select(x => x.Name),
            Is.SubsetOf(new[] { "ok", "engine", "session", "state", "error", "sessions" }));
        return json;
    }

    [Test]
    public async Task ShortLivedCliReadsEditorTransitionsAndRestart()
    {
        Assert.That((await Status(_root, 2)).GetProperty("error").GetString(), Is.EqualTo("not_running"));
        Assert.That(Directory.Exists(Records), Is.False);
        string phase = "idle";
        string first;
        using (var host = new EditorStatusHost(_root, "unity", () => Volatile.Read(ref phase)))
        {
            first = host.Instance.Session;
            Assert.That(File.Exists(Path.Combine(Records, ".gitignore")), Is.True);
            Assert.That(Directory.GetFiles(Records, "*.tmp"), Is.Empty);
            foreach (var next in new[] { "idle", "playing", "idle", "compiling", "reloading" })
            {
                Volatile.Write(ref phase, next);
                var reply = await Status(_root, 0, secret: host.Instance.Secret);
                Assert.That(reply.GetProperty("engine").GetString(), Is.EqualTo("unity"));
                Assert.That(reply.GetProperty("session").GetString(), Is.EqualTo(first));
                Assert.That(reply.GetProperty("state").GetString(), Is.EqualTo(next));
            }
        }
        Assert.That(Directory.GetFiles(Records, "*.json"), Is.Empty);
        using var restarted = new EditorStatusHost(_root, "unity", () => "idle");
        Assert.That(restarted.Instance.Session, Is.Not.EqualTo(first));
        await Status(_root, 2, first);
        await Status(_root, 0, restarted.Instance.Session);
    }

    [Test]
    public async Task MultipleInstancesAndDifferentProjectsAreExplicitlyScoped()
    {
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        using var a = new EditorStatusHost(_root, "godot", () => "idle");
        using var b = new EditorStatusHost(_root, "godot", () => "playing");
        using var c = new EditorStatusHost(other, "unity", () => "compiling");
        Assert.That(new[] { a.Instance.Port, b.Instance.Port, c.Instance.Port }, Is.Unique);
        var ambiguous = await Status(_root, 3, secret: a.Instance.Secret);
        Assert.That(ambiguous.GetProperty("error").GetString(), Is.EqualTo("multiple_instances"));
        Assert.That(ambiguous.GetProperty("sessions").EnumerateArray().Select(x => x.GetString()),
            Is.EquivalentTo(new[] { a.Instance.Session, b.Instance.Session }));
        var selected = await Status(_root, 0, b.Instance.Session);
        Assert.That(selected.GetProperty("state").GetString(), Is.EqualTo("playing"));
        Assert.That(selected.GetProperty("engine").GetString(), Is.EqualTo("godot"));
        Assert.That((await Status(other, 0)).GetProperty("session").GetString(), Is.EqualTo(c.Instance.Session));
        await Status(_root, 2, c.Instance.Session);
        await Status(_root, 1, "invalid");
    }

    [Test]
    public async Task StalePidIsPrunedButLiveUnreachableRecordIsPreserved()
    {
        using var host = new EditorStatusHost(_root, "godot", () => "idle");
        var instance = host.Instance;
        var path = Path.Combine(Records, instance.Session + ".json");
        host.Dispose();
        File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(instance));
        await Status(_root, 5, secret: instance.Secret);
        Assert.That(File.Exists(path), Is.True);
        instance.Pid = int.MaxValue;
        File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(instance));
        await Status(_root, 2);
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public async Task DisconnectDuringDispatchLeavesNoSessionAndDoesNotReusePriorResponse()
    {
        using var resume = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new EditorStatusHost(_root, "godot", () =>
        {
            entered.TrySetResult();
            resume.Wait(TimeSpan.FromSeconds(5));
            return "idle";
        });

        var instance = host.Instance;
        var first = instance.CreateRequest();
        var reply = instance.Respond(first, () => "idle");
        Assert.That(instance.Verify(first, reply), Is.True);
        Assert.That(instance.Verify(instance.CreateRequest(), reply), Is.False);

        var pending = Status(_root, 5, instance.Session, instance.Secret);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
            host.Dispose();
        }
        finally { resume.Set(); }
        Assert.That((await pending).GetProperty("error").GetString(), Is.EqualTo("unreachable"));
        Assert.That(Directory.GetFiles(Records, "*.json"), Is.Empty);
    }

    [Test]
    public async Task WrongProjectProtocolSessionCredentialAndPeerNeverReturnStatus()
    {
        using var host = new EditorStatusHost(_root, "unity", () => "idle");
        using var other = new EditorStatusHost(_root, "unity", () => "playing");
        var source = host.Instance;
        var path = Path.Combine(Records, source.Session + ".json");
        var original = File.ReadAllText(path);
        async Task Reject(Action<EditorInstance> change, int code)
        {
            var invalid = Newtonsoft.Json.JsonConvert.DeserializeObject<EditorInstance>(original)!;
            change(invalid);
            File.WriteAllText(path, Newtonsoft.Json.JsonConvert.SerializeObject(invalid));
            await Status(_root, code, source.Session, invalid.Secret);
            Assert.That(File.Exists(path), Is.True);
        }
        await Reject(x => x.Project = "foreign", 4);
        await Reject(x => x.Version++, 4);
        await Reject(x => x.Session = Guid.NewGuid().ToString("N"), 4);
        await Reject(x => x.Secret = EditorInstance.RandomValue(), 5);
        await Reject(x => x.Port = other.Instance.Port, 5);
        File.WriteAllText(path, "{");
        await Status(_root, 4, source.Session);
        File.WriteAllText(path, original);
        await Status(_root, 0, source.Session);
    }
}

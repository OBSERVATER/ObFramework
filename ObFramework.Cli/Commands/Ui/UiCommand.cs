using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ObFramework.Cli.Commands.Editor;
using ObFramework.Editor.Status;
using ObFramework.Plugins.Communication;
using Spectre.Console.Cli;
using JsonException = System.Text.Json.JsonException;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace ObFramework.Cli.Commands.Ui;

internal sealed class UiCommand : AsyncCommand<UiCommand.Settings>
{
    internal sealed class Settings : CommandSettings
    {
        [Description("inspect, bind, generate, or validate.")]
        [CommandArgument(0, "<action>")] public string Action { get; init; } = "";
        [CommandOption("--project <PATH>")] public string? Project { get; init; }
        [CommandOption("--session <ID>")] public string? Session { get; init; }
        [CommandOption("--scene <RES_PATH>")] public string? Scene { get; init; }
        [CommandOption("--window <NODE_PATH>")] public string? Window { get; init; }
        [Description("JSON request file path, or 'stdin' (or --spec=-) to read stdin (required for bind, optional for generate).")]
        [CommandOption("--spec <FILE>")] public string? Spec { get; init; }
        [CommandOption("--json")] public bool Json { get; init; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var action = settings.Action.Trim().ToLowerInvariant();
        if (action is not ("inspect" or "bind" or "generate" or "validate"))
            return EmitError(settings.Json, action, 1, "invalid_arguments",
                "Use: ob ui <inspect|bind|generate|validate> [--project <PATH>] [--session <ID>] [--scene <RES_PATH>] [--window <NODE_PATH>] [--spec <FILE|->] [--json].");

        try
        {
            if (settings.Session != null && !Guid.TryParseExact(settings.Session, "N", out _))
                return EmitError(settings.Json, action, 1, "invalid_arguments", "Invalid --session value.");

            JsonObject payload;
            try
            {
                payload = BuildPayload(action, settings);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or JsonException or UnauthorizedAccessException)
            {
                return EmitError(settings.Json, action, 1, "invalid_arguments", ex.Message);
            }

            var (root, activation) = UICliModule.ResolveProject(settings.Project);
            if (activation is UiModuleActivationState.DisabledByProject or UiModuleActivationState.DisabledByDefault)
                return EmitError(settings.Json, action, 1, "disabled", UICliModule.GetDisabledUsageMessage(activation));
            if (root == null)
                return EmitError(settings.Json, action, 1, "invalid_arguments", "Project directory does not exist.");

            var discovery = await EditorDiscovery.FindLiveAsync(root, settings.Session, cancellationToken);
            if (discovery.ExitCode != 0 || discovery.Instance == null)
                return EmitError(settings.Json, action, discovery.ExitCode, discovery.ErrorCode,
                    discovery.ErrorCode == "multiple_instances"
                        ? "Multiple editor instances are running. Specify --session."
                        : $"Editor unavailable: {discovery.ErrorCode}.",
                    sessions: discovery.Sessions);

            using var connection = new CommunicationConnection(discovery.Instance.Port, TimeSpan.FromSeconds(15));
            var client = new EditorUiBridgeClient(discovery.Instance, connection);

            if (action == "bind" && payload["expectedConfigHash"] == null)
            {
                // Snapshot current hash before issuing the write challenge.
                var inspectPayload = JsonSerializer.Serialize(new
                {
                    scenePath = payload["scenePath"]?.GetValue<string>(),
                    windowPath = payload["windowPath"]?.GetValue<string>(),
                    openScene = payload["openScene"]?.GetValue<bool>() ?? false,
                }, JsonOptions);
                var inspectReply = await client.SendAsync("inspect", inspectPayload, ct: cancellationToken);
                if (!inspectReply.Ok)
                    return EmitBridgeReply(settings.Json, action, inspectReply);
                // The active scene may change between the two RPCs. A hash alone does not
                // distinguish windows with identical metadata (notably two new windows).
                var inspected = JsonNode.Parse(inspectReply.PayloadJson);
                if (inspected?["configHash"]?.GetValue<string>() is not string hash ||
                    inspected["scenePath"]?.GetValue<string>() is not string scene ||
                    inspected["windowPath"]?.GetValue<string>() is not string window)
                    return EmitError(settings.Json, action, 5, "unreachable", "Incomplete editor response.");
                payload["expectedConfigHash"] = hash;
                payload["scenePath"] = scene;
                payload["windowPath"] = window;
                payload["openScene"] = false;
            }

            var payloadJson = payload.ToJsonString(JsonOptions);
            if (payloadJson.Length > EditorUiProtocol.MaxPayloadChars)
                return EmitError(settings.Json, action, 1, "invalid_arguments", "Request payload exceeds size limit.");

            string? challenge = null;
            if (EditorUiProtocol.IsWriteAction(action))
                challenge = await client.RequestChallengeAsync(cancellationToken);

            var reply = await client.SendAsync(action, payloadJson, challenge, cancellationToken);
            return EmitBridgeReply(settings.Json, action, reply);
        }
        catch (OperationCanceledException)
        {
            return EmitError(settings.Json, action, 1, "cancelled", "Operation cancelled.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("No handler registered", StringComparison.Ordinal))
        {
            return EmitError(settings.Json, action, 9, "unsupported_engine",
                "The running editor does not expose the UI CLI bridge.");
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or IOException)
        {
            return EmitError(settings.Json, action, 5, "unreachable", "Failed to communicate with the running editor.");
        }
    }

    private static JsonObject BuildPayload(string action, Settings settings)
    {
        if (action is "inspect" or "validate")
        {
            if (settings.Spec != null)
                throw new ArgumentException($"Action '{action}' does not accept --spec.");
            var target = new JsonObject();
            if (settings.Scene != null) target["scenePath"] = settings.Scene;
            if (settings.Window != null) target["windowPath"] = settings.Window;
            return target;
        }

        if (action == "bind" && string.IsNullOrWhiteSpace(settings.Spec))
            throw new ArgumentException("Action 'bind' requires --spec <FILE|->.");

        JsonObject payload;
        if (settings.Spec != null)
        {
            var text = settings.Spec is "-" || settings.Spec.Equals("stdin", StringComparison.OrdinalIgnoreCase)
                ? ReadStdinBounded(EditorUiProtocol.MaxPayloadChars)
                : ReadBoundedFile(settings.Spec, EditorUiProtocol.MaxPayloadChars);
            text = text.TrimStart('\uFEFF');
            payload = JsonNode.Parse(text) as JsonObject
                ?? throw new ArgumentException("Spec must be a JSON object.");
            NormalizeAndValidateKnownKeys(payload);
        }
        else
        {
            payload = new JsonObject();
        }

        if (settings.Scene != null)
        {
            payload["scenePath"] = settings.Scene;
        }
        if (settings.Window != null)
        {
            payload["windowPath"] = settings.Window;
        }
        if (payload.ToJsonString(JsonOptions).Length > EditorUiProtocol.MaxPayloadChars)
            throw new ArgumentException("Request payload exceeds size limit.");
        return payload;
    }

    private static string ReadStdinBounded(int maxChars)
    {
        using var stream = Console.OpenStandardInput();
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return ReadBounded(reader, maxChars);
    }

    private static string ReadBoundedFile(string path, int maxChars)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException($"Spec file not found: '{path}'.", path);
        // UTF-8 uses at most 4 bytes per char.
        if (info.Length > (long)maxChars * 4)
            throw new ArgumentException("Spec file exceeds size limit.");
        using var reader = new StreamReader(path);
        return ReadBounded(reader, maxChars);
    }

    private static string ReadBounded(TextReader reader, int maxChars)
    {
        var sb = new System.Text.StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (sb.Length + read > maxChars)
                throw new ArgumentException("Spec input exceeds size limit.");
            sb.Append(buffer, 0, read);
        }
        return sb.ToString();
    }

    private static void NormalizeAndValidateKnownKeys(JsonObject payload)
    {
        NormalizeStringOrNull(payload, "expectedConfigHash");
        NormalizeStringOrNull(payload, "scenePath");
        NormalizeStringOrNull(payload, "windowPath");
        NormalizeBool(payload, "openScene");
        NormalizeBool(payload, "saveScene");
        NormalizeBool(payload, "dryRun");
    }

    private static string? FindAndCanonicalize(JsonObject payload, string canonicalKey)
    {
        var matches = payload.Where(p => string.Equals(p.Key, canonicalKey, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Key).ToList();
        if (matches.Count == 0)
            return null;
        if (matches.Count > 1)
            throw new ArgumentException($"Duplicate keys differing only in case for '{canonicalKey}'.");
        var existingKey = matches[0];
        if (!string.Equals(existingKey, canonicalKey, StringComparison.Ordinal))
        {
            var value = payload[existingKey]?.DeepClone();
            payload.Remove(existingKey);
            payload[canonicalKey] = value;
        }
        return canonicalKey;
    }

    private static void NormalizeStringOrNull(JsonObject payload, string canonicalKey)
    {
        if (FindAndCanonicalize(payload, canonicalKey) == null)
            return;
        var node = payload[canonicalKey];
        if (node == null)
            return;
        if (node is not JsonValue value || !value.TryGetValue<string>(out _))
            throw new ArgumentException($"Field '{canonicalKey}' must be a string or null.");
    }

    private static void NormalizeBool(JsonObject payload, string canonicalKey)
    {
        if (FindAndCanonicalize(payload, canonicalKey) == null)
            return;
        var node = payload[canonicalKey];
        if (node is not JsonValue value || !value.TryGetValue<bool>(out _))
            throw new ArgumentException($"Field '{canonicalKey}' must be a boolean.");
    }

    private static int EmitBridgeReply(bool json, string action, UiCommandReply reply)
    {
        var exitCode = reply.Ok ? 0 : MapExitCode(reply.ErrorCode);
        JsonObject payload;
        try
        {
            payload = JsonNode.Parse(reply.PayloadJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            payload = new JsonObject();
        }

        if (json)
        {
            var output = new JsonObject
            {
                ["ok"] = reply.Ok,
                ["action"] = action,
                ["engine"] = reply.Engine,
                ["session"] = reply.Session,
            };
            if (!reply.Ok)
            {
                output["error"] = reply.ErrorCode;
                output["exitCode"] = exitCode;
            }
            foreach (var kv in payload)
            {
                if (output.ContainsKey(kv.Key)) continue;
                output[kv.Key] = kv.Value?.DeepClone();
            }
            Console.WriteLine(output.ToJsonString(JsonOptions));
            return exitCode;
        }

        var message = payload["message"]?.GetValue<string>();
        if (reply.Ok)
        {
            Console.WriteLine(FormatHumanSuccess(action, payload));
        }
        else
        {
            Console.Error.WriteLine($"ui {action} failed ({reply.ErrorCode}): {message ?? "unknown error"}");
            if (payload["diagnostics"] is JsonArray diagnostics)
            {
                foreach (var diag in diagnostics)
                {
                    if (diag is JsonObject d)
                        Console.Error.WriteLine($"  [{d["severity"]}] {d["code"]} {d["target"]}: {d["message"]}");
                }
            }
        }
        return exitCode;
    }

    private static string FormatHumanSuccess(string action, JsonObject payload)
    {
        var scene = payload["scenePath"]?.GetValue<string>() ?? "";
        var window = payload["windowPath"]?.GetValue<string>() ?? ".";
        var hash = payload["configHash"]?.GetValue<string>() ?? "";
        return action switch
        {
            "inspect" => $"inspect {scene}#{window} bindings={((payload["config"]?["bindings"] as JsonArray)?.Count ?? 0)} nodes={((payload["nodes"] as JsonArray)?.Count ?? 0)} hash={hash}",
            "bind" => $"bind {scene}#{window} applied={payload["applied"]} saved={payload["saved"]} hash={hash}",
            "generate" => $"generate {scene}#{window} written={payload["writtenCount"]} kept={payload["keptCount"]}",
            "validate" => $"validate {scene}#{window} ok (warnings={payload["warningCount"]})",
            _ => $"{action} ok",
        };
    }

    private static int MapExitCode(string errorCode) => errorCode switch
    {
        "invalid_arguments" or "invalid_request" => 1,
        "replay_rejected" => 6,
        "conflict" => 7,
        "validation_failed" or "missing_scene" or "scene_not_open" or "no_open_scene" or "missing_window"
            or "unsaved_scene" or "missing_metadata" or "invalid_metadata" or "missing_binding" => 8,
        _ => 9,
    };

    private static int EmitError(bool json, string action, int exitCode, string errorCode, string message,
        string[]? sessions = null)
    {
        if (json)
        {
            var obj = new JsonObject
            {
                ["ok"] = false,
                ["action"] = action,
                ["error"] = errorCode,
                ["message"] = message,
                ["exitCode"] = exitCode,
            };
            if (sessions != null)
            {
                var arr = new JsonArray();
                foreach (var s in sessions) arr.Add(s);
                obj["sessions"] = arr;
            }
            Console.WriteLine(obj.ToJsonString(JsonOptions));
        }
        else
        {
            var suffix = sessions == null ? "" : $" Use --session with one of {string.Join(", ", sessions)}";
            Console.Error.WriteLine($"ui {action} failed ({errorCode}): {message}{suffix}");
        }
        return exitCode;
    }
}

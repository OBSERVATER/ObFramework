using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ObFramework.Cli.Commands.Proto;

internal static class Protoc
{
    internal static string Find(string? explicitPath)
    {
        var configured = explicitPath ?? Environment.GetEnvironmentVariable("OB_PROTOC");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!File.Exists(configured))
                throw new FileNotFoundException($"protoc executable not found: {configured}");
            return Path.GetFullPath(configured);
        }

        var executable = OperatingSystem.IsWindows() ? "protoc.exe" : "protoc";
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            var path = Path.Combine(folder.Trim('"'), executable);
            if (File.Exists(path)) return Path.GetFullPath(path);
        }

        var platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macosx" : "linux";
        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var home = Environment.GetEnvironmentVariable(OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME") ??
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(home, ".nuget", "packages");
        var tools = Path.Combine(cache, "grpc.tools");
        if (Directory.Exists(tools))
        {
            foreach (var folder in Directory.EnumerateDirectories(tools).OrderByDescending(
                         path => Version.TryParse(Path.GetFileName(path), out var version) ? version : null))
            {
                var path = Path.Combine(folder, "tools", $"{platform}_{architecture}", executable);
                if (File.Exists(path)) return Path.GetFullPath(path);
            }
        }
        throw new FileNotFoundException("Missing protoc. Pass --protoc <executable>, set OB_PROTOC, or install protoc on PATH or in the Grpc.Tools cache.");
    }

    internal static string Prepare(string executable, string scratch)
    {
        // NuGet can unpack Grpc.Tools without the Unix execute bit. Do not mutate its shared cache.
        if (!OperatingSystem.IsWindows() &&
            Path.GetDirectoryName(executable)?.Split(Path.DirectorySeparatorChar).Contains("grpc.tools") == true &&
            (File.GetUnixFileMode(executable) & UnixFileMode.UserExecute) == 0)
        {
            string copy = Path.Combine(scratch, "protoc");
            File.Copy(executable, copy);
            File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            return copy;
        }
        return executable;
    }

    internal static IEnumerable<string> Includes(string executable)
    {
        var bin = Path.GetDirectoryName(executable)!;
        // Official protoc archive and Grpc.Tools have different header layouts.
        foreach (var relative in new[] { "../include", "../../build/native/include" })
        {
            var path = Path.GetFullPath(relative, bin);
            if (File.Exists(Path.Combine(path, "google/protobuf/descriptor.proto"))) yield return path;
        }
    }

    internal static async Task<string> Run(string executable, IEnumerable<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo(executable)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start protoc.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var diagnostics = (await errors).Trim();
        var result = (await output).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"protoc failed ({process.ExitCode}): {diagnostics} {result}");
        if (diagnostics.Length != 0) Console.Error.WriteLine(diagnostics);
        return result;
    }

    internal static async Task<string> VersionString(string executable, CancellationToken ct)
    {
        var version = await Run(executable, ["--version"], ct);
        const string prefix = "libprotoc ";
        if (!version.StartsWith(prefix, StringComparison.Ordinal) ||
            !Version.TryParse(version[prefix.Length..].Split('-')[0], out var parsed) || parsed < new Version(3, 15))
            throw new InvalidOperationException($"Expected protoc 3.15 or later, got '{version}'.");
        return version;
    }
}

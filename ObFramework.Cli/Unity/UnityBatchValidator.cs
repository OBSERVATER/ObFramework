namespace ObFramework.Cli.Unity;

internal static class UnityBatchValidator
{
    public static void Run(string editor, string root, string log, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        // A previous successful run must never satisfy this invocation.
        // Windows may briefly retain the previous batch's write handle on immediate retries.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.WriteAllText(log, string.Empty);
                break;
            }
            catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 32 && attempt < 50)
            {
                if (cancellationToken.WaitHandle.WaitOne(100)) cancellationToken.ThrowIfCancellationRequested();
            }
        }
        ToolProcess.Run(editor, ["-batchmode", "-nographics", "-quit", "-projectPath", root, "-logFile", log],
            root, cancellationToken, TimeSpan.FromMinutes(10));

        // Unity helper processes can still hold the log open after the editor exits.
        using var stream = File.Open(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        VerifyLog(reader);
    }

    internal static void VerifyLog(TextReader reader)
    {
        var completed = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.Contains("Scripts have compiler errors.", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Aborting batchmode due to failure", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unity reported a batch import or compilation failure.");
            if (line.Trim() == "Exiting batchmode successfully now!") completed = true;
        }
        if (!completed) throw new InvalidOperationException("Unity did not confirm successful batch completion.");
    }
}

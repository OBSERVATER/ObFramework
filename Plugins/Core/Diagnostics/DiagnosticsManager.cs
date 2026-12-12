using System;
using System.IO;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace ObFramework.Integrated.Diagnostics
{
    internal sealed class DiagnosticsManager
    {
        private ILogger? _logger;
        private Logger? _ownedLogger;

        internal void Initialize(string outputDirectory,LogEventLevel lvl, ILogEventSink? extraSink,
            long fileSizeLimitBytes = 10L * 1024 * 1024, int retainedFileCountLimit = 10)
        {
            if (fileSizeLimitBytes <= 0) throw new ArgumentOutOfRangeException(nameof(fileSizeLimitBytes));
            if (retainedFileCountLimit <= 0) throw new ArgumentOutOfRangeException(nameof(retainedFileCountLimit));
            Directory.CreateDirectory(outputDirectory);
            var config = new LoggerConfiguration().MinimumLevel.Is(lvl).WriteTo.Async(sink =>
                sink.File(Path.Combine(outputDirectory, $"game-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log"),
                    outputTemplate: "[{Timestamp:HH:mm:ss.fff}][{Level}][{SourceContext}]{Message:lj}{NewLine}{Exception}",
                    fileSizeLimitBytes: fileSizeLimitBytes,
                    rollOnFileSizeLimit: true, retainedFileCountLimit: retainedFileCountLimit));
            if (extraSink != null)
                config.WriteTo.Sink(new BorrowedSink(extraSink));
            _ownedLogger = config.CreateLogger();
            _logger = _ownedLogger;
        }

        internal void Initialize(ILogger logger) => _logger = logger;
        public ILogger GetLogger(string source) => (_logger ?? throw new InvalidOperationException("Diagnostics is not initialized or has been stopped.")).ForContext("SourceContext", source);

        internal void Shutdown()
        {
            var logger = _ownedLogger;
            _ownedLogger = null;
            _logger = null;
            logger?.Dispose();
        }

        private sealed class BorrowedSink : ILogEventSink
        {
            private readonly ILogEventSink _sink;
            internal BorrowedSink(ILogEventSink sink) => _sink = sink;
            public void Emit(LogEvent logEvent) => _sink.Emit(logEvent);
        }
    }
}

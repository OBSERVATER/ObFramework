using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ObFramework.Core;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace ObFramework.Integrated.Diagnostics
{
    /// <summary>
    /// Engine-neutral diagnostics plugin. Log output goes to a rolling file and, when an engine
    /// adapter supplied <see cref="IPlatformLogSink"/> at host startup, to that platform sink as well.
    /// Runtime parameters are read from plugins.ini (defaultConfigs + manual edits).
    /// </summary>
    public sealed class DiagnosticsPlugin : IPlugin, IPluginCanConfig
    {
        private readonly string? _outputDirectory;
        private readonly ILogEventSink? _extraSink;
        private readonly ILogger? _externalLogger;
        private readonly DiagnosticsManager _manager = new DiagnosticsManager();
        private LogEventLevel _level = LogEventLevel.Debug;
        private string? _outputDirectoryPath;
        private long _fileSizeLimitBytes = 10L * 1024 * 1024;
        private int _retainedFileCountLimit = 10;

        /// <summary>Manifest entry point. Parameters come from plugins.ini through <see cref="Configure"/>.</summary>
        public DiagnosticsPlugin()
        {
        }

        public DiagnosticsPlugin(string outputDirectory, LogEventLevel lvl, ILogEventSink? extraSink = null)
        {
            _outputDirectory = outputDirectory ?? throw new ArgumentNullException(nameof(outputDirectory));
            _level = lvl;
            _extraSink = extraSink;
        }

        public DiagnosticsPlugin(ILogger logger, LogEventLevel lvl)
        {
            _externalLogger = logger ?? throw new ArgumentNullException(nameof(logger));
            _level = lvl;
        }

        public ILogger GetLogger(string source) => _manager.GetLogger(source);

        /// <summary>
        /// Applies plugins.ini values: MaxFileSizeMB, MaxFileCount, OutputDirPath and MinLevel.
        /// Unknown keys are ignored so the ini can carry adapter-specific settings.
        /// </summary>
        public void Configure(IReadOnlyDictionary<string, string> content)
        {
            if (content == null)
                throw new ArgumentNullException(nameof(content));

            if (TryGet(content, "MaxFileSizeMB", out var sizeText))
            {
                if (!int.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sizeMb) || sizeMb <= 0)
                    throw new FormatException($"Invalid MaxFileSizeMB '{sizeText}' for plugin 'obf.diagnostics'.");
                _fileSizeLimitBytes = sizeMb * 1024L * 1024L;
            }

            if (TryGet(content, "MaxFileCount", out var countText))
            {
                if (!int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
                    throw new FormatException($"Invalid MaxFileCount '{countText}' for plugin 'obf.diagnostics'.");
                _retainedFileCountLimit = count;
            }

            if (TryGet(content, "OutputDirPath", out var pathText))
                _outputDirectoryPath = pathText;

            if (TryGet(content, "MinLevel", out var levelText))
            {
                if (!Enum.TryParse<LogEventLevel>(levelText, ignoreCase: true, out var level))
                    throw new FormatException($"Invalid MinLevel '{levelText}' for plugin 'obf.diagnostics'.");
                _level = level;
            }
        }

        private string OutputDirectory(IPluginContext plugins)
        {
            if (!string.IsNullOrWhiteSpace(_outputDirectory))
                return _outputDirectory!;

            string configured = _outputDirectoryPath ?? DefaultOutputDirectoryName;
            if (Path.IsPathRooted(configured))
                return configured;

            // Relative paths resolve against the adapter-provided per-user directory.
            var platform = plugins.GetService<IPlatformPaths>();
            string baseDirectory = platform?.BaseDirectory ?? AppContext.BaseDirectory;
            return Path.Combine(baseDirectory, configured);
        }

        private const string DefaultOutputDirectoryName = "Logs";

        Task IPlugin.InitAsync(IPluginContext plugins, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (_externalLogger != null)
            {
                _manager.Initialize(_externalLogger);
                return Task.CompletedTask;
            }

            var platform = plugins.GetService<IPlatformLogSink>();
            var sinks = new List<ILogEventSink>();
            if (_extraSink != null)
                sinks.Add(_extraSink);
            if (platform != null)
                sinks.Add(new PlatformLogSinkAdapter(platform));

            _manager.Initialize(OutputDirectory(plugins), _level, Compose(sinks), _fileSizeLimitBytes, _retainedFileCountLimit);
            return Task.CompletedTask;
        }

        Task IPlugin.StopAsync(IPluginContext plugins)
        {
            _manager.Shutdown();
            return Task.CompletedTask;
        }

        private static ILogEventSink? Compose(List<ILogEventSink> sinks) => sinks.Count switch
        {
            0 => null,
            1 => sinks[0],
            _ => new CompositeSink(sinks)
        };

        private static bool TryGet(IReadOnlyDictionary<string, string> content, string key, out string value)
        {
            value = string.Empty;
            foreach (var pair in content)
            {
                if (!string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(pair.Value))
                    continue;

                value = pair.Value.Trim();
                return true;
            }

            return false;
        }

        private sealed class CompositeSink : ILogEventSink
        {
            private readonly List<ILogEventSink> _sinks;
            internal CompositeSink(List<ILogEventSink> sinks) => _sinks = sinks;
            public void Emit(LogEvent logEvent)
            {
                foreach (var sink in _sinks)
                    sink.Emit(logEvent);
            }
        }

        /// <summary>Bridges the engine-neutral platform log port to the Serilog pipeline.</summary>
        private sealed class PlatformLogSinkAdapter : ILogEventSink
        {
            private readonly IPlatformLogSink _platform;
            internal PlatformLogSinkAdapter(IPlatformLogSink platform) => _platform = platform;

            public void Emit(LogEvent logEvent)
            {
                _platform.Write(ToPlatformLevel(logEvent.Level), logEvent.RenderMessage(), logEvent.Exception);
            }

            private static EPlatformLogLevel ToPlatformLevel(LogEventLevel level) => level switch
            {
                LogEventLevel.Verbose => EPlatformLogLevel.Verbose,
                LogEventLevel.Debug => EPlatformLogLevel.Debug,
                LogEventLevel.Information => EPlatformLogLevel.Information,
                LogEventLevel.Warning => EPlatformLogLevel.Warning,
                LogEventLevel.Error => EPlatformLogLevel.Error,
                _ => EPlatformLogLevel.Fatal
            };
        }
    }
}

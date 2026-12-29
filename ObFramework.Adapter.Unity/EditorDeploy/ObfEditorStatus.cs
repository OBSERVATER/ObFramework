#if UNITY_EDITOR || TOOLS || OBF_CLI
#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using ObFramework.Plugins.Communication;
using ObFramework.Plugins.Communication.Editor;

namespace ObFramework.Editor.Status
{
    // Shared by the CLI and the two editor payloads. Never compiled into a player.
    internal sealed class EditorInstance
    {
        public const int ProtocolVersion = 1;
        public string Project = "";
        public string Session = "";
        public string Engine = "";
        public string Secret = "";
        public int Version;
        public int Port;
        public int Pid;

        public static string DirectoryPath(string root) => Path.Combine(root, ".obf", "editor-instances");

        public static string ProjectId(string root)
        {
            string path = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Path.DirectorySeparatorChar == '\\') path = path.ToUpperInvariant();
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(path)));
        }

        internal static string RandomValue()
        {
            var bytes = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }

        // Direction and nonce bind a reply to a single call. Only proofs cross the socket.
        private string Sign(string direction, string nonce, string state)
        {
            using var hmac = new HMACSHA256(Convert.FromBase64String(Secret));
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(direction);
            writer.Write(Version);
            writer.Write(Project);
            writer.Write(Session);
            writer.Write(Engine);
            writer.Write(Port);
            writer.Write(Pid);
            writer.Write(nonce);
            writer.Write(state);
            writer.Flush();
            return Convert.ToBase64String(hmac.ComputeHash(stream.ToArray()));
        }

        private static bool Matches(string expected, string actual) =>
            actual != null && actual.Length == expected.Length &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));

        public StatusRequest CreateRequest()
        {
            string nonce = RandomValue();
            return new StatusRequest { Project = Project, Session = Session, Version = Version,
                Nonce = nonce, Proof = Sign("request", nonce, "") };
        }

        internal StatusReply Respond(StatusRequest request, Func<string> readState)
        {
            if (request.Version != ProtocolVersion || request.Project != Project || request.Session != Session ||
                request.Nonce == null || request.Nonce.Length != 44 ||
                !Matches(Sign("request", request.Nonce, ""), request.Proof))
                throw new InvalidOperationException("Invalid editor request.");
            string state = readState();
            return new StatusReply { Project = Project, Session = Session, Version = Version, Engine = Engine,
                State = state, Proof = Sign("reply", request.Nonce, state) };
        }

        public bool Verify(StatusRequest request, StatusReply reply) =>
            reply != null && reply.Version == ProtocolVersion && reply.Project == Project &&
            reply.Session == Session && reply.Engine == Engine &&
            (reply.State == "idle" || reply.State == "playing" || reply.State == "compiling" || reply.State == "reloading") &&
            Matches(Sign("reply", request.Nonce, reply.State), reply.Proof);
    }

    internal sealed class EditorStatusHost : IDisposable
    {
        private readonly CommunicationServer _server;
        private readonly string _record;
        private int _disposed;
        internal EditorInstance Instance { get; }

        internal EditorStatusHost(string root, string engine, Func<string> readState)
        {
            if (readState == null) throw new ArgumentNullException(nameof(readState));
            if (engine != "unity" && engine != "godot") throw new ArgumentException(nameof(engine));
            using var process = Process.GetCurrentProcess();
            Instance = new EditorInstance
            {
                Project = EditorInstance.ProjectId(root), Engine = engine, Pid = process.Id,
                Session = Guid.NewGuid().ToString("N"), Version = EditorInstance.ProtocolVersion,
                Secret = EditorInstance.RandomValue()
            };
            var handlers = new CommunicationHandlers();
            handlers.On<StatusRequest, StatusReply>(StatusRequest.Id, (request, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(Instance.Respond(request, readState));
            });
            string folder = EditorInstance.DirectoryPath(root);
            _record = Path.Combine(folder, Instance.Session + ".json");
            // The successful bind owns its port. Never probe and release a candidate before binding.
            for (int attempt = 0; ; attempt++)
            {
                Instance.Port = attempt == 0 ? 32523 : RandomNumberGenerator.GetInt32(49152, 65536);
                try
                {
                    _server = new CommunicationServer(Instance.Port, handlers);
                    break;
                }
                catch (SocketException ex) when (attempt < 32 &&
                    (ex.SocketErrorCode == SocketError.AddressAlreadyInUse || ex.SocketErrorCode == SocketError.AccessDenied)) { }
            }

            string temporary = _record + ".tmp";
            try
            {
                Directory.CreateDirectory(folder);
                string ignore = Path.Combine(folder, ".gitignore");
                if (!File.Exists(ignore))
                {
                    try
                    {
                        using var file = new FileStream(ignore, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                        file.WriteByte((byte)'*');
                    }
                    catch (IOException) when (File.Exists(ignore)) { }
                }
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                    writer.Write(JsonConvert.SerializeObject(Instance));
                File.Move(temporary, _record);
            }
            catch
            {
                _server.Dispose();
                File.Delete(temporary);
                throw;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { _server.Dispose(); }
            finally { File.Delete(_record); }
        }
    }
}
#endif

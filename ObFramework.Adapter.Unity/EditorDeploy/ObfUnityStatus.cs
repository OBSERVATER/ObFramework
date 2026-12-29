#if UNITY_EDITOR
#nullable enable
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ObFramework.Editor.Status
{
    internal static class ObfUnityStatus
    {
        private static EditorStatusHost? _host;
        private static volatile string _state = "reloading";

        // Unity invokes this on editor startup and again in the new domain after a reload.
        [InitializeOnLoadMethod]
        private static void Start()
        {
            if (_host != null) return;
            try
            {
                var project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                UpdateState();
                _host = new EditorStatusHost(project, "unity", () => _state);
                EditorApplication.update += UpdateState;
                AssemblyReloadEvents.beforeAssemblyReload += Stop;
                EditorApplication.quitting += Stop;
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogWarning($"OBF editor status failed to start ({error.GetType().Name}).");
            }
        }

        // Only the editor thread calls Unity APIs. A worker can read the last snapshot
        // while the editor is busy and never has to wait for a main-thread callback.
        private static void UpdateState()
        {
            _state = EditorApplication.isCompiling ? "compiling"
                : EditorApplication.isUpdating ? "reloading"
                : EditorApplication.isPlaying ? "playing"
                : "idle";
        }

        private static void Stop()
        {
            EditorApplication.update -= UpdateState;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.quitting -= Stop;
            _state = "reloading";
            var host = _host;
            _host = null;
            try { host?.Dispose(); }
            catch (Exception error)
            {
                Debug.LogWarning($"OBF editor status cleanup failed ({error.GetType().Name}).");
            }
        }
    }
}
#endif

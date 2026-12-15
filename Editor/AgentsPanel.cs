// Optional Editor side of ulive. Copy this file into any Editor folder of the project.
// It shows who is working on the project, lets you hold landings, keeps the Editor from
// reloading scripts in the middle of a Play session, and lands queued work when Play ends.
// All state lives in <project>/Library/AgentWork; nothing here touches project assets.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AgentWork
{
    [InitializeOnLoad]
    static class Guard
    {
        const string HeldKey = "AgentWork.ReloadLockHeld";

        public static string Home => Path.Combine(Directory.GetCurrentDirectory(), "Library", "AgentWork");
        static string OffSwitch => Path.Combine(Home, "playlock.off");

        public static bool HoldWhilePlaying
        {
            get => !File.Exists(OffSwitch);
            set
            {
                Directory.CreateDirectory(Home);
                if (value) File.Delete(OffSwitch);
                else File.WriteAllText(OffSwitch, "");
            }
        }

        static bool Held
        {
            get => SessionState.GetBool(HeldKey, false);
            set => SessionState.SetBool(HeldKey, value);
        }

        static Guard()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return; // only the Editor a person sees
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.quitting += () => WriteState(false);
            // The lock is only ever meant to last for one Play session.
            if (Held && !EditorApplication.isPlayingOrWillChangePlaymode) Release();
            else WriteState(Held);
        }

        static void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && HoldWhilePlaying && !Held)
            {
                EditorApplication.LockReloadAssemblies();
                Held = true;
                WriteState(true);
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                Release();
                Run("flush");
            }
        }

        static void Release()
        {
            if (Held)
            {
                EditorApplication.UnlockReloadAssemblies();
                Held = false;
            }
            WriteState(false);
        }

        static void WriteState(bool locked)
        {
            try
            {
                Directory.CreateDirectory(Home);
                File.WriteAllText(Path.Combine(Home, "editor.json"),
                    "{\"playLock\": " + (locked ? "true" : "false") + ", \"pid\": " + Process.GetCurrentProcess().Id + "}\n");
            }
            catch (IOException) { }
        }

        [Serializable]
        class Config
        {
            public string ulive;
            public string python;
        }

        /// Runs a ulive command for this project in the background and logs what it says.
        public static void Run(string arguments)
        {
            var path = Path.Combine(Home, "config.json");
            if (!File.Exists(path)) return; // no agent has joined this project yet
            var config = JsonUtility.FromJson<Config>(File.ReadAllText(path));
            if (config == null || string.IsNullOrEmpty(config.ulive) || !File.Exists(config.ulive)) return;
            var info = new ProcessStartInfo(string.IsNullOrEmpty(config.python) ? "python3" : config.python,
                "\"" + config.ulive + "\" --project \"" + Directory.GetCurrentDirectory() + "\" " + arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            try
            {
                var process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.Exited += (_, __) =>
                {
                    var said = (process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd()).Trim();
                    if (said.Length > 0) Debug.Log("Agents: " + said);
                    process.Dispose();
                };
                process.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning("Agents: could not run ulive: " + e.Message);
            }
        }
    }

    public class AgentsPanel : EditorWindow
    {
        [Serializable]
        class Meta
        {
            public string name;
            public string note;
            public double last_used;
            public double queued;
            public string[] deleted;
            public string[] rejected;
        }

        [Serializable]
        class Landed
        {
            public string path;
            public string how;
        }

        [Serializable]
        class Entry
        {
            public string at;
            public string agent;
            public Landed[] files;
        }

        class Row
        {
            public Meta meta;
            public List<string> changed = new List<string>();
        }

        readonly Dictionary<string, bool> _open = new Dictionary<string, bool>();
        List<Row> _rows = new List<Row>();
        List<Entry> _recent = new List<Entry>();
        Vector2 _scroll;
        double _nextRead;

        [MenuItem("Window/Agents")]
        static void Open() => GetWindow<AgentsPanel>("Agents");

        void OnEnable() => EditorApplication.update += Tick;
        void OnDisable() => EditorApplication.update -= Tick;

        void Tick()
        {
            if (EditorApplication.timeSinceStartup < _nextRead) return;
            _nextRead = EditorApplication.timeSinceStartup + 1.0;
            Read();
            Repaint();
        }

        static string HoldFile => Path.Combine(Guard.Home, "hold.json");

        void Read()
        {
            var rows = new List<Row>();
            var agents = Path.Combine(Guard.Home, "agents");
            if (Directory.Exists(agents))
            {
                foreach (var dir in Directory.GetDirectories(agents).OrderBy(d => d))
                {
                    var metaPath = Path.Combine(dir, "meta.json");
                    if (!File.Exists(metaPath)) continue;
                    Meta meta;
                    try { meta = JsonUtility.FromJson<Meta>(File.ReadAllText(metaPath)); }
                    catch (Exception) { continue; }
                    if (meta == null) continue;
                    var row = new Row { meta = meta };
                    var files = Path.Combine(dir, "files");
                    var baseDir = Path.Combine(dir, "base");
                    if (Directory.Exists(files))
                    {
                        foreach (var f in Directory.GetFiles(files, "*", SearchOption.AllDirectories))
                        {
                            var rel = f.Substring(files.Length + 1);
                            var was = Path.Combine(baseDir, rel);
                            if (!File.Exists(was)) row.changed.Add("A " + rel);
                            else if (!Same(f, was)) row.changed.Add("M " + rel);
                        }
                    }
                    foreach (var d in meta.deleted ?? Array.Empty<string>()) row.changed.Add("D " + d);
                    rows.Add(row);
                }
            }
            _rows = rows;

            var journal = Path.Combine(Guard.Home, "journal.jsonl");
            var recent = new List<Entry>();
            if (File.Exists(journal))
            {
                foreach (var line in File.ReadLines(journal).Reverse().Take(8))
                {
                    try { recent.Add(JsonUtility.FromJson<Entry>(line)); }
                    catch (Exception) { }
                }
            }
            _recent = recent;
        }

        static bool Same(string a, string b)
        {
            var x = new FileInfo(a);
            var y = new FileInfo(b);
            return x.Length == y.Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        static string Ago(double unixSeconds)
        {
            var s = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - unixSeconds);
            if (s >= 3600) return (int)(s / 3600) + "h ago";
            if (s >= 60) return (int)(s / 60) + "m ago";
            return (int)Math.Max(0, s) + "s ago";
        }

        void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                var held = File.Exists(HoldFile);
                var want = GUILayout.Toggle(held, "Hold landings", EditorStyles.toolbarButton);
                if (want != held)
                {
                    if (want)
                    {
                        Directory.CreateDirectory(Guard.Home);
                        File.WriteAllText(HoldFile, "{\"by\": \"" + Environment.UserName + " (Editor)\"}\n");
                    }
                    else
                    {
                        File.Delete(HoldFile);
                        Guard.Run("flush");
                    }
                }
                var queued = _rows.Count(r => r.meta.queued > 0);
                using (new EditorGUI.DisabledScope(queued == 0 || EditorApplication.isPlaying))
                {
                    if (GUILayout.Button("Land " + queued + " queued now", EditorStyles.toolbarButton))
                    {
                        File.Delete(HoldFile);
                        Guard.Run("flush");
                    }
                }
                GUILayout.FlexibleSpace();
                var hold = Guard.HoldWhilePlaying;
                var wantHold = GUILayout.Toggle(hold,
                    new GUIContent("No reloads while playing", "Script changes wait until Play mode ends."),
                    EditorStyles.toolbarButton);
                if (wantHold != hold) Guard.HoldWhilePlaying = wantHold;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_rows.Count == 0)
                EditorGUILayout.HelpBox("No agents are working on this project.", MessageType.None);
            foreach (var row in _rows)
            {
                var state = row.meta.queued > 0 ? "queued" : (row.meta.rejected != null && row.meta.rejected.Length > 0) ? "rejected" : "working";
                using (new EditorGUILayout.HorizontalScope())
                {
                    _open.TryGetValue(row.meta.name, out var open);
                    _open[row.meta.name] = EditorGUILayout.Foldout(open,
                        row.meta.name + "   " + state + "   " + row.changed.Count + " change(s)   " + Ago(row.meta.last_used)
                        + (string.IsNullOrEmpty(row.meta.note) ? "" : "   " + row.meta.note), true);
                    if (GUILayout.Button("Drop", GUILayout.Width(48)) &&
                        EditorUtility.DisplayDialog("Drop " + row.meta.name + "?",
                            "Its " + row.changed.Count + " unlanded change(s) are thrown away.", "Drop", "Cancel"))
                        Guard.Run("drop " + row.meta.name + " --force");
                }
                if (!_open[row.meta.name]) continue;
                using (new EditorGUI.IndentLevelScope())
                {
                    foreach (var c in row.changed) EditorGUILayout.LabelField(c);
                    foreach (var r in row.meta.rejected ?? Array.Empty<string>())
                        EditorGUILayout.LabelField(r, EditorStyles.wordWrappedMiniLabel);
                }
            }

            if (_recent.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Landed", EditorStyles.boldLabel);
                foreach (var e in _recent)
                    EditorGUILayout.LabelField(e.at + "   " + e.agent + "   " +
                        string.Join(", ", (e.files ?? Array.Empty<Landed>()).Select(f => Path.GetFileName(f.path))),
                        EditorStyles.wordWrappedLabel);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}

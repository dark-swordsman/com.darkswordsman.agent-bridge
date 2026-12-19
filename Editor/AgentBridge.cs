using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // Polls Temp/AgentBridge/in/ for *.req files and answers each one in Temp/AgentBridge/out/<id>.txt.
    // A request is a command name on the first line, then key=value lines. Results are plain text;
    // failures start with "ERROR:". The CLI in Tools~/ub writes requests and prints capped previews.
    // Polling runs from EditorApplication.update, which keeps firing while the editor is unfocused.
    // A command that will take long gets out/<id>.wait first, holding the seconds ub should wait and the
    // command name, so the CLI needn't know every slow command. A command returning Task<string> is answered
    // when the task completes; if scripts reload first, the .wait left behind turns into an ERROR answer.
    [InitializeOnLoad]
    internal static class AgentBridge
    {
        private const double PollSeconds = 0.25;

        internal static readonly string Root = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp", "AgentBridge");
        private static readonly string InDir = Path.Combine(Root, "in");
        private static readonly string OutDir = Path.Combine(Root, "out");
        private static double _nextPoll;
        private static readonly List<KeyValuePair<string, Task<string>>> Pending = new List<KeyValuePair<string, Task<string>>>();

        static AgentBridge()
        {
            EditorApplication.update += Tick;
            // ub looks for a modal dialog of this process when an answer is late (a dialog blocks every request).
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "editor.pid"), System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            Registry.Extensions.Count.ToString(); // scan for extensions now, so problems are logged at load
            AnswerLostRequests();
        }

        // A .wait with no answer after a script reload belongs to a request whose task was dropped with the old scripts.
        private static void AnswerLostRequests()
        {
            if (!Directory.Exists(OutDir)) return;
            foreach (var wait in Directory.GetFiles(OutDir, "*.wait"))
            {
                var id = Path.GetFileNameWithoutExtension(wait);
                if (File.Exists(Path.Combine(OutDir, id + ".txt"))) { File.Delete(wait); continue; }
                var cmd = File.ReadAllLines(wait).ElementAtOrDefault(1) ?? "the command";
                Write(id, $"ERROR: scripts reloaded before {cmd} finished, so its result is lost; check `ub logs` for what it did");
            }
        }

        // A package installed from git lives in Library/PackageCache/<name>@<hash>/, so ask Unity where `ub` is.
        [MenuItem("Tools/Agent Bridge/Copy ub Path")]
        private static void CopyUbPath()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AgentBridge).Assembly);
            // Windows ignores the shebang, so hand out the ub.cmd launcher there.
            var name = Application.platform == RuntimePlatform.WindowsEditor ? "ub.cmd" : "ub";
            var ub = Path.Combine(package.resolvedPath, "Tools~", name);
            EditorGUIUtility.systemCopyBuffer = ub;
            Debug.Log("[AgentBridge] copied ub path: " + ub);
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup < _nextPoll) return;
            _nextPoll = EditorApplication.timeSinceStartup + PollSeconds;
            for (var i = Pending.Count - 1; i >= 0; i--)
            {
                var (id, task) = (Pending[i].Key, Pending[i].Value);
                if (!task.IsCompleted) continue;
                Pending.RemoveAt(i);
                Write(id, task.Status == TaskStatus.RanToCompletion ? task.Result ?? "" : Failure(task.Exception?.GetBaseException() ?? new OperationCanceledException("the task was cancelled")));
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || !Directory.Exists(InDir)) return;

            foreach (var req in Directory.GetFiles(InDir, "*.req").OrderBy(File.GetLastWriteTimeUtc))
            {
                var id = Path.GetFileNameWithoutExtension(req);
                string text;
                try
                {
                    text = File.ReadAllText(req);
                    File.Delete(req);
                }
                catch (IOException)
                {
                    continue; // still being written; pick it up next tick
                }
                var answer = Run(id, text);
                if (answer != null) Write(id, answer);
            }
        }

        // The answer, or null when the command returned a task that Tick answers later.
        private static string Run(string id, string text)
        {
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return "ERROR: empty request";
            var args = new List<KeyValuePair<string, string>>();
            foreach (var l in lines.Skip(1))
            {
                var eq = l.IndexOf('=');
                if (eq > 0) args.Add(new KeyValuePair<string, string>(l.Substring(0, eq).Trim(), l.Substring(eq + 1)));
            }
            var cmd = lines[0].Trim();
            try
            {
                var a = new UbArgs(args);
                var entry = Registry.Resolve(cmd, a);
                if (entry.Timeout > 0)
                {
                    Directory.CreateDirectory(OutDir);
                    File.WriteAllText(Path.Combine(OutDir, id + ".wait"), $"{entry.Timeout}\n{cmd}{(entry.Name != cmd ? " " + entry.Name : "")}\n");
                }
                var result = entry.Invoke(a);
                if (result is Task<string> task)
                {
                    Pending.Add(new KeyValuePair<string, Task<string>>(id, task));
                    return null;
                }
                return (string)result ?? "";
            }
            catch (Exception e)
            {
                return Failure(e);
            }
        }

        private static string Failure(Exception e) =>
            e is ArgumentException ? $"ERROR: {e.Message}" : $"ERROR: {e.GetType().Name}: {e.Message}\n{e.StackTrace}";

        private static void Write(string id, string result)
        {
            Directory.CreateDirectory(OutDir);
            var final = Path.Combine(OutDir, id + ".txt");
            var tmp = final + ".tmp";
            File.WriteAllText(tmp, result);
            // On Windows, antivirus can hold a fresh file for a moment. The request is already deleted,
            // so giving up here would leave the CLI waiting until its timeout.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(final)) File.Delete(final);
                    File.Move(tmp, final);
                    var wait = Path.Combine(OutDir, id + ".wait");
                    if (File.Exists(wait)) File.Delete(wait);
                    return;
                }
                catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && attempt < 10)
                {
                    System.Threading.Thread.Sleep(50);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Editor;
using VRC.SDKBase.Editor;

namespace DarkSwordsman.AgentBridge
{
    // `ub build vrchat [test|reload|last]` drives the VRChat Worlds SDK's own build flow through its public
    // builder API, the way the SDK panel's Build & Test, Build & Reload and Test Last Build buttons do. It never
    // uploads. Compiled only when com.vrchat.worlds (3.10+) is installed.
    internal static class VRChatWorldBuild
    {
        private const string Steps = "test (build, then launch test clients), reload (build; clients started with watch=1 reload the world), last (launch clients with the last build)";
        private const int ClientLogWaitSeconds = 30;

        [UbBuildProvider("vrchat",
            Usage = "build vrchat [test|reload|last] [clients=<n>] [novr=0|1] [watch=0|1]",
            Description = "Builds the open scene through the VRChat SDK; with no step, shows the SDK panel's client settings and the last build. clients=, novr= and watch= override the panel's settings for this run only. Never uploads.")]
        private static async Task<string> Build(UbArgs a)
        {
            var step = a.Get("sub");
            // A bare `ub build vrchat` must not build or launch anything, like a bare `ub build`.
            if (step == null) return Status();
            if (step != "test" && step != "reload" && step != "last") throw new ArgumentException($"unknown step '{step}': {Steps}");
            var target = UbBuild.CheckCanBuild(a);
            var builder = await GetBuilder();
            if (builder.BuildState == SdkBuildState.Building) throw new ArgumentException("the VRChat SDK is already building");

            // The panel's settings decide how clients launch (count, --no-vr, --watch-worlds); apply overrides for this run only.
            var saved = (VRCSettings.NumClients, VRCSettings.ForceNoVR, VRCSettings.WatchWorlds);
            if (a.Get("clients") != null) VRCSettings.NumClients = Math.Max(1, a.Int("clients", VRCSettings.NumClients));
            if (a.Get("novr") != null) VRCSettings.ForceNoVR = a.Bool("novr", VRCSettings.ForceNoVR);
            if (a.Get("watch") != null) VRCSettings.WatchWorlds = a.Bool("watch", VRCSettings.WatchWorlds);
            var launches = step != "reload";
            var (clients, novr, watchWorlds) = (VRCSettings.NumClients, VRCSettings.ForceNoVR, VRCSettings.WatchWorlds);

            var before = UbBuild.SnapshotFiles();
            var watch = Stopwatch.StartNew();
            var r = new UbBuildResult { Target = target, FilesBefore = before };
            if (launches) r.Extra.Add($"clients={clients} novr={(novr ? 1 : 0)} watch={(watchWorlds ? 1 : 0)}");
            var started = DateTime.Now;
            var logsBefore = new HashSet<string>(ClientLogs());
            // A failed build often explains itself only in the console (a build hook's error), so keep what's logged.
            var logged = new List<string>();
            Application.LogCallback onLog = (message, stack, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                    lock (logged) logged.Add(message);
            };
            Application.logMessageReceivedThreaded += onLog;
            try
            {
                VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Test;
                switch (step)
                {
                    case "test": await builder.BuildAndTest(); break;
                    case "reload": await builder.Build(); break;
                    case "last":
                        if (!File.Exists(LastBuildPath())) throw new ArgumentException("no last VRChat build; run `ub build vrchat test` or `reload` first");
                        await builder.TestLastBuild();
                        break;
                }
            }
            catch (ValidationException e)
            {
                r.Result = "Failed";
                r.Errors.Add(e.Message);
                r.Errors.AddRange(e.Errors ?? new List<string>());
            }
            catch (Exception e) when (!(e is ArgumentException))
            {
                // BuilderException, BuildBlockedException (a build hook said no), or an export failure.
                r.Result = "Failed";
                r.Errors.Add($"{e.GetType().Name}: {e.Message}");
            }
            finally
            {
                Application.logMessageReceivedThreaded -= onLog;
                (VRCSettings.NumClients, VRCSettings.ForceNoVR, VRCSettings.WatchWorlds) = saved;
            }
            r.Time = watch.Elapsed;
            if (!r.Succeeded)
                lock (logged) r.Errors.AddRange(logged.Distinct().Where(m => !r.Errors.Any(x => x.EndsWith(m.Trim()))));

            var bundle = LastBuildPath();
            var fresh = File.Exists(bundle) && File.GetLastWriteTime(bundle) >= started.AddSeconds(-1);
            // `last` reuses the previous bundle; a failed build must not pass off the previous bundle as its output.
            if (fresh || (step == "last" && r.Succeeded && File.Exists(bundle))) r.Output = bundle;
            if (fresh && step != "last") r.Size = new FileInfo(bundle).Length;

            if (r.Succeeded && launches)
            {
                r.Lines.Add($"asked the VRChat SDK for {clients} client(s), with{(novr ? " --no-vr" : "out --no-vr")} and{(watchWorlds ? " --watch-worlds" : "out --watch-worlds")}");
                // Each client writes its own log at startup, so new logs count the clients that really started.
                if (ClientLogDirs().Any(Directory.Exists))
                {
                    var logs = await NewClientLogs(logsBefore, clients);
                    r.Lines.Add(logs.Count == 0
                        ? $"no client log appeared within {ClientLogWaitSeconds} s, so no client seems to have started; they log to {ClientLogDirs().First(Directory.Exists)}"
                        : $"{logs.Count} of {clients} client(s) started within {ClientLogWaitSeconds} s");
                    r.Lines.AddRange(logs.Select(l => "client log: " + l));
                }
            }
            if (r.Succeeded && step == "reload")
            {
                r.Lines.Add("clients started with watch=1 reload this world now; with none running this was a build only");
                if (ClientLogs().OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() is string log)
                    r.Lines.Add($"newest client log (last written {Ago(File.GetLastWriteTime(log))}): {log}");
            }
            return r.Answer("vrchat " + step);
        }

        // build vrchat (no step): what a step would launch with, and the last build, without building.
        private static string Status()
        {
            var bundle = LastBuildPath();
            return $"steps: {Steps}\n" +
                   $"SDK panel settings: clients={VRCSettings.NumClients} novr={(VRCSettings.ForceNoVR ? 1 : 0)} watch={(VRCSettings.WatchWorlds ? 1 : 0)} (clients=, novr= and watch= override them for one run)\n" +
                   "last build: " + (File.Exists(bundle) ? $"{bundle} (built {Ago(File.GetLastWriteTime(bundle))})" : "none") + "\n";
        }

        private static string Ago(DateTime t)
        {
            var s = Math.Max(0, (DateTime.Now - t).TotalSeconds);
            return s < 120 ? $"{s:0} s ago" : s < 7200 ? $"{s / 60:0} min ago" : t.ToString("yyyy-MM-dd HH:mm");
        }

        // Logs that appear after the launch, waiting until each asked-for client has one or the wait runs out.
        private static async Task<List<string>> NewClientLogs(HashSet<string> before, int expected)
        {
            var found = new List<string>();
            for (var s = 0; s < ClientLogWaitSeconds && found.Count < expected; s++)
            {
                await Task.Delay(1000);
                found = ClientLogs().Where(l => !before.Contains(l)).OrderBy(File.GetLastWriteTimeUtc).ToList();
            }
            return found;
        }

        // The SDK only hands out its builder while the control panel is open, so open it and wait for the builder.
        private static async Task<IVRCSdkWorldBuilderApi> GetBuilder()
        {
            if (VRCSdkControlPanel.window == null) EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
            for (var i = 0; i < 60; i++)
            {
                // TryGetBuilder logs an error while the window is still null, so only ask once it exists.
                if (VRCSdkControlPanel.window != null && VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder)) return builder;
                await Task.Delay(500);
            }
            throw new ArgumentException("the VRChat SDK panel didn't provide a world builder within 30 s. Open it (VRChat SDK > Show Control Panel), sign in, and check the Builder tab shows this scene");
        }

        // Where the SDK keeps the last built world bundle (the panel's Reload Last Build reads the same key).
        private static string LastBuildPath() => EditorPrefs.GetString("lastVRCPath", "");

        // VRChat client logs (output_log_*.txt), where world and Udon output goes. ~/.steam/steam usually links to
        // ~/.local/share/Steam, so one log can turn up twice; its name (a timestamp) tells them apart.
        private static IEnumerable<string> ClientLogs() =>
            ClientLogDirs().Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "output_log_*.txt"))
                .GroupBy(Path.GetFileName).Select(g => g.First());

        private static List<string> ClientLogDirs()
        {
            var dirs = new List<string>();
#if UNITY_EDITOR_WIN
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "VRChat", "VRChat"));
#elif UNITY_EDITOR_LINUX
            // VRChat runs under Proton on Linux, in the Steam prefix for its app id.
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var steam in new[] { ".steam/steam", ".local/share/Steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam" })
                dirs.Add(Path.Combine(home, steam, "steamapps/compatdata/438100/pfx/drive_c/users/steamuser/AppData/LocalLow/VRChat/VRChat"));
#endif
            return dirs;
        }
    }
}

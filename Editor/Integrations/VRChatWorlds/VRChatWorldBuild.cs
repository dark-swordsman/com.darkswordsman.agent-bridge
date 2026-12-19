using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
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

        [UbBuildProvider("vrchat",
            Usage = "build vrchat [test|reload|last] [clients=<n>] [novr=0|1] [watch=0|1]",
            Description = "Builds the open scene through the VRChat SDK. clients=, novr= and watch= override the SDK panel's settings for this run only. Never uploads.")]
        private static async Task<string> Build(UbArgs a)
        {
            var step = a.Get("sub", "test");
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
                // BuilderException, BuildBlockedException, or an export failure; the console has the details.
                r.Result = "Failed";
                r.Errors.Add($"{e.GetType().Name}: {e.Message}");
                r.Lines.Add("details are in the console: ub logs -g error");
            }
            finally
            {
                (VRCSettings.NumClients, VRCSettings.ForceNoVR, VRCSettings.WatchWorlds) = saved;
            }
            r.Time = watch.Elapsed;

            var bundle = LastBuildPath();
            if (File.Exists(bundle))
            {
                r.Output = bundle;
                // `last` doesn't rebuild, so don't report an older bundle as this run's output size.
                if (step != "last" && File.GetLastWriteTime(bundle) >= started.AddSeconds(-1)) r.Size = new FileInfo(bundle).Length;
            }
            if (r.Succeeded && launches)
                r.Lines.Add($"launched {clients} client(s) through the VRChat SDK, with{(novr ? " --no-vr" : "out --no-vr")} and{(watchWorlds ? " --watch-worlds" : "out --watch-worlds")}");
            if (r.Succeeded && step == "reload")
                r.Lines.Add("clients started with watch=1 reload this world now; with none running this was a build only");
            if (ClientLog() is string log) r.Lines.Add("newest client log: " + log);
            return r.Answer("vrchat " + step);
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

        // The newest VRChat client log, where world and Udon output goes.
        private static string ClientLog()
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
            return dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "output_log_*.txt"))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
    }
}

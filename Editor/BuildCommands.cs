using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // `build` drives Unity's own BuildPipeline. A build blocks the editor until it ends, so the bridge can't
    // answer anything meanwhile: `build player` and `build bundles` answer when the build is done (ub waits up
    // to 1800 s), and `build status` reports the last result. That result lives on disk in
    // Temp/AgentBridge/build/, since statics don't survive the script reload a build can trigger.
    internal static partial class Commands
    {
        private static readonly string BuildDir = Path.Combine(AgentBridge.Root, "build");
        internal static readonly string LastBuildFile = Path.Combine(BuildDir, "last.txt");
        private static readonly string LastPlayerFile = Path.Combine(BuildDir, "player-path.txt");
        private static string ProjectDir => Path.GetDirectoryName(Application.dataPath);

        // build [status|player|bundles|run] ...
        private static string Build(UbArgs a)
        {
            var action = a.Get("action", "status");
            switch (action)
            {
                case "status": return BuildStatus();
                case "player": return BuildPlayer(a);
                case "bundles": return BuildBundles(a);
                case "run": return RunLastPlayer(a);
                default: throw new ArgumentException($"unknown action '{action}': {string.Join(", ", Registry.BuiltInBuildActions.Concat(Registry.BuildProviders.Keys))}");
            }
        }

        // build status
        private static string BuildStatus()
        {
            var sb = new StringBuilder();
            var profile = ActiveBuildProfile();
            sb.AppendLine($"target={EditorUserBuildSettings.activeBuildTarget}{(profile != null ? $" profile={profile}" : "")}");
            if (Registry.BuildProviders.Count > 0) sb.AppendLine("providers: " + string.Join(", ", Registry.BuildProviders.Keys.OrderBy(k => k)) + " (ub help for usage)");
            sb.Append(File.Exists(LastBuildFile) ? "last build:\n" + File.ReadAllText(LastBuildFile) : "no build since Temp/ was last cleared\n");
            return sb.ToString();
        }

        // build player [target=<active target>] [scenes=<a.unity,b.unity>] [out=Builds/<target>/<product>] [dev=0] [run=0] [args=<player args>]
        private static string BuildPlayer(UbArgs a)
        {
            var target = CheckCanBuild(a);
            var run = a.Bool("run", false);
            if (run && !IsStandalone(target)) throw new ArgumentException($"run=1 only launches desktop players; the active target is {target}");

            var scenesArg = a.Get("scenes");
            string[] scenes;
            string sceneSource;
            if (scenesArg != null)
            {
                scenes = scenesArg.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                var missing = scenes.Where(s => AssetDatabase.LoadAssetAtPath<SceneAsset>(s) == null).ToList();
                if (missing.Count > 0) throw new ArgumentException($"no scene at {string.Join(", ", missing)}");
                sceneSource = "scenes=";
            }
            else
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                sceneSource = "build settings";
                if (scenes.Length == 0)
                {
                    scenes = Enumerable.Range(0, UnityEngine.SceneManagement.SceneManager.sceneCount)
                        .Select(i => UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path).Where(p => p.Length > 0).ToArray();
                    sceneSource = "open scenes, since build settings list none";
                }
            }

            var path = FullPath(a.Get("out", $"Builds/{target}/{PlayerFileName(target)}"));
            var options = a.Bool("dev", false) ? BuildOptions.Development : BuildOptions.None;
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            var before = UbBuild.SnapshotFiles();
            BuildReport report = null;
#if UNITY_6000_0_OR_NEWER
            // A Unity 6 build profile carries its own scene list and settings, so build through it as the Build
            // Profiles window would, unless scenes= asks for specific scenes.
            var profile = UnityEditor.Build.Profile.BuildProfile.GetActiveBuildProfile();
            if (profile != null && scenesArg == null)
            {
                sceneSource = "build profile " + AssetDatabase.GetAssetPath(profile);
                report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions { buildProfile = profile, locationPathName = path, options = options });
            }
#endif
            if (report == null)
            {
                if (scenes.Length == 0) throw new ArgumentException("nothing to build: build settings list no enabled scenes and no saved scene is open; pass scenes=<a.unity,b.unity>");
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = path,
                    target = target,
                    targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                    options = options,
                });
            }

            var s = report.summary;
            var r = new UbBuildResult
            {
                Result = s.result.ToString(), Target = target, Time = s.totalTime, Output = path, FilesBefore = before,
                Size = (long)s.totalSize, ErrorCount = s.totalErrors, WarningCount = s.totalWarnings,
            };
            if (options == BuildOptions.Development) r.Extra.Add("dev=1");
            r.Lines.Add($"scenes ({sceneSource}): " + (scenes.Length == 0 || sceneSource.StartsWith("build profile") ? "see the profile" : string.Join(", ", scenes.Take(10)) + (scenes.Length > 10 ? $", ... {scenes.Length - 10} more" : "")));
            r.Lines.Add("report: " + WriteBuildReport(report));
            r.Errors.AddRange(report.steps.SelectMany(st => st.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception || m.type == LogType.Assert).Select(m => m.content));
            if (r.Succeeded)
            {
                File.WriteAllText(LastPlayerFile, path);
                if (run) r.Lines.Add(Launch(path, a.Get("args")).TrimEnd());
            }
            return r.Answer("player");
        }

        // build bundles [target=<active target>] [out=Builds/<target>/AssetBundles] [assets=<a.prefab,b.mat>]
        private static string BuildBundles(UbArgs a)
        {
            var target = CheckCanBuild(a);
            // Names whose assets were all deleted stay registered until "Remove Unused Names", and building one fails
            // without a console message, so only bundles that still hold assets count.
            var all = AssetDatabase.GetAllAssetBundleNames().Where(n => AssetDatabase.GetAssetPathsFromAssetBundle(n).Length > 0).ToArray();

            var names = all;
            var assetsArg = a.Get("assets");
            if (assetsArg != null)
            {
                var picked = new List<string>();
                foreach (var asset in assetsArg.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(asset))) throw new ArgumentException($"no asset at {asset}");
                    var name = AssetDatabase.GetImplicitAssetBundleName(asset);
                    if (string.IsNullOrEmpty(name))
                        throw new ArgumentException($"{asset} isn't in an AssetBundle; set one in the Inspector's AssetBundle field. " + (all.Length == 0 ? "No bundles are defined yet" : "Bundles: " + string.Join(", ", all.Take(20))));
                    var variant = AssetDatabase.GetImplicitAssetBundleVariantName(asset);
                    picked.Add(string.IsNullOrEmpty(variant) ? name : name + "." + variant);
                }
                names = picked.Distinct().ToArray();
            }
            // A full name is "name.variant", but names can contain dots too, so ask a member asset for the split.
            var builds = names.Select(full =>
            {
                var members = AssetDatabase.GetAssetPathsFromAssetBundle(full);
                return new AssetBundleBuild
                {
                    assetBundleName = AssetDatabase.GetImplicitAssetBundleName(members[0]),
                    assetBundleVariant = AssetDatabase.GetImplicitAssetBundleVariantName(members[0]),
                    assetNames = members,
                };
            }).ToArray();

            if (all.Length == 0) throw new ArgumentException("no AssetBundles are defined; assign assets to a bundle in the Inspector's AssetBundle field first");
            var dir = FullPath(a.Get("out", $"Builds/{target}/AssetBundles"));
            Directory.CreateDirectory(dir);
            var before = UbBuild.SnapshotFiles();
            var watch = Stopwatch.StartNew();
            var manifest = BuildPipeline.BuildAssetBundles(dir, builds, BuildAssetBundleOptions.None, target);
            watch.Stop();

            var r = new UbBuildResult { Target = target, Time = watch.Elapsed, Output = dir, FilesBefore = before };
            if (manifest == null)
            {
                r.Result = "Failed";
                r.Lines.Add("Unity returned no manifest; check the console: ub logs -g error");
            }
            else
            {
                var bundles = manifest.GetAllAssetBundles();
                var sizes = bundles.Select(b => new FileInfo(Path.Combine(dir, b))).Select(f => f.Exists ? f.Length : 0).ToArray();
                r.Size = sizes.Sum();
                r.Extra.Add($"bundles={bundles.Length}");
                for (var i = 0; i < bundles.Length && i < 50; i++) r.Lines.Add($"bundle: {bundles[i]} ({Bytes(sizes[i])})");
                if (bundles.Length > 50) r.Lines.Add($"... {bundles.Length - 50} more");
            }
            return r.Answer("bundles");
        }

        // build run [args=<player args>] — relaunches the last player built through `build player`
        private static string RunLastPlayer(UbArgs a)
        {
            if (!File.Exists(LastPlayerFile)) throw new ArgumentException("no player built since Temp/ was last cleared; `ub build player` first");
            return Launch(File.ReadAllText(LastPlayerFile).Trim(), a.Get("args"));
        }

        // Starts a desktop player with its log sent to Temp/AgentBridge/build/player.log, so agents can grep it.
        private static string Launch(string player, string extra)
        {
            var exe = player;
            if (player.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(player))
            {
                // A macOS app bundle; run its binary directly so the PID is the player's, not `open`'s.
                var macos = Path.Combine(player, "Contents", "MacOS");
                exe = Directory.Exists(macos) ? Directory.GetFiles(macos).FirstOrDefault() : null;
            }
            if (exe == null || !File.Exists(exe)) throw new ArgumentException($"no player executable at {player}; build it again with `ub build player`");
            var log = Path.Combine(BuildDir, "player.log");
            var args = $"-logFile \"{log}\"" + (string.IsNullOrWhiteSpace(extra) ? "" : " " + extra.Trim());
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            if (p == null) throw new InvalidOperationException($"couldn't start {exe}");
            return $"launched pid={p.Id}\ncommand: \"{exe}\" {args}\nlog: {log}\n";
        }

        // The active build target, after checking that a build can start now. Building for another target
        // means switching platforms first, which reimports assets and reloads scripts, dropping this request.
        internal static BuildTarget CheckCanBuild(UbArgs a)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new ArgumentException("exit play mode first (ub play exit)");
            if (BuildPipeline.isBuildingPlayer) throw new ArgumentException("a build is already running");
            var target = EditorUserBuildSettings.activeBuildTarget;
            var asked = a.Get("target");
            if (asked != null)
            {
                if (!Enum.TryParse<BuildTarget>(asked, true, out var t) || !Enum.IsDefined(typeof(BuildTarget), t) || int.TryParse(asked, out _))
                    throw new ArgumentException($"unknown target '{asked}'; the active target is {target}");
                if (t != target)
                    throw new ArgumentException($"the active build target is {target}, not {t}. Switch platforms in Build Settings (or your SDK's build panel) first; switching reimports assets and reloads scripts, which would drop this request");
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildPipeline.GetBuildTargetGroup(target), target))
                throw new ArgumentException($"{target} build support isn't installed for this editor; add the module in Unity Hub");
            var dirty = DirtyScenes();
            if (dirty.Count > 0)
                throw new ArgumentException($"unsaved changes in {string.Join(", ", dirty)}. Builds read scenes from disk, so `ub save` first, or discard them with `ub open scene=<path> force=1`");
            return target;
        }

        // The state of the files under Assets/ and ProjectSettings/. Other packages' build hooks can change settings
        // or add files and only undo that after a successful build, so builds report what changed. In a git repo
        // this is `git status`, which compares content: builds (VRChat's, for one) rewrite many files unchanged.
        // Without git it's write times, which over-report such rewrites.
        internal sealed class FileSnapshot
        {
            public HashSet<string> Git; // porcelain lines, or null when git isn't usable here
            public Dictionary<string, DateTime> Times; // only without git
        }

        internal static FileSnapshot SnapshotFiles()
        {
            if (GitStatus() is HashSet<string> git) return new FileSnapshot { Git = git };
            var times = new Dictionary<string, DateTime>();
            foreach (var dir in new[] { "Assets", "ProjectSettings" })
            {
                var root = Path.Combine(ProjectDir, dir);
                if (!Directory.Exists(root)) continue;
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    times[f.Substring(ProjectDir.Length + 1).Replace('\\', '/')] = File.GetLastWriteTimeUtc(f);
            }
            return new FileSnapshot { Times = times };
        }

        // `git status --porcelain` lines for Assets/ and ProjectSettings/, or null without git or a repo.
        private static HashSet<string> GitStatus()
        {
            try
            {
                var psi = new ProcessStartInfo("git", "status --porcelain=v1 --untracked-files=all -- Assets ProjectSettings")
                {
                    WorkingDirectory = ProjectDir, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    var output = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { p.Kill(); return null; }
                    return p.ExitCode == 0 ? new HashSet<string>(output.Result.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 3)) : null;
                }
            }
            catch (Exception)
            {
                return null; // git isn't installed or can't run
            }
        }

        // "changed during build: ..." for files added, changed or deleted since the snapshot, or null. A new file's
        // .meta is left out of the list. With git, a file that was already modified before the build and changes
        // again keeps the same status line, so it isn't listed.
        internal static string ChangedFiles(FileSnapshot before)
        {
            var after = SnapshotFiles();
            List<string> changed;
            if (before.Git != null && after.Git != null)
            {
                var lines = after.Git.Except(before.Git).ToList();
                var added = new HashSet<string>(lines.Where(l => l.StartsWith("??")).Select(l => l.Substring(3)));
                changed = lines.Select(l => (code: l.Substring(0, 2), path: l.Substring(3)))
                    .Where(x => !(x.code == "??" && x.path.EndsWith(".meta") && added.Contains(x.path.Substring(0, x.path.Length - 5))))
                    .Select(x => x.path + (x.code == "??" ? " (new)" : x.code.Contains("D") ? " (deleted)" : ""))
                    .OrderBy(k => k).ToList();
            }
            else if (before.Times != null && after.Times != null)
            {
                var added = after.Times.Keys.Where(k => !before.Times.ContainsKey(k)).ToList();
                changed = after.Times.Where(kv => before.Times.TryGetValue(kv.Key, out var t) && t != kv.Value).Select(kv => kv.Key)
                    .Concat(added.Where(k => !(k.EndsWith(".meta") && added.Contains(k.Substring(0, k.Length - 5)))).Select(k => k + " (new)"))
                    .Concat(before.Times.Keys.Where(k => !after.Times.ContainsKey(k)).Select(k => k + " (deleted)"))
                    .OrderBy(k => k).ToList();
            }
            else return null; // git came or went mid-build; nothing comparable
            if (changed.Count == 0) return null;
            return $"changed during build ({(after.Git != null ? "per git status" : "by write time")}; build hooks may not have undone this): " +
                string.Join(", ", changed.Take(10)) + (changed.Count > 10 ? $", ... {changed.Count - 10} more" : "");
        }

        // Every step's duration and message, so agents can grep the whole report.
        private static string WriteBuildReport(BuildReport report)
        {
            Directory.CreateDirectory(BuildDir);
            var path = Path.Combine(BuildDir, "report.txt");
            var sb = new StringBuilder();
            var s = report.summary;
            sb.AppendLine($"result={s.result} platform={s.platform} output={s.outputPath} time={s.totalTime.TotalSeconds:0.0}s size={Bytes((long)s.totalSize)} errors={s.totalErrors} warnings={s.totalWarnings}");
            foreach (var step in report.steps)
            {
                sb.AppendLine($"{new string(' ', step.depth * 2)}{step.name} ({step.duration.TotalSeconds:0.00}s)");
                foreach (var m in step.messages) sb.AppendLine($"{new string(' ', step.depth * 2 + 2)}{m.type.ToString().ToLowerInvariant()}: {m.content.Trim().Replace("\n", " | ")}");
            }
            File.WriteAllText(path, sb.ToString());
            return path;
        }

        private static string ActiveBuildProfile()
        {
#if UNITY_6000_0_OR_NEWER
            var profile = UnityEditor.Build.Profile.BuildProfile.GetActiveBuildProfile();
            return profile == null ? null : AssetDatabase.GetAssetPath(profile);
#else
            return null;
#endif
        }

        private static bool IsStandalone(BuildTarget t) =>
            t == BuildTarget.StandaloneWindows || t == BuildTarget.StandaloneWindows64 || t == BuildTarget.StandaloneLinux64 || t == BuildTarget.StandaloneOSX;

        private static string PlayerFileName(BuildTarget t)
        {
            var name = string.Join("_", PlayerSettings.productName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (name.Length == 0) name = "Player";
            switch (t)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64: return name + ".exe";
                case BuildTarget.StandaloneLinux64: return name + ".x86_64";
                case BuildTarget.StandaloneOSX: return name + ".app";
                case BuildTarget.Android: return name + (EditorUserBuildSettings.buildAppBundle ? ".aab" : ".apk");
                default: return name; // WebGL, iOS and the rest build into a folder
            }
        }

        // Relative paths are relative to the project folder.
        private static string FullPath(string path) => Path.GetFullPath(Path.Combine(ProjectDir, path));

        internal static string Bytes(long n) =>
            n >= 1 << 30 ? $"{n / (double)(1 << 30):0.00} GB" : n >= 1 << 20 ? $"{n / (double)(1 << 20):0.0} MB" : n >= 1 << 10 ? $"{n / 1024.0:0.0} KB" : $"{n} B";
    }
}

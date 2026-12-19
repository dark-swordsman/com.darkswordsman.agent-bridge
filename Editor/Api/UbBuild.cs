using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;

namespace DarkSwordsman.AgentBridge
{
    // Shared pieces for build providers ([UbBuildProvider]), so their builds behave like `ub build player`.
    public static class UbBuild
    {
        // The active build target, after refusing what would break a build started from ub: play mode, a build
        // already running, target= naming another platform, missing build support, unsaved scenes.
        public static BuildTarget CheckCanBuild(UbArgs a) => Commands.CheckCanBuild(a);

        // Take before building and set as UbBuildResult.FilesBefore, so the answer lists files under Assets/ and
        // ProjectSettings/ that the build changed (other packages' build hooks don't always undo their changes).
        public static UbFileSnapshot SnapshotFiles() => new UbFileSnapshot(Commands.SnapshotFiles());
    }

    // The state of the project's files at one moment (git status, or write times without git); see UbBuild.SnapshotFiles.
    public sealed class UbFileSnapshot
    {
        internal readonly Commands.FileSnapshot Files;
        internal UbFileSnapshot(Commands.FileSnapshot files) => Files = files;
    }

    // One build's outcome. Answer() formats it the way every ub build answers, and saves it for `ub build status`:
    //   result=Succeeded target=StandaloneWindows64 time=42.1s size=80.0 MB errors=0 warnings=3 <Extra...>
    //   output: <Output>            (marked incomplete when the build failed)
    //   changed during build: ...   (when FilesBefore is set and files changed)
    //   <Lines...>
    //   error: <the first 10 Errors>
    public sealed class UbBuildResult
    {
        // Succeeded, Failed or Cancelled; anything but Succeeded makes the answer an ERROR.
        public string Result = "Succeeded";
        public BuildTarget Target;
        public TimeSpan Time;
        public string Output;
        public long Size = -1; // bytes; -1 leaves it out, as does a failed build
        public UbFileSnapshot FilesBefore; // from UbBuild.SnapshotFiles before the build, to list what it changed
        public int ErrorCount = -1, WarningCount = -1; // -1 leaves them out
        public readonly List<string> Extra = new List<string>(); // more key=value pairs for the first line
        public readonly List<string> Lines = new List<string>(); // e.g. "report: <path>", "launched pid=..."
        public readonly List<string> Errors = new List<string>();

        public bool Succeeded => Result == "Succeeded";

        // The answer to return from the command. `what` names the build in `ub build status`, e.g. "vrchat test".
        public string Answer(string what)
        {
            var sb = new StringBuilder();
            sb.Append($"result={Result} target={Target} time={Time.TotalSeconds:0.0}s");
            // A failed incremental build can leave a partial player behind, so don't make it look usable.
            if (Size >= 0 && Succeeded) sb.Append(" size=" + Commands.Bytes(Size));
            if (ErrorCount >= 0) sb.Append($" errors={ErrorCount}");
            if (WarningCount >= 0) sb.Append($" warnings={WarningCount}");
            foreach (var x in Extra) sb.Append(" " + x);
            sb.AppendLine();
            if (Output != null) sb.AppendLine("output: " + Output + (Succeeded ? "" : " (incomplete: the build failed)"));
            if (FilesBefore != null && Commands.ChangedFiles(FilesBefore.Files) is string changed) sb.AppendLine(changed);
            foreach (var l in Lines) sb.AppendLine(l);
            foreach (var e in Errors.Take(10)) sb.AppendLine("error: " + e.Trim().Split('\n')[0]);
            if (Errors.Count > 10) sb.AppendLine($"... {Errors.Count - 10} more errors");
            Directory.CreateDirectory(Path.GetDirectoryName(Commands.LastBuildFile));
            File.WriteAllText(Commands.LastBuildFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} build {what}\n{sb}");
            return Succeeded ? sb.ToString() : "ERROR: build " + sb;
        }
    }
}

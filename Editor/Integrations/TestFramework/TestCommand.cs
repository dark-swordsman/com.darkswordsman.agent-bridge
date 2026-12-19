using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DarkSwordsman.AgentBridge
{
    // `test` runs edit-mode tests synchronously through the Test Framework's TestRunnerApi. It lives in its
    // own assembly, compiled only when com.unity.test-framework (1.1.3+, for synchronous runs) is installed,
    // so the core keeps no dependencies, and registers itself like any extension command.
    internal static class TestCommand
    {
        [UbCommand("test", Usage = "test [assembly=<name>] [filter=<regex on full test name>] [all=0] [limit=50]",
            Description = "Runs edit-mode tests and prints pass/fail counts, then failures.", Timeout = 600)]
        private static string Test(UbArgs a)
        {
            var mode = a.Get("mode", "edit");
            // Play mode runs reload the domain mid-run, which would drop the request.
            if (mode == "play") throw new ArgumentException("only mode=edit is supported; run play mode tests from the Test Runner window");
            if (mode != "edit") throw new ArgumentException($"unknown mode '{mode}'; use mode=edit");
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new ArgumentException("exit play mode first (ub play exit)");

            // A dirty scene makes the runner show a save dialog, which would block the editor until someone clicks it.
            var dirty = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s => s.isDirty)
                .Select(s => s.path.Length > 0 ? s.path : "(untitled)").ToList();
            if (dirty.Count > 0)
                throw new ArgumentException("scenes have unsaved changes and the Test Runner would ask to save them; `ub save` or discard first: " + string.Join(", ", dirty));

            var assembly = a.Get("assembly");
            var known = TestAssemblies();
            if (assembly != null && !known.Contains(assembly))
                throw new ArgumentException($"no test assembly '{assembly}'. Test assemblies: {string.Join(", ", known)}");
            var filter = a.Get("filter");

            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var collector = new Collector();
            api.RegisterCallbacks(collector);
            try
            {
                api.Execute(new ExecutionSettings(new Filter
                {
                    testMode = TestMode.EditMode,
                    assemblyNames = assembly == null ? null : new[] { assembly },
                    groupNames = filter == null ? null : new[] { filter },
                }) { runSynchronously = true });
            }
            finally
            {
                api.UnregisterCallbacks(collector);
                Object.DestroyImmediate(api);
            }
            if (collector.Result == null) throw new InvalidOperationException("the test run did not finish synchronously");

            var leaves = new List<ITestResultAdaptor>();
            Leaves(collector.Result, leaves);
            if (leaves.Count == 0)
                throw new ArgumentException("no tests matched" + (assembly != null ? $" assembly={assembly}" : "") + (filter != null ? $" filter={filter}" : "") +
                    $". Test assemblies: {string.Join(", ", known)}. A package's tests only run when it is listed under \"testables\" in Packages/manifest.json");

            int Count(TestStatus s) => leaves.Count(l => l.TestStatus == s);
            var sb = new StringBuilder();
            sb.AppendLine($"passed={Count(TestStatus.Passed)} failed={Count(TestStatus.Failed)} skipped={Count(TestStatus.Skipped)} inconclusive={Count(TestStatus.Inconclusive)} ({collector.Result.Duration:0.00} s)");
            var shown = leaves.Where(l => a.Bool("all", false) || l.TestStatus != TestStatus.Passed).ToList();
            var limit = a.Int("limit", 50);
            foreach (var l in shown.Take(limit))
            {
                var line = $"{l.TestStatus.ToString().ToLowerInvariant()} {l.FullName}";
                var message = l.Message?.Trim().Split('\n')[0].Trim();
                sb.AppendLine(string.IsNullOrEmpty(message) ? line : $"{line}: {message}");
            }
            if (shown.Count > limit) sb.AppendLine($"... {shown.Count - limit} more (limit={limit})");
            return sb.ToString();
        }

        private static void Leaves(ITestResultAdaptor r, List<ITestResultAdaptor> into)
        {
            // An empty suite has no children either, so check IsSuite rather than HasChildren.
            if (!r.Test.IsSuite) { into.Add(r); return; }
            if (r.HasChildren) foreach (var c in r.Children) Leaves(c, into);
        }

        // Project assemblies whose compiled code uses NUnit, i.e. test assemblies. Unity passes NUnit and the test
        // runner to nearly every assembly's compiler once the Test Framework is installed, but only code that uses
        // them keeps the reference in its metadata.
        private static List<string> TestAssemblies()
        {
            var project = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.Editor).Select(x => x.name));
            return AppDomain.CurrentDomain.GetAssemblies()
                .Where(x => !x.IsDynamic && project.Contains(x.GetName().Name))
                .Where(x => !x.GetName().Name.EndsWith(".TestRunner")) // the Test Framework itself
                .Where(x => x.GetReferencedAssemblies().Any(r => r.Name == "nunit.framework"))
                .Select(x => x.GetName().Name).OrderBy(n => n).ToList();
        }

        private class Collector : ICallbacks
        {
            public ITestResultAdaptor Result;
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void RunFinished(ITestResultAdaptor result) => Result = result;
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }
        }
    }
}

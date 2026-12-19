using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // One command the bridge can run: a built-in, an extension ([UbCommand]) or a build provider.
    internal sealed class CommandEntry
    {
        public string Name;
        public string Usage;
        public string Description;
        public string Source; // assembly, for extensions
        public int Timeout; // seconds ub should wait; 0 = ub's default
        public Func<UbArgs, object> Invoke; // returns string or Task<string>
    }

    // Finds extension commands and build providers through TypeCache, once per script load, and resolves a
    // request to the entry that answers it.
    internal static class Registry
    {
        // Built-ins that block the editor for long, and how long ub should wait for them.
        private static readonly Dictionary<string, int> BuiltInTimeouts = new Dictionary<string, int> { ["menu"] = 600, ["build"] = 1800 };

        // Commands that come from an optional assembly, and what to install when it didn't compile.
        private static readonly Dictionary<string, string> Optional = new Dictionary<string, string>
        {
            ["test"] = "test needs the Test Framework package (com.unity.test-framework 1.1.3 or newer)",
        };

        private static readonly Regex ValidName = new Regex("^[a-z0-9][a-z0-9_.-]*$");

        internal static readonly Dictionary<string, CommandEntry> Extensions = new Dictionary<string, CommandEntry>();
        internal static readonly Dictionary<string, CommandEntry> BuildProviders = new Dictionary<string, CommandEntry>();
        internal static readonly string[] BuiltInBuildActions = { "status", "player", "bundles", "run" };

        static Registry()
        {
            foreach (var m in TypeCache.GetMethodsWithAttribute<UbCommandAttribute>())
            {
                var at = m.GetCustomAttribute<UbCommandAttribute>();
                var taken = Commands.All.ContainsKey(at.Name) || Extensions.ContainsKey(at.Name) ? "a command with that name already exists" : null;
                if (Make(m, at.Name, at.Usage, at.Description, at.Timeout, "[UbCommand]", taken) is CommandEntry e) Extensions[at.Name] = e;
            }
            foreach (var m in TypeCache.GetMethodsWithAttribute<UbBuildProviderAttribute>())
            {
                var at = m.GetCustomAttribute<UbBuildProviderAttribute>();
                var taken = BuiltInBuildActions.Contains(at.Name) || BuildProviders.ContainsKey(at.Name) ? "a build action with that name already exists" : null;
                if (Make(m, at.Name, at.Usage, at.Description, at.Timeout, "[UbBuildProvider]", taken) is CommandEntry e) BuildProviders[at.Name] = e;
            }
        }

        private static CommandEntry Make(MethodInfo m, string name, string usage, string description, int timeout, string kind, string taken)
        {
            var where = $"{m.DeclaringType?.FullName}.{m.Name} ({m.DeclaringType?.Assembly.GetName().Name})";
            string problem = null;
            var ps = m.GetParameters();
            if (name == null || !ValidName.IsMatch(name)) problem = $"name '{name}' must be lowercase letters, digits, '-', '_' or '.'";
            else if (taken != null) problem = $"'{name}': {taken}";
            else if (!m.IsStatic || ps.Length != 1 || ps[0].ParameterType != typeof(UbArgs)) problem = "the method must be static and take one UbArgs";
            else if (m.ReturnType != typeof(string) && m.ReturnType != typeof(Task<string>)) problem = "the method must return string or Task<string>";
            if (problem != null)
            {
                Debug.LogError($"[AgentBridge] skipped {kind} on {where}: {problem}");
                return null;
            }
            return new CommandEntry
            {
                Name = name,
                Usage = usage,
                Description = description,
                Source = m.DeclaringType?.Assembly.GetName().Name,
                Timeout = timeout > 0 ? timeout : m.ReturnType == typeof(Task<string>) ? 600 : 0,
                Invoke = a =>
                {
                    try
                    {
                        return m.Invoke(null, new object[] { a });
                    }
                    catch (TargetInvocationException e) when (e.InnerException != null)
                    {
                        ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                        throw;
                    }
                },
            };
        }

        // The entry for a request, or an ArgumentException that lists what exists.
        internal static CommandEntry Resolve(string cmd, UbArgs a)
        {
            if (cmd == "build" && a.Get("action") is string action && BuildProviders.TryGetValue(action, out var provider)) return provider;
            if (Commands.All.TryGetValue(cmd, out var fn))
                return new CommandEntry { Name = cmd, Invoke = fn, Timeout = BuiltInTimeouts.TryGetValue(cmd, out var t) ? t : 0 };
            if (Extensions.TryGetValue(cmd, out var e)) return e;
            if (Optional.TryGetValue(cmd, out var hint)) throw new ArgumentException(hint);
            throw new ArgumentException($"unknown command '{cmd}'. Commands: {string.Join(", ", Names())}");
        }

        private static IEnumerable<string> Names() => Commands.All.Keys.Concat(Extensions.Keys).OrderBy(k => k);

        // help [<command>]
        internal static string Help(UbArgs a)
        {
            if (a.Get("action") is string name)
            {
                if (Commands.All.ContainsKey(name)) return $"{name} is built in; the package README documents it\n";
                if (Extensions.TryGetValue(name, out var e)) return Describe(e, "");
                if (Optional.TryGetValue(name, out var hint)) return hint + "\n";
                throw new ArgumentException($"no command '{name}'. Commands: {string.Join(", ", Names())}");
            }
            var sb = new StringBuilder();
            sb.AppendLine("built in (see the package README): " + string.Join(", ", Commands.All.Keys.OrderBy(k => k)));
            sb.AppendLine(Extensions.Count == 0 ? "extensions: none" : "extensions:");
            foreach (var e in Extensions.Values.OrderBy(e => e.Name)) sb.Append(Describe(e, "  "));
            sb.AppendLine(BuildProviders.Count == 0 ? "build providers: none" : "build providers (ub build <name> ...):");
            foreach (var e in BuildProviders.Values.OrderBy(e => e.Name)) sb.Append(Describe(e, "  "));
            var missing = Optional.Keys.Where(k => !Extensions.ContainsKey(k)).ToList();
            if (missing.Count > 0) sb.AppendLine("not installed: " + string.Join("; ", missing.Select(k => Optional[k])));
            return sb.ToString();
        }

        private static string Describe(CommandEntry e, string indent) =>
            $"{indent}{e.Usage ?? e.Name}  [{e.Source}]\n" + (string.IsNullOrEmpty(e.Description) ? "" : $"{indent}  {e.Description}\n");
    }
}

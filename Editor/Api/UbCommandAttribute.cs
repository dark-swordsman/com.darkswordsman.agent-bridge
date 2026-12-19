using System;

namespace DarkSwordsman.AgentBridge
{
    // Makes a static method a ub command, found at load through TypeCache, so another package or a project's
    // editor scripts can add commands without touching this one. The method takes one UbArgs and returns either
    // string (the answer) or Task<string> for work that finishes over later editor updates; the answer is
    // written when the task completes. Throw ArgumentException for user errors: its message becomes the
    // ERROR: line, and should say what does exist. A name that's already taken is logged and skipped.
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class UbCommandAttribute : Attribute
    {
        public UbCommandAttribute(string name) => Name = name;

        // Lowercase, no spaces, e.g. "vrcf-toggles".
        public string Name { get; }

        // One line listed by `ub help`, e.g. "vrcf-toggles path=<avatar root> [limit=50]".
        public string Usage { get; set; }

        public string Description { get; set; }

        // Seconds ub waits for the answer when the caller gives no --timeout. 0 means ub's default (30 s, or
        // 600 s for a command returning Task<string>). Set it for anything that blocks the editor for long.
        public int Timeout { get; set; }
    }

    // Adds a build flow to `ub build`: `ub build <name> [<sub>] ...` calls the method, and `ub build` lists it.
    // Same method shape as [UbCommand]. Use UbBuild.CheckCanBuild before starting and report through
    // UbBuildResult, so every build answers in the same shape and `ub build status` shows it.
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class UbBuildProviderAttribute : Attribute
    {
        public UbBuildProviderAttribute(string name) => Name = name;

        // Lowercase, no spaces, e.g. "vrchat". The built-in actions (status, player, bundles, run) are taken.
        public string Name { get; }

        public string Usage { get; set; }

        public string Description { get; set; }

        // As UbCommandAttribute.Timeout, but builds default to 1800 s.
        public int Timeout { get; set; } = 1800;
    }
}

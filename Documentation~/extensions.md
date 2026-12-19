# Extending Agent Bridge

Other packages, and a project's own editor scripts, can add to `ub` without changing this package. There are three extension points:

| Point | What it adds | Example |
|---|---|---|
| `[UbCommand]` | A new command | `ub count-lights path=Level` |
| `[UbBuildProvider]` | A build flow under `ub build` | `ub build vrchat test` |
| `IUbComponentNames` | Names that `component=` matches and listings print | `component=Toggle` finds VRCFury Toggle features |

Everything public is in the `DarkSwordsman.AgentBridge` namespace, in the `DarkSwordsman.AgentBridge.Editor` assembly. The API is new and may still change before 1.0; the CHANGELOG calls out any change.

## Where the code goes

- **In a project:** any editor script (under an `Editor` folder) can use the API directly, since the core assembly is auto-referenced.
- **In a package or with an asmdef:** reference `DarkSwordsman.AgentBridge.Editor` and limit the assembly to the Editor platform. To make the bridge optional for your package, compile the integration only when it's installed:

```json
{
    "name": "MyPackage.AgentBridge",
    "references": ["MyPackage.Editor", "DarkSwordsman.AgentBridge.Editor"],
    "includePlatforms": ["Editor"],
    "autoReferenced": false,
    "defineConstraints": ["MY_PACKAGE_AGENT_BRIDGE"],
    "versionDefines": [
        { "name": "com.darkswordsman.agent-bridge", "expression": "0.4.0", "define": "MY_PACKAGE_AGENT_BRIDGE" }
    ]
}
```

The integrations in this repo (`Editor/Integrations/`) work the same way in reverse: each one compiles only when *its* package is installed, and uses nothing but the public API.

Commands and providers are found at every script load through `TypeCache`. `ub help` lists what was found. A command that's skipped (wrong signature, bad or taken name) logs an `[AgentBridge] skipped …` error once, which `ub logs` shows.

## Commands

```csharp
using DarkSwordsman.AgentBridge;
using UnityEngine;

static class LightCommands
{
    [UbCommand("count-lights", Usage = "count-lights [path=<root>]", Description = "Counts lights under an object, or in the scene.")]
    static string CountLights(UbArgs a)
    {
        if (a.Get("path") == null)
            return $"{Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length} lights\n";
        using (var t = UbTarget.From(a))
            return $"{t.Object.GetComponentsInChildren<Light>(true).Length} lights under {Ub.ScenePath(t.Object.transform)}\n";
    }
}
```

- **Shape:** a static method (any visibility) that takes one `UbArgs` and returns `string`, or `Task<string>` (see below).
- **Name:** lowercase letters, digits, `-`, `_` and `.`. Names are flat; a name that a built-in or another extension already uses is skipped. A prefix for your package (`vrcf-toggles`) avoids clashes.
- **Arguments:** `a.Get(key, fallback)`, `a.Require(key)`, `a.Int`, `a.Bool` (`1`, `true` or `yes`), and `a.Pairs` for free-form keys in request order. The first bare word on the command line arrives as `action`, the second as `sub`.
- **Errors:** throw `ArgumentException` for anything the caller got wrong. Its message becomes the `ERROR:` line, so say what does exist (similar names, valid values). Other exceptions print their type and stack trace.
- **Output:** short plain text, filtered by default, with `limit=`/`filter=` where a list could be long. `ub` prints a capped preview and keeps the full answer on disk.
- **Timeout:** `ub` waits 30 s by default. If the command can block the editor longer, set `Timeout` (seconds); `ub` extends its wait when the bridge picks the request up. An explicit `--timeout` from the caller still wins.

### Work that takes several editor updates

Return `Task<string>` when the work finishes over later editor updates, for example an SDK call that returns a `Task`, or anything driven by callbacks. The bridge keeps polling other requests and writes the answer when the task completes. A faulted task answers like a thrown exception.

```csharp
[UbCommand("wait-frames", Usage = "wait-frames [n=10]", Timeout = 60)]
static async Task<string> WaitFrames(UbArgs a)
{
    var n = a.Int("n", 10);
    for (var i = 0; i < n; i++) await NextEditorUpdate();
    return $"waited {n} editor updates\n";
}

static Task NextEditorUpdate()
{
    var done = new TaskCompletionSource<bool>();
    EditorApplication.CallbackFunction tick = null;
    tick = () => { EditorApplication.update -= tick; done.SetResult(true); };
    EditorApplication.update += tick;
    return done.Task;
}
```

`await` in the editor resumes on the main thread, so Unity APIs are safe after it. Task-based commands wait 600 s by default. If scripts reload before the task finishes (a recompile, or entering play mode with domain reload on), the task is lost and `ub` gets `ERROR: scripts reloaded before … finished`.

## Writes

Every write goes through `UbEdit`, so extension writes behave like the built-ins: one Undo step per command in a scene, and load, change and save for `asset=<.prefab>`. Report what changed as `old -> new`.

```csharp
[UbCommand("rename", Usage = "rename <target> to=<name>")]
static string Rename(UbArgs a)
{
    var to = a.Require("to");
    using (var e = UbEdit.From(a, "rename"))
    {
        var before = e.Object.name;
        if (!e.IsAsset) Undo.RecordObject(e.Object, "ub rename");
        e.Object.name = to;
        return e.Commit($"name: {before} -> {to}\n");
    }
}
```

`UbEdit.From(a, action, pathOptional)` resolves `path=` in the open scene (or the open prefab stage), or `asset=<.prefab> [path=…]` inside the prefab's contents. `e.PathOf(transform)` prints a path in the same form. `e.Commit(result)` collapses the Undo group and marks the scene dirty, or saves the prefab; scene edits still need `ub save`.

For reads, `UbTarget.From(a, loadContents)` resolves the same targets without writing (`loadContents: true` loads a prefab's contents, which prefab-instance APIs need). Dispose both.

`Ub.FindComponent(go, name, index)` picks a component the way `component=`/`index=` do, including integration names, and errors with what's on the object. `Ub.Label(component)` prints a component the way listings do.

## Build providers

A build provider adds `ub build <name> [<step>] …`. `ub build` and `ub help` list providers, and `ub build status` shows the last result of any build.

```csharp
[UbBuildProvider("my-sdk", Usage = "build my-sdk [test|upload]", Description = "Builds through MySDK's pipeline.")]
static async Task<string> Build(UbArgs a)
{
    var target = UbBuild.CheckCanBuild(a); // play mode, target=, missing modules, unsaved scenes
    var step = a.Get("sub", "test");
    var before = UbBuild.SnapshotFiles();
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var output = await MySdk.BuildAsync(step == "upload");
    return new UbBuildResult
    {
        Result = output != null ? "Succeeded" : "Failed",
        Target = target,
        Time = watch.Elapsed,
        Output = output,
        FilesBefore = before,
    }.Answer($"my-sdk {step}");
}
```

- `UbBuild.CheckCanBuild(a)` applies the same refusals as `build player` and returns the active target.
- `UbBuild.SnapshotFiles()` before the build, set as `FilesBefore`, makes the answer list files under `Assets/` and `ProjectSettings/` that the build changed (by `git status` in a git repo, else by write time). Other packages' build hooks don't always undo their changes when a build fails.
- `UbBuildResult.Answer(what)` formats the shared answer and records it for `ub build status`. The first line is always `result=<Succeeded|Failed|Cancelled> target=… time=…`, followed by `size=`, `errors=` and `warnings=` when you set them and any `Extra` key=value pairs. Then come `output:`, your `Lines` (a report path, a launched PID and log path, the arguments a client was started with) and the first ten `Errors`. A failed result answers as an `ERROR:`, so `ub` exits with 1, leaves out `size=` and marks the output incomplete.
- Providers default to a 1800 s timeout. Most SDK build flows are asynchronous, which is what `Task<string>` is for.

## Component names

Some packages put many kinds of thing in one component type. VRCFury, for example, keeps every feature in a `VRCFury` component. `IUbComponentNames` lets `component=` match them by the name a person would use, and makes listings print that name:

```csharp
sealed class MyFeatureNames : IUbComponentNames
{
    public string Label(Component c) => c is MyFeatureHost h ? $"MyFeature:{h.Kind}" : null;
    public bool Matches(Component c, string name) => c is MyFeatureHost h && h.Kind == name;
}
```

Return `null` from `Label` and `false` from `Matches` for components you don't handle; the type name always matches as well. Implementations need a public parameterless constructor and are created once per script load. `Editor/Integrations/VRCFury/VRCFuryNames.cs` is a complete example.

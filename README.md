# Agent Bridge

A small Unity editor package that lets coding agents (Claude Code, Codex, Cursor, …) read and edit the open editor. Any agent with a shell can use the `ub` CLI, and there's an optional MCP server for clients without one. Answers are short plain text with a capped preview; the full output stays on disk to grep.

It's a general Unity tool, built and tested on **Unity 2022.3** for **VRChat** projects. Integrations for VRCFury and Poiyomi light up when those packages are present and stay out of the way otherwise.

## ⚠️ Risks: read this first

**This is vibe coded slop, use at your own risk.** More concretely:

- **Edits happen without confirmation.** `ub` changes the open editor directly. Scene edits can be undone (one Undo step per command) and stay unsaved until `ub save`. **Prefab, asset and material edits save to disk immediately.** Commit to git before you let an agent loose.
- **`menu` runs any menu item,** which in practice means arbitrary editor code, including from other packages.
- **No authentication.** Anything that can write a file into `<project>/Temp/AgentBridge/in/` can drive the editor while it's open. That's no more than local file access already allows, but know it's there. Nothing listens on the network.
- **Your agent's permission settings are the only gate.** Keep per-command approval on (for the shell or the MCP tool) until you trust what it does.
- Tested on Linux with Unity 2022.3. **Windows is written for but not yet confirmed**; see [issue #1](https://github.com/dark-swordsman/com.darkswordsman.agent-bridge/issues/1).

## 🤔 Why not just a Unity MCP server?

MCP results are large and stay in the agent's context for the rest of the session. A scene hierarchy can be 50 KB+, and a Poiyomi material has hundreds of properties. Existing tools also often can't see inactive objects, can't read or write a single serialized property, and fail across script reloads. The bridge answers narrow questions, caps what it prints, and waits out recompiles instead of failing.

## 📦 Install

Pick one:

- **From git:** in Package Manager, use **+ > Add package from git URL…** with `https://github.com/dark-swordsman/com.darkswordsman.agent-bridge.git#v0.3.1`. The `#v0.3.1` pins a release; without it you get whatever release is on `main` when you install.
- **From disk:** clone the repo somewhere outside your project, then use **+ > Add package from disk…** and pick its `package.json`.

`main` always matches the latest release. Day-to-day work happens on `dev`, which may be broken at any time, so don't install from it unless you're testing a fix.

The CLI is `Tools~/ub`, written in Python 3.7+ with no dependencies. **Tools > Agent Bridge > Copy ub Path** copies its location; with a git install it lives under `Library/PackageCache/`. Run it from anywhere inside the project, or pass `--project DIR`. On Windows, run `Tools~\ub.cmd` (the menu item copies that path there), which starts the script with `py` or `python`.

## 🔍 Reads

Each command's general form comes first, with its examples indented below it. `<x>` is a value you fill in, `[key=value]` is optional and shows the default, and `a | b` means one or the other. `<target>` is `path=<scene path>`, or `asset=<prefab> [path=<child path>]` to work inside a prefab asset. `<type>` is a component type, or a name an integration adds (such as a VRCFury feature).

```
ub help [<command>]                                      # every command, including extensions and build providers

ub ping                                                  # Unity state, open scenes, selection

ub find name=<substring> [component=<type>] [limit=200]  # scene paths, inactive objects included
    ub find name=Hoodie

ub hierarchy <target> [depth=2] [components=1]
    ub hierarchy path=Avatar depth=1
    ub hierarchy asset="Assets/Avatar/Avatar.prefab" depth=1

ub props <target> [component=<type>] [index=<n>] [filter=<substring>] [limit=400]
    ub props path=Avatar/Hoodie component=Toggle         # VRCFury features match by feature type
    ub props path=Avatar/Body component=SkinnedMeshRenderer filter=m_Materials

ub props asset=<non-prefab asset> [sub=<sub-asset name>] [filter=<substring>] [limit=400]  # plain assets work too
    ub props asset="Assets/Avatar/Parameters.asset"

ub material (asset=<.mat> | <target> [slot=0]) [prefix=<property prefix>] [keywords=0]
    ub material asset="Assets/Avatar/Body.mat" prefix=_Color
    ub material path=Avatar/Body slot=0 prefix=_UDIM

ub mesh <target> [shapes=<substring>]                    # blendshapes, UV tiles they move, bones
    ub mesh path=Avatar/Hoodie shapes=Hide

ub overrides <target> [filter=<substring>] [limit=200] [defaults=0]  # prefab instance overrides
    ub overrides path=Avatar

ub logs [-g <regex>] [--all] [--stack] [--raw]           # console messages since the last `ub logs`
    ub logs
    ub logs -g "error|exception"
```

## ✏️ Writes

The full design is in `Documentation~/write-commands.md`.

```
ub set <target> component=<type> [index=<n>] <propertyPath>=<value> ...
    ub set path=Avatar/Hoodie component=Transform m_LocalPosition=0,0.1,0
    ub set path=Avatar/Hoodie component=GameObject m_IsActive=false
    ub set path=Avatar/Hoodie component=Toggle content.name="Clothing/Hoodie" content.saved=true
    ub set path=Avatar/Hoodie component=Toggle content.state.actions.Array.size=1 "content.state.actions.Array.data[0]=new:BlendShapeAction"
    ub set asset="Assets/Avatar/Avatar.prefab" path=Body component=SkinnedMeshRenderer "m_Materials.Array.data[0]=Assets/Avatar/Body.mat"

ub set asset=<non-prefab asset> [sub=<sub-asset name>] <propertyPath>=<value> ...
    ub set asset="Assets/Avatar/Parameters.asset" "parameters.Array.data[3].saved=false"

ub setmat (asset=<.mat> | <target> [slot=0]) <_Property>=<value> ...
    ub setmat asset="Assets/Avatar/Body.mat" _Color="#ff8080" _Cutoff=0.5

ub create [<target>] name=<name> [prefab=<prefab>]       # <target> is the parent; none means the scene root
    ub create path=Avatar name=Props                     # or prefab=Assets/x.prefab for a linked instance

ub duplicate <target> [name=<name>]
    ub duplicate path=Avatar/Hoodie name="Hoodie 2"

ub reparent <target> to=<new parent path> [keepworld=1] [sibling=<n>]  # empty to= moves it to the root
    ub reparent path=Avatar/Props to=Avatar/Armature/Hips  # keeps world position unless keepworld=0

ub addcomp <target> type=<component type> [<propertyPath>=<value> ...]  # pairs are set on the new component, as `set` would
    ub addcomp path=Avatar/Props type=BoxCollider m_IsTrigger=true
    ub addcomp path=Avatar/Props type=VRCFury content=new:Toggle

ub rmcomp <target> component=<type> [index=<n>]
    ub rmcomp path=Avatar/Props component=BoxCollider

ub delete <target>
    ub delete path=Avatar/Props

ub revert <target> [component=<type> [index=<n>]] [prop=<propertyPath>] [to=<prefab>]
    ub revert path=Avatar/Body component=SkinnedMeshRenderer "prop=m_Materials.Array.data[0]"

ub apply <target> [component=<type> [index=<n>]] [prop=<propertyPath>] [to=<prefab>]
    ub apply path=Avatar/Body                            # that object's and its components' overrides

ub select path=<scene path>                              # works on inactive objects
    ub select path=Avatar

ub menu item=<menu path>                                 # waits up to 600 s
    ub menu item="Tools/VRCFury/Build an Editor Test Copy"

ub refresh                                               # AssetDatabase.Refresh

ub save [scene=<scene path>]                             # dirty scenes, the prefab stage, and assets
    ub save

ub open scene=<scene path> [additive=0] [force=0]        # refuses with unsaved changes unless force=1
    ub open scene="Assets/Scenes/Main.unity"

ub play [enter|exit|pause|resume]                        # alone, shows play mode status
    ub play enter
```

- `set` takes `<propertyPath>=<value>` pairs and applies them in order. It accepts the same paths and value formats that `props` prints, so you can read a value and write it back. `component=GameObject` targets the GameObject itself. On a non-prefab asset (`.asset`, `.controller`, …), `set` edits the asset itself, and `sub=` picks a sub-asset by name.
- Scene edits are undoable, one Undo step per command (`ub menu item=Edit/Undo` works). They only dirty the scene until `save`. Edits with `asset=<.prefab>` or on plain assets, and `setmat`, save the asset immediately, so commit first.
- Each write prints what changed (`old -> new`). Errors list what does exist: similar property paths, the components on the object, the types that fit a managed reference.

## 🧪 Tests

```
ub test [assembly=<name>] [filter=<regex>] [all=0] [limit=50]  # edit-mode tests; counts, then failures
    ub test
    ub test assembly=MyPackage.Tests.Editor
    ub test filter=Toggle all=1                          # all=1 lists passing tests too
```

- Needs the Test Framework package (`com.unity.test-framework` 1.1.3 or newer); without it, `test` answers with an error saying so.
- Runs edit-mode tests synchronously, so the answer comes back when the run ends. Play mode tests reload the domain mid-run and aren't supported; run them from the Test Runner window.
- Refuses while a scene has unsaved changes, because the Test Runner would block on a save dialog. `ub save` first, or discard the changes.
- A package's tests only run when the package is listed under `"testables"` in the project's `Packages/manifest.json`.

## 🏗️ Builds

```
ub build [status]                                        # active target (and Unity 6 build profile), last result
ub build player [scenes=<a.unity,b.unity>] [out=Builds/<target>/<product>] [dev=0] [run=0] [args=<player args>]
    ub build player
    ub build player dev=1 run=1 args="-screen-width 1280 -screen-height 720"
ub build bundles [assets=<a.prefab,b.mat>] [out=Builds/<target>/AssetBundles]  # all bundles, or the ones holding those assets
    ub build bundles
ub build run [args=<player args>]                        # relaunch the last player built with `build player`
    ub build run args="-batchmode -nographics"
```

- Builds use Unity's `BuildPipeline` for the **active build target**. `target=` only confirms it: building for another platform means switching first, which reimports assets and reloads scripts and would drop the request. Switch in Build Settings (or your SDK's build panel), then build.
- A build blocks the editor until it ends, so the answer comes back when the build finishes. `ub` waits up to 1800 s by default; raise it with `--timeout`.
- Other packages can add build flows (for example an SDK's "Build & Test") as build providers: `ub build <provider> [<step>]`. `ub build` and `ub help` list them. See `Documentation~/extensions.md`.
- Refuses while a scene has unsaved changes, because builds read scenes from disk. `ub save` first, or discard the changes.
- Scenes come from `scenes=`, else the enabled scenes in Build Settings, else the open scenes. On Unity 6, an active build profile is built as the Build Profiles window would, with its own scene list, unless you pass `scenes=`.
- Output paths are relative to the project. Add `Builds/` to your `.gitignore`.
- The answer starts with one line, `result=Succeeded target=… time=… size=… errors=… warnings=…`, then the output path and up to 10 errors. A failed build leaves out `size=` and marks the output `(incomplete: the build failed)`, since an incremental build can leave a partial player on disk. The full report (every step and message) is in `Temp/AgentBridge/build/report.txt`, and `build status` repeats the last result.
- Other packages' build hooks still run, and some only undo their changes when a build succeeds (XR Management, for example, can leave an entry in Player Settings' preloaded assets). So the answer lists files under `Assets/` and `ProjectSettings/` that changed during the build, as `changed during build: …`. In a git repo it compares `git status` before and after, so files a build rewrites unchanged aren't listed; without git it compares write times, which lists those too.
- `run=1` and `build run` start a desktop player with `-logFile Temp/AgentBridge/build/player.log` plus your `args=`, and print its PID, the full command line and the log path.

## 🔌 MCP

For clients without a shell, or if you prefer MCP tools, `ub mcp` serves the same commands as an MCP server over stdio. It has no dependencies; it's the same Python file. With Claude Code:

```
claude mcp add unity -- python3 /path/to/Tools~/ub mcp --project /path/to/YourProject
```

On Windows, use `py` instead of `python3`, since `python3` there often opens the Microsoft Store.

There are two tools:
- `unity(command, args, max, timeout)` runs any command above. For example, `{"command": "set", "args": {"path": "Avatar/Hoodie", "component": "Transform", "m_LocalPosition": "0,0.1,0"}}`.
- `unity_logs(grep, stack, all, raw)` reads the console.

It deliberately exposes one generic tool rather than one per command, because every tool's schema costs context in every session. Answers are capped the same way as the CLI's. The risks above apply equally; your client's tool-approval setting is the gate.

## ⚙️ General

- `path=` is a scene path whose first segment is a root object. With `asset=`, it's a path inside that prefab (empty means the root).
- Quote any argument containing `[ ]` or spaces. zsh treats brackets as a glob pattern and fails.
- `--max N` caps the printed preview (6000 characters by default). The full answer stays in `Temp/AgentBridge/out/`, so it can be grepped.
- `--timeout S` defaults to 30. Slow commands extend it themselves when Unity picks them up (`menu` and `test` to 600, `build` to 1800, extensions as they declare); an explicit `--timeout` wins. Requests wait while Unity compiles or imports. A request nobody picked up is removed when it times out.
- Bare words after the command become `action=` and then `sub=`: `ub play enter`, `ub build vrchat test`.
- A modal dialog (a build hook's prompt, a save prompt) blocks the editor until a person answers it, and nothing gets an answer meanwhile. On Linux (X11) and Windows, when an answer is late and the editor has shown a dialog for 8 s, `ub` stops waiting and names it (exit code 3). A command that was already running carries on once someone answers; a build's result then shows in `ub build status`. Windows detection is untested so far; macOS has none.
- Exit codes:
  - 0: success
  - 1: `ERROR: …` answer
  - 2: usage error
  - 3: timeout, or the editor is stuck on a dialog

## 📝 Notes

- How it works: `ub` writes `Temp/AgentBridge/in/<id>.req`, a command line followed by `key=value` lines. `Editor/AgentBridge.cs` polls that folder every 0.25 s from `EditorApplication.update` and writes `out/<id>.txt`. There's no network and no open port.
- **Unfocused editor:** on Linux, the update loop keeps running while Unity is in the background. On Windows, Unity may throttle it. If requests hang until you click into Unity, that's why. A Win32 timer calling `EditorApplication.QueuePlayerLoopUpdate()` (as mcp-unity's `McpBackgroundTick.cs` does) would fix it. Reports welcome.
- `logs` reads Editor.log directly and never talks to Unity. The log is in `~/.config/unity3d/` on Linux, `%LOCALAPPDATA%\Unity\Editor\` on Windows and `~/Library/Logs/Unity/` on macOS; override with `UB_EDITOR_LOG`.
  - By default it prints only console messages (the line before each `(Filename: …)` marker) and compiler `error CS`/`warning CS` lines, and filters out mcp-unity's request echo.
  - `--stack` adds stack frames, `--raw` prints every log line, and `--all` starts from the top of the log rather than the last `ub logs`.
- `overrides` hides default overrides (root name and position) unless `defaults=1`.

## 🧩 Integrations

Each lives in `Editor/Integrations/` in its own assembly, compiled only when its package is installed, and plugs in through the same extension API other packages use:

- **VRCFury** (`com.vrcfury.vrcfury`): `component=Toggle` (or any feature type) matches VRCFury components by feature, and listings print `VRCFury:Toggle(<name>)`. `addcomp type=VRCFury content=new:Toggle` creates one, and `set` reaches into feature content, including `new:<ActionType>` for action lists. This reads VRCFury's serialized `content` field; if a VRCFury update renames it, feature matching stops and plain type names keep working.
- **Test Framework** (`com.unity.test-framework` 1.1.3+): the `test` command.
- **VRChat Worlds SDK** (`com.vrchat.worlds` 3.10+): the `vrchat` build provider, which builds the open scene through the SDK's own flow, the way the SDK panel's buttons do. It never uploads.
  ```
  ub build vrchat [test|reload|last] [clients=<n>] [novr=0|1] [watch=0|1]
      ub build vrchat                                 # no step: the panel's client settings and the last build; builds nothing
      ub build vrchat test clients=2 novr=1 watch=1   # Build & Test: build, then launch 2 desktop clients that watch for rebuilds
      ub build vrchat reload                          # Build & Reload: build; running clients started with watch=1 load it
      ub build vrchat last                            # Test Last Build: launch clients with the last build
  ```
  `clients=`, `novr=` and `watch=` override the SDK panel's settings for that run only. The answer has the bundle path and the client settings. `test` and `last` wait up to 30 s for each client to write its log, so the count of clients that started and their log paths are this run's (VRChat client logs are where world and Udon output goes; on Linux they're inside VRChat's Proton prefix). `reload` names the newest log and how long ago it was written. A failed build adds the errors logged during it, and reports no output path unless it wrote one. It opens the SDK control panel if needed, since the SDK only builds from there; you need to be signed in.

  Build hooks from other packages can prompt mid-build: VRWorld Toolkit asks about "Multiple Pipeline managers" when a scene has two scene descriptors. `ub` reports the dialog and stops waiting (see Options); someone has to answer it in the editor.

Built into the core, with no dependency:

- **Poiyomi:** `material` flags locked shaders, `setmat` warns before editing one, and `mesh` names UV tiles the way Poiyomi's UDIM discard does. These only read shader property names, so they do nothing on other shaders.

## 🛠️ Extending

Another package, or your project's own editor scripts, can add to `ub` without changing this package:

- **Commands:** put `[UbCommand("my-command")]` on a `static string MyCommand(UbArgs a)`. Return `Task<string>` instead for work that finishes over later editor updates.
- **Build providers:** put `[UbBuildProvider("my-sdk")]` on the same kind of method to add `ub build my-sdk [<step>]`.
- **Component names:** implement `IUbComponentNames` to make `component=` match, and listings name, components the way VRCFury features work.

```csharp
using DarkSwordsman.AgentBridge;
using UnityEngine;

static class MyCommands
{
    [UbCommand("count-lights", Usage = "count-lights [path=<root>]", Description = "Counts lights under an object, or in the scene.")]
    static string CountLights(UbArgs a)
    {
        if (a.Get("path") == null)
            return $"{Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length} lights\n";
        using (var t = UbTarget.From(a)) // path=, or asset= plus path=, like the built-ins
            return $"{t.Object.GetComponentsInChildren<Light>(true).Length} lights under {Ub.ScenePath(t.Object.transform)}\n";
    }
}
```

The full guide, including writes (`UbEdit`), builds (`UbBuild`, `UbBuildResult`) and packaging an integration, is in `Documentation~/extensions.md`. The API is new and may still change before 1.0.

## 🤝 Contributing

Fork the repo and open a PR against `dev`. See `.github/CONTRIBUTING.md`; coding agents should also read `AGENTS.md`.

## 📄 License

MIT. See `LICENSE.md`.

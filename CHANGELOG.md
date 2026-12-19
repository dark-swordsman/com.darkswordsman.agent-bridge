# Changelog

## Unreleased

- `build vrchat [test|reload|last]`: a build provider for the VRChat Worlds SDK (3.10+), in an optional integration assembly. It runs the SDK's Build & Test, Build & Reload and Test Last Build through its public builder API, with `clients=`, `novr=` and `watch=` overriding the panel's settings for one run, and reports the bundle path and launch settings. `test` and `last` wait for the new clients' logs, so the answer says how many clients really started and names this run's logs. A failed build lists the errors logged during it and doesn't report an older bundle as its output. A bare `build vrchat` shows the panel's settings and the last build instead of building. It never uploads. Part of [#5](https://github.com/dark-swordsman/com.darkswordsman.agent-bridge/issues/5).
- Extension API ([#2](https://github.com/dark-swordsman/com.darkswordsman.agent-bridge/issues/2)): other packages and project scripts can add commands with `[UbCommand]`, build flows with `[UbBuildProvider]` (`ub build <provider> [<step>]`) and component names with `IUbComponentNames`. Commands may return `Task<string>` and are answered when the task completes. `UbArgs`, `UbTarget`, `UbEdit`, `UbBuild`, `UbBuildResult` and `Ub` are public. See `Documentation~/extensions.md`. The API may still change before 1.0.
- `ub` notices when the editor is stuck on a modal dialog (a build hook's prompt, say) while an answer is late. After 8 s it stops waiting and names the dialog (exit code 3) instead of waiting out the timeout. Linux (X11) and Windows; Windows is untested. The bridge writes the editor's PID to `Temp/AgentBridge/editor.pid` for this.
- `help` lists every command, including extensions, build providers and integrations that aren't installed.
- Slow commands now tell `ub` how long to wait (`out/<id>.wait`), so extensions can declare their own timeout; `--timeout` still overrides. If scripts reload before a task-based command finishes, it answers with an error instead of timing out.
- `ub` maps a second bare word to `sub=` (`ub build vrchat test`).
- VRCFury support moves to an optional integration assembly (`Editor/Integrations/VRCFury/`), compiled only when `com.vrcfury.vrcfury` is installed. `test` moves to `Editor/Integrations/TestFramework/` and registers through `[UbCommand]`.
- **Changed:** `addcomp` takes `<propertyPath>=<value>` pairs to set on the new component, replacing the VRCFury-only `feature=`. Use `addcomp type=VRCFury content=new:Toggle` instead of `feature=Toggle`.
- `build`: `build player` and `build bundles` build for the active target through `BuildPipeline` and print the result, output path, size and errors, with the full report in `Temp/AgentBridge/build/report.txt`. `build status` shows the last result, and `run=1` / `build run` start the player with extra arguments and print its PID and log path. On Unity 6, an active build profile is used. Lists files under `Assets/` and `ProjectSettings/` that changed during the build, since other packages' build hooks may not undo their changes after a failure. A failed build marks its output as incomplete and leaves out the size. Refuses while scenes have unsaved changes or when `target=` isn't the active target. Waits up to 1800 s by default.
- `test`: runs edit-mode tests synchronously and prints pass/fail counts plus failing tests (`assembly=`, `filter=`, `all=`, `limit=`). Needs `com.unity.test-framework` 1.1.3+; it lives in its own assembly so the core stays dependency-free. Refuses while scenes have unsaved changes, since the Test Runner would block on a save dialog. Waits up to 600 s by default.

## 0.3.1 (2026-10-31)

- Windows: `Tools~/ub.cmd` launcher, which **Copy ub Path** now copies on Windows. Not yet confirmed on Windows ([#1](https://github.com/dark-swordsman/com.darkswordsman.agent-bridge/issues/1)).
- Retry writing an answer when the file is briefly locked (e.g. by antivirus), instead of dropping it.
- README: the install URL pins the release tag by default.

## 0.3.0 (2026-10-31)

First public release.

- Read commands: `ping`, `find`, `hierarchy`, `props`, `material`, `mesh`, `overrides`, plus `ub logs`, which reads console messages straight from Editor.log.
- Write commands:
  - `set` writes any serialized property by path, including VRCFury managed references and plain assets.
  - `setmat`, `create`, `delete`, `duplicate`, `reparent`, `addcomp`, `rmcomp`.
  - `apply` and `revert` for prefab overrides.
  - `select`, `refresh`, `menu`, `save`, `open`, `play`.
- `ub mcp`: the same commands as a dependency-free stdio MCP server.
- Scene edits are one Undo step each; prefab-asset edits load, change and save the contents.
- **Tools > Agent Bridge > Copy ub Path**.

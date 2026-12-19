using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DarkSwordsman.AgentBridge
{
    // The object a write command changes: path=<scene path> in the open scene, with every change in one Undo
    // group, or asset=<.prefab> [path=<path inside it>], loaded, changed and saved. Every write goes through
    // it so extensions behave like the built-ins:
    //   using (var e = UbEdit.From(a, "my-command")) { Undo.RecordObject(...) unless e.IsAsset; change e.Object; return e.Commit("x: old -> new\n"); }
    public sealed class UbEdit : IDisposable
    {
        public GameObject Object { get; private set; }
        public GameObject Root { get; private set; } // prefab contents root in asset mode
        public bool IsAsset => Root != null;
        private string _asset;
        public string AssetPath => _asset;
        private Scene _scene;
        private int _group;

        public static UbEdit From(UbArgs a, string action, bool pathOptional = false)
        {
            var e = new UbEdit();
            var asset = a.Get("asset");
            if (asset == null)
            {
                if (!(pathOptional && a.Get("path") == null)) e.Object = Commands.ResolveScenePath(a.Require("path"));
                var stage = PrefabStageUtility.GetCurrentPrefabStage();
                e._scene = e.Object != null ? e.Object.scene : stage != null ? stage.scene : SceneManager.GetActiveScene();
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("ub " + action);
                e._group = Undo.GetCurrentGroup();
                return e;
            }
            if (!Commands.IsPrefab(asset)) throw new ArgumentException($"{asset} is not a .prefab; only prefab assets can be edited this way");
            if (AssetDatabase.LoadAssetAtPath<GameObject>(asset) == null) throw new ArgumentException($"no prefab at {asset}");
            e._asset = asset;
            e.Root = PrefabUtility.LoadPrefabContents(asset);
            try
            {
                e.Object = e.FindInAsset(a.Get("path", ""));
            }
            catch
            {
                e.Dispose();
                throw;
            }
            return e;
        }

        // Where a parentless create or `to=` lands: the prefab root in asset mode or an open prefab stage, else the scene root.
        public Transform DefaultParent => IsAsset ? Root.transform : PrefabStageUtility.GetCurrentPrefabStage()?.prefabContentsRoot.transform;

        public GameObject FindInAsset(string path)
        {
            if (path.StartsWith("./")) path = path.Substring(2);
            if (path == "" || path == ".") return Root;
            var t = Root.transform.Find(path);
            return t != null ? t.gameObject : throw new ArgumentException($"'{path}' not found inside {_asset}");
        }

        public string PathOf(Transform t) => IsAsset ? Commands.RelPath(Root.transform, t) : Commands.ScenePath(t);

        public string Commit(string result)
        {
            if (IsAsset)
            {
                PrefabUtility.SaveAsPrefabAsset(Root, _asset, out var ok);
                if (!ok) throw new InvalidOperationException($"saving {_asset} failed; see `ub logs`");
                return result + $"saved {_asset}\n";
            }
            Undo.CollapseUndoOperations(_group);
            if (EditorApplication.isPlaying) return result + "WARNING: play mode; scene changes are discarded when it ends\n";
            if (_scene.IsValid() && !EditorSceneManager.IsPreviewScene(_scene)) EditorSceneManager.MarkSceneDirty(_scene);
            return result;
        }

        public void Dispose()
        {
            if (Root != null) PrefabUtility.UnloadPrefabContents(Root);
            Root = null;
        }
    }
}

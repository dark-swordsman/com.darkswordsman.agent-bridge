using System;
using UnityEditor;
using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // The object a read command works on: path=<scene path> (inactive objects included), or
    // asset=<prefab or model> [path=<path inside it>]. Dispose it; with loadContents it holds the prefab's
    // loaded contents (needed for prefab-instance APIs such as overrides).
    public sealed class UbTarget : IDisposable
    {
        public GameObject Object { get; private set; }
        private GameObject _contentsRoot;

        public static UbTarget From(UbArgs a, bool loadContents = false)
        {
            var asset = a.Get("asset");
            var path = a.Get("path", "");
            if (asset == null) return new UbTarget { Object = Commands.ResolveScenePath(a.Require("path")) };

            var t = new UbTarget();
            GameObject root;
            if (loadContents)
                root = t._contentsRoot = PrefabUtility.LoadPrefabContents(asset);
            else
                root = AssetDatabase.LoadAssetAtPath<GameObject>(asset) ?? throw new ArgumentException($"no prefab or model at {asset}");
            var tr = path == "" || path == "." ? root.transform : root.transform.Find(path);
            if (tr == null)
            {
                t.Dispose();
                throw new ArgumentException($"'{path}' not found inside {asset}");
            }
            t.Object = tr.gameObject;
            return t;
        }

        public void Dispose()
        {
            if (_contentsRoot != null) PrefabUtility.UnloadPrefabContents(_contentsRoot);
            _contentsRoot = null;
        }
    }
}

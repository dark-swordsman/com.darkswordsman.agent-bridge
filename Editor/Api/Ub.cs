using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // Helpers extension commands share with the built-ins, so their output reads the same.
    public static class Ub
    {
        // "Root/Child/Leaf", the form path= takes.
        public static string ScenePath(Transform t) => Commands.ScenePath(t);

        // The component's type name, or an integration's label for it (IUbComponentNames).
        public static string Label(Component c) => Commands.Label(c);

        // The component component=<name> [index=<n>] picks on go, or an ArgumentException listing what's there.
        public static Component FindComponent(GameObject go, string name, string index = null) => Commands.PickComponent(go, name, index);
    }
}

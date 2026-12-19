using UnityEditor;
using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // VRCFury puts every feature (Toggle, ArmatureLink, ...) in one VRCFury component, in a managed reference
    // field named `content`. This names those components by feature, so component=Toggle finds them and
    // listings print "VRCFury:Toggle(Clothing/Hoodie)". It reads the serialized field rather than VRCFury's
    // types, so a VRCFury update that renames `content` stops feature matching and nothing else.
    // Compiled only when com.vrcfury.vrcfury is installed.
    internal sealed class VRCFuryNames : IUbComponentNames
    {
        public string Label(Component c)
        {
            if (c.GetType().Name != "VRCFury") return null;
            var name = new SerializedObject(c).FindProperty("content.name");
            return $"VRCFury:{Feature(c)}" + (name != null && name.propertyType == SerializedPropertyType.String && name.stringValue != "" ? $"({name.stringValue})" : "");
        }

        public bool Matches(Component c, string name) => c.GetType().Name == "VRCFury" && Feature(c) == name;

        private static string Feature(Component c)
        {
            var p = new SerializedObject(c).FindProperty("content");
            if (p == null || p.propertyType != SerializedPropertyType.ManagedReference) return null;
            var full = p.managedReferenceFullTypename;
            return string.IsNullOrEmpty(full) ? null : full.Substring(full.LastIndexOf('.') + 1);
        }
    }
}

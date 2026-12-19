using UnityEngine;

namespace DarkSwordsman.AgentBridge
{
    // Lets an integration name components when one type stands for many things, the way VRCFury's single
    // component holds a feature such as Toggle. Commands that take component= (find, props, set, rmcomp, ...)
    // match through every implementation, and their listings print its labels. Implementations are found
    // through TypeCache and need a public parameterless constructor.
    public interface IUbComponentNames
    {
        // A label such as "VRCFury:Toggle(Clothing/Hoodie)", or null to fall back to the type name.
        string Label(Component c);

        // Whether component=<name> picks this component. Its type name always matches as well.
        bool Matches(Component c, string name);
    }
}

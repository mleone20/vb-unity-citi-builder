using UnityEngine;

namespace BSCCityBuilder.Core
{
/// <summary>
/// Dove guarda il "davanti" di un prefab (muso di un'auto, seduta di una panchina...). Il City Builder ragiona in +Z:
/// con un altro asse il prefab viene ruotato al piazzamento, senza bisogno di prefab contenitore.
/// </summary>
public enum PrefabForward
{
    PlusZ = 0,
    PlusX = 1,
    MinusZ = 2,
    MinusX = 3
}

public static class PrefabForwardUtility
{
    public static readonly string[] Labels = { "+Z (convenzione)", "+X", "−Z", "−X" };

    /// <summary>Rotazione attorno a Y che porta l'asse <paramref name="forward"/> del prefab su +Z.</summary>
    public static float Yaw(PrefabForward forward)
    {
        switch (forward)
        {
            case PrefabForward.PlusX: return -90f;
            case PrefabForward.MinusZ: return 180f;
            case PrefabForward.MinusX: return 90f;
            default: return 0f;
        }
    }

    /// <summary>Da applicare tra la rotazione di piazzamento e quella del prefab: <c>piazzamento * Correction * prefab</c>.</summary>
    public static Quaternion Correction(PrefabForward forward) => Quaternion.Euler(0f, Yaw(forward), 0f);

    /// <summary>Asse locale del prefab che corrisponde al davanti.</summary>
    public static Vector3 Axis(PrefabForward forward)
    {
        switch (forward)
        {
            case PrefabForward.PlusX: return Vector3.right;
            case PrefabForward.MinusZ: return Vector3.back;
            case PrefabForward.MinusX: return Vector3.left;
            default: return Vector3.forward;
        }
    }

    public static bool AlongX(PrefabForward forward) => forward == PrefabForward.PlusX || forward == PrefabForward.MinusX;
}
}

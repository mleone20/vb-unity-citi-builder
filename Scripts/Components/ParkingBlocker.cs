using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Components
{
/// <summary>
/// Volume (in pianta) in cui il traffico generato non mette veicoli: cantieri, cassoni, aree chiuse in carreggiata.
/// Va sul prefab d'arredo; vale sia se il traffico è generato dopo l'arredo sia prima (l'arredo toglie i veicoli).
/// </summary>
public class ParkingBlocker : MonoBehaviour
{
    [Tooltip("Centro del volume, in coordinate locali.")]
    public Vector3 center = new Vector3(0f, 0f, 2.5f);
    [Tooltip("Dimensioni del volume (X lungo la strada, Z verso la carreggiata); l'altezza è ignorata.")]
    public Vector3 size = new Vector3(12f, 4f, 3.5f);

    public bool Contains(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world) - center;
        return Mathf.Abs(p.x) <= size.x * 0.5f && Mathf.Abs(p.z) <= size.z * 0.5f;
    }

    /// <summary>Vero se il punto cade in almeno uno dei volumi.</summary>
    public static bool AnyContains(List<ParkingBlocker> blockers, Vector3 world)
    {
        for (int i = 0; i < blockers.Count; i++)
            if (blockers[i] != null && blockers[i].Contains(world)) return true;
        return false;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.5f, 0f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(center + Vector3.up * 0.5f, new Vector3(size.x, 1f, size.z));
    }
}
}

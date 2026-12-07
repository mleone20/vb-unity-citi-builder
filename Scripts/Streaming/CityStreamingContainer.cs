using UnityEngine;

namespace BSCCityBuilder.Streaming
{
/// <summary>
/// Segna i contenitori vuoti di una scena di cella (es. "Meridian Prova/Generated Traffic/Auto"): ricreano la
/// gerarchia della scena principale attorno agli oggetti della cella. Quando la città torna nella scena
/// principale i contenitori si fondono con quelli di là; il resto si sposta.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class CityStreamingContainer : MonoBehaviour
{
}
}

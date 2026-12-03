using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Config;
using BSCCityBuilder.Generation;

namespace BSCCityBuilder.Plugins
{
[CityPlugin("bsc.default.lot-selection", "Default Lot Selection", CityPluginCategory.LotSelection, "Selezione prefab con peso e tie-break deterministico opzionale.")]
public class DefaultLotSelectionPlugin : ILotSelectionPlugin
{
    public int PickCandidateIndex(CityLotSelectionContext context)
    {
        List<CityLotCandidate> candidates = context.candidates;
        int count = candidates != null ? candidates.Count : 0;
        if (count <= 0)
        {
            return -1;
        }

        if (count == 1)
        {
            return 0;
        }

        // Pesi della zona, avvicinati all'altezza obiettivo del lotto se richiesto.
        float influence = Mathf.Clamp01(context.heightInfluence);
        var weights = new float[count];
        float totalWeight = 0f;
        for (int i = 0; i < count; i++)
        {
            float weight = Mathf.Max(0f, candidates[i].weight);
            if (influence > 0f && context.targetHeight > 0f)
                weight *= Mathf.Lerp(1f, CityBuildingHeights.HeightAffinity(candidates[i].height, context.targetHeight), influence);
            weights[i] = weight;
            totalWeight += weight;
        }

        if (totalWeight <= 0f)
        {
            return 0;
        }

        ZoneType zone = context.zoneType;
        bool deterministic = zone != null && zone.deterministicPrefabSelection;
        int seed = zone != null ? zone.prefabSelectionSeed : 0;

        float randomValue;
        if (deterministic)
        {
            randomValue = GetDeterministic01(seed, context.blockSeed, context.edgeIndex, context.lotIndex, 0) * totalWeight;
        }
        else
        {
            randomValue = Random.value * totalWeight;
        }

        int selectedIndex = count - 1;
        float cumulative = 0f;
        for (int i = 0; i < count; i++)
        {
            cumulative += weights[i];
            if (randomValue <= cumulative)
            {
                selectedIndex = i;
                break;
            }
        }

        float selectedWeight = weights[selectedIndex];
        List<int> sameWeight = null;

        for (int i = 0; i < count; i++)
        {
            if (Mathf.Approximately(weights[i], selectedWeight))
            {
                if (sameWeight == null)
                {
                    sameWeight = new List<int>();
                }

                sameWeight.Add(i);
            }
        }

        if (sameWeight == null || sameWeight.Count <= 1)
        {
            return selectedIndex;
        }

        int tieIndex;
        if (deterministic)
        {
            float tieRandom = GetDeterministic01(seed, context.blockSeed, context.edgeIndex, context.lotIndex, 1);
            tieIndex = Mathf.FloorToInt(tieRandom * sameWeight.Count);
        }
        else
        {
            tieIndex = Random.Range(0, sameWeight.Count);
        }

        tieIndex = Mathf.Clamp(tieIndex, 0, sameWeight.Count - 1);
        return sameWeight[tieIndex];
    }

    private static float GetDeterministic01(int seed, int blockIdx, int edgeIdx, int lotIdx, int salt)
    {
        unchecked
        {
            uint hash = 2166136261u;

            hash ^= (uint)seed;
            hash *= 16777619u;

            hash ^= (uint)blockIdx;
            hash *= 16777619u;

            hash ^= (uint)edgeIdx;
            hash *= 16777619u;

            hash ^= (uint)lotIdx;
            hash *= 16777619u;

            hash ^= (uint)salt;
            hash *= 16777619u;

            return (hash & 0x00FFFFFFu) / 16777216f;
        }
    }
}

}

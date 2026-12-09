using UnityEngine;
using System.Collections.Generic;
using BSCCityBuilder.Core;
using BSCCityBuilder.Components;
using BSCCityBuilder.Plugins;

namespace BSCCityBuilder.Generation
{
/// <summary>
/// Genera lotti per un blocco usando l'approccio "Frontage" (affaccio su strada).
/// Per ogni edge del blocco percorre il bordo e ritaglia lotti la cui larghezza
/// corrisponde esattamente a footprintSize.x del prefab selezionato, mentre la
/// profondita' corrisponde a footprintSize.y. Garantisce che ogni lotto abbia
/// il fronte sulla strada.
/// Convenzione vertici: [0]=frontLeft, [1]=frontRight, [2]=backRight, [3]=backLeft.
/// </summary>
public static class CityLotGenerator
{
    // Evita che tolleranze geometriche, miter e patch di intersezione portino
    // il footprint dell'edificio a toccare visivamente la mesh stradale.
    public const float LotSafetyMargin = 0.5f;

    /// <summary>
    /// Distanza minima dalla mezzeria per ogni lato del poligono (metà carreggiata
    /// + marciapiede e blockInset del profilo + margine). Le strade curve usano la larghezza
    /// del segmento reale.
    /// </summary>
    public static float[] GetEdgeRoadClearances(
        CityData cityData, List<Vector3> polygon, float safetyMargin = LotSafetyMargin)
    {
        return BuildRoadClearances(cityData, polygon, safetyMargin);
    }

    /// <summary>Larghezza della carreggiata servita da ogni lato del poligono (m).</summary>
    public static float[] GetEdgeRoadWidths(CityData cityData, List<Vector3> polygon)
    {
        var widths = new float[polygon != null ? polygon.Count : 0];
        BuildRoadClearances(cityData, polygon, 0f, widths);
        return widths;
    }

    public static List<CityLot> GenerateLotsForBlock(
        CityBlock block,
        ZoneType zoning,
        int blockIndex,
        CityData cityData,
        ILotSelectionPlugin lotSelectionPlugin = null,
        BlockLayoutProfile layoutProfile = null)
    {
        if (block == null || cityData == null)
            return new List<CityLot>();
        if (block.generatedLayoutAreas == null)
            block.generatedLayoutAreas = new List<CityBlockLayoutArea>();
        block.generatedLayoutAreas.Clear();
        block.buildableVertices = CityBlockInset.ComputeBuildablePolygon(cityData, block);

        // Zona di spazio aperto (parco, piazza): nessun lotto, l'intera area edificabile
        // diventa un'area tipizzata che l'Open Space Set riempie.
        if (zoning != null && zoning.IsOpenSpace)
        {
            List<Vector3> shape = block.buildableVertices != null && block.buildableVertices.Count >= 3
                ? block.buildableVertices
                : block.vertices;
            if (shape != null && shape.Count >= 3)
            {
                block.generatedLayoutAreas.Add(new CityBlockLayoutArea
                {
                    typeId = zoning.openSpaceTypeId.Trim(),
                    label = string.IsNullOrWhiteSpace(zoning.displayName) ? zoning.openSpaceTypeId : zoning.displayName,
                    vertices = new List<Vector3>(shape)
                });
            }
            return new List<CityLot>();
        }

        // Zona con regole degli edifici nello stile (e senza profilo esplicito): particelle
        // dimensionate sulla zona, edifici procedurali, kit o prefab secondo i pesi.
        ZoneBuildingRule buildingRule = layoutProfile == null ? CityBuildingLotPlanner.ActiveRule(cityData, zoning) : null;
        if (buildingRule != null)
        {
            var ruleContext = new BlockLayoutOperationContext
            {
                cityData = cityData,
                block = block,
                zoneType = zoning,
                blockIndex = blockIndex,
                seed = block.GetLayoutSeed(cityData.lotLayoutSeed),
                buildableArea = block.buildableVertices,
                lotSelectionPlugin = lotSelectionPlugin
            };
            CityBuildingLotPlanner.Apply(ruleContext, buildingRule);
            block.generatedLayoutAreas.AddRange(ruleContext.reservedAreas);
            CityTerrain.FilterLots(cityData, block, ruleContext.lots);
            ApplyHeights(cityData, block, zoning, ruleContext.lots);
            CityBuildingLotPlanner.FinishLots(buildingRule, ruleContext.lots);
            return ruleContext.lots;
        }

        if (layoutProfile != null)
        {
            var operationContext = new BlockLayoutOperationContext
            {
                cityData = cityData,
                block = block,
                zoneType = zoning,
                blockIndex = blockIndex,
                seed = block.GetLayoutSeed(cityData.lotLayoutSeed),
                buildableArea = block.buildableVertices,
                lotSelectionPlugin = lotSelectionPlugin
            };
            if (layoutProfile.operations != null)
            {
                for (int i = 0; i < layoutProfile.operations.Count; i++)
                {
                    BlockLayoutOperation operation = layoutProfile.operations[i];
                    if (operation != null && operation.CanExecute(operationContext))
                        operation.Execute(operationContext);
                }
            }
            block.generatedLayoutAreas.AddRange(operationContext.reservedAreas);
            CityTerrain.FilterLots(cityData, block, operationContext.lots);
            ApplyHeights(cityData, block, zoning, operationContext.lots);
            return operationContext.lots;
        }

        // Zona con kit modulare e senza profilo: suddivisione catastale con particelle
        // dimensionate sul kit (gli edifici si compongono a moduli, non servono prefab).
        ModularBuildingKit layoutKit = zoning != null ? zoning.GetPrimaryModularKit() : null;
        if (layoutKit != null)
        {
            var modularContext = new BlockLayoutOperationContext
            {
                cityData = cityData,
                block = block,
                zoneType = zoning,
                blockIndex = blockIndex,
                seed = block.GetLayoutSeed(cityData.lotLayoutSeed),
                buildableArea = block.buildableVertices,
                lotSelectionPlugin = lotSelectionPlugin
            };
            CityLotSubdivider.Apply(modularContext, CityLotSubdivider.SettingsFor(layoutKit), null, null);
            block.generatedLayoutAreas.AddRange(modularContext.reservedAreas);
            CityTerrain.FilterLots(cityData, block, modularContext.lots);
            ApplyHeights(cityData, block, zoning, modularContext.lots);
            return modularContext.lots;
        }

        // Default moderno per città senza un profilo esplicito: frontage interno
        // con footprint, clearance stradali e collisioni validate.
        List<CityLot> lots = GenerateFrontageLotsForBlock(
            block, zoning, blockIndex, cityData, false, lotSelectionPlugin);
        CityTerrain.FilterLots(cityData, block, lots);
        ApplyHeights(cityData, block, zoning, lots);
        return lots;
    }

    /// <summary>Altezza obiettivo ed effettiva di ogni lotto (vedi CityBuildingHeights).</summary>
    public static void ApplyHeights(CityData cityData, CityBlock block, ZoneType zoning, List<CityLot> lots)
    {
        if (lots == null || lots.Count == 0) return;
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(cityData, block);
        for (int i = 0; i < lots.Count; i++) heights.Apply(lots[i], zoning);
    }

    public static List<CityLot> GenerateFrontageLotsForBlock(
        CityBlock block,
        ZoneType zoning,
        int blockIndex,
        CityData cityData,
        bool placeOutsideBlock,
        ILotSelectionPlugin lotSelectionPlugin = null)
    {
        bool isExterior = placeOutsideBlock;
        List<CityLot> lots = new List<CityLot>();
        if (block == null || cityData == null || block.vertices.Count < 3) return lots;

        float buildingHeight  = cityData.GetZoneHeight(zoning);
        List<Vector3> verts   = block.vertices;
        // Il verso di percorrenza del poligono indica da che parte sta l'interno:
        // a differenza del baricentro dei vertici funziona anche per blocchi concavi.
        float windingSign     = SignedAreaXZ(verts) >= 0f ? 1f : -1f;
        int blockSeed         = block.GetLayoutSeed(cityData.lotLayoutSeed);
        int tempID            = 0;
        float[] edgeRoadClearances = BuildRoadClearances(
            cityData, verts, LotSafetyMargin);
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(cityData, block);

        // Raccolta candidati prefab con metadata valida.
        List<CityLotCandidate> candidates = CollectCandidates(zoning);
        if (candidates.Count == 0)
        {
            return lots;
        }

        // Registro 2D (piano XZ) delle aree gia' occupate (anti-overlap SAT).
        List<Vector2[]> occupied = new List<Vector2[]>();

        for (int edgeIdx = 0; edgeIdx < verts.Count; edgeIdx++)
        {
            Vector3 edgeStart  = verts[edgeIdx];
            Vector3 edgeEnd    = verts[(edgeIdx + 1) % verts.Count];
            float   edgeLength = Vector3.Distance(edgeStart, edgeEnd);

            if (edgeLength < 2f) continue;

            // Setback basato sulla larghezza reale della strada su questo edge
            float roadSetback = edgeRoadClearances[edgeIdx];

            Vector3 edgeDir = (edgeEnd - edgeStart).normalized;
            // Perpendicolare verso l'interno del blocco.
            Vector3 inward  = new Vector3(-edgeDir.z, 0f, edgeDir.x) * windingSign;
            
            // Se il blocco è orientato verso l'esterno, inverte la direzione
            if (isExterior) inward = -inward;

            float cursor = isExterior
                ? 0f
                : edgeRoadClearances[(edgeIdx - 1 + verts.Count) % verts.Count];
            float usableEnd = isExterior
                ? edgeLength
                : edgeLength - edgeRoadClearances[(edgeIdx + 1) % verts.Count];
            int   lotIdx = 0;

            while (cursor < usableEnd)
            {
                // ── Gap procedurale deterministico (o override per blocco) ──────
                float lotGap;
                if (block.lotGapOverride >= 0f)
                {
                    lotGap = block.lotGapOverride;
                }
                else
                {
                    float gapNoise = CitySeed.Value01(blockSeed, edgeIdx, lotIdx, 11);
                    lotGap         = Mathf.Lerp(cityData.gapMinimum, cityData.gapMaximum, gapNoise);
                }
                float posFrom = cursor + lotGap;
                float skipStep = block.lotGapOverride >= 0f ? block.lotGapOverride : cityData.gapMinimum;
                if (skipStep <= 0f) skipStep = 0.1f;
                if (posFrom >= usableEnd) break;

                float targetHeight = heights.Target(
                    zoning, Vector3.Lerp(edgeStart, edgeEnd, Mathf.Clamp01(posFrom / edgeLength)));
                int preferred = PickCandidateIndex(
                    blockIndex, blockSeed, edgeIdx, lotIdx, candidates, zoning, lotSelectionPlugin,
                    targetHeight, heights.HeightInfluence);
                if (preferred < 0) break;
                bool placed = false;
                float acceptedEnd = posFrom;
                for (int attempt = 0; attempt < candidates.Count; attempt++)
                {
                    int prefabIndex = (preferred + attempt) % candidates.Count;
                    Vector2 footprint = candidates[prefabIndex].meta.GetAlignedFootprintSize();
                    float lotWidth = footprint.x;
                    float lotDepth = footprint.y;
                    float posTo = posFrom + lotWidth;
                    if (posTo > usableEnd) continue;

                    Vector3 roadFL = Vector3.Lerp(edgeStart, edgeEnd, posFrom / edgeLength);
                    Vector3 roadFR = Vector3.Lerp(edgeStart, edgeEnd, posTo / edgeLength);
                    Vector3 frontL = ProjectPointOnFrontageLine(
                        roadFL + inward * roadSetback, roadFL + inward * roadSetback, edgeDir);
                    Vector3 frontR = ProjectPointOnFrontageLine(
                        roadFR + inward * roadSetback, roadFR + inward * roadSetback, edgeDir);
                    Vector3 backL = isExterior
                        ? frontL + inward * lotDepth
                        : ClampInsidePolygon(frontL, frontL + inward * lotDepth, verts);
                    Vector3 backR = isExterior
                        ? frontR + inward * lotDepth
                        : ClampInsidePolygon(frontR, frontR + inward * lotDepth, verts);

                    // Il lotto deve contenere davvero il footprint: nessun prefab
                    // viene assegnato a una particella accorciata al bordo.
                    if (Vector3.Distance(frontL, backL) < lotDepth * 0.98f ||
                        Vector3.Distance(frontR, backR) < lotDepth * 0.98f) continue;

                    List<Vector3> lotVerts = new List<Vector3> { frontL, frontR, backR, backL };
                    bool valid = isExterior
                        ? IsOutsideBuildableArea(lotVerts, verts, roadSetback)
                        : IsInsideRoadClearances(lotVerts, verts, edgeRoadClearances);
                    if (!valid) continue;

                    Vector2[] polygon = ToXZ(frontL, frontR, backR, backL);
                    if (OverlapsAny(polygon, occupied)) continue;

                    occupied.Add(polygon);
                    Quaternion rotation = Quaternion.FromToRotation(
                        candidates[prefabIndex].meta.GetFrontageDirectionLocal(), -inward);
                    lots.Add(new CityLot(blockIndex * 1000 + tempID, block.id)
                    {
                        buildingCenter = (frontL + frontR + backL + backR) * 0.25f,
                        buildingHeight = buildingHeight,
                        vertices = lotVerts,
                        lotGap = lotGap,
                        assignedPrefab = candidates[prefabIndex].prefab,
                        assignedPrefabIndex = prefabIndex,
                        assignedSpawnRotation = rotation,
                        hasAssignedSpawnRotation = true
                    });
                    tempID++;
                    acceptedEnd = posTo;
                    placed = true;
                    break;
                }

                cursor = placed ? acceptedEnd + lotGap : cursor + skipStep;
                lotIdx++;
            }
        }

        return lots;
    }

    /// <summary>
    /// Implementazione generica del riempimento interno usata dal plugin predefinito.
    /// Plugin esterni possono ignorarla e produrre direttamente i propri CityLot.
    /// </summary>
    public static List<CityLot> GenerateGridFillLots(
        BlockLayoutOperationContext context,
        GridFillBlockLayoutOperation operation)
    {
        var result = new List<CityLot>();
        if (context == null || context.cityData == null || context.block == null ||
            context.zoneType == null || operation == null)
        {
            return result;
        }

        List<CityLotCandidate> candidates = CollectCandidates(context.zoneType);
        if (candidates.Count == 0) return result;

        List<Vector3> polygon = context.block.vertices;
        GetBlockAxes(polygon, out Vector3 tangent, out Vector3 forward);
        GetProjectionBounds(polygon, tangent, forward,
            out float minW, out float maxW, out float minD, out float maxD);

        float cellWidth = float.MaxValue;
        float cellDepth = float.MaxValue;
        for (int i = 0; i < candidates.Count; i++)
        {
            Vector2 footprint = candidates[i].meta.GetAlignedFootprintSize();
            cellWidth = Mathf.Min(cellWidth, footprint.x);
            cellDepth = Mathf.Min(cellDepth, footprint.y);
        }
        if (!float.IsFinite(cellWidth) || !float.IsFinite(cellDepth) ||
            cellWidth <= 0f || cellDepth <= 0f) return result;

        float roadMargin = GetMaximumRoadSetback(context.cityData, polygon);
        int maximumRows = Mathf.Max(1, operation.maximumRows);
        float centerY = context.block.GetCenter().y;
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(context.cityData, context.block);

        var occupied = new List<Vector2[]>();
        if (context.lots != null)
        {
            for (int i = 0; i < context.lots.Count; i++)
            {
                CityLot lot = context.lots[i];
                if (lot != null && lot.vertices != null && lot.vertices.Count >= 3)
                    occupied.Add(ToXZ(lot.vertices));
            }
        }

        var reservedPolygons = new List<Vector2[]>();
        for (int i = 0; i < context.reservedAreas.Count; i++)
        {
            CityBlockLayoutArea area = context.reservedAreas[i];
            if (area != null && area.vertices != null && area.vertices.Count >= 3)
                reservedPolygons.Add(ToXZ(area.vertices));
        }

        int row = 0;
        int filledRows = 0;
        int lotSequence = 0;
        for (float d = minD + roadMargin + cellDepth * 0.5f;
             d <= maxD - roadMargin - cellDepth * 0.5f && filledRows < maximumRows;
             d += cellDepth + Mathf.Max(0f, operation.rowGap), row++)
        {
            bool filledThisRow = false;
            int column = 0;
            for (float w = minW + roadMargin + cellWidth * 0.5f;
                 w <= maxW - roadMargin - cellWidth * 0.5f;
                 w += cellWidth + Mathf.Max(0f, operation.columnGap), column++)
            {
                Vector3 center = tangent * w + forward * d;
                center.y = centerY;
                int preferredIndex = PickCandidateIndex(
                    context.blockIndex, context.seed, 1000 + row, column, candidates,
                    context.zoneType, context.lotSelectionPlugin,
                    heights.Target(context.zoneType, center), heights.HeightInfluence);
                if (preferredIndex < 0 || preferredIndex >= candidates.Count)
                {
                    continue;
                }

                // Se il prefab scelto non entra in questa cella, prova in ordine
                // deterministico gli altri candidati. Evita buchi artificiali
                // dovuti a un singolo edificio grande estratto casualmente.
                for (int attempt = 0; attempt < candidates.Count; attempt++)
                {
                    int candidateIndex = (preferredIndex + attempt) % candidates.Count;
                    CityBuilderPrefab metadata = candidates[candidateIndex].meta;
                    Vector2 footprint = metadata.GetAlignedFootprintSize();
                    List<Vector3> lotVertices = BuildOrientedRectangle(
                        center, tangent, forward, footprint.x, footprint.y);
                    Vector2[] lotPolygon = ToXZ(lotVertices);

                    if (!IsInsideBuildableArea(lotVertices, polygon, roadMargin) ||
                        OverlapsAny(lotPolygon, occupied) ||
                        OverlapsAny(lotPolygon, reservedPolygons))
                    {
                        continue;
                    }

                    Vector3 desiredFront = -forward;
                    Quaternion rotation = Quaternion.FromToRotation(
                        metadata.GetFrontageDirectionLocal(), desiredFront);
                    result.Add(new CityLot(context.blockIndex * 100000 + lotSequence, context.block.id)
                    {
                        buildingCenter = center,
                        buildingHeight = context.cityData.GetZoneHeight(context.zoneType),
                        vertices = lotVertices,
                        lotGap = operation.columnGap,
                        assignedPrefab = candidates[candidateIndex].prefab,
                        assignedPrefabIndex = candidateIndex,
                        assignedSpawnRotation = rotation,
                        hasAssignedSpawnRotation = true
                    });
                    occupied.Add(lotPolygon);
                    lotSequence++;
                    filledThisRow = true;
                    break;
                }
            }
            if (filledThisRow) filledRows++;
        }

        return result;
    }

    private static float GetMaximumRoadSetback(CityData cityData, List<Vector3> polygon)
    {
        float fallback = cityData.globalRoadWidth * 0.5f + LotSafetyMargin;
        return Mathf.Max(fallback, MaxOrDefault(BuildRoadClearances(cityData, polygon, LotSafetyMargin), fallback));
    }

    private static float MaxOrDefault(float[] values, float fallback)
    {
        if (values == null || values.Length == 0) return fallback;
        float max = values[0];
        for (int i = 1; i < values.Length; i++) max = Mathf.Max(max, values[i]);
        return max;
    }

    private static float SignedAreaXZ(List<Vector3> polygon)
    {
        float area = 0f;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            area += a.x * b.z - b.x * a.z;
        }
        return area * 0.5f;
    }

    private static void GetBlockAxes(
        List<Vector3> vertices,
        out Vector3 tangent,
        out Vector3 forward)
    {
        tangent = Vector3.right;
        float longest = 0f;
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector3 edge = vertices[(i + 1) % vertices.Count] - vertices[i];
            edge.y = 0f;
            if (edge.sqrMagnitude > longest)
            {
                longest = edge.sqrMagnitude;
                tangent = edge.normalized;
            }
        }
        forward = new Vector3(-tangent.z, 0f, tangent.x);
    }

    private static void GetProjectionBounds(
        List<Vector3> vertices,
        Vector3 tangent,
        Vector3 forward,
        out float minW,
        out float maxW,
        out float minD,
        out float maxD)
    {
        minW = minD = float.MaxValue;
        maxW = maxD = float.MinValue;
        for (int i = 0; i < vertices.Count; i++)
        {
            float w = Vector3.Dot(vertices[i], tangent);
            float d = Vector3.Dot(vertices[i], forward);
            minW = Mathf.Min(minW, w);
            maxW = Mathf.Max(maxW, w);
            minD = Mathf.Min(minD, d);
            maxD = Mathf.Max(maxD, d);
        }
    }

    private static List<Vector3> BuildOrientedRectangle(
        Vector3 center,
        Vector3 tangent,
        Vector3 forward,
        float width,
        float depth)
    {
        Vector3 halfW = tangent * (width * 0.5f);
        Vector3 halfD = forward * (depth * 0.5f);
        return new List<Vector3>
        {
            center - halfW - halfD,
            center + halfW - halfD,
            center + halfW + halfD,
            center - halfW + halfD
        };
    }

    // ── Modalità Sparse ──────────────────────────────────────────────────────

    private static List<CityLot> GenerateSparseLotsForBlock(
        CityBlock block,
        ZoneType zoning,
        int blockIndex,
        CityData cityData,
        ILotSelectionPlugin lotSelectionPlugin,
        List<CityLot> existingLots = null,
        List<CityBlockLayoutArea> reservedAreas = null)
    {
        List<CityLot> lots = new List<CityLot>();
        if (block.vertices.Count < 3) return lots;

        float buildingHeight = cityData.GetZoneHeight(zoning);
        List<Vector3> verts  = block.vertices;
        float[] edgeClearances = BuildRoadClearances(cityData, verts, LotSafetyMargin);
        CityHeightEvaluator heights = CityHeightEvaluator.ForBlock(cityData, block);
        int blockSeed = block.GetLayoutSeed(cityData.lotLayoutSeed);
        float margin         = MaxOrDefault(edgeClearances, cityData.globalRoadWidth * 0.5f + LotSafetyMargin);
        int   tempID         = 0;

        List<CityLotCandidate> candidates = CollectCandidates(zoning);
        if (candidates.Count == 0) return lots;

        // AABB del blocco in XZ.
        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (Vector3 v in verts)
        {
            if (v.x < minX) minX = v.x;
            if (v.x > maxX) maxX = v.x;
            if (v.z < minZ) minZ = v.z;
            if (v.z > maxZ) maxZ = v.z;
        }

        // Passo griglia basato su footprint medio + gap massimo.
        float avgW = 0f, avgD = 0f;
        for (int i = 0; i < candidates.Count; i++)
        {
            Vector2 fp = candidates[i].meta.GetAlignedFootprintSize();
            avgW += fp.x;
            avgD += fp.y;
        }
        avgW /= candidates.Count;
        avgD /= candidates.Count;

        float sparseGap = block.lotGapOverride >= 0f ? block.lotGapOverride : cityData.gapMaximum;
        float stepX    = avgW + sparseGap;
        float stepZ    = avgD + sparseGap;
        float centerY = block.GetCenter().y;

        List<Vector2[]> occupied = new List<Vector2[]>();
        if (existingLots != null)
        {
            for (int i = 0; i < existingLots.Count; i++)
            {
                CityLot existing = existingLots[i];
                if (existing != null && existing.vertices != null && existing.vertices.Count >= 3)
                    occupied.Add(ToXZ(existing.vertices));
            }
        }
        if (reservedAreas != null)
        {
            for (int i = 0; i < reservedAreas.Count; i++)
            {
                CityBlockLayoutArea area = reservedAreas[i];
                if (area != null && area.vertices != null && area.vertices.Count >= 3)
                    occupied.Add(ToXZ(area.vertices));
            }
        }
        int cellIdx = 0;

        for (float gz = minZ + margin; gz < maxZ - margin; gz += stepZ)
        {
            for (float gx = minX + margin; gx < maxX - margin; gx += stepX)
            {
                // Offset deterministico derivato dal seed del blocco.
                float noiseX = CitySeed.ValueSigned(blockSeed, cellIdx, 0, 21);
                float noiseZ = CitySeed.ValueSigned(blockSeed, cellIdx, 0, 22);
                float cx     = gx + noiseX * stepX * 0.3f;
                float cz     = gz + noiseZ * stepZ * 0.3f;

                Vector3 center = new Vector3(cx, centerY, cz);

                // Prefab e rotazione (multipli di 90°, deterministici).
                int preferredIndex = PickCandidateIndex(blockIndex, blockSeed, cellIdx, 0, candidates, zoning, lotSelectionPlugin,
                    heights.Target(zoning, center), heights.HeightInfluence);
                int   angleSteps  = CitySeed.Hash(blockSeed, cellIdx, 23) & 3;
                float angleDeg    = angleSteps * 90f;
                Quaternion rot    = Quaternion.Euler(0f, angleDeg, 0f);

                if (preferredIndex >= 0 && preferredIndex < candidates.Count)
                {
                    // Come nel grid-fill, un candidato troppo grande non deve
                    // annullare l'intera cella se ne esiste uno compatibile.
                    for (int attempt = 0; attempt < candidates.Count; attempt++)
                    {
                        int prefabIndex = (preferredIndex + attempt) % candidates.Count;
                        Vector2 footprint = candidates[prefabIndex].meta.GetAlignedFootprintSize();
                        float hw = footprint.x * 0.5f;
                        float hd = footprint.y * 0.5f;

                        Vector3 frontL = center + rot * new Vector3(-hw, 0f, -hd);
                        Vector3 frontR = center + rot * new Vector3( hw, 0f, -hd);
                        Vector3 backR  = center + rot * new Vector3( hw, 0f,  hd);
                        Vector3 backL  = center + rot * new Vector3(-hw, 0f,  hd);
                        List<Vector3> lotVerts = new List<Vector3> { frontL, frontR, backR, backL };

                        if (!IsInsideRoadClearances(lotVerts, verts, edgeClearances)) continue;

                        Vector2[] poly2D = ToXZ(frontL, frontR, backR, backL);
                        if (OverlapsAny(poly2D, occupied)) continue;

                        occupied.Add(poly2D);
                        lots.Add(new CityLot(blockIndex * 1000 + tempID, block.id)
                        {
                            buildingCenter           = center,
                            buildingHeight           = buildingHeight,
                            vertices                 = lotVerts,
                            lotGap                   = cityData.gapMinimum,
                            assignedPrefab           = candidates[prefabIndex].prefab,
                            assignedPrefabIndex      = prefabIndex,
                            assignedSpawnRotation    = rot,
                            hasAssignedSpawnRotation = true
                        });
                        tempID++;
                        break;
                    }
                }
                cellIdx++;
            }
        }

        return lots;
    }

    public static List<CityLot> GenerateScatterLots(BlockLayoutOperationContext context)
    {
        if (context == null) return new List<CityLot>();
        return GenerateSparseLotsForBlock(
            context.block,
            context.zoneType,
            context.blockIndex,
            context.cityData,
            context.lotSelectionPlugin,
            context.lots,
            context.reservedAreas);
    }

    public static void AppendNonOverlappingLots(
        BlockLayoutOperationContext context,
        List<CityLot> candidates)
    {
        if (context == null || candidates == null) return;
        var occupied = new List<Vector2[]>();
        for (int i = 0; i < context.lots.Count; i++)
        {
            CityLot lot = context.lots[i];
            if (lot != null && lot.vertices != null && lot.vertices.Count >= 3)
                occupied.Add(ToXZ(lot.vertices));
        }
        for (int i = 0; i < context.reservedAreas.Count; i++)
        {
            CityBlockLayoutArea area = context.reservedAreas[i];
            if (area != null && area.vertices != null && area.vertices.Count >= 3)
                occupied.Add(ToXZ(area.vertices));
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            CityLot candidate = candidates[i];
            if (candidate == null || candidate.vertices == null || candidate.vertices.Count < 3)
                continue;
            Vector2[] polygon = ToXZ(candidate.vertices);
            if (OverlapsAny(polygon, occupied)) continue;
            context.lots.Add(candidate);
            occupied.Add(polygon);
        }
    }

    // ── Selezione prefab ─────────────────────────────────────────────────────

    internal static List<CityLotCandidate> CollectCandidates(ZoneType zone)
    {
        var result = new List<CityLotCandidate>();
        if (zone == null)
        {
            return result;
        }

        // Stessa lista usata da spawner e renderer per risolvere gli indici legacy.
        List<ZonePrefabSpawnEntry> entries = zone.GetLayoutPrefabEntries();
        for (int i = 0; i < entries.Count; i++)
        {
            ZonePrefabSpawnEntry entry = entries[i];
            result.Add(new CityLotCandidate
            {
                prefab = entry.prefab,
                meta = entry.prefab.GetComponent<CityBuilderPrefab>(),
                weight = Mathf.Max(0f, entry.spawnProbability)
            });
            CityLotCandidate added = result[result.Count - 1];
            added.height = added.meta != null ? added.meta.GetBuildingHeight() : 0f;
            result[result.Count - 1] = added;
        }
        return result;
    }

    internal static int PickCandidateIndex(
        int blockIdx,
        int blockSeed,
        int edgeIdx,
        int lotIdx,
        List<CityLotCandidate> candidates,
        ZoneType zone,
        ILotSelectionPlugin lotSelectionPlugin,
        float targetHeight = 0f,
        float heightInfluence = 0f)
    {
        CityLotSelectionContext context = new CityLotSelectionContext
        {
            blockIndex = blockIdx,
            blockSeed = blockSeed,
            edgeIndex = edgeIdx,
            lotIndex = lotIdx,
            zoneType = zone,
            candidates = candidates,
            targetHeight = targetHeight,
            heightInfluence = heightInfluence
        };

        return (lotSelectionPlugin ?? new DefaultLotSelectionPlugin()).PickCandidateIndex(context);
    }

    // ── SAT 2-D ──────────────────────────────────────────────────────────────

    private static bool OverlapsAny(Vector2[] poly, List<Vector2[]> others)
    {
        for (int i = 0; i < others.Count; i++)
            if (SATOverlap(poly, others[i])) return true;
        return false;
    }

    private static bool SATOverlap(Vector2[] a, Vector2[] b)
    {
        return !HasSeparator(a, b) && !HasSeparator(b, a);
    }

    private static bool HasSeparator(Vector2[] poly1, Vector2[] poly2)
    {
        for (int i = 0; i < poly1.Length; i++)
        {
            Vector2 edge = poly1[(i + 1) % poly1.Length] - poly1[i];
            Vector2 axis = new Vector2(-edge.y, edge.x);

            float mn1 = float.MaxValue, mx1 = float.MinValue;
            foreach (var p in poly1) { float d = Vector2.Dot(p, axis); if (d < mn1) mn1 = d; if (d > mx1) mx1 = d; }

            float mn2 = float.MaxValue, mx2 = float.MinValue;
            foreach (var p in poly2) { float d = Vector2.Dot(p, axis); if (d < mn2) mn2 = d; if (d > mx2) mx2 = d; }

            if (mx1 + 0.05f <= mn2 || mx2 + 0.05f <= mn1) return true;
        }
        return false;
    }

    // ── Geometria dentro al blocco ───────────────────────────────────────────

    private static Vector3 ProjectPointOnFrontageLine(Vector3 point, Vector3 frontageOrigin, Vector3 edgeDirection)
    {
        Vector3 delta = point - frontageOrigin;
        float distanceAlongEdge = Vector3.Dot(delta, edgeDirection);
        return frontageOrigin + edgeDirection * distanceAlongEdge;
    }

    private static bool IsInsideBuildableArea(List<Vector3> vertices, List<Vector3> blockPolygon, float roadSetback)
    {
        if (vertices == null || vertices.Count == 0) return false;

        for (int i = 0; i < vertices.Count; i++)
        {
            if (!PointInPolygonXZ(vertices[i], blockPolygon)) return false;

            float edgeDistance = DistanceToPolygonEdgesXZ(vertices[i], blockPolygon);
            if (edgeDistance + 0.01f < roadSetback)
            {
                return false;
            }
        }

        Vector3 center = Vector3.zero;
        for (int i = 0; i < vertices.Count; i++)
        {
            center += vertices[i];
        }
        center /= vertices.Count;

        return PointInPolygonXZ(center, blockPolygon) && DistanceToPolygonEdgesXZ(center, blockPolygon) + 0.01f >= roadSetback;
    }

    /// <summary>
    /// Valida ogni vertice del lotto rispetto alla carreggiata specifica di
    /// ciascun lato del blocco. È importante agli angoli tra strade di gerarchia
    /// diversa, dove un unico setback non è sufficiente.
    /// </summary>
    private static bool IsInsideRoadClearances(
        List<Vector3> vertices,
        List<Vector3> blockPolygon,
        float[] edgeRoadClearances)
    {
        if (vertices == null || vertices.Count == 0 ||
            blockPolygon == null || blockPolygon.Count < 3 ||
            edgeRoadClearances == null ||
            edgeRoadClearances.Length != blockPolygon.Count)
        {
            return false;
        }

        for (int v = 0; v < vertices.Count; v++)
        {
            Vector3 point = vertices[v];
            if (!PointInPolygonXZ(point, blockPolygon)) return false;

            for (int edge = 0; edge < blockPolygon.Count; edge++)
            {
                Vector3 a = blockPolygon[edge];
                Vector3 b = blockPolygon[(edge + 1) % blockPolygon.Count];
                float requiredClearance = edgeRoadClearances[edge];
                if (DistancePointToSegmentXZ(point, a, b) + 0.01f < requiredClearance)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Calcola per ogni lato del poligono la distanza minima dalla mezzeria
    /// stradale. I vertici del blocco che coincidono con nodi (o che stanno
    /// sull'anello di una rotonda) delimitano i tratti: tutti i lati campionati
    /// lungo una curva Bezier ereditano cosi' la larghezza del segmento reale,
    /// invece di ricadere sulla larghezza globale.
    /// </summary>
    private static float[] BuildRoadClearances(
        CityData cityData,
        List<Vector3> blockPolygon,
        float safetyMargin,
        float[] widthsOut = null)
    {
        int edgeCount = blockPolygon != null ? blockPolygon.Count : 0;
        float[] clearances = new float[edgeCount];
        if (edgeCount == 0) return clearances;

        List<CityNode> roundabouts = CollectRoundabouts(cityData);
        CityNode[] vertexNodes = MatchPolygonVerticesToNodes(cityData, blockPolygon, roundabouts);
        bool anyMatch = false;
        for (int i = 0; i < edgeCount; i++) anyMatch |= vertexNodes[i] != null;

        for (int edge = 0; edge < edgeCount; edge++)
        {
            Vector3 start = blockPolygon[edge];
            Vector3 end = blockPolygon[(edge + 1) % edgeCount];
            CityNode roundabout = FindRoundaboutForArcEdge(roundabouts, start, end);
            CitySegment segment = null;
            if (roundabout == null && cityData != null)
            {
                // Poligoni disegnati a mano: nessun vertice coincide con un nodo,
                // quindi resta la ricerca per prossimita' sui due estremi.
                segment = anyMatch
                    ? FindSegmentForEdge(cityData, vertexNodes, edge)
                    : cityData.FindSegmentBetweenPositions(start, end, Mathf.Max(2f, cityData.globalRoadWidth));
            }
            clearances[edge] = GetRoadClearance(cityData, roundabout, segment, safetyMargin);
            if (widthsOut != null && edge < widthsOut.Length)
                widthsOut[edge] = GetRoadWidth(cityData, roundabout, segment);
        }
        return clearances;
    }

    private static List<CityNode> CollectRoundabouts(CityData cityData)
    {
        var result = new List<CityNode>();
        if (cityData == null || cityData.nodes == null) return result;
        for (int i = 0; i < cityData.nodes.Count; i++)
        {
            CityNode node = cityData.nodes[i];
            if (node != null &&
                node.junctionType != CityJunctionType.Standard &&
                node.roundabout != null &&
                node.connectedSegmentIDs != null &&
                node.connectedSegmentIDs.Count >= 3)
            {
                result.Add(node);
            }
        }
        return result;
    }

    private static CityNode[] MatchPolygonVerticesToNodes(
        CityData cityData, List<Vector3> polygon, List<CityNode> roundabouts)
    {
        var result = new CityNode[polygon.Count];
        if (cityData == null || cityData.nodes == null) return result;

        // Griglia locale limitata all'AABB del blocco: una passata sui nodi,
        // poi O(1) per vertice.
        const float cellSize = 4f;
        const float matchTolerance = 0.05f;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < polygon.Count; i++)
        {
            minX = Mathf.Min(minX, polygon[i].x); maxX = Mathf.Max(maxX, polygon[i].x);
            minZ = Mathf.Min(minZ, polygon[i].z); maxZ = Mathf.Max(maxZ, polygon[i].z);
        }
        var grid = new Dictionary<Vector2Int, List<CityNode>>();
        for (int i = 0; i < cityData.nodes.Count; i++)
        {
            CityNode node = cityData.nodes[i];
            if (node == null) continue;
            Vector3 p = node.position;
            if (p.x < minX - 1f || p.x > maxX + 1f || p.z < minZ - 1f || p.z > maxZ + 1f) continue;
            Vector2Int key = new Vector2Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));
            List<CityNode> bucket;
            if (!grid.TryGetValue(key, out bucket)) grid[key] = bucket = new List<CityNode>();
            bucket.Add(node);
        }

        for (int v = 0; v < polygon.Count; v++)
        {
            Vector3 point = polygon[v];
            Vector2Int cell = new Vector2Int(Mathf.FloorToInt(point.x / cellSize), Mathf.FloorToInt(point.z / cellSize));
            float best = matchTolerance;
            for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                List<CityNode> bucket;
                if (!grid.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out bucket)) continue;
                for (int i = 0; i < bucket.Count; i++)
                {
                    float distance = FlatDistance(point, bucket[i].position);
                    if (distance <= best)
                    {
                        best = distance;
                        result[v] = bucket[i];
                    }
                }
            }

            if (result[v] == null)
            {
                for (int r = 0; r < roundabouts.Count; r++)
                {
                    if (IsOnRoundaboutRing(roundabouts[r], point))
                    {
                        result[v] = roundabouts[r];
                        break;
                    }
                }
            }
        }
        return result;
    }

    private static CitySegment FindSegmentForEdge(CityData cityData, CityNode[] vertexNodes, int edge)
    {
        int count = vertexNodes.Length;
        CityNode from = null;
        CityNode to = null;
        for (int step = 0; step < count && from == null; step++)
            from = vertexNodes[(edge - step + count) % count];
        for (int step = 1; step <= count && to == null; step++)
            to = vertexNodes[(edge + step) % count];
        if (from == null || to == null || from == to || from.connectedSegmentIDs == null) return null;

        for (int i = 0; i < from.connectedSegmentIDs.Count; i++)
        {
            CitySegment segment = cityData.GetSegment(from.connectedSegmentIDs[i]);
            if (segment != null &&
                ((segment.nodeA_ID == from.id && segment.nodeB_ID == to.id) ||
                 (segment.nodeA_ID == to.id && segment.nodeB_ID == from.id)))
            {
                return segment;
            }
        }
        return null;
    }

    private static float GetRoadClearance(
        CityData cityData,
        CityNode roundabout,
        CitySegment segment,
        float safetyMargin)
    {
        if (roundabout != null)
        {
            float roundaboutInset = GetRoundaboutBlockInset(cityData, roundabout);
            return Mathf.Max(2f, roundabout.roundabout.carriagewayWidth) * 0.5f +
                   roundaboutInset +
                   Mathf.Max(0f, safetyMargin);
        }

        float fallbackWidth = cityData != null
            ? Mathf.Max(0.5f, cityData.globalRoadWidth)
            : 3f;
        float roadWidth = segment != null
            ? segment.GetConfiguredWidth(fallbackWidth)
            : fallbackWidth;
        // Marciapiede + arretramento: i lotti iniziano dove finisce il marciapiede.
        float blockInset = segment != null && segment.roadProfile != null
            ? segment.roadProfile.BlockSideInset
            : 0f;
        return roadWidth * 0.5f + blockInset + Mathf.Max(0f, safetyMargin);
    }

    private static float GetRoadWidth(CityData cityData, CityNode roundabout, CitySegment segment)
    {
        if (roundabout != null) return Mathf.Max(2f, roundabout.roundabout.carriagewayWidth);
        float fallbackWidth = cityData != null ? Mathf.Max(0.5f, cityData.globalRoadWidth) : 3f;
        return segment != null ? segment.GetConfiguredWidth(fallbackWidth) : fallbackWidth;
    }

    private static CityNode FindRoundaboutForArcEdge(
        List<CityNode> roundabouts,
        Vector3 edgeStart,
        Vector3 edgeEnd)
    {
        for (int i = 0; i < roundabouts.Count; i++)
        {
            CityNode node = roundabouts[i];
            if (IsOnRoundaboutRing(node, edgeStart) && IsOnRoundaboutRing(node, edgeEnd))
            {
                return node;
            }
        }
        return null;
    }

    private static bool IsOnRoundaboutRing(CityNode node, Vector3 point)
    {
        float centerlineRadius =
            Mathf.Max(1f, node.roundabout.islandRadius) +
            Mathf.Max(2f, node.roundabout.carriagewayWidth) * 0.5f;
        float tolerance = Mathf.Max(0.15f, centerlineRadius * 0.025f);
        return Mathf.Abs(FlatDistance(point, node.position) - centerlineRadius) <= tolerance;
    }

    private static float GetRoundaboutBlockInset(CityData cityData, CityNode node)
    {
        float result = 0f;
        if (cityData == null || node.connectedSegmentIDs == null)
        {
            return result;
        }

        for (int i = 0; i < node.connectedSegmentIDs.Count; i++)
        {
            CitySegment segment = cityData.GetSegment(node.connectedSegmentIDs[i]);
            if (segment != null && segment.roadProfile != null)
            {
                result = Mathf.Max(result, segment.roadProfile.BlockSideInset);
            }
        }
        return result;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x;
        float z = a.z - b.z;
        return Mathf.Sqrt(x * x + z * z);
    }

    private static bool IsOutsideBuildableArea(List<Vector3> vertices, List<Vector3> blockPolygon, float roadSetback)
    {
        if (vertices == null || vertices.Count == 0) return false;

        for (int i = 0; i < vertices.Count; i++)
        {
            if (PointInPolygonXZ(vertices[i], blockPolygon)) return false;

            float edgeDistance = DistanceToPolygonEdgesXZ(vertices[i], blockPolygon);
            if (edgeDistance + 0.01f < roadSetback)
            {
                return false;
            }
        }

        Vector3 center = Vector3.zero;
        for (int i = 0; i < vertices.Count; i++)
        {
            center += vertices[i];
        }
        center /= vertices.Count;

        return !PointInPolygonXZ(center, blockPolygon) && DistanceToPolygonEdgesXZ(center, blockPolygon) + 0.01f >= roadSetback;
    }

    private static float DistanceToPolygonEdgesXZ(Vector3 point, List<Vector3> polygon)
    {
        float minDistance = float.MaxValue;
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector3 a = polygon[i];
            Vector3 b = polygon[(i + 1) % polygon.Count];
            float distance = DistancePointToSegmentXZ(point, a, b);
            if (distance < minDistance)
            {
                minDistance = distance;
            }
        }
        return minDistance;
    }

    private static float DistancePointToSegmentXZ(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector2 p = new Vector2(point.x, point.z);
        Vector2 s0 = new Vector2(a.x, a.z);
        Vector2 s1 = new Vector2(b.x, b.z);
        Vector2 segment = s1 - s0;
        float lengthSq = segment.sqrMagnitude;
        if (lengthSq <= 0.0001f)
        {
            return Vector2.Distance(p, s0);
        }

        float t = Mathf.Clamp01(Vector2.Dot(p - s0, segment) / lengthSq);
        Vector2 projection = s0 + segment * t;
        return Vector2.Distance(p, projection);
    }

    private static Vector3 ClampInsidePolygon(Vector3 front, Vector3 back, List<Vector3> poly)
    {
        if (PointInPolygonXZ(back, poly)) return back;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 10; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (PointInPolygonXZ(Vector3.Lerp(front, back, mid), poly)) lo = mid; else hi = mid;
        }
        return Vector3.Lerp(front, back, lo * 0.95f);
    }

    private static bool PointInPolygonXZ(Vector3 pt, List<Vector3> poly)
    {
        bool inside = false;
        int n = poly.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = poly[i].x, zi = poly[i].z, xj = poly[j].x, zj = poly[j].z;
            if (((zi > pt.z) != (zj > pt.z)) && (pt.x < (xj - xi) * (pt.z - zi) / (zj - zi) + xi))
                inside = !inside;
        }
        return inside;
    }

    private static Vector2[] ToXZ(Vector3 a, Vector3 b, Vector3 c, Vector3 d) =>
        new Vector2[] { new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z), new Vector2(d.x, d.z) };

    private static Vector2[] ToXZ(IList<Vector3> vertices)
    {
        Vector2[] result = new Vector2[vertices.Count];
        for (int i = 0; i < vertices.Count; i++)
            result[i] = new Vector2(vertices[i].x, vertices[i].z);
        return result;
    }
}

}

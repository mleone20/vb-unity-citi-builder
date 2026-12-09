using System;
using System.Collections.Generic;
using UnityEngine;

namespace BSCCityBuilder.Core
{
/// <summary>Come è regolato un incrocio: decide quali rami si fermano, l'arredo (semafori, cartelli) e le code.</summary>
public enum JunctionControl
{
    /// <summary>Nessuna regolazione: nessun ramo si ferma.</summary>
    Free,
    /// <summary>Precedenza: la strada secondaria cede il passo, la principale prosegue.</summary>
    Yield,
    /// <summary>Stop sulla strada secondaria, la principale prosegue.</summary>
    Stop,
    /// <summary>Stop su tutti i rami ("all-way stop").</summary>
    AllWayStop,
    /// <summary>Semaforo: tutti i rami hanno la linea di stop.</summary>
    Signal
}

/// <summary>Insieme di tipi d'incrocio (filtro delle regole di arredo). Vuoto = tutti.</summary>
[Flags]
public enum JunctionControlMask
{
    None = 0,
    Free = 1 << (int)JunctionControl.Free,
    Yield = 1 << (int)JunctionControl.Yield,
    Stop = 1 << (int)JunctionControl.Stop,
    AllWayStop = 1 << (int)JunctionControl.AllWayStop,
    Signal = 1 << (int)JunctionControl.Signal
}

/// <summary>Tipo d'incrocio per una coppia di strade: la più importante e la seconda per importanza.</summary>
[Serializable]
public sealed class JunctionControlEntry
{
    [Tooltip("Strada più importante dell'incrocio.")]
    public RoadHierarchyLevel major = RoadHierarchyLevel.MainRoad;
    [Tooltip("Seconda strada per importanza (uguale alla prima se si incrociano due strade dello stesso tipo).")]
    public RoadHierarchyLevel minor = RoadHierarchyLevel.LocalStreet;
    public JunctionControl control = JunctionControl.Signal;
    [Tooltip("Tipo usato su una parte degli incroci, per variare.")]
    public JunctionControl alternative = JunctionControl.Stop;
    [Tooltip("Quota degli incroci con il tipo alternativo: 0 = nessuno, 0,3 = circa 3 su 10.")]
    [Range(0f, 1f)] public float alternativeShare;
}

/// <summary>
/// Tabella dei tipi d'incrocio di uno stile: per ogni coppia di strade (la più importante e la seconda) il tipo
/// principale e uno alternativo con la sua quota. Vuota = tutti gli incroci con almeno tre strade sono
/// regolati come prima (arredo e code ovunque).
/// </summary>
[Serializable]
public sealed class JunctionControlTable
{
    public List<JunctionControlEntry> entries = new List<JunctionControlEntry>();
    [Tooltip("Tipo per le coppie di strade che non sono nella tabella.")]
    public JunctionControl fallback = JunctionControl.Signal;

    public bool IsEmpty => entries == null || entries.Count == 0;

    /// <summary>La riga per la coppia (in qualsiasi ordine), null se manca.</summary>
    public JunctionControlEntry Find(RoadHierarchyLevel a, RoadHierarchyLevel b)
    {
        if (entries == null) return null;
        RoadHierarchyLevel major = a >= b ? a : b, minor = a >= b ? b : a;
        foreach (JunctionControlEntry entry in entries)
        {
            if (entry == null) continue;
            RoadHierarchyLevel em = entry.major >= entry.minor ? entry.major : entry.minor;
            RoadHierarchyLevel en = entry.major >= entry.minor ? entry.minor : entry.major;
            if (em == major && en == minor) return entry;
        }
        return null;
    }

    /// <summary>La riga per la coppia, creata (con il tipo di ripiego) se manca.</summary>
    public JunctionControlEntry GetOrAdd(RoadHierarchyLevel a, RoadHierarchyLevel b)
    {
        JunctionControlEntry entry = Find(a, b);
        if (entry != null) return entry;
        if (entries == null) entries = new List<JunctionControlEntry>();
        entry = new JunctionControlEntry
        {
            major = a >= b ? a : b,
            minor = a >= b ? b : a,
            control = fallback,
            alternative = fallback
        };
        entries.Add(entry);
        return entry;
    }

    /// <summary>Tipi tipici di una città americana: semafori tra le principali, stop e precedenze sulle secondarie.</summary>
    public static JunctionControlTable AmericanDefaults()
    {
        var table = new JunctionControlTable { fallback = JunctionControl.Stop };
        void Add(RoadHierarchyLevel major, RoadHierarchyLevel minor, JunctionControl control, JunctionControl alternative, float share) =>
            table.entries.Add(new JunctionControlEntry { major = major, minor = minor, control = control, alternative = alternative, alternativeShare = share });
        Add(RoadHierarchyLevel.Highway, RoadHierarchyLevel.Highway, JunctionControl.Signal, JunctionControl.Signal, 0f);
        Add(RoadHierarchyLevel.Highway, RoadHierarchyLevel.MainRoad, JunctionControl.Signal, JunctionControl.Signal, 0f);
        Add(RoadHierarchyLevel.Highway, RoadHierarchyLevel.LocalStreet, JunctionControl.Stop, JunctionControl.Signal, 0.3f);
        Add(RoadHierarchyLevel.MainRoad, RoadHierarchyLevel.MainRoad, JunctionControl.Signal, JunctionControl.AllWayStop, 0.1f);
        Add(RoadHierarchyLevel.MainRoad, RoadHierarchyLevel.LocalStreet, JunctionControl.Stop, JunctionControl.Signal, 0.35f);
        Add(RoadHierarchyLevel.MainRoad, RoadHierarchyLevel.Alley, JunctionControl.Yield, JunctionControl.Stop, 0.3f);
        Add(RoadHierarchyLevel.LocalStreet, RoadHierarchyLevel.LocalStreet, JunctionControl.AllWayStop, JunctionControl.Free, 0.4f);
        Add(RoadHierarchyLevel.LocalStreet, RoadHierarchyLevel.Alley, JunctionControl.Yield, JunctionControl.Free, 0.5f);
        Add(RoadHierarchyLevel.Alley, RoadHierarchyLevel.Alley, JunctionControl.Free, JunctionControl.Free, 0f);
        return table;
    }

    public static JunctionControlMask MaskOf(JunctionControl control) => (JunctionControlMask)(1 << (int)control);
}
}

namespace BSCCityBuilder.Core
{
/// <summary>
/// Hash deterministici per la generazione procedurale. Non usano lo stato
/// globale di UnityEngine.Random: lo stesso input dà lo stesso valore su ogni
/// macchina, in Editor e nel player.
/// </summary>
public static class CitySeed
{
    public static int Hash(int a, int b)
    {
        return Finalize(Mix(Mix(2166136261u, a), b));
    }

    public static int Hash(int a, int b, int c)
    {
        return Finalize(Mix(Mix(Mix(2166136261u, a), b), c));
    }

    public static int Hash(int a, int b, int c, int d)
    {
        return Finalize(Mix(Mix(Mix(Mix(2166136261u, a), b), c), d));
    }

    /// <summary>Valore in [0, 1) derivato da seed e coordinate.</summary>
    public static float Value01(int seed, int a, int b, int salt)
    {
        uint hash = (uint)Hash(seed, a, b, salt);
        return (hash & 0x00FFFFFFu) / 16777216f;
    }

    /// <summary>Valore in [-1, 1) derivato da seed e coordinate.</summary>
    public static float ValueSigned(int seed, int a, int b, int salt)
    {
        return Value01(seed, a, b, salt) * 2f - 1f;
    }

    private static uint Mix(uint hash, int value)
    {
        unchecked
        {
            hash ^= (uint)value;
            return hash * 16777619u;
        }
    }

    // Avalanche finale (murmur3 fmix32): input vicini producono seed scorrelati.
    private static int Finalize(uint hash)
    {
        unchecked
        {
            hash ^= hash >> 16;
            hash *= 0x85ebca6bu;
            hash ^= hash >> 13;
            hash *= 0xc2b2ae35u;
            hash ^= hash >> 16;
            return (int)hash;
        }
    }
}
}

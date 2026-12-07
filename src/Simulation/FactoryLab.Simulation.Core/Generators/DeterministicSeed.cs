namespace FactoryLab.Simulation.Core.Generators;

/// <summary>
/// Derives a stable per-device seed (FNV-1a), independent of process, platform and string.GetHashCode randomization.
/// </summary>
public static class DeterministicSeed
{
    public static int ForDevice(int runSeed, string deviceCode)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var b in BitConverter.GetBytes(runSeed)) hash = (hash ^ b) * 16777619;
            foreach (var ch in deviceCode)
            {
                hash = (hash ^ (byte)ch) * 16777619;
                hash = (hash ^ (byte)(ch >> 8)) * 16777619;
            }
            return (int)(hash & 0x7FFFFFFF);
        }
    }

    /// <summary>System.Random with an explicit seed uses a fixed, documented algorithm and is reproducible.</summary>
    public static Random CreateRandom(int runSeed, string deviceCode) => new(ForDevice(runSeed, deviceCode));
}

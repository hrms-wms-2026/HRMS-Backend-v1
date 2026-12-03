namespace ONEVO.Infrastructure.Persistence.Seeders;

/// <summary>
/// Development/Test-only: deterministic ids for the "dapi" smoke tenant seeders, so re-running
/// them on every dev boot finds the rows it wrote before instead of inserting duplicates.
/// The MD5-of-seed-string scheme is unchanged from the former WorkManagementDapiDemoSeeder
/// helper, so ids written by earlier boots (leave types, clock-in policy) stay the same.
/// </summary>
internal static class DapiSeedIds
{
    public static Guid DeterministicGuid(string seed)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(seed));
        return new Guid(hash);
    }
}

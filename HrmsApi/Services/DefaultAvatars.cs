namespace HrmsApi.Services;

/// <summary>
/// Default pictures printed in place of a child's photo until a real one is uploaded (hall tickets): the same
/// boy / girl / child drawings the web (<c>core/avatar.ts</c>) and the app show. Built into the API as resources.
/// </summary>
public static class DefaultAvatars
{
    private static readonly string[] Male = { "male", "m", "boy" };
    private static readonly string[] Female = { "female", "f", "girl" };
    private static readonly Dictionary<string, byte[]> Cache = new();

    /// <summary>"Boy"/"Male" → boy, "Girl"/"Female" → girl, anything else → child.</summary>
    public static byte[]? ForStudent(string? gender)
    {
        var g = (gender ?? "").Trim().ToLowerInvariant();
        return Load(Male.Contains(g) ? "boy" : Female.Contains(g) ? "girl" : "child");
    }

    private static byte[]? Load(string name)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var bytes)) return bytes;
            using var stream = typeof(DefaultAvatars).Assembly.GetManifestResourceStream($"Avatars.{name}.png");
            if (stream == null) return null;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return Cache[name] = copy.ToArray();
        }
    }
}

namespace HrmsApi.Services;

/// <summary>
/// The usual classes of an Indian school (pre-primary Play–UKG, then 1st–12th), for the
/// "Set up standard classes" button on Classes &amp; Sections: the school picks the last class
/// it teaches and its sections, and gets e.g. "LKG-A", "LKG-B", "1st-A" … in order.
/// </summary>
public static class StandardClasses
{
    public static readonly string[] India =
    {
        "Play", "Nursery", "LKG", "UKG",
        "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th", "10th", "11th", "12th"
    };

    public static readonly string[] Sections = { "A", "B", "C", "D", "E" };

    /// <summary>
    /// Class names from <paramref name="from"/> to <paramref name="to"/>, each with the sections
    /// (no sections → the class alone): "1st-A", "1st-B", "2nd-A" …
    /// </summary>
    public static List<string> Names(string from, string to, IReadOnlyCollection<string> sections)
    {
        var start = Array.IndexOf(India, from);
        var end = Array.IndexOf(India, to);
        if (start < 0 || end < 0 || end < start) return new();
        var secs = sections.Where(s => Sections.Contains(s)).Distinct().OrderBy(s => s).ToList();
        return India[start..(end + 1)]
            .SelectMany(c => secs.Count == 0 ? new[] { c } : secs.Select(s => $"{c}-{s}"))
            .ToList();
    }
}

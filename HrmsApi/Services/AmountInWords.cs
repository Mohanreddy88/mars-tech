namespace HrmsApi.Services;

/// <summary>
/// Money in words for receipts: India uses lakh and crore ("Rupees Twelve Lakh Thirty Four Thousand
/// Five Hundred Sixty Seven and Fifty Paise Only"); other countries thousand / million
/// ("Ringgit One Thousand Two Hundred and Fifty Sen Only").
/// </summary>
public static class AmountInWords
{
    private static readonly string[] Ones =
    {
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    };
    private static readonly string[] Tens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };

    public static string For(CountryProfile country, decimal amount)
    {
        var value = Math.Round(Math.Abs(amount), 2);
        var whole = (long)Math.Floor(value);
        var cents = (int)Math.Round((value - whole) * 100);
        var india = country.Code == Countries.IndiaCode;
        var (unit, sub) = india ? ("Rupees", "Paise") : country.Code == Countries.MalaysiaCode ? ("Ringgit", "Sen") : (country.CurrencyCode, "Cents");

        var words = whole == 0 ? "Zero" : india ? Indian(whole) : International(whole);
        var text = $"{unit} {words}";
        if (cents > 0) text += $" and {Below100(cents)} {sub}";
        return text + " Only";
    }

    private static string Below100(long n) => n < 20 ? Ones[n] : Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");

    private static string Below1000(long n) =>
        n < 100 ? Below100(n) : Ones[n / 100] + " Hundred" + (n % 100 > 0 ? " " + Below100(n % 100) : "");

    /// <summary>12,34,56,789 → "Twelve Crore Thirty Four Lakh Fifty Six Thousand Seven Hundred Eighty Nine".</summary>
    private static string Indian(long n)
    {
        var parts = new List<string>();
        if (n >= 10_000_000) { parts.Add(Indian(n / 10_000_000) + " Crore"); n %= 10_000_000; }
        if (n >= 100_000) { parts.Add(Below100(n / 100_000) + " Lakh"); n %= 100_000; }
        if (n >= 1_000) { parts.Add(Below100(n / 1_000) + " Thousand"); n %= 1_000; }
        if (n > 0) parts.Add(Below1000(n));
        return string.Join(" ", parts);
    }

    private static string International(long n)
    {
        var parts = new List<string>();
        foreach (var (size, name) in new[] { (1_000_000_000L, "Billion"), (1_000_000L, "Million"), (1_000L, "Thousand") })
            if (n >= size) { parts.Add(Below1000(n / size) + " " + name); n %= size; }
        if (n > 0) parts.Add(Below1000(n));
        return string.Join(" ", parts);
    }
}

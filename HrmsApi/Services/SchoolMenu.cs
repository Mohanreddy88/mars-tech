namespace HrmsApi.Services;

/// <summary>One School menu entry: a page key (clients map it to their own page and icon) and its name.</summary>
public sealed record SchoolMenuItem(string Key, string Label);

/// <summary>
/// The School menu per country and role — the one place both the web app and the mobile app read
/// (GET /api/school/me → menu). Pages shared by every country are the same screens; a country can
/// give them its own name ("Registrations" in Malaysia, "Admission" in India) and has pages of its
/// own. Malaysia's lists are exactly the menu as it was before countries existed.
/// Page keys: classes, timetable, registrations, pickup-people, attendance, announcements,
/// stories, messages, fees, my-class, fees-master, fee-collection, academic-year, exams and marks (India).
/// Banners are set-up data, so the clients show them under Master (school companies only), not here.
/// </summary>
public static class SchoolMenu
{
    private static readonly SchoolMenuItem[] MalaysiaAdmin =
    {
        new("classes",       "Classes"),
        new("timetable",     "Timetable"),
        new("registrations", "Registrations"),
        new("pickup-people", "Pick-up People"),
        new("attendance",    "Attendance & Reports"),
        new("announcements", "Announcements"),
        new("stories",       "Stories"),
        new("messages",      "Messages"),
        new("fees",          "Fees"),
    };

    private static readonly SchoolMenuItem[] MalaysiaTeacher =
    {
        new("my-class",      "My Class"),
        new("attendance",    "Attendance & Reports"),
        new("timetable",     "Class Timetable"),
        new("messages",      "Messages"),
        new("announcements", "Announcements"),
        new("stories",       "Stories"),
    };

    // India: the shared pages under Indian school names. India-only pages (Fees Master,
    // Fee Collection, Family Group, Transport, ID Cards) are added here as they are built.
    // "Fee Invoices" is the shared fee page: the invoices Fees Master generates, payments, receipts.
    private static readonly SchoolMenuItem[] IndiaAdmin =
    {
        new("classes",       "Classes & Sections"),
        new("registrations", "Admission"),
        new("academic-year", "Academic Year & Promotion"),
        new("exams",         "Exams & Subjects"),
        new("marks",         "Marks & Results"),
        new("timetable",     "Timetable"),
        new("attendance",    "Attendance"),
        new("announcements", "Announcements"),
        new("stories",       "Stories"),
        new("messages",      "Messages"),
        new("fee-collection", "Fee Collection"),
        new("fees-master",   "Fees Master"),
        new("fees",          "Fee Invoices"),
    };

    private static readonly SchoolMenuItem[] IndiaTeacher =
    {
        new("my-class",      "My Class"),
        new("attendance",    "Attendance"),
        new("marks",         "Marks & Results"),
        new("timetable",     "Class Timetable"),
        new("messages",      "Messages"),
        new("announcements", "Announcements"),
        new("stories",       "Stories"),
    };

    /// <summary>The admin's School menu for a country (unknown country → Malaysia).</summary>
    public static IReadOnlyList<SchoolMenuItem> ForAdmin(string? country) =>
        Countries.For(country).Code == Countries.IndiaCode ? IndiaAdmin : MalaysiaAdmin;

    /// <summary>A class teacher's School menu for a country (unknown country → Malaysia).</summary>
    public static IReadOnlyList<SchoolMenuItem> ForTeacher(string? country) =>
        Countries.For(country).Code == Countries.IndiaCode ? IndiaTeacher : MalaysiaTeacher;
}

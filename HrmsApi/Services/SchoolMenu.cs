namespace HrmsApi.Services;

/// <summary>One School menu entry: a page key (clients map it to their own page and icon) and its name.</summary>
public sealed record SchoolMenuItem(string Key, string Label);

/// <summary>
/// The School menu per country and role — the one place both the web app and the mobile app read
/// (GET /api/school/me → menu). Pages shared by every country are the same screens; a country can
/// give them its own name ("Registrations" in Malaysia, "Admission" in India) and has pages of its
/// own. Malaysia's lists are exactly the menu as it was before countries existed.
/// Page keys: classes, timetable, registrations, pickup-people, attendance, announcements,
/// stories, messages, fees, my-class, fees-master, fee-collection, academic-year, certificates, exams, marks, enquiries, transport, expenses, library, store and gate (India), homework (schools that switched it on).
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
    // Fee Collection, Family Group, ID Cards) are added here as they are built.
    // "Fees" is one page with tabs: Fees Master, Fee Collection, Deposits, Invoices, To confirm.
    // The web shows academic-year, transport, certificates, fees and exams as their own menus,
    // the rest (in this order) under School Management.
    private static readonly SchoolMenuItem[] IndiaAdmin =
    {
        new("academic-year", "Academic Year & Promotion"),
        new("enquiries",     "Enquiries"),
        new("registrations", "Admission"),
        new("classes",       "Classes"),
        new("transport",     "Transport"),
        new("certificates",  "Certificates"),
        new("exams",         "Exams & Subjects"),
        new("marks",         "Marks & Results"),
        new("timetable",     "Timetable"),
        new("attendance",    "Attendance"),
        new("announcements", "Announcements"),
        new("stories",       "Stories"),
        new("messages",      "Messages"),
        new("fees",          "Fees"),   // one page: Fees Master, Fee Collection, Deposits, Invoices, To confirm
        new("expenses",      "Expenses & Day Book"),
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

    private static readonly SchoolMenuItem HomeworkItem = new("homework", "Homework");

    /// <summary>The admin's School menu for a country (unknown country → Malaysia).</summary>
    public static IReadOnlyList<SchoolMenuItem> ForAdmin(string? country, bool homework = false, bool library = false, bool store = false, bool gate = false)
    {
        var menu = With(Countries.For(country).Code == Countries.IndiaCode ? IndiaAdmin : MalaysiaAdmin, homework);
        if (library) menu = menu.Append(new("library", "Library")).ToList();
        if (store) menu = menu.Append(new("store", "School Store")).ToList();
        return gate ? menu.Append(new("gate", "Visitors & Gate")).ToList() : menu;
    }

    /// <summary>A class teacher's School menu for a country (unknown country → Malaysia).</summary>
    public static IReadOnlyList<SchoolMenuItem> ForTeacher(string? country, bool homework = false) =>
        With(Countries.For(country).Code == Countries.IndiaCode ? IndiaTeacher : MalaysiaTeacher, homework);

    /// <summary>A teacher who isn't named on any class but takes subjects in the timetable: homework and marks (India) of those.</summary>
    public static IReadOnlyList<SchoolMenuItem> ForSubjectTeacher(bool homework, bool marks) =>
        new[] { homework ? HomeworkItem : null, marks ? new SchoolMenuItem("marks", "Marks") : null }.OfType<SchoolMenuItem>().ToList();

    /// <summary>Homework comes right after Attendance.</summary>
    private static IReadOnlyList<SchoolMenuItem> With(SchoolMenuItem[] menu, bool homework) =>
        !homework ? menu : menu.SelectMany(i => i.Key == "attendance" ? new[] { i, HomeworkItem } : new[] { i }).ToList();
}

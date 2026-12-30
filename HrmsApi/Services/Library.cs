using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Hubs;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>The school library (India): who runs it, due dates, numbers and what a scanned code stands for.</summary>
public static class Library
{
    private static readonly string[] ReadyCategories = { "Story", "Reference", "Subject", "Science", "Biography", "Comics", "Magazine", "Teachers", "Other" };

    // ── Who ──

    public static async Task<bool> MayRunAsync(HrmsDbContext db, SchoolViewer me) =>
        me.IsAdmin || (!me.IsParent && await db.LibraryStaff.AnyAsync(s => s.UserId == me.UserId && s.User.IsActive && s.User.Role != SchoolViewer.ParentRole));

    /// <summary>The signed-in user when they run the library, else null. A librarian of a branch is limited to it for the request.</summary>
    public static async Task<SchoolViewer?> LoadUserAsync(HrmsDbContext db, ClaimsPrincipal principal)
    {
        var me = await SchoolViewer.LoadAsync(db, principal);
        if (me == null || !await MayRunAsync(db, me)) return null;
        if (!me.IsAdmin && me.BranchId != null) db.BranchFilter = me.BranchId;
        return me;
    }

    // ── Lists and numbers ──

    /// <summary>The kinds of book; the ready list is made the first time.</summary>
    public static async Task<List<LibraryCategory>> CategoriesAsync(HrmsDbContext db)
    {
        if (!await db.LibraryCategories.AnyAsync())
        {
            var made = ReadyCategories.Select((n, i) => new LibraryCategory { Name = n, SortOrder = i + 1 }).ToList();
            db.LibraryCategories.AddRange(made);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { foreach (var c in made) db.Entry(c).State = EntityState.Detached; }   // someone else made it at the same moment
        }
        return await db.LibraryCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync();
    }

    /// <summary>The next automatic accession number of the branch: one after its highest plain number.</summary>
    public static async Task<long> NextNumberAsync(HrmsDbContext db, int? branchId) =>
        (await db.LibraryCopies.IgnoreQueryFilters().Where(c => c.BranchId == branchId).Select(c => c.AccessionNo).ToListAsync())
            .Select(n => n.Length <= 9 && long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : 0).DefaultIfEmpty(0).Max() + 1;

    // ── Dates ──

    /// <summary>The day itself when the school is open, else the next school day.</summary>
    public static async Task<DateTime> SchoolDayFromAsync(HrmsDbContext db, DateTime day)
    {
        var last = day.AddDays(60);
        var holidays = (await db.PublicHolidays.Where(h => h.Date >= day && h.Date <= last).Select(h => h.Date).ToListAsync()).Select(d => d.Date).ToHashSet();
        for (var d = day; d <= last; d = d.AddDays(1))
            if (SchoolClock.IsSchoolWeekday(d) && !holidays.Contains(d)) return d;
        return day;
    }

    // ── Scanned codes ──

    /// <summary>What is printed in the QR code of a book label.</summary>
    public static string CopyCode(int copyId) => $"LIB:{copyId}";

    /// <summary>The copy a label or a typed accession number stands for; null when there is none (or more than one, across branches).</summary>
    public static async Task<LibraryCopy?> FindCopyAsync(HrmsDbContext db, string? code)
    {
        code = code?.Trim() ?? "";
        var copies = db.LibraryCopies.Include(c => c.Book);
        if (Regex.Match(code, @"^LIB:(\d{1,9})$", RegexOptions.IgnoreCase) is { Success: true } m)
        {
            var id = int.Parse(m.Groups[1].Value);
            return await copies.FirstOrDefaultAsync(c => c.Id == id);
        }
        if (code.Length is 0 or > 30) return null;
        var found = await copies.Where(c => c.AccessionNo.ToLower() == code.ToLower()).Take(2).ToListAsync();
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>The child or staff member of a scanned ID card (its QR has "Adm No:" / "Staff No:"), or of a typed number.</summary>
    public static async Task<(Student? student, Employee? employee)> FindPersonAsync(HrmsDbContext db, string? code)
    {
        code = code?.Trim() ?? "";
        // A scanner that types may join the card's lines into one
        string? Of(string label) => Regex.Match(code, label + @"\s*:\s*(.+?)\s*(?=$|\r|\n|Class\s*:|Phone\s*:)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
        var admission = Of("Adm No");
        var staffNo = Of("Staff No");
        var plain = admission == null && staffNo == null && code.Length is > 0 and <= 50 ? code : null;
        if ((admission ?? plain)?.ToLower() is { Length: > 0 } a)
        {
            var kids = await db.Students.Include(s => s.Class).Where(s => s.IsActive && s.AdmissionNo != null && s.AdmissionNo.ToLower() == a).Take(2).ToListAsync();
            if (kids.Count == 1) return (kids[0], null);
        }
        if ((staffNo ?? plain)?.ToLower() is { Length: > 0 } e)
        {
            var staff = await Staff(db).Where(x => x.EmployeeCode.ToLower() == e).Take(2).ToListAsync();
            if (staff.Count == 1) return (null, staff[0]);
        }
        return (null, null);
    }

    /// <summary>Someone found by name or number: "child" or "staff".</summary>
    public sealed record Person(string Kind, int Id, string Name, string Detail);

    public static async Task<List<Person>> PeopleAsync(HrmsDbContext db, string? q)
    {
        var term = q?.Trim().ToLower() ?? "";
        if (term.Length < 2) return new();
        var children = await db.Students.AsNoTracking().Where(s => s.IsActive && (s.FullName.ToLower().Contains(term) || (s.AdmissionNo != null && s.AdmissionNo.ToLower().Contains(term))))
            .OrderBy(s => s.FullName).Take(15).Select(s => new { s.Id, s.FullName, cls = s.Class != null ? s.Class.Name : null, s.AdmissionNo }).ToListAsync();
        var staff = await Staff(db).AsNoTracking().Where(e => e.Name.ToLower().Contains(term) || e.EmployeeCode.ToLower().Contains(term))
            .OrderBy(e => e.Name).Take(10).Select(e => new { e.Id, e.Name, e.EmployeeCode }).ToListAsync();
        return children.Select(s => new Person("child", s.Id, s.FullName, (s.cls ?? "No class") + (s.AdmissionNo != null ? " · " + s.AdmissionNo : "")))
            .Concat(staff.Select(e => new Person("staff", e.Id, e.Name, "Staff · " + e.EmployeeCode))).ToList();
    }

    /// <summary>Working staff this request may see (employees have no branch filter of their own).</summary>
    public static IQueryable<Employee> Staff(HrmsDbContext db) =>
        db.Employees.Where(e => e.IsActive && (db.BranchFilter == null || e.BranchId == null || e.BranchId == db.BranchFilter));

    // ── Reservations ──

    public static async Task<List<LibraryReservation>> WaitingAsync(HrmsDbContext db, int bookId) =>
        await db.LibraryReservations.Where(r => r.BookId == bookId && r.Status == LibraryReservation.Waiting).OrderBy(r => r.Id).ToListAsync();
}

/// <summary>
/// Books due tomorrow, and late ones (the first day, then once a week): one notice per child to the parents, and to the staff member.
/// Sent once a day from 9:00 by the 2-minute school-day run.
/// </summary>
public static class LibraryNotices
{
    public static async Task RunAsync(HrmsDbContext db, IPushService push, IChatNotifier live, DateTime nowUtc)
    {
        var s = await db.CompanySettings.FirstOrDefaultAsync();
        if (s == null || !s.SchoolFeaturesEnabled || !s.LibraryEnabled || Countries.For(s.Country).Code != Countries.IndiaCode) return;
        SchoolClock.UseCountry(s.Country);   // background work: the company's own clock
        var local = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc) + SchoolClock.Offset;
        var today = local.Date;
        var now = TimeOnly.FromDateTime(local);
        if (s.LibraryNoticeOn >= today || now < TransportNotices.From || now >= TransportNotices.Until) return;
        s.LibraryNoticeOn = today;
        await db.SaveChangesAsync();   // first, so a restart never tells them twice

        var tomorrow = today.AddDays(1);
        var loans = (await db.LibraryLoans.AsNoTracking().Where(l => l.ClosedOn == null && l.DueOn <= tomorrow && l.DueOn != today && l.GivenOn < today)
                .Select(l => new { l.StudentId, l.EmployeeId, l.DueOn, l.Copy.Book.Title, Child = l.Student!.FullName, Studying = l.Student == null || l.Student.IsActive, Email = l.Employee!.Email })
                .ToListAsync())
            .Where(l => l.Studying && (l.DueOn == tomorrow || (today - l.DueOn).Days % 7 == 1)).ToList();

        static string Books(IReadOnlyList<string> titles) => string.Join(", ", titles.Take(3)) + (titles.Count > 3 ? $" and {titles.Count - 3} more" : "");
        foreach (var g in loans.GroupBy(l => (l.StudentId, l.EmployeeId, Late: l.DueOn < today)))
        {
            var books = g.Select(l => l.Title).ToList();
            var many = books.Count > 1;
            var title = g.Key.Late ? $"Library {(many ? "books are" : "book is")} late" : $"Library {(many ? "books" : "book")} due tomorrow";
            if (g.Key.StudentId is { } child)
                await SchoolAlerts.SendAsync(db, push, live, await SchoolParticipants.ParentUserIdsAsync(db, child), title,
                    $"{g.First().Child}: {Books(books)}. " + (g.Key.Late ? "Please send it back to school." : "Please send it to school tomorrow."),
                    "school_library", $"/parent/child/{child}?view=library", "library", new { studentId = child });
            else if (g.First().Email is { Length: > 0 } email)
            {
                var users = await db.Users.Where(u => u.IsActive && u.Email.ToLower() == email.ToLower() && u.Role != SchoolViewer.ParentRole).Select(u => u.Id).ToListAsync();
                await SchoolAlerts.SendAsync(db, push, live, users, title, Books(books) + ".", "school_library", "/school/library-books", "library", new { });
            }
        }
    }
}

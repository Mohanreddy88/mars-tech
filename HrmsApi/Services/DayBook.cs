using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>Who may use expenses, the ready list of types, and numbers.</summary>
public static class Expenses
{
    private static readonly (string Name, bool Monthly)[] ExpenseTypes =
    {
        ("Salaries", true), ("Electricity", true), ("Water", true), ("Rent", true), ("Internet and phone", true), ("Diesel", false), ("Bus repair", false),
        ("Stationery and printing", false), ("Repairs and maintenance", false), ("Cleaning", false), ("Events and functions", false),
        ("Books and lab items", false), ("Furniture and equipment", false), ("Travel", false), ("Advertising", false), ("Other", false)
    };
    private static readonly string[] IncomeTypes = { "Donation", "Hall or ground rent", "Sale of old items", "Books and uniform sale", "Other" };

    public static async Task<bool> MayUseAsync(HrmsDbContext db, SchoolViewer me) =>
        me.IsAdmin || (!me.IsParent && await db.ExpenseStaff.AnyAsync(s => s.UserId == me.UserId && s.User.IsActive && s.User.Role != SchoolViewer.ParentRole));

    /// <summary>The signed-in user when they may add expenses, else null. Staff of a branch are limited to it for the request.</summary>
    public static async Task<SchoolViewer?> LoadUserAsync(HrmsDbContext db, ClaimsPrincipal principal)
    {
        var me = await SchoolViewer.LoadAsync(db, principal);
        if (me == null || !await MayUseAsync(db, me)) return null;
        if (!me.IsAdmin && me.BranchId != null) db.BranchFilter = me.BranchId;
        return me;
    }

    /// <summary>The types of both kinds; the ready list is made the first time.</summary>
    public static async Task<List<MoneyType>> TypesAsync(HrmsDbContext db)
    {
        if (!await db.MoneyTypes.AnyAsync())
        {
            var made = ExpenseTypes.Select((t, i) => new MoneyType { Kind = MoneyEntry.Expense, Name = t.Name, Monthly = t.Monthly, SortOrder = i + 1 })
                .Concat(IncomeTypes.Select((n, i) => new MoneyType { Kind = MoneyEntry.Income, Name = n, SortOrder = i + 1 })).ToList();
            db.MoneyTypes.AddRange(made);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { foreach (var t in made) db.Entry(t).State = EntityState.Detached; }   // someone else made it at the same moment
        }
        return await db.MoneyTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
    }

    public static string NumberPrefix(string kind, DateTime date) =>
        (kind == MoneyEntry.Expense ? "EXP" : kind == MoneyEntry.Income ? "INC" : "TRF") + $"-{date:yyyyMM}-";
}

/// <summary>
/// The day book (India). Its lines are worked out from fee receipts, online payments, deposit refunds, the school store and
/// <see cref="MoneyEntry"/>, and compared with what is written already (<see cref="SyncAsync"/>), so cancelling a receipt or
/// removing a payment anywhere in the app shows here by itself. Days up to the last closed one are never touched: what changed
/// since is written on the day it is noticed (the 2-minute run).
/// </summary>
public static class DayBook
{
    private sealed record Expected(string Key, int? BranchId, DateTime Date, decimal Amount, string Method, string Kind, string Title, string? RefNo,
        int? EntryId, string ByName);

    // One writer per company at a time (one app server); the unique index on (SourceKey, Seq) is the safety net
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();
    private static readonly ConcurrentDictionary<string, string> Seen = new();

    // ── Cash boxes ──

    /// <summary>The last closed day of each branch (key 0 = no branch); days up to it can't change.</summary>
    public static async Task<Dictionary<int, DateTime>> ClosedUntilAsync(HrmsDbContext db) =>
        (await db.DayBookCloses.IgnoreQueryFilters().AsNoTracking().Where(c => c.ReopenedAt == null).Select(c => new { c.BranchId, c.Date }).ToListAsync())
            .GroupBy(c => c.BranchId ?? 0).ToDictionary(g => g.Key, g => g.Max(c => c.Date));

    public static async Task<DateTime?> ClosedUntilAsync(HrmsDbContext db, int? branchId) =>
        (await ClosedUntilAsync(db)).TryGetValue(branchId ?? 0, out var d) ? d : null;

    /// <summary>Cash in the box at the start of <paramref name="day"/>.</summary>
    public static async Task<decimal> OpeningCashAsync(HrmsDbContext db, DayBookStart start, DateTime day) =>
        start.OpeningCash
        + await db.DayBookLines.IgnoreQueryFilters().Where(l => l.BranchId == start.BranchId && l.Date < day && l.Method == MoneyEntry.Cash).SumAsync(l => l.Amount)
        + await db.DayBookCloses.IgnoreQueryFilters().Where(c => c.BranchId == start.BranchId && c.Date < day && c.ReopenedAt == null).SumAsync(c => c.Difference);

    /// <summary>Runs <paramref name="work"/> while nobody else writes this company's day book, seeing every branch.</summary>
    public static async Task<T> LockedAsync<T>(HrmsDbContext db, Func<Task<T>> work)
    {
        var gate = Locks.GetOrAdd(DbKey(db) ?? "", _ => new SemaphoreSlim(1, 1));
        var branch = db.BranchFilter;
        await gate.WaitAsync();
        db.BranchFilter = null;   // lines are written for every branch at once
        try { return await work(); }
        finally { db.BranchFilter = branch; gate.Release(); }
    }

    // ── Lines ──

    /// <summary>Brings the lines up to date. Call after your own SaveChanges. Skipped when nothing changed since the last time.</summary>
    public static async Task SyncAsync(HrmsDbContext db, bool force = false)
    {
        if (!await db.DayBookStarts.IgnoreQueryFilters().AnyAsync()) return;   // not used by this school
        await LockedAsync(db, async () => { await SyncInsideAsync(db, force); return true; });
    }

    /// <summary>The same, for callers already inside <see cref="LockedAsync{T}"/>.</summary>
    public static async Task SyncInsideAsync(HrmsDbContext db, bool force)
    {
        var starts = await db.DayBookStarts.AsNoTracking().ToListAsync();
        if (starts.Count == 0) return;
        var key = DbKey(db);
        var print = await FingerprintAsync(db);
        if (!force && key != null && Seen.GetValueOrDefault(key) == print) return;

        var startOf = starts.ToDictionary(s => s.BranchId ?? 0, s => s.StartDate);
        var closed = await ClosedUntilAsync(db);
        DateTime ClosedOf(int? b) => closed.GetValueOrDefault(b ?? 0, DateTime.MinValue);
        DateTime NowFor(int? b) => ClosedOf(b) >= SchoolClock.Today ? ClosedOf(b).AddDays(1) : SchoolClock.Today;

        var expected = (await ExpectedAsync(db, starts.Min(s => s.StartDate)))
            .Where(e => startOf.TryGetValue(e.BranchId ?? 0, out var from) && e.Date >= from).ToDictionary(e => e.Key);
        var written = (await db.DayBookLines.AsNoTracking().ToListAsync()).GroupBy(l => l.SourceKey).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Seq).ToList());

        foreach (var k in expected.Keys.Union(written.Keys))
        {
            var e = expected.GetValueOrDefault(k);
            var lines = written.GetValueOrDefault(k) ?? new();
            var fixedOnes = lines.Where(l => l.Date <= ClosedOf(l.BranchId)).ToList();
            var open = lines.Where(l => l.Date > ClosedOf(l.BranchId)).ToList();
            DayBookLine? want = null;
            if (fixedOnes.Count == 0)
            {
                if (e != null)
                {
                    want = Line(e, e.BranchId);
                    if (e.Date <= ClosedOf(e.BranchId))   // entered after its day was closed
                    {
                        want.ForDate = e.Date;
                        want.Date = open.FirstOrDefault(l => l.ForDate == e.Date)?.Date ?? NowFor(e.BranchId);
                    }
                }
            }
            else
            {
                var first = fixedOnes[0];
                var change = (e?.Amount ?? 0) - fixedOnes.Sum(l => l.Amount);
                if (change != 0)
                {
                    want = e != null ? Line(e, first.BranchId)
                        : new DayBookLine { BranchId = first.BranchId, Kind = first.Kind, SourceKey = k, Method = first.Method, Title = first.Title, RefNo = first.RefNo, EntryId = first.EntryId, ByName = first.ByName };
                    want.Amount = change;
                    want.Title = Cut((e == null ? "Cancelled: " : "Corrected: ") + first.Title, 200);
                    want.ForDate = first.ForDate ?? first.Date;
                    want.Date = open.FirstOrDefault()?.Date ?? NowFor(first.BranchId);
                }
            }

            var keep = want == null ? null : open.FirstOrDefault();
            foreach (var l in open.Where(l => l != keep)) db.DayBookLines.Remove(l);
            if (want == null) continue;
            if (keep == null)
            {
                want.Seq = lines.Count == 0 ? 1 : lines.Max(l => l.Seq) + 1;
                want.CreatedAt = DateTime.UtcNow;
                db.DayBookLines.Add(want);
            }
            else if (!Same(keep, want))
            {
                (want.Id, want.Seq, want.CreatedAt) = (keep.Id, keep.Seq, keep.CreatedAt);
                db.DayBookLines.Update(want);
            }
        }
        try { await db.SaveChangesAsync(); }
        finally { foreach (var x in db.ChangeTracker.Entries<DayBookLine>().ToList()) x.State = EntityState.Detached; }
        if (key != null) Seen[key] = print;
    }

    private static DayBookLine Line(Expected e, int? branchId) => new()
    {
        BranchId = branchId, Date = e.Date, Kind = e.Kind, SourceKey = e.Key, Amount = e.Amount, Method = e.Method, Title = Cut(e.Title, 200),
        RefNo = e.RefNo, EntryId = e.EntryId, ByName = Cut(e.ByName, 150)
    };

    private static bool Same(DayBookLine a, DayBookLine b) =>
        a.BranchId == b.BranchId && a.Date == b.Date && a.Kind == b.Kind && a.Amount == b.Amount && a.Method == b.Method && a.Title == b.Title
        && a.RefNo == b.RefNo && a.ForDate == b.ForDate && a.EntryId == b.EntryId;

    /// <summary>Everything that should be in the book from <paramref name="from"/> on, each once.</summary>
    private static async Task<List<Expected>> ExpectedAsync(HrmsDbContext db, DateTime from)
    {
        var list = new List<Expected>();

        // Fees: per receipt and way of paying (advance used is not new money; advance added is)
        var receipts = await db.FeeReceipts.AsNoTracking().Where(r => r.Status == FeeReceipt.Active && r.PaidOn >= from)
            .Select(r => new
            {
                r.Id, r.ReceiptNo, r.FamilyReceiptNo, r.PaidOn, r.AdvanceAdded, r.AdvanceMethods, r.Methods, r.RecordedByName, r.Student.BranchId,
                name = r.Student.FullName, cls = r.Student.Class != null ? r.Student.Class.Name : null
            }).ToListAsync();
        var payments = await db.FeePayments.AsNoTracking().Where(p => p.PaidOn >= from && p.Method != FeeCollectionService.AdvanceMethod)
            .Select(p => new
            {
                p.Id, p.ReceiptNo, p.PaidOn, p.Amount, p.Method, p.FeeReceiptId, p.RecordedByName, p.Invoice.Student.BranchId,
                name = p.Invoice.Student.FullName, cls = p.Invoice.Student.Class != null ? p.Invoice.Student.Class.Name : null
            }).ToListAsync();
        var online = await db.OnlinePayments.AsNoTracking().Where(o => o.FeeReceiptId != null)
            .Select(o => new { o.FeeReceiptId, o.FamilyReceiptNo, o.TestMode }).ToListAsync();
        var onlineIds = online.GroupBy(o => o.FeeReceiptId!.Value).ToDictionary(g => g.Key, g => g.All(o => o.TestMode));
        var onlineFamilies = online.Where(o => o.FamilyReceiptNo != null).GroupBy(o => o.FamilyReceiptNo!).ToDictionary(g => g.Key, g => g.All(o => o.TestMode));

        var paidOf = payments.Where(p => p.FeeReceiptId != null).ToLookup(p => p.FeeReceiptId!.Value);
        foreach (var r in receipts)
        {
            bool? test = onlineIds.TryGetValue(r.Id, out var t) ? t : r.FamilyReceiptNo != null && onlineFamilies.TryGetValue(r.FamilyReceiptNo, out t) ? t : null;
            if (test == true) continue;   // Razorpay test keys: no real money
            var byMethod = paidOf[r.Id].GroupBy(p => p.Method).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
            foreach (var (method, amount) in AdvanceParts(r.AdvanceMethods, r.Methods, byMethod, r.AdvanceAdded))
                byMethod[method] = byMethod.GetValueOrDefault(method) + amount;
            foreach (var (method, amount) in byMethod.Where(m => m.Value != 0))
                list.Add(new($"R{r.Id}|{method}", r.BranchId, r.PaidOn, amount, method, test == false ? DayBookLine.Online : DayBookLine.Fees,
                    Child(r.name, r.cls), r.ReceiptNo, null, r.RecordedByName));
        }
        foreach (var p in payments.Where(p => p.FeeReceiptId == null))
            list.Add(new($"P{p.Id}|{p.Method}", p.BranchId, p.PaidOn, p.Amount, p.Method, DayBookLine.Fees, Child(p.name, p.cls), p.ReceiptNo, null, p.RecordedByName));

        foreach (var d in await db.StudentDeposits.AsNoTracking()
                     .Where(d => d.Status == StudentDeposit.Refunded && d.RefundMethod != null && d.RefundedOn >= from)
                     .Select(d => new { d.Id, d.Amount, d.RefundMethod, d.RefundedOn, d.SettledByName, d.Student.BranchId, d.Student.FullName }).ToListAsync())
            list.Add(new($"D{d.Id}|{d.RefundMethod}", d.BranchId, d.RefundedOn!.Value, -d.Amount, d.RefundMethod!, DayBookLine.Refund, $"Deposit returned: {d.FullName}", null, null, d.SettledByName ?? ""));

        // School store: money taken and given back there (what is added to a child's fees comes with the fee receipts)
        foreach (var p in await db.StorePayments.AsNoTracking().Where(p => p.Status == StoreSale.Active && p.Date >= from)
                     .Select(p => new { p.Id, p.Amount, p.Method, p.Date, p.ByName, p.BranchId, p.Sale.PersonName, p.Sale.ClassName, p.Sale.SaleNo }).ToListAsync())
            list.Add(new($"S{p.Id}|{p.Method}", p.BranchId, p.Date, p.Amount, p.Method, DayBookLine.Store,
                (p.Amount < 0 ? "School store, returned: " : "School store: ") + Child(p.PersonName, p.ClassName), p.SaleNo, null, p.ByName));

        foreach (var m in await db.MoneyEntries.AsNoTracking().Include(m => m.Type).Where(m => m.Status == MoneyEntry.Active && m.Date >= from).ToListAsync())
        {
            var title = string.Join(" · ", new[] { m.Type?.Name, m.Party }.Where(v => !string.IsNullOrWhiteSpace(v)));
            void Add(string method, decimal amount, string kind, string text) =>
                list.Add(new($"M{m.Id}|{method}", m.BranchId, m.Date, amount, method, kind, text, m.VoucherNo, m.Id, m.CreatedByName));
            switch (m.Kind)
            {
                case MoneyEntry.Expense: Add(m.Method, -m.Amount, DayBookLine.Expense, title); break;
                case MoneyEntry.Income: Add(m.Method, m.Amount, DayBookLine.Income, title); break;
                default:
                    var sign = m.Kind == MoneyEntry.ToBank ? -1 : 1;
                    var words = m.Kind == MoneyEntry.ToBank ? "Cash put in the bank" : "Cash taken from the bank";
                    Add(MoneyEntry.Cash, sign * m.Amount, DayBookLine.Transfer, words);
                    Add(MoneyEntry.Bank, -sign * m.Amount, DayBookLine.Transfer, words);
                    break;
            }
        }
        return list;
    }

    private static string Child(string name, string? cls) => cls == null ? name : $"{name} ({cls})";

    /// <summary>
    /// How the money kept as advance was paid. New receipts say it ("Cash=500.00"); on older ones it is what is left of each
    /// amount in the receipt's text after the fees it paid.
    /// </summary>
    public static Dictionary<string, decimal> AdvanceParts(string? saved, string text, IReadOnlyDictionary<string, decimal> paid, decimal added)
    {
        var parts = new Dictionary<string, decimal>();
        if (added <= 0) return parts;
        if (saved != null)
        {
            foreach (var p in saved.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')))
                parts[p[0]] = parts.GetValueOrDefault(p[0]) + decimal.Parse(p[1], CultureInfo.InvariantCulture);
            return parts;
        }
        var given = new Dictionary<string, decimal>();
        foreach (Match m in Regex.Matches(text, @"(?:^|; )(" + string.Join('|', FeePayment.Methods.Select(Regex.Escape)) + @") \D{0,4}([\d,]+\.\d\d)"))
            given[m.Groups[1].Value] = given.GetValueOrDefault(m.Groups[1].Value) + decimal.Parse(m.Groups[2].Value.Replace(",", ""), CultureInfo.InvariantCulture);
        var left = added;
        foreach (var (method, amount) in given)
        {
            var rest = Math.Min(left, amount - paid.GetValueOrDefault(method));
            if (rest > 0) { parts[method] = rest; left -= rest; }
        }
        if (left > 0) { var last = given.Keys.LastOrDefault() ?? MoneyEntry.Cash; parts[last] = parts.GetValueOrDefault(last) + left; }
        return parts;
    }

    public static string SaveParts(IEnumerable<(string Method, decimal Amount)> parts) =>
        string.Join(';', parts.Where(p => p.Amount > 0).GroupBy(p => p.Method).Select(g => $"{g.Key}={g.Sum(p => p.Amount).ToString("0.00", CultureInfo.InvariantCulture)}"));

    /// <summary>Cheap check whether anything the lines come from changed.</summary>
    private static async Task<string> FingerprintAsync(HrmsDbContext db)
    {
        var payments = await db.FeePayments.GroupBy(_ => 1).Select(g => new { n = g.Count(), max = g.Max(x => x.Id), sum = g.Sum(x => x.Amount) }).FirstOrDefaultAsync();
        var receipts = await db.FeeReceipts.GroupBy(r => r.Status).Select(g => new { g.Key, n = g.Count(), max = g.Max(x => x.Id) }).OrderBy(g => g.Key).ToListAsync();
        var entries = await db.MoneyEntries.GroupBy(r => r.Status).Select(g => new { g.Key, n = g.Count(), max = g.Max(x => x.Id) }).OrderBy(g => g.Key).ToListAsync();
        var online = await db.OnlinePayments.CountAsync(o => o.FeeReceiptId != null);
        var refunds = await db.StudentDeposits.CountAsync(d => d.RefundMethod != null);
        var store = await db.StorePayments.GroupBy(p => p.Status).Select(g => new { g.Key, n = g.Count(), max = g.Max(x => x.Id) }).OrderBy(g => g.Key).ToListAsync();
        var closes = await db.DayBookCloses.GroupBy(c => c.ReopenedAt == null).Select(g => new { g.Key, n = g.Count() }).OrderBy(g => g.Key).ToListAsync();
        var starts = await db.DayBookStarts.MaxAsync(s => (DateTime?)s.UpdatedAt);
        return $"{payments}|{string.Join(',', receipts)}|{string.Join(',', entries)}|{online}|{refunds}|{string.Join(',', store)}|{string.Join(',', closes)}|{starts:O}";
    }

    private static string? DbKey(HrmsDbContext db) => db.Database.IsRelational() ? db.Database.GetConnectionString() : null;
    private static string Cut(string v, int max) => v.Length > max ? v[..max] : v;
}

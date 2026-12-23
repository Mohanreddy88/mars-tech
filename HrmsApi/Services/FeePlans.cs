using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>What the office chose for a child's year: class, tuition, discount, transport (and at admission the one-time fees).</summary>
public sealed record FeePlanInput(
    int StudentId,
    int AcademicYearId,
    int? ClassId,
    /// <summary>Null = the class's tuition from the fee structure.</summary>
    decimal? TuitionFee,
    decimal Discount,
    string? DiscountReason,
    int? TransportItemId,
    /// <summary>Null = the slab's amount from the fee structure.</summary>
    decimal? TransportFee,
    string? Notes,
    /// <summary>Admission only: the one-time fees and deposit to bill now (registration, caution deposit).</summary>
    IReadOnlyCollection<int>? AdmissionItemIds = null);

/// <summary>What making or changing a plan did.</summary>
public sealed record FeePlanResult(StudentFeePlan Plan, List<FeeInvoice> Invoices);

/// <summary>
/// Term-wise fees (India): turns a child's fee plan into invoices — tuition (less the discount) and
/// transport each spread over their terms by the structure's percentages, plus one "Admission fees"
/// invoice for the one-time fees and caution deposit. Changing the plan later (class change, discount,
/// transport) re-spreads the new yearly amount: a term never drops below what was already paid on it,
/// the difference goes to the later terms, and a term left at nothing with no payment is cancelled.
/// </summary>
public static class FeePlans
{
    public const string ChangedReason = "Fee plan changed";

    /// <summary>The structure for a year: the branch's own, else the one for every branch.</summary>
    public static async Task<FeeStructure?> StructureForAsync(HrmsDbContext db, int academicYearId, int? branchId)
    {
        var list = await db.FeeStructures.Include(s => s.Classes).Include(s => s.Items).Include(s => s.Terms)
            .Where(s => s.AcademicYearId == academicYearId && (s.BranchId == null || s.BranchId == branchId))
            .ToListAsync();
        return list.FirstOrDefault(s => s.BranchId != null && s.BranchId == branchId) ?? list.FirstOrDefault(s => s.BranchId == null);
    }

    /// <summary>
    /// The yearly tuition of a class. A section without its own amount (e.g. "Nursery-C" added later) has the
    /// fee of its class's other sections, when they all pay the same.
    /// </summary>
    public static async Task<decimal?> TuitionAsync(HrmsDbContext db, FeeStructure structure, int? classId)
    {
        if (classId == null) return null;
        if (structure.Classes.FirstOrDefault(c => c.ClassId == classId) is { } own) return own.Amount;
        var ids = structure.Classes.Select(c => c.ClassId).Append(classId.Value).ToList();
        var classes = await db.SchoolClasses.IgnoreQueryFilters().AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync();
        if (classes.FirstOrDefault(c => c.Id == classId) is not { } mine || ClassOrder.StandardName(mine) is not { } standard) return null;
        var sections = classes.Where(c => ClassOrder.StandardName(c) == standard).Select(c => c.Id).ToHashSet();
        var amounts = structure.Classes.Where(c => sections.Contains(c.ClassId)).Select(c => c.Amount).Distinct().ToList();
        return amounts.Count == 1 ? amounts[0] : null;
    }

    /// <summary>
    /// Splits <paramref name="total"/> by the percentages, in whole rupees (the last share takes what
    /// rounding leaves). Percentages that don't add up to 100 are scaled; none at all puts everything last.
    /// </summary>
    public static List<decimal> Split(decimal total, IReadOnlyList<decimal> percents)
    {
        var n = percents.Count;
        var shares = new List<decimal>(new decimal[n]);
        if (n == 0) return shares;
        var sum = percents.Sum();
        if (sum <= 0) { shares[n - 1] = total; return shares; }
        decimal given = 0;
        for (var i = 0; i < n - 1; i++)
        {
            shares[i] = Math.Round(total * percents[i] / sum, 0, MidpointRounding.AwayFromZero);
            given += shares[i];
        }
        shares[n - 1] = total - given;
        return shares;
    }

    /// <summary>
    /// Splits <paramref name="total"/> by the percentages, but no share below its minimum (money already
    /// paid on that term). The extra a raised share needs comes off the other shares, latest first.
    /// Null when the total is less than what was already paid altogether.
    /// </summary>
    public static List<decimal>? Spread(decimal total, IReadOnlyList<decimal> percents, IReadOnlyList<decimal> minimums)
    {
        if (total < minimums.Sum()) return null;
        var shares = Split(total, percents);
        decimal extra = 0;
        for (var i = 0; i < shares.Count; i++)
            if (shares[i] < minimums[i]) { extra += minimums[i] - shares[i]; shares[i] = minimums[i]; }
        for (var i = shares.Count - 1; i >= 0 && extra > 0; i--)
        {
            var spare = shares[i] - minimums[i];
            var take = Math.Min(spare, extra);
            shares[i] -= take;
            extra -= take;
        }
        return shares;
    }

    /// <summary>A new plan (admission, or a child's next year) and its invoices. Nothing is saved when it fails.</summary>
    public static async Task<(FeePlanResult? result, string? error)> CreateAsync(HrmsDbContext db, FeePlanInput input, DateTime today, string byName)
    {
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == input.StudentId);
        if (student == null) return (null, "Student not found.");
        var year = await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == input.AcademicYearId);
        if (year == null) return (null, "Choose the academic year.");
        if (await db.StudentFeePlans.AnyAsync(p => p.StudentId == student.Id && p.AcademicYearId == year.Id))
            return (null, $"{student.FullName} already has fees for {year.Name}. Change them instead.");
        var structure = await StructureForAsync(db, year.Id, student.BranchId);
        if (structure == null) return (null, $"There is no fee structure for {year.Name} yet. Add it under Fees Master → Fee Structure.");

        var plan = new StudentFeePlan
        {
            StudentId = student.Id, AcademicYearId = year.Id, FeeStructureId = structure.Id, CreatedByName = byName
        };
        var error = Apply(plan, input, structure, await TuitionAsync(db, structure, input.ClassId), byName);
        if (error != null) return (null, error);

        // One-time fees and the deposit, billed now on one invoice
        var admissionItems = new List<FeeStructureItem>();
        foreach (var id in (input.AdmissionItemIds ?? Array.Empty<int>()).Distinct())
        {
            var item = structure.Items.FirstOrDefault(i => i.Id == id && i.Kind != FeeStructureItem.Transport);
            if (item == null) return (null, "One of the admission fees is not in the fee structure. Reload the page.");
            admissionItems.Add(item);
        }
        if (plan.NetTuition > 0 && !structure.Terms.Any(t => t.Category == FeeCategory.Tuition))
            return (null, "The fee structure has no tuition terms. Add them under Fees Master → Fee Structure.");
        if (plan.TransportFee > 0 && !structure.Terms.Any(t => t.Category == FeeCategory.Transport))
            return (null, "The fee structure has no transport terms. Add them under Fees Master → Fee Structure.");

        db.StudentFeePlans.Add(plan);
        await db.SaveChangesAsync();

        var numbers = new BranchNumbers.Counter(db.FeeInvoices.IgnoreQueryFilters().Select(i => i.InvoiceNo));
        var code = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(db, student.Id));
        var invoices = new List<FeeInvoice>();

        // Each admission fee on its own invoice (registration, prospectus, caution deposit…), so the office
        // collects and receipts them one by one
        foreach (var item in admissionItems.OrderBy(i => i.Kind == FeeStructureItem.Deposit ? 1 : 0).ThenBy(i => i.SortOrder))
        {
            var inv = await NewInvoiceAsync(numbers, code, plan, today, today, byName);
            var deposit = item.Kind == FeeStructureItem.Deposit;
            inv.Category = deposit ? FeeCategory.Deposit : FeeCategory.Admission;
            inv.Title = $"{item.Name} ({year.Name})";
            inv.Lines.Add(new FeeInvoiceLine { Description = deposit ? $"{item.Name} (refundable)" : item.Name, Amount = item.Amount });
            inv.Recalculate();
            db.FeeInvoices.Add(inv);
            invoices.Add(inv);
            await db.SaveChangesAsync();
            if (deposit && item.Amount > 0)
                db.StudentDeposits.Add(new StudentDeposit { StudentId = student.Id, Description = item.Name, Amount = item.Amount, InvoiceId = inv.Id });
        }

        var (changed, syncError) = await SyncAsync(db, plan, structure, year, today, byName, numbers, code);
        if (syncError != null) return (null, syncError);   // can't happen for a new plan (nothing paid yet)
        invoices.AddRange(changed);
        await db.SaveChangesAsync();
        return (new FeePlanResult(plan, invoices), null);
    }

    /// <summary>Changes a plan (class change, discount, transport) and re-spreads its unpaid terms.</summary>
    public static async Task<(FeePlanResult? result, string? error)> UpdateAsync(HrmsDbContext db, int planId, FeePlanInput input, DateTime today, string byName)
    {
        var plan = await db.StudentFeePlans.Include(p => p.AcademicYear).FirstOrDefaultAsync(p => p.Id == planId);
        if (plan == null) return (null, "Fee plan not found.");
        var student = await db.Students.FirstAsync(s => s.Id == plan.StudentId);
        var structure = plan.FeeStructureId != null
            ? await db.FeeStructures.Include(s => s.Classes).Include(s => s.Items).Include(s => s.Terms).FirstOrDefaultAsync(s => s.Id == plan.FeeStructureId)
            : null;
        structure ??= await StructureForAsync(db, plan.AcademicYearId, student.BranchId);
        if (structure == null) return (null, $"There is no fee structure for {plan.AcademicYear.Name}.");
        plan.FeeStructureId = structure.Id;

        var error = Apply(plan, input, structure, await TuitionAsync(db, structure, input.ClassId), byName);
        if (error != null) return (null, error);
        plan.UpdatedAt = DateTime.UtcNow;

        var numbers = new BranchNumbers.Counter(db.FeeInvoices.IgnoreQueryFilters().Select(i => i.InvoiceNo));
        var code = BranchNumbers.Code(await BranchNumbers.OfStudentAsync(db, student.Id));
        var (changed, syncError) = await SyncAsync(db, plan, structure, plan.AcademicYear, today, byName, numbers, code);
        if (syncError != null) return (null, syncError);
        await db.SaveChangesAsync();
        return (new FeePlanResult(plan, changed), null);
    }

    public static string AlreadyGiven(StudentFeePlan plan) =>
        $"A fee concession of {SchoolClock.Country.Money(plan.Discount)} was already given" +
        (plan.DiscountByName != null ? $" by {plan.DiscountByName}" : "") +
        (plan.DiscountAt is { } at ? $" on {(at + SchoolClock.Offset):d MMM yyyy}" : "") +
        ". A concession is given only once, so it can't be changed.";

    /// <summary>
    /// Fee concession from the counter: a discount on the year's tuition (amount), given once per plan.
    /// The unpaid tuition terms are spread again; terms already paid keep what was paid.
    /// </summary>
    public static async Task<(FeePlanResult? result, string? error)> GiveConcessionAsync(HrmsDbContext db, int planId, decimal amount,
        string? reason, DateTime today, string byName)
    {
        var plan = await db.StudentFeePlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId);
        if (plan == null) return (null, "Fee plan not found.");
        if (plan.Discount > 0) return (null, AlreadyGiven(plan));
        if (Math.Round(amount, 2) <= 0) return (null, "Enter the concession amount.");
        return await UpdateAsync(db, planId, new FeePlanInput(plan.StudentId, plan.AcademicYearId, plan.ClassId, plan.TuitionFee, amount, reason,
            plan.TransportItemId, plan.TransportItemId != null ? plan.TransportFee : null, plan.Notes), today, byName);
    }

    /// <summary>Copies the office's choices onto the plan, checking them against the structure.</summary>
    private static string? Apply(StudentFeePlan plan, FeePlanInput input, FeeStructure structure, decimal? classTuition, string byName)
    {
        decimal tuition;
        if (input.TuitionFee is { } typed)
        {
            if (typed < 0) return "The tuition fee can't be negative.";
            tuition = Math.Round(typed, 2);
        }
        else
        {
            if (input.ClassId == null) return "Choose the class, or type the tuition fee.";
            if (classTuition == null) return "The fee structure has no tuition fee for this class. Add it under Fees Master → Fee Structure, or type the fee.";
            tuition = classTuition.Value;
        }
        var discount = Math.Round(input.Discount, 2);
        if (discount < 0) return "The discount can't be negative.";
        if (discount > tuition) return "The discount can't be more than the tuition fee.";
        var reason = string.IsNullOrWhiteSpace(input.DiscountReason) ? null : input.DiscountReason.Trim();
        if (reason?.Length > 200) return "The discount reason can be at most 200 characters.";
        if (input.Notes?.Trim().Length > 500) return "The note can be at most 500 characters.";

        FeeStructureItem? slab = null;
        decimal transport = 0;
        if (input.TransportItemId != null)
        {
            slab = structure.Items.FirstOrDefault(i => i.Id == input.TransportItemId && i.Kind == FeeStructureItem.Transport);
            if (slab == null) return "That transport slab is not in the fee structure. Reload the page.";
            transport = input.TransportFee is { } t ? Math.Round(t, 2) : slab.Amount;
            if (transport < 0) return "The transport fee can't be negative.";
        }

        // A fee concession is given once: after that it stays as it is (who gave it and when are kept)
        if (plan.Discount > 0)
        {
            if (discount != plan.Discount || (reason ?? "") != (plan.DiscountReason ?? ""))
                return AlreadyGiven(plan);
        }
        else if (discount > 0)
        {
            plan.DiscountByName = byName;
            plan.DiscountAt = DateTime.UtcNow;
        }

        plan.ClassId = input.ClassId;
        plan.TuitionFee = tuition;
        plan.Discount = discount;
        plan.DiscountReason = discount > 0 ? reason : null;
        plan.TransportItemId = slab?.Id;
        plan.TransportName = slab?.Name;
        plan.TransportFee = transport;
        plan.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        return null;
    }

    /// <summary>
    /// Makes the plan's tuition and transport invoices match it: one per term, each the term's share of
    /// the year (never below what was paid on it). Returns the invoices created or changed.
    /// </summary>
    private static async Task<(List<FeeInvoice> changed, string? error)> SyncAsync(HrmsDbContext db, StudentFeePlan plan, FeeStructure structure,
        AcademicYear year, DateTime today, string byName, BranchNumbers.Counter numbers, string code)
    {
        var existing = plan.Id == 0 ? new List<FeeInvoice>() : await db.FeeInvoices.Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => i.StudentFeePlanId == plan.Id && i.Status != FeeInvoice.Void
                        && (i.Category == FeeCategory.Tuition || i.Category == FeeCategory.Transport))
            .ToListAsync();
        var changed = new List<FeeInvoice>();

        foreach (var category in FeeCategory.Termed)
        {
            var terms = structure.Terms.Where(t => t.Category == category).OrderBy(t => t.TermNo).ToList();
            var mine = existing.Where(i => i.Category == category).ToList();
            // Every term of the structure, plus any term an earlier version of it had that still has an invoice
            var slots = terms.Select(t => t.TermNo).Union(mine.Select(i => i.TermNo ?? 0)).Distinct().OrderBy(n => n).ToList();
            if (slots.Count == 0)
            {
                var needed = category == FeeCategory.Tuition ? plan.NetTuition : plan.TransportFee;
                if (needed > 0) return (changed, $"The fee structure has no {category.ToLower()} terms. Add them under Fees Master → Fee Structure.");
                continue;
            }

            var percents = slots.Select(n => terms.FirstOrDefault(t => t.TermNo == n)?.Percent ?? 0).ToList();
            var paid = slots.Select(n => mine.Where(i => i.TermNo == n).Sum(i => i.AmountPaid)).ToList();
            var yearly = category == FeeCategory.Tuition ? plan.NetTuition : plan.TransportFee;
            var targets = Spread(yearly, percents, paid);
            if (targets == null)
                return (changed, $"{(category == FeeCategory.Tuition ? "Tuition" : "Transport")}: more was already paid ({SchoolClock.Country.Money(paid.Sum())}) " +
                                 $"than the new yearly fee ({SchoolClock.Country.Money(yearly)}). Cancel a receipt first, or keep the fee higher.");
            var gross = Split(category == FeeCategory.Tuition ? plan.TuitionFee : plan.TransportFee, percents);
            var discounts = category == FeeCategory.Tuition ? Split(plan.Discount, percents) : percents.Select(_ => 0m).ToList();

            for (var k = 0; k < slots.Count; k++)
            {
                var term = terms.FirstOrDefault(t => t.TermNo == slots[k]);
                var inv = mine.FirstOrDefault(i => i.TermNo == slots[k]);
                var target = targets[k];
                if (inv == null && target <= 0) continue;
                if (inv != null && target <= 0 && inv.AmountPaid <= 0)
                {
                    inv.Status = FeeInvoice.Void;
                    inv.VoidReason = ChangedReason;
                    changed.Add(inv);
                    continue;
                }

                var termName = term?.Name ?? $"Term {slots[k]}";
                var what = category == FeeCategory.Tuition ? "Tuition fee" : "Transport" + (plan.TransportName != null ? $" ({plan.TransportName})" : "");
                if (inv == null)
                {
                    var due = term != null && term.DueDate.Date > today ? term.DueDate.Date : today;
                    inv = await NewInvoiceAsync(numbers, code, plan, today, due, byName);
                    inv.Category = category;
                    inv.TermNo = slots[k];
                    db.FeeInvoices.Add(inv);
                }
                inv.Title = $"{(category == FeeCategory.Tuition ? "Tuition fee" : "Transport fee")} — {termName} ({year.Name})";

                var lines = new List<FeeInvoiceLine>();
                if (gross[k] != 0) lines.Add(new FeeInvoiceLine { Description = $"{what} — {termName}", Amount = gross[k] });
                if (discounts[k] != 0)
                    lines.Add(new FeeInvoiceLine { Description = "Discount" + (plan.DiscountReason != null ? $" ({plan.DiscountReason})" : ""), Amount = -discounts[k] });
                var adjust = target - (gross[k] - discounts[k]);
                if (adjust != 0) lines.Add(new FeeInvoiceLine { Description = "Adjustment (fee changed during the year)", Amount = adjust });
                if (lines.Count == 0) lines.Add(new FeeInvoiceLine { Description = $"{what} — {termName}", Amount = 0 });

                var same = inv.Lines.Count == lines.Count && inv.Lines.OrderBy(l => l.SortOrder).Zip(lines)
                    .All(p => p.First.Description == p.Second.Description && p.First.Amount == p.Second.Amount);
                if (same && inv.Id != 0) continue;
                if (inv.Lines.Count > 0) { db.FeeInvoiceLines.RemoveRange(inv.Lines); inv.Lines.Clear(); }
                for (var o = 0; o < lines.Count; o++) { lines[o].SortOrder = o; inv.Lines.Add(lines[o]); }
                inv.Recalculate();
                changed.Add(inv);
            }
        }
        return (changed, null);
    }

    private static async Task<FeeInvoice> NewInvoiceAsync(BranchNumbers.Counter numbers, string code, StudentFeePlan plan,
        DateTime today, DateTime due, string byName) => new()
    {
        InvoiceNo = await numbers.TakeAsync($"{code}INV-{due:yyyyMM}-"),
        StudentId = plan.StudentId, StudentFeePlanId = plan.Id, Year = due.Year, Month = due.Month,
        IssueDate = today, DueDate = due, CreatedByName = byName
    };

    /// <summary>
    /// The next year's fees for every active child placed in a class for that year (the year-end
    /// promotion) who has no plan yet: the class's tuition from the new structure, the same transport
    /// slab (by name) when the new structure has it, and — when asked — last year's discount.
    /// </summary>
    public static async Task<(int created, List<string> skipped)> NextYearAsync(HrmsDbContext db, int toYearId, bool keepDiscount,
        DateTime today, string byName)
    {
        var year = await db.AcademicYears.FirstOrDefaultAsync(y => y.Id == toYearId) ?? throw new KeyNotFoundException("Academic year not found.");
        var have = await db.StudentFeePlans.Where(p => p.AcademicYearId == toYearId).Select(p => p.StudentId).ToListAsync();
        var enrolments = await db.StudentEnrolments.AsNoTracking()
            .Where(e => e.AcademicYearId == toYearId && e.Student.IsActive && e.Status != StudentEnrolment.Left && !have.Contains(e.StudentId))
            .Select(e => new { e.StudentId, e.ClassId, e.Student.FullName, e.Student.BranchId }).ToListAsync();

        var created = 0;
        var skipped = new List<string>();
        foreach (var e in enrolments.OrderBy(x => x.FullName))
        {
            if (e.ClassId == null) { skipped.Add($"{e.FullName}: no class for {year.Name}"); continue; }
            var structure = await StructureForAsync(db, toYearId, e.BranchId);
            if (structure == null) { skipped.Add($"{e.FullName}: no fee structure for {year.Name}"); continue; }
            var tuition = await TuitionAsync(db, structure, e.ClassId);
            if (tuition == null) { skipped.Add($"{e.FullName}: the fee structure has no tuition for their class"); continue; }

            var last = await db.StudentFeePlans.AsNoTracking().Where(p => p.StudentId == e.StudentId && p.AcademicYearId != toYearId)
                .OrderByDescending(p => p.AcademicYear.StartDate).FirstOrDefaultAsync();
            var slab = last?.TransportName == null ? null
                : structure.Items.FirstOrDefault(i => i.Kind == FeeStructureItem.Transport && i.Name == last.TransportName);
            var discount = keepDiscount && last != null ? Math.Min(last.Discount, tuition.Value) : 0;

            var (made, error) = await CreateAsync(db, new FeePlanInput(e.StudentId, toYearId, e.ClassId, null, discount,
                discount > 0 ? last!.DiscountReason : null, slab?.Id, null, null), today, byName);
            if (error != null) { skipped.Add($"{e.FullName}: {error}"); continue; }
            if (discount > 0 && last!.DiscountByName != null)
            {
                // The concession is last year's: say who gave it
                made!.Plan.DiscountByName = $"{last.DiscountByName} (kept from last year)";
                made.Plan.DiscountAt = last.DiscountAt;
                await db.SaveChangesAsync();
            }
            created++;
        }
        return (created, skipped);
    }
}

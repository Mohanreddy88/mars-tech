using System.Security.Claims;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>The school store (India): who runs it, and the one place where stock changes.</summary>
public static class Store
{
    /// <summary>The expense type of stock bought in, made the first time it is needed.</summary>
    public const string ExpenseTypeName = "School store stock";

    public static async Task<bool> MayRunAsync(HrmsDbContext db, SchoolViewer me) =>
        me.IsAdmin || (!me.IsParent && await db.StoreStaff.AnyAsync(s => s.UserId == me.UserId && s.User.IsActive && s.User.Role != SchoolViewer.ParentRole));

    /// <summary>The signed-in user when they run the store, else null. Staff of a branch are limited to it for the request.</summary>
    public static async Task<SchoolViewer?> LoadUserAsync(HrmsDbContext db, ClaimsPrincipal principal)
    {
        var me = await SchoolViewer.LoadAsync(db, principal);
        if (me == null || !await MayRunAsync(db, me)) return null;
        if (!me.IsAdmin && me.BranchId != null) db.BranchFilter = me.BranchId;
        return me;
    }

    /// <summary>
    /// Changes the stock of a size (loaded with its item) and writes why. The caller checks first that there is enough and saves;
    /// a change by someone else in between fails the save (<see cref="StoreSize.Stock"/> is a concurrency token).
    /// </summary>
    public static StoreMove Move(HrmsDbContext db, StoreSize size, string kind, int qty, string by, string? party = null, string? note = null)
    {
        if (size.Stock + qty < 0) throw new InvalidOperationException($"Stock of {size.FullName} can't fall below zero.");
        size.Stock += qty;
        var move = new StoreMove
        {
            BranchId = size.BranchId, Size = size, Date = SchoolClock.Today, Kind = kind, Qty = qty, StockAfter = size.Stock, Cost = size.Cost, Party = party, Note = note, ByName = by
        };
        db.StoreMoves.Add(move);
        return move;
    }

    /// <summary>The average cost of one after <paramref name="qty"/> more came in at <paramref name="cost"/> (call before the stock changes).</summary>
    public static decimal CostAfter(StoreSize size, int qty, decimal cost) =>
        size.Cost is { } now && size.Stock > 0 ? Math.Round((now * size.Stock + cost * qty) / (size.Stock + qty), 4) : cost;

    /// <summary>The average cost without <paramref name="qty"/> that came in by mistake at <paramref name="cost"/> (call before the stock changes).</summary>
    public static decimal? CostWithout(StoreSize size, int qty, decimal cost) =>
        size.Cost is { } now && size.Stock > qty && (now * size.Stock - cost * qty) / (size.Stock - qty) is > 0 and var c ? Math.Round(c, 4) : size.Cost;

    public static async Task<MoneyType> ExpenseTypeAsync(HrmsDbContext db)
    {
        var types = await Expenses.TypesAsync(db);
        var t = await db.MoneyTypes.FirstOrDefaultAsync(x => x.Kind == MoneyEntry.Expense && x.Name == ExpenseTypeName);
        if (t != null) return t;
        t = new MoneyType { Kind = MoneyEntry.Expense, Name = ExpenseTypeName, SortOrder = types.Where(x => x.Kind == MoneyEntry.Expense).Select(x => x.SortOrder).DefaultIfEmpty(0).Max() + 1 };
        db.MoneyTypes.Add(t);
        return t;
    }

    public static string Rs(decimal v) => Countries.For(Countries.IndiaCode).Money(v);
}

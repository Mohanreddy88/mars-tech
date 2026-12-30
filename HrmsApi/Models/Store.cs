namespace HrmsApi.Models;

// ── School store (India, off until CompanySettings.StoreEnabled): items with sizes, stock, sales to children and staff, stock bought in. ──

/// <summary>Something the store keeps ("School shirt"). Every item has at least one <see cref="StoreSize"/>; without sizes it is one with an empty name.</summary>
public class StoreItem
{
    public const string Uniform = "Uniform", Books = "Books", Stationery = "Stationery", Other = "Other";
    public static readonly string[] Categories = { Uniform, Books, Stationery, Other };

    public int      Id        { get; set; }
    public int?     BranchId  { get; set; }
    public string   Name      { get; set; } = string.Empty;
    public string   Category  { get; set; } = Other;
    public decimal  Price     { get; set; }
    /// <summary>The office is told when a size falls to this number; 0 = no notice.</summary>
    public int      LowStock  { get; set; }
    /// <summary>False = only for the school's own use (chalk, cleaning things): never offered in a sale.</summary>
    public bool     ForSale   { get; set; } = true;
    public bool     IsActive  { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<StoreSize> Sizes { get; set; } = new();
}

/// <summary>A size of an item, with its own stock and, when set, its own price.</summary>
public class StoreSize
{
    public int      Id        { get; set; }
    public int      ItemId    { get; set; }
    public int?     BranchId  { get; set; }
    /// <summary>"32"; empty for an item without sizes.</summary>
    public string   Size      { get; set; } = string.Empty;
    /// <summary>Null = the item's price.</summary>
    public decimal? Price     { get; set; }
    /// <summary>On the shelf, never below zero. Changed only together with a <see cref="StoreMove"/>; two people at once: the second is worked out again.</summary>
    public int      Stock     { get; set; }
    /// <summary>What one costs the school, averaged over what is in stock; null = not known.</summary>
    public decimal? Cost      { get; set; }
    public bool     IsActive  { get; set; } = true;
    public int      SortOrder { get; set; }

    public StoreItem Item { get; set; } = null!;

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public decimal SellPrice => Price ?? Item.Price;
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string FullName => Size.Length == 0 ? Item.Name : $"{Item.Name} ({Size})";
}

/// <summary>Things sold together ("Class 3 book set"): one tap adds them all.</summary>
public class StoreSet
{
    public int    Id       { get; set; }
    public int?   BranchId { get; set; }
    public string Name     { get; set; } = string.Empty;

    public List<StoreSetLine>  Lines   { get; set; } = new();
    public List<StoreSetClass> Classes { get; set; } = new();
}

public class StoreSetLine
{
    public int  Id     { get; set; }
    public int  SetId  { get; set; }
    public int  ItemId { get; set; }
    /// <summary>Null = the size is chosen at the sale.</summary>
    public int? SizeId { get; set; }
    public int  Qty    { get; set; } = 1;

    public StoreSet Set { get; set; } = null!;
    public StoreItem Item { get; set; } = null!;
    public StoreSize? Size { get; set; }
}

/// <summary>A class the set is for: offered first when a child of it is chosen.</summary>
public class StoreSetClass
{
    public int SetId   { get; set; }
    public int ClassId { get; set; }

    public StoreSet Set { get; set; } = null!;
    public SchoolClass Class { get; set; } = null!;
}

/// <summary>
/// One sale to a child or a staff member. Never deleted: a mistake is cancelled with a reason, things brought back are lines with a
/// negative <see cref="StoreSaleLine.Qty"/>.
/// </summary>
public class StoreSale
{
    public const string Active = "Active", Cancelled = "Cancelled";

    public int       Id              { get; set; }
    public int?      BranchId        { get; set; }
    /// <summary>"STR-202612-0001", with the branch's code in front.</summary>
    public string    SaleNo          { get; set; } = string.Empty;
    public DateTime  Date            { get; set; }
    public int?      StudentId       { get; set; }
    public int?      EmployeeId      { get; set; }
    /// <summary>Kept, so the sale stays readable after the person is removed or the child changes class.</summary>
    public string    PersonName      { get; set; } = string.Empty;
    public string?   ClassName       { get; set; }
    /// <summary>Added to the child's fees: the ordinary <see cref="FeeInvoice"/>. Null = paid at the store.</summary>
    public int?      InvoiceId       { get; set; }
    /// <summary>What was kept: all lines together, returns taken off.</summary>
    public decimal   Total           { get; set; }
    public string?   Note            { get; set; }
    public string    Status          { get; set; } = Active;
    public string?   CancelReason    { get; set; }
    public string?   CancelledByName { get; set; }
    public DateTime? CancelledAt     { get; set; }
    /// <summary>Goes up with every change, so the same thing can't be returned or handed over twice at the same moment.</summary>
    public int       Version         { get; set; }
    /// <summary>Made by the page for each new sale: pressing Save twice makes one sale.</summary>
    public string?   ClientKey       { get; set; }
    public string    CreatedByName   { get; set; } = string.Empty;
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;

    public Student? Student { get; set; }
    public Employee? Employee { get; set; }
    public FeeInvoice? Invoice { get; set; }
    public List<StoreSaleLine> Lines { get; set; } = new();
    public List<StorePayment> Payments { get; set; } = new();
}

/// <summary>Things sold (+) or brought back (−), with the price and the school's cost of that day.</summary>
public class StoreSaleLine
{
    public int      Id         { get; set; }
    public int      SaleId     { get; set; }
    public int      SizeId     { get; set; }
    public string   ItemName   { get; set; } = string.Empty;
    public int      Qty        { get; set; }
    public decimal  Price      { get; set; }
    /// <summary>The usual price, when an admin gave it for less.</summary>
    public decimal? FullPrice  { get; set; }
    public decimal? Cost       { get; set; }
    /// <summary>Paid but not given yet, because it was out of stock.</summary>
    public int      Waiting    { get; set; }
    /// <summary>The day it was sold or brought back.</summary>
    public DateTime Date       { get; set; }
    /// <summary>On a returned line: the line it was sold on.</summary>
    public int?     ReturnOfId { get; set; }
    public string   ByName     { get; set; } = string.Empty;

    public StoreSale Sale { get; set; } = null!;
    public StoreSize Size { get; set; } = null!;
    public StoreSaleLine? ReturnOf { get; set; }

    public decimal Amount => Qty * Price;
}

/// <summary>Money taken (+) or given back (−) at the store. The day book copies these; money for an invoice is in the fees.</summary>
public class StorePayment
{
    public static readonly string[] Methods = { "Cash", "UPI", "Card", "Bank transfer" };

    public int      Id        { get; set; }
    public int      SaleId    { get; set; }
    public int?     BranchId  { get; set; }
    public DateTime Date      { get; set; }
    public decimal  Amount    { get; set; }
    public string   Method    { get; set; } = "Cash";
    public string?  Reference { get; set; }
    /// <summary><see cref="StoreSale.Active"/>, or Cancelled together with the sale.</summary>
    public string   Status    { get; set; } = StoreSale.Active;
    public string   ByName    { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public StoreSale Sale { get; set; } = null!;
}

/// <summary>Stock bought from a supplier, on one bill.</summary>
public class StorePurchase
{
    public int       Id              { get; set; }
    public int?      BranchId        { get; set; }
    public DateTime  Date            { get; set; }
    public string    Supplier        { get; set; } = string.Empty;
    public string?   BillNo          { get; set; }
    public decimal   Total           { get; set; }
    public string?   Note            { get; set; }
    /// <summary>The expense made with it, when ticked.</summary>
    public int?      ExpenseId       { get; set; }
    public string?   FileName        { get; set; }
    public string?   FileType        { get; set; }
    public string?   StoragePath     { get; set; }
    /// <summary>Two people cancelling at once: only the first one takes the stock out.</summary>
    public string    Status          { get; set; } = StoreSale.Active;
    public string?   CancelReason    { get; set; }
    public string?   CancelledByName { get; set; }
    public DateTime? CancelledAt     { get; set; }
    public int       CreatedByUserId { get; set; }
    public string    CreatedByName   { get; set; } = string.Empty;
    public DateTime  CreatedAt       { get; set; } = DateTime.UtcNow;

    public MoneyEntry? Expense { get; set; }
    public List<StorePurchaseLine> Lines { get; set; } = new();
}

public class StorePurchaseLine
{
    public int     Id         { get; set; }
    public int     PurchaseId { get; set; }
    public int     SizeId     { get; set; }
    public int     Qty        { get; set; }
    /// <summary>For one.</summary>
    public decimal Cost       { get; set; }

    public StorePurchase Purchase { get; set; } = null!;
    public StoreSize Size { get; set; } = null!;
}

/// <summary>Every change of the stock, so what is on the shelf can always be explained.</summary>
public class StoreMove
{
    public const string Opening = "Opening", In = "In", Sold = "Sold", Return = "Return", Used = "Used", Damaged = "Damaged", Missing = "Missing", Count = "Count", Cancelled = "Cancelled";

    public int      Id         { get; set; }
    public int?     BranchId   { get; set; }
    public int      SizeId     { get; set; }
    public DateTime Date       { get; set; }
    public string   Kind       { get; set; } = In;
    /// <summary>+ came in, − went out; 0 for a count that was right.</summary>
    public int      Qty        { get; set; }
    public int      StockAfter { get; set; }
    /// <summary>What one cost the school then.</summary>
    public decimal? Cost       { get; set; }
    public int?     SaleId     { get; set; }
    public int?     PurchaseId { get; set; }
    /// <summary>Given to (school use), or bought from / sold to.</summary>
    public string?  Party      { get; set; }
    public string?  Note       { get; set; }
    public string   ByName     { get; set; } = string.Empty;
    public DateTime CreatedAt  { get; set; } = DateTime.UtcNow;

    public StoreSize Size { get; set; } = null!;
    public StoreSale? Sale { get; set; }
    public StorePurchase? Purchase { get; set; }
}

/// <summary>A staff login that runs the store. Admins always can.</summary>
public class StoreStaff
{
    public int  UserId { get; set; }
    public User User   { get; set; } = null!;
}

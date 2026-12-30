using System.Globalization;
using HrmsApi.Data;
using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Services;

/// <summary>The store's item list from a sheet: one line per item and size. Only a missing name or an item that is there already stops a line.</summary>
public static class StoreImport
{
    public const string Item = "Item", Category = "Category", Size = "Size", Price = "Price", Cost = "Cost", Stock = "In stock", Low = "Low stock";
    public static readonly string[] Fields = { Item, Category, Size, Price, Cost, Stock, Low };

    private static readonly ImportTable Table = new(new[]
    {
        (Item, new[] { "item", "itemname", "nameoftheitem", "nameofitem", "product", "productname", "particulars", "description", "name", "articles", "article" }),
        (Category, new[] { "category", "type", "group", "itemtype", "itemgroup", "itemcategory" }),
        (Size, new[] { "size", "sizes", "itemsize", "variant" }),
        (Price, new[] { "price", "sellingprice", "saleprice", "salesprice", "rate", "mrp", "sellingrate", "amount", "priceinrs", "salerate" }),
        (Cost, new[] { "cost", "costprice", "purchaseprice", "purchaserate", "buyingprice", "costrate" }),
        (Stock, new[] { "instock", "stock", "qty", "quantity", "openingstock", "opening", "balance", "closingstock", "currentstock", "stockinhand", "nos" }),
        (Low, new[] { "lowstock", "minimumstock", "minstock", "reorderlevel", "reorder", "minimum", "minqty", "alertat" })
    }, Item, "No heading for the item's name was found. The first row needs headings such as Item and Price.", 3000);

    public sealed class Row
    {
        public int Line { get; init; }
        public string? Name { get; init; }
        public string Category { get; init; } = StoreItem.Other;
        public string Size { get; init; } = "";
        public decimal? Price { get; init; }
        public decimal? Cost { get; init; }
        public int Stock { get; init; }
        public int? Low { get; init; }
        public string? Problem { get; set; }
    }

    public static byte[] Template() => ImportTable.Template("Items", Fields, Item, new[] { Item }, new[] { Price, Cost, Stock, Low }, new[]
    {
        "One line for each item. An item with sizes has one line for each size, with the same name.",
        "Only Item is needed. Category: Uniform, Books, Stationery or Other.",
        "An item without a price is for the school's own use (chalk, cleaning things) and isn't offered in a sale.",
        "Cost: what one costs the school. In stock: how many are on the shelf now. Low stock: the office is told at this number."
    });

    public static async Task<(List<ImportTable.Column> columns, List<Row> rows, string? problem)> ReadAsync(HrmsDbContext db, Stream file, Dictionary<int, string?>? chosen, int? branchId)
    {
        var (columns, lines, problem) = Table.Read(file, chosen);
        if (problem != null) return (columns, new(), problem);
        var there = (await db.StoreSizes.IgnoreQueryFilters().Where(s => s.BranchId == branchId).Select(s => new { s.Item.Name, s.Size }).ToListAsync()).Select(s => Key(s.Name, s.Size)).ToHashSet();
        var inFile = new HashSet<string>();
        var rows = new List<Row>();
        foreach (var l in lines)
        {
            var r = new Row
            {
                Line = l.Row, Name = l.Get(Item, 100), Category = CategoryOf(l.Get(Category, 40)), Size = l.Get(Size, 30) ?? "", Price = ImportTable.Money(l.Get(Price, 30)),
                Cost = ImportTable.Money(l.Get(Cost, 30)), Stock = Whole(l.Get(Stock, 20)) ?? 0, Low = Whole(l.Get(Low, 20))
            };
            if (r.Name == null && r.Price == null) continue;   // empty line, or a total at the end
            if (r.Name == null) r.Problem = "No name";
            else if (there.Contains(Key(r.Name, r.Size))) r.Problem = "It is in the store already";
            else if (!inFile.Add(Key(r.Name, r.Size))) r.Problem = "It is in this file twice";
            rows.Add(r);
        }
        return rows.Count == 0 ? (columns, rows, "There are no items under the headings.") : (columns, rows, null);
    }

    /// <summary>Adds the rows (not saved yet): the same name is one item with several sizes, also with items already there.</summary>
    public static async Task<(int items, int sizes)> AddAsync(HrmsDbContext db, List<Row> rows, int? branchId, string by)
    {
        var there = (await db.StoreItems.IgnoreQueryFilters().Include(i => i.Sizes).Where(i => i.BranchId == branchId).ToListAsync()).GroupBy(i => Key(i.Name, "")).ToDictionary(g => g.Key, g => g.First());
        var (items, sizes) = (0, 0);
        foreach (var g in rows.GroupBy(r => Key(r.Name!, "")))
        {
            if (!there.TryGetValue(g.Key, out var item))
            {
                // The price most sizes have is the item's; the others get their own
                var price = g.Where(r => r.Price != null).GroupBy(r => r.Price!.Value).OrderByDescending(p => p.Count()).ThenBy(p => p.Key).FirstOrDefault()?.Key;
                db.StoreItems.Add(item = new StoreItem
                {
                    BranchId = branchId, Name = g.First().Name!, Category = g.Select(r => r.Category).FirstOrDefault(c => c != StoreItem.Other) ?? StoreItem.Other, Price = price ?? 0, ForSale = price != null,
                    LowStock = g.Max(r => r.Low) ?? 0
                });
                items++;
            }
            foreach (var r in g)
            {
                var size = new StoreSize { BranchId = branchId, Item = item, Size = r.Size, Price = r.Price == item.Price ? null : r.Price, Cost = r.Cost, SortOrder = item.Sizes.Count };
                item.Sizes.Add(size);
                if (r.Stock > 0) Store.Move(db, size, StoreMove.Opening, r.Stock, by, note: "From the imported list");
                sizes++;
            }
        }
        return (items, sizes);
    }

    private static string Key(string name, string size) => $"{name.Trim().ToLowerInvariant()}|{size.Trim().ToLowerInvariant()}";

    private static int? Whole(string? s) =>
        s != null && decimal.TryParse(s.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100_000 && v == Math.Floor(v) ? (int)v : null;

    private static string CategoryOf(string? text)
    {
        var t = ImportColumns.Key(text);
        if (t.Contains("uniform") || t.Contains("dress") || t.Contains("cloth")) return StoreItem.Uniform;
        if (t.Contains("station") || t.Contains("notebook")) return StoreItem.Stationery;
        return t.Contains("book") ? StoreItem.Books : StoreItem.Other;
    }
}

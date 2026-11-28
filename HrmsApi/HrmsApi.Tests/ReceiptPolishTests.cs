using FluentAssertions;
using HrmsApi.Models;
using HrmsApi.Services;

namespace HrmsApi.Tests;

/// <summary>Fee receipts: the amount in words (Indian lakh / crore, Malaysian ringgit) and the receipt PDFs with QR and DUPLICATE.</summary>
public class ReceiptPolishTests
{
    [Theory]
    [InlineData(5500, "Rupees Five Thousand Five Hundred Only")]
    [InlineData(1200.50, "Rupees One Thousand Two Hundred and Fifty Paise Only")]
    [InlineData(1234567, "Rupees Twelve Lakh Thirty Four Thousand Five Hundred Sixty Seven Only")]
    [InlineData(123456789, "Rupees Twelve Crore Thirty Four Lakh Fifty Six Thousand Seven Hundred Eighty Nine Only")]
    [InlineData(100000, "Rupees One Lakh Only")]
    [InlineData(19, "Rupees Nineteen Only")]
    [InlineData(0.75, "Rupees Zero and Seventy Five Paise Only")]
    public void Indian_amounts_in_words(decimal amount, string words) =>
        AmountInWords.For(Countries.India, amount).Should().Be(words);

    [Fact]
    public void Malaysian_amounts_use_thousands_and_millions() =>
        AmountInWords.For(Countries.Malaysia, 1_250_300.05m).Should().Be("Ringgit One Million Two Hundred Fifty Thousand Three Hundred and Five Sen Only");

    [Theory]
    [InlineData("a4", false)]
    [InlineData("a5", true)]
    [InlineData("thermal", true)]
    public void Receipts_are_pdfs_in_every_size_original_or_duplicate(string format, bool duplicate)
    {
        var company = new CompanySettings { LegalName = "Sri Vidya School", Country = "IN" };
        var receipt = new FeeReceipt { ReceiptNo = "RCT-202611-0001", PaidOn = new DateTime(2026, 11, 20), AmountReceived = 5500, Methods = "Cash ₹5,500.00", RecordedByName = "Office" };
        var data = new ReceiptData(receipt, "Lasya Reddy", "SVS/1001", "6th-B", "Ravi Reddy",
            new[] { new ReceiptMonth("Nov 2026", "Tuition fee", 5500, 0) }, 0);
        FeeReceiptPdf.Generate(company, data, format, duplicate).Take(4).Should().Equal("%PDF"u8.ToArray());
    }
}

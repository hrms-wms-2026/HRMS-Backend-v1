using System.Text;
using ClosedXML.Excel;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;
using Xunit;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

/// <summary>Reading an uploaded roster, recognising its columns and dates, and writing one back.</summary>
public sealed class BulkImportFileTests
{
    private static readonly BulkImportLimits Limits = new();

    private static ONEVO.Application.Common.Models.Result<RosterFile> Csv(string text, int? header = null) =>
        RosterFileReader.Read(Encoding.UTF8.GetBytes(text), ".csv", Limits, null, header);

    private static byte[] Workbook(Action<XLWorkbook> fill)
    {
        using var workbook = new XLWorkbook();
        fill(workbook);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // ---- CSV ----

    [Fact]
    public void Csv_KeepsQuotedCommasDoubledQuotesAndLineBreaks()
    {
        var file = Csv("First Name,Note\r\nJane,\"a, \"\"b\"\"\nc\"\r\nJohn,plain\r\n").Value!;

        Assert.Equal(["First Name", "Note"], file.Headers);
        Assert.Equal(["Jane", "a, \"b\"\nc"], file.Rows[0].Cells);
        Assert.Equal(4, file.Rows[1].SheetRowNumber);
    }

    [Theory]
    [InlineData("First Name;Work Email\nJane;jane@example.com")]
    [InlineData("First Name\tWork Email\nJane\tjane@example.com")]
    [InlineData("\uFEFFFirst Name,Work Email\nJane,jane@example.com")]
    public void Csv_AcceptsTheSeparatorsAndMarkExcelWrites(string text) =>
        Assert.Equal(["Jane", "jane@example.com"], Csv(text).Value!.Rows.Single().Cells);

    [Theory]
    [InlineData("", "empty")]
    [InlineData("First Name,Last Name\n", "no employee rows")]
    [InlineData("First Name\n\"Jane", "never closed")]
    [InlineData("First Name\nJane,Doe", "more values")]
    public void Csv_ThatCannotBeReadSafely_SaysWhy(string text, string reason) => Assert.Contains(reason, Csv(text).Error);

    [Fact]
    public void Csv_NotUtf8_IsRefusedInsteadOfReadWithWrongLetters() =>
        Assert.Contains("UTF-8", RosterFileReader.Read([.. "Name\nJos"u8, 0xE9], ".csv", Limits).Error);

    [Fact]
    public void RowLimit_Allows200_Refuses201()
    {
        static string People(int count) => "Email\n" + string.Concat(Enumerable.Range(0, count).Select(i => $"u{i}@example.com\n"));
        Assert.Equal(200, Csv(People(200)).Value!.Rows.Count);
        Assert.False(Csv(People(201)).IsSuccess);
    }

    [Fact]
    public void OtherFileTypes_AreRefused() => Assert.False(RosterFileReader.Read([1, 2], ".xls", Limits).IsSuccess);

    // ---- Excel ----

    [Fact]
    public void Xlsx_ReadsWhatHrSees_DatesLeadingZerosAndSavedFormulaResults()
    {
        var content = Workbook(w =>
        {
            var s = w.AddWorksheet("People");
            s.Cell(1, 1).Value = "Employee No";
            s.Cell(1, 2).Value = "Joining Date";
            s.Cell(2, 1).Value = 42;
            s.Cell(2, 1).Style.NumberFormat.Format = "00000";
            s.Cell(2, 2).Value = new DateTime(2026, 9, 1);
        });

        var file = RosterFileReader.Read(content, ".xlsx", Limits).Value!;

        Assert.Equal(["00042", "2026-09-01"], file.Rows.Single().Cells);
        Assert.False(file.NeedsSheetChoice);
    }

    [Fact]
    public void Xlsx_WithSeveralSheets_AsksWhichOne()
    {
        var content = Workbook(w =>
        {
            foreach (var name in new[] { "Old", "New" })
            {
                var s = w.AddWorksheet(name);
                s.Cell(1, 1).Value = "First Name";
                s.Cell(2, 1).Value = name;
            }
        });

        var unasked = RosterFileReader.Read(content, ".xlsx", Limits).Value!;
        Assert.True(unasked.NeedsSheetChoice);
        Assert.Equal(["Old", "New"], unasked.SheetNames);
        var chosen = RosterFileReader.Read(content, ".xlsx", Limits, "New").Value!;
        Assert.False(chosen.NeedsSheetChoice);
        Assert.Equal("New", chosen.Rows.Single().Cells[0]);
        Assert.False(RosterFileReader.Read(content, ".xlsx", Limits, "Missing").IsSuccess);
    }

    [Fact]
    public void Xlsx_ThatIsNotAWorkbook_IsRefused() =>
        Assert.Contains("Could not read", RosterFileReader.Read([1, 2, 3], ".xlsx", Limits).Error);

    [Fact]
    public void Xlsx_ThatUnpacksToTooMuch_IsRefusedBeforeItIsOpened()
    {
        var content = Workbook(w => w.AddWorksheet("People").Cell(1, 1).Value = "First Name");
        Assert.Contains("too large", RosterFileReader.Read(content, ".xlsx", new BulkImportLimits { MaxUnpackedBytes = 100 }).Error);
    }

    // ---- Columns ----

    [Fact]
    public void Suggest_IgnoresCaseSpacesAndPunctuation_AndNeverUsesOurOwnColumns()
    {
        var found = BulkImportMappingSuggester.Suggest(["first_name", "WORK EMAIL", "_crownus_row_id", "Favourite colour"], Fields.All);

        Assert.Equal([(0, Fields.FirstName), (1, Fields.WorkEmail)], found.Select(s => (s.Index, s.FieldKey)));
    }

    [Fact]
    public void Suggest_KnowsShortHeaders() =>
        Assert.Equal([Fields.FirstName, Fields.LastName, Fields.WorkEmail],
            BulkImportMappingSuggester.Suggest(["First", "Last", "Mail"], Fields.All).Select(s => s.FieldKey));

    [Fact]
    public void Suggest_TwoColumnsForOneField_PrefersTheExactNameOtherwiseLeavesItToHr()
    {
        var label = Fields.Get(Fields.WorkEmail).Label;
        var alias = Fields.Get(Fields.WorkEmail).Aliases[0];
        Assert.Equal(1, BulkImportMappingSuggester.Suggest([alias, label], Fields.All).Single().Index);
        Assert.Empty(BulkImportMappingSuggester.Suggest([label, label], Fields.All));
    }

    // ---- Dates ----

    [Theory]
    [InlineData("2026-09-01", null, "2026-09-01")]
    [InlineData("1 Sep 2026", null, "2026-09-01")]
    [InlineData("25/12/2026", null, "2026-12-25")]
    [InlineData("03/01/2026", "dmy", "2026-01-03")]
    [InlineData("03/01/2026", "mdy", "2026-03-01")]
    public void Date_WithOneMeaning_IsRead(string text, string? format, string expected)
    {
        Assert.Equal(expected, BulkImportDates.Format(BulkImportDates.Parse(text, format, out var ambiguous)!.Value));
        Assert.False(ambiguous);
    }

    [Fact]
    public void Date_WithTwoMeanings_IsNeverGuessed()
    {
        Assert.Null(BulkImportDates.Parse("03/01/2026", null, out var ambiguous));
        Assert.True(ambiguous);
    }

    [Theory]
    [InlineData("dmy", "03/01/2026", "25/01/2026")]
    [InlineData("mdy", "03/01/2026", "01/25/2026")]
    [InlineData("mixed", "25/01/2026", "01/25/2026")]
    [InlineData("ambiguous", "03/01/2026", "04/05/2026")]
    [InlineData("ymd", "2026-01-03", "")]
    [InlineData("none", "", "soon")]
    public void DateFormat_IsDecidedByTheWholeColumn(string expected, string first, string second) =>
        Assert.Equal(expected, BulkImportDates.Detect([first, second]));

    // ---- Downloads ----

    [Theory]
    [InlineData("csv")]
    [InlineData("xlsx")]
    public void Export_CannotRunAsAFormula_AndReadsBackUnchanged(string format)
    {
        string[] values = ["=HYPERLINK(\"http://x\")", "+94771234567", "-1", "@me", "00123", "O'Neil, \"Jo\""];
        var content = BulkImportExporter.Write(format, "Employees", ["A", "B", "C", "D", "E", "F"], [values]);

        if (format == "csv")
            Assert.Contains("'+94771234567", Encoding.UTF8.GetString(content));
        else
            using (var workbook = new XLWorkbook(new MemoryStream(content)))
                Assert.All(workbook.Worksheet(1).CellsUsed(), c => Assert.False(c.HasFormula));
        Assert.Equal(values, RosterFileReader.Read(content, "." + format, Limits).Value!.Rows.Single().Cells);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("XLSX")]
    public async Task Template_MapsItselfAndHoldsEveryRequiredField(string format)
    {
        var result = await new GetBulkImportTemplateQueryHandler().Handle(new GetBulkImportTemplateQuery(format), default);

        var file = RosterFileReader.Read(result.Value!.Content, Path.GetExtension(result.Value.FileName), Limits).Value!;
        var mapped = BulkImportMappingSuggester.Suggest(file.Headers, Fields.All).Select(s => s.FieldKey).ToList();
        Assert.Equal(file.Headers.Count, mapped.Count);
        Assert.All(Fields.All.Where(f => f.Required), f => Assert.Contains(f.Key, mapped));
    }

    [Fact]
    public async Task Template_OtherFormat_IsRefused() =>
        Assert.False((await new GetBulkImportTemplateQueryHandler().Handle(new GetBulkImportTemplateQuery("pdf"), default)).IsSuccess);
}

#pragma warning disable S3220 // The SDK's element constructors take params children; the IEnumerable overload it reports is not the intended call.
using BlazeHarness.Core.Web.Content.Office;
using BlazeHarness.Tests.Shared.Office;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class SpreadsheetTextReaderTests
{
    [Test]
    public async Task Read_SharedAndInlineStrings_BecomeATable(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet(
            [("Data", false, [OfficeFiles.Row(OfficeFiles.SharedCell("A1", 0), OfficeFiles.SharedCell("B1", 1)), OfficeFiles.Row(OfficeFiles.InlineCell("A2", "Ann"), OfficeFiles.NumberCell("B2", "30"))])],
            ["Name", "Age"]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).IsEqualTo("## Data\n\n| Name | Age |\n| --- | --- |\n| Ann | 30 |");
    }

    [Test]
    public async Task Read_SparseCells_KeepTheirColumns(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "a"), OfficeFiles.InlineCell("C1", "c"))])]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| a |  | c |");
    }

    [Test]
    public async Task Read_HiddenSheet_IsSkipped(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet(
            [("Secret", true, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "hidden"))]), ("Shown", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "visible"))])]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text)
            .Contains("visible")
            .And.DoesNotContain("hidden")
            .And.DoesNotContain("Secret");
    }

    [Test]
    public async Task Read_DateStyledNumber_IsShownAsDate(CancellationToken cancellationToken)
    {
        // Arrange
        var styles = new S.Stylesheet(new S.CellFormats(new S.CellFormat { NumberFormatId = 0 }, new S.CellFormat { NumberFormatId = 14 }));
        var file = OfficeFiles.Spreadsheet(
            [("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "When"), OfficeFiles.InlineCell("B1", "N")), OfficeFiles.Row(OfficeFiles.NumberCell("A2", "45000", 1), OfficeFiles.NumberCell("B2", "45000", 0))])],
            styles: styles);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| 2023-03-15 | 45000 |");
    }

    [Test]
    public async Task Read_Date1904Workbook_UsesTheWorkbookEpoch(CancellationToken cancellationToken)
    {
        // Arrange
        var styles = new S.Stylesheet(new S.CellFormats(new S.CellFormat { NumberFormatId = 14 }));
        var file = OfficeFiles.Spreadsheet(
            [("Data", false, [OfficeFiles.Row(OfficeFiles.NumberCell("A1", "43538.5", 0))])],
            styles: styles,
            date1904: true);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("2023-03-15 12:00:00");
    }

    [Test]
    public async Task Read_CustomDateFormat_IsShownAsDate(CancellationToken cancellationToken)
    {
        // Arrange
        var styles = new S.Stylesheet(
            new S.NumberingFormats(new S.NumberingFormat { NumberFormatId = 164, FormatCode = "yyyy\\-mm\\-dd hh:mm" }),
            new S.CellFormats(new S.CellFormat { NumberFormatId = 164 }));
        var file = OfficeFiles.Spreadsheet(
            [("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "When")), OfficeFiles.Row(OfficeFiles.NumberCell("A2", "45000.5", 0))])],
            styles: styles);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| 2023-03-15 12:00:00 |");
    }

    [Test]
    public async Task Read_Boolean_IsUppercase(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "Flag")), OfficeFiles.Row(OfficeFiles.BooleanCell("A2", true))])]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| TRUE |");
    }

    [Test]
    public async Task Read_MoreRowsThanTheLimit_AddsANotice(CancellationToken cancellationToken)
    {
        // Arrange
        var rows = Enumerable.Range(1, SpreadsheetTextReader.MaxRowsPerSheet + 5)
            .Select(i => OfficeFiles.Row(OfficeFiles.InlineCell($"A{i}", "x")))
            .ToArray();
        var file = OfficeFiles.Spreadsheet([("S", false, rows)]);

        // Act
        var (_, notice) = Read(file, cancellationToken);

        // Assert
        await Assert.That(notice).Contains("rows");
    }

    [Test]
    public async Task Read_MoreColumnsThanTheLimit_AddsANotice(CancellationToken cancellationToken)
    {
        // Arrange
        var cells = Enumerable.Range(1, SpreadsheetTextReader.MaxColumns + 5).Select(i => OfficeFiles.InlineCell($"{ColumnName(i)}1", $"c{i}")).ToArray();
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(cells)])]);

        // Act
        var (text, notice) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("c100");
        await Assert.That(text).DoesNotContain("c101");
        await Assert.That(notice).Contains("columns");
    }

    [Test]
    public async Task Read_Formula_ShowsTheCachedValue(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "Sum")), OfficeFiles.Row(OfficeFiles.FormulaCell("A2", "1+41", "42"))])]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| 42 |");
        await Assert.That(text).DoesNotContain("1+41");
    }

    [Test]
    public async Task Read_CellsWithoutReferences_FollowEachOther(CancellationToken cancellationToken)
    {
        // Arrange
        var first = new S.Cell { DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("a")) };
        var second = new S.Cell { DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("b")) };
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(first, second)])]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| a | b |");
    }

    [Test]
    public async Task Read_ChartSheet_IsSkipped(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet([("Data", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "x"))])], withChartSheet: true);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("## Data");
        await Assert.That(text).DoesNotContain("ChartOnly");
    }

    [Test]
    public async Task Read_SharedStringWithPhoneticRun_LeavesThePhoneticTextOut(CancellationToken cancellationToken)
    {
        // Arrange
        var item = new S.SharedStringItem(new S.Text("漢字"), new S.PhoneticRun(new S.Text("かんじ")) { BaseTextStartIndex = 0, EndingBaseIndex = 2 });
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.SharedCell("A1", 0))])], sharedItems: [item]);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("漢字");
        await Assert.That(text).DoesNotContain("かんじ");
    }

    [Test]
    public async Task Read_DateStyledNumberOutsideTheDateRange_IsShownAsStored(CancellationToken cancellationToken)
    {
        // Arrange
        var styles = new S.Stylesheet(new S.CellFormats(new S.CellFormat { NumberFormatId = 14 }));
        var file = OfficeFiles.Spreadsheet(
            [("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "When")), OfficeFiles.Row(OfficeFiles.NumberCell("A2", "99999999999", 0))])],
            styles: styles);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| 99999999999 |");
    }

    [Test]
    public async Task Read_CustomFormatWithOnlyQuotedLetters_IsNotADate(CancellationToken cancellationToken)
    {
        // Arrange
        var styles = new S.Stylesheet(
            new S.NumberingFormats(new S.NumberingFormat { NumberFormatId = 165, FormatCode = "0.0 \"days\"" }),
            new S.CellFormats(new S.CellFormat { NumberFormatId = 165 }));
        var file = OfficeFiles.Spreadsheet(
            [("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "Length")), OfficeFiles.Row(OfficeFiles.NumberCell("A2", "45000", 0))])],
            styles: styles);

        // Act
        var (text, _) = Read(file, cancellationToken);

        // Assert
        await Assert.That(text).Contains("| 45000 |");
    }

    private static string ColumnName(int number)
    {
        var name = new System.Text.StringBuilder();
        while (number > 0)
        {
            var rest = (number - 1) % 26;
            name.Insert(0, (char)('A' + rest));
            number = (number - 1) / 26;
        }

        return name.ToString();
    }

    private static (string Text, string? Notice) Read(byte[] file, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(file);
        using var document = SpreadsheetDocument.Open(stream, false);
        var output = new OfficeTextBuilder();
        var notice = SpreadsheetTextReader.Read(document, output, cancellationToken);
        return (output.ToString(), notice);
    }
}

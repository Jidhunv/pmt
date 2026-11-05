using DailyTracker.Api.Endpoints;
using DailyTracker.Api.Services;
using Xunit;

namespace DailyTracker.Tests.Unit;

// The CSV reader for the item import, and the reading of the local AI model's test-case reply.
public class CsvAndAiParseTests
{
    [Fact]
    public void ParseCsvHandlesQuotedCommasDoubledQuotesAndLineBreaks()
    {
        var records = ItemSheet.ParseCsv("a,\"b, c\",\"say \"\"hi\"\"\"\r\n\"line one\nline two\",x,y\r\n");
        Assert.Equal(2, records.Count);
        Assert.Equal(["a", "b, c", "say \"hi\""], records[0]);
        Assert.Equal(["line one\nline two", "x", "y"], records[1]);
    }

    [Fact]
    public void ParseCsvKeepsTheLastLineWithoutANewline()
    {
        var records = ItemSheet.ParseCsv("h1,h2\nv1,v2");
        Assert.Equal(["v1", "v2"], records[1]);
    }

    [Fact]
    public void ParseCsvRefusesAnUnclosedQuote()
    {
        Assert.Throws<ItemSheet.UnreadableSheet>(() => ItemSheet.ParseCsv("a,\"never closed\n"));
    }

    [Fact]
    public void ReadCsvAcceptsTheTemplateAndRefusesMissingColumns()
    {
        var template = ItemSheet.BuildCsvTemplate();
        Assert.Empty(ItemSheet.ReadCsv(template));

        var missing = System.Text.Encoding.UTF8.GetBytes("Type,Project,Title\r\nfeature,Demo,Something\r\n");
        var ex = Assert.Throws<ItemSheet.UnreadableSheet>(() => ItemSheet.ReadCsv(missing));
        Assert.Contains("missing", ex.Message);
    }

    [Fact]
    public void ReadCsvReturnsRowsKeyedByColumnHeader()
    {
        var header = string.Join(",", ItemSheet.Columns.Select(c => c.Header));
        var values = ItemSheet.Columns.Select(c => c.Header == ItemSheet.Title ? "\"Export, PDF\"" : c.Header == ItemSheet.Type ? "Announcement" : "").ToArray();
        var file = System.Text.Encoding.UTF8.GetBytes(header + "\r\n" + string.Join(",", values) + "\r\n");

        var rows = ItemSheet.ReadCsv(file);
        var row = Assert.Single(rows);
        Assert.Equal("Export, PDF", row[ItemSheet.Title]);
        Assert.Equal("Announcement", row[ItemSheet.Type]);
    }

    [Fact]
    public void ParseTestCasesReadsAnArrayEvenWithWordsAround()
    {
        var reply = "Here are the cases:\n[{\"title\":\"Book a fare\",\"steps\":[\"Open search\",\"Pick a fare\"],\"expected\":\"Fare is held\"}]\nDone.";
        var cases = AiPrompts.ParseTestCases(reply);
        var c = Assert.Single(cases!);
        Assert.Equal("Book a fare", c.Title);
        Assert.Equal(["Open search", "Pick a fare"], c.Steps);
        Assert.Equal("Fare is held", c.Expected);
    }

    [Fact]
    public void ParseTestCasesDropsEntriesWithoutATitleAndCapsTheCount()
    {
        var many = string.Join(",", Enumerable.Range(1, 30).Select(n => $"{{\"title\":\"Case {n}\",\"steps\":[\"Do it\"],\"expected\":\"ok\"}}"));
        var cases = AiPrompts.ParseTestCases("[{\"steps\":[\"no title\"]}," + many + "]");
        Assert.Equal(12, cases!.Count);
        Assert.Equal("Case 1", cases[0].Title);
    }

    [Fact]
    public void ParseTestCasesReturnsNullWhenNothingUsableIsThere()
    {
        Assert.Null(AiPrompts.ParseTestCases("Sorry, I cannot help with that."));
        Assert.Null(AiPrompts.ParseTestCases("[not json]"));
        Assert.Null(AiPrompts.ParseTestCases("[]"));
    }
}

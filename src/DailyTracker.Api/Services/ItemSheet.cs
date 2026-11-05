using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;

namespace DailyTracker.Api.Services;

// The Excel workbook people fill in to raise features, bugs and enhancements in bulk.
// This class only knows the workbook: it builds the template and reads rows back as text.
// Deciding whether a row is valid belongs to the import endpoint.
public static class ItemSheet
{
    public const string ItemsSheet = "Items";
    public const string ListsSheet = "Lists";
    public const string InstructionsSheet = "Instructions";
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public const int MaxRows = 1000;
    public const int MaxUploadBytes = 5 * 1024 * 1024;
    private const long MaxUnpackedBytes = 100 * 1024 * 1024; // a small .xlsx can unpack to something enormous

    public const string Type = "Type";
    public const string Project = "Project";
    public const string Title = "Title";
    public const string Feature = "Belongs to feature";
    public const string Severity = "Severity";
    public const string Priority = "Priority";
    public const string Description = "Description";
    public const string Reason = "Reason";
    public const string FixNeeded = "What needs to be fixed or changed";
    public const string BusinessCase = "Business case";
    public const string AcceptanceCriteria = "Acceptance criteria";
    public const string StepsToReproduce = "Steps to reproduce";
    public const string ExpectedResult = "Expected result";
    public const string ActualResult = "Actual result";
    public const string Environment = "Environment";
    public const string RequestedByClient = "Requested by client";
    public const string Stage = "Stage";
    public const string Sprint = "Sprint";
    public const string StoryPoints = "Story points";
    public const string StartDate = "Start date";
    public const string DueDate = "Due date";
    public const string Assignees = "Assignees";

    public const string NeedAlways = "All types";
    public const string NeedBug = "Bugs";
    public const string NeedProposal = "Features and enhancements";
    public const string NeedOptional = "Optional";

    public sealed record Column(string Header, string RequiredFor, int Width, string Help);

    public static readonly Column[] Columns =
    [
        new(Type, NeedAlways, 14, "Choose Feature, Bug or Enhancement."),
        new(Project, NeedAlways, 26, "Choose the project."),
        new(Title, NeedAlways, 40, "A short name. Up to 200 characters."),
        new(Feature, NeedBug, 32, "The feature this belongs to. It can be an existing feature, or one added higher up in this sheet. Enhancements may use it too."),
        new(Severity, NeedBug, 12, "Bugs only. How badly it hurts when it happens."),
        new(Priority, NeedOptional, 12, "How soon it should be picked up."),
        new(Description, NeedOptional, 44, "Any background that helps."),
        new(Reason, NeedAlways, 44, "Why this is being raised."),
        new(FixNeeded, NeedAlways, 44, "The specific thing to fix, build or change."),
        new(BusinessCase, NeedProposal, 44, "The value of doing it: who benefits, what it saves or earns, what happens if it is not done."),
        new(AcceptanceCriteria, NeedOptional, 44, "How everyone will know it is finished."),
        new(StepsToReproduce, NeedBug, 44, "Bugs. The steps that make it happen, one per line."),
        new(ExpectedResult, NeedBug, 36, "Bugs. What should have happened."),
        new(ActualResult, NeedBug, 36, "Bugs. What happened instead."),
        new(Environment, NeedOptional, 24, "Where it was seen, for example production, Chrome on Windows, version 2.3."),
        new(RequestedByClient, NeedOptional, 14, "Yes if the client asked for it. Empty means No."),
        new(Stage, NeedOptional, 24, "The project stage it was raised in."),
        new(Sprint, NeedOptional, 22, "An open sprint on this project. Empty leaves it in the backlog."),
        new(StoryPoints, NeedOptional, 10, "A whole number from 0 to 100."),
        new(StartDate, NeedOptional, 13, "A date. Shown as yyyy-mm-dd."),
        new(DueDate, NeedOptional, 13, "A date. Shown as yyyy-mm-dd."),
        new(Assignees, NeedOptional, 30, "Usernames from the Lists sheet, separated by semicolons."),
    ];

    public sealed record Person(string Name, string Username);

    // Everything the template's dropdowns offer. Stored as names: no record IDs leave the server in a workbook.
    public sealed record Choices(
        IReadOnlyList<string> Projects, IReadOnlyList<string> Features, IReadOnlyList<string> Stages,
        IReadOnlyList<string> Sprints, IReadOnlyList<Person> People);

    public sealed record Row(int Number, IReadOnlyDictionary<string, string> Values)
    {
        public string this[string header] => Values.GetValueOrDefault(header, "");
    }

    // The workbook cannot be used at all. The message is safe to show to the person who uploaded it.
    public sealed class UnreadableSheet(string message) : Exception(message);

    // ---------- Building the template ----------

    public static byte[] BuildTemplate(Choices choices)
    {
        using var book = new XLWorkbook();
        var items = book.AddWorksheet(ItemsSheet);
        var lists = book.AddWorksheet(ListsSheet);
        var instructions = book.AddWorksheet(InstructionsSheet);

        var ranges = WriteLists(lists, choices);
        for (var i = 0; i < Columns.Length; i++)
        {
            var c = Columns[i];
            var number = i + 1;
            var header = items.Cell(1, number);
            header.Value = c.Header;
            header.Style.Font.Bold = true;
            header.Style.Alignment.WrapText = true;
            header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            header.Style.Fill.BackgroundColor = HeaderColor(c.RequiredFor);

            var column = items.Column(number);
            column.Width = c.Width;
            column.Style.Alignment.WrapText = true;
            column.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            AddValidation(items.Range(2, number, MaxRows + 1, number), c, ranges);
        }
        items.Column(Array.FindIndex(Columns, c => c.Header == StartDate) + 1).Style.DateFormat.Format = "yyyy-mm-dd";
        items.Column(Array.FindIndex(Columns, c => c.Header == DueDate) + 1).Style.DateFormat.Format = "yyyy-mm-dd";
        items.SheetView.FreezeRows(1);
        items.SheetView.FreezeColumns(3);
        items.Row(1).Height = 32;

        WriteInstructions(instructions);
        items.SetTabActive();

        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    private static XLColor HeaderColor(string requiredFor) => requiredFor switch
    {
        NeedAlways => XLColor.FromHtml("#F4B6B6"),
        NeedOptional => XLColor.FromHtml("#E4E7EC"),
        _ => XLColor.FromHtml("#FBDFA5"),
    };

    private static Dictionary<string, IXLRange> WriteLists(IXLWorksheet sheet, Choices choices)
    {
        var ranges = new Dictionary<string, IXLRange>();
        var next = 1;
        void Add(string header, IReadOnlyList<string> values)
        {
            var column = next++;
            sheet.Cell(1, column).Value = header;
            sheet.Cell(1, column).Style.Font.Bold = true;
            for (var i = 0; i < values.Count; i++) sheet.Cell(i + 2, column).Value = values[i];
            sheet.Column(column).Width = 28;
            if (values.Count > 0) ranges[header] = sheet.Range(2, column, values.Count + 1, column);
        }

        Add(Type, ["Feature", "Bug", "Enhancement", "Announcement"]);
        Add(Project, choices.Projects);
        Add(Feature, choices.Features);
        Add(Severity, ["Low", "Medium", "High", "Critical"]);
        Add(Priority, ["Low", "Medium", "High", "Urgent"]);
        Add(RequestedByClient, ["Yes", "No"]);
        Add(Stage, choices.Stages);
        Add(Sprint, choices.Sprints);
        Add("Username", choices.People.Select(p => p.Username).ToList());
        Add("Name", choices.People.Select(p => p.Name).ToList());
        sheet.SheetView.FreezeRows(1);
        return ranges;
    }

    // A feature can be one added higher up in the same sheet, so that list only warns. The other lists are firm.
    private static void AddValidation(IXLRange range, Column column, Dictionary<string, IXLRange> lists)
    {
        var rule = range.CreateDataValidation();
        rule.IgnoreBlanks = true;
        rule.ShowInputMessage = true;
        rule.InputMessage = column.Help;
        rule.ShowErrorMessage = true;

        if (lists.TryGetValue(column.Header, out var list))
        {
            rule.List(list, true);
            rule.ErrorStyle = column.Header == Feature ? XLErrorStyle.Warning : XLErrorStyle.Stop;
            rule.ErrorMessage = column.Header == Feature
                ? "This feature is not in the list. Keep it only if it is added higher up in this sheet."
                : "Choose a value from the list.";
        }
        else if (column.Header == StoryPoints)
        {
            rule.WholeNumber.Between(0, 100);
            rule.ErrorMessage = "Enter a whole number from 0 to 100.";
        }
        else if (column.Header is StartDate or DueDate)
        {
            rule.Date.GreaterThan(new DateTime(2000, 1, 1));
            rule.ErrorMessage = "Enter a date.";
        }
        else if (column.Header is Title)
        {
            rule.TextLength.EqualOrLessThan(200);
            rule.ErrorMessage = "A title can be up to 200 characters.";
        }
        else
        {
            rule.TextLength.EqualOrLessThan(5000);
            rule.ErrorMessage = "This can be up to 5000 characters.";
        }
    }

    private static void WriteInstructions(IXLWorksheet sheet)
    {
        var row = 1;
        void Line(string text, bool bold = false)
        {
            sheet.Cell(row, 1).Value = text;
            sheet.Cell(row, 1).Style.Font.Bold = bold;
            row++;
        }

        Line("How to fill in this template", true);
        Line("1. Fill in one row per item on the Items sheet. Do not rename the sheet or its column headings.");
        Line($"2. Red headings are needed for every row, amber for some types, and grey are optional. Up to {MaxRows} rows.");
        Line("3. Add a feature above the bugs that belong to it, or choose an existing feature from the list.");
        Line("4. Import the file on the Features and bugs page. If any row has a problem, nothing is saved and each problem is listed, so fix them and import the same file again.");
        Line("5. Dropdowns are current for the day you downloaded the template. Download it again to pick up new projects, sprints or people.");
        row++;

        Line("Columns", true);
        var head = row;
        sheet.Cell(head, 1).Value = "Column";
        sheet.Cell(head, 2).Value = "Required for";
        sheet.Cell(head, 3).Value = "What to enter";
        sheet.Range(head, 1, head, 3).Style.Font.Bold = true;
        sheet.Range(head, 1, head, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#E4E7EC");
        row++;
        foreach (var c in Columns)
        {
            sheet.Cell(row, 1).Value = c.Header;
            sheet.Cell(row, 2).Value = c.RequiredFor;
            sheet.Cell(row, 2).Style.Fill.BackgroundColor = HeaderColor(c.RequiredFor);
            sheet.Cell(row, 3).Value = c.Help;
            sheet.Cell(row, 3).Style.Alignment.WrapText = true;
            row++;
        }
        sheet.Column(1).Width = 36;
        sheet.Column(2).Width = 26;
        sheet.Column(3).Width = 90;
    }

    // ---------- Reading a filled-in workbook ----------

    public static List<Row> Read(byte[] file)
    {
        CheckUnpackedSize(file);

        XLWorkbook book;
        try { book = new XLWorkbook(new MemoryStream(file)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new UnreadableSheet("This is not a readable Excel workbook. Use the .xlsx template.");
        }

        using (book)
        {
            if (!book.TryGetWorksheet(ItemsSheet, out var sheet))
                throw new UnreadableSheet($"The workbook has no sheet named {ItemsSheet}. Use the template.");

            var headers = new Dictionary<int, string>();
            foreach (var cell in sheet.Row(1).CellsUsed())
                headers[cell.Address.ColumnNumber] = Text(cell.CachedValue);
            var missing = Columns.Select(c => c.Header).Except(headers.Values).ToList();
            if (missing.Count > 0)
                throw new UnreadableSheet($"These columns are missing: {string.Join(", ", missing)}. Use the template.");

            var rows = new List<Row>();
            foreach (var sheetRow in sheet.RowsUsed(r => r.RowNumber() > 1))
            {
                var values = new Dictionary<string, string>();
                foreach (var (number, header) in headers)
                {
                    var value = sheetRow.Cell(number).CachedValue;
                    values[header] = header is StartDate or DueDate ? DateText(value) : Text(value);
                }
                if (values.Values.All(v => v.Length == 0)) continue;
                rows.Add(new Row(sheetRow.RowNumber(), values));
                if (rows.Count > MaxRows)
                    throw new UnreadableSheet($"The sheet has more than {MaxRows} rows. Split it into smaller files.");
            }
            return rows;
        }
    }

    // ---------- CSV: the same columns as the workbook, for people who work in plain text or a CSV export ----------

    public const string CsvContentType = "text/csv";

    // A header row only, with a byte-order mark so Excel opens the accented text correctly.
    public static byte[] BuildCsvTemplate()
    {
        var header = string.Join(",", Columns.Select(c => CsvField(c.Header)));
        return [.. System.Text.Encoding.UTF8.GetPreamble(), .. System.Text.Encoding.UTF8.GetBytes(header + "\r\n")];
    }

    public static List<Row> ReadCsv(byte[] file)
    {
        if (file.Length > MaxUploadBytes) throw new UnreadableSheet("The file is too large to import.");
        var text = System.Text.Encoding.UTF8.GetString(file).TrimStart('﻿');
        var records = ParseCsv(text);
        if (records.Count == 0) throw new UnreadableSheet("The CSV file is empty. Use the CSV template.");

        var headers = records[0].Select(h => h.Trim()).ToList();
        var missing = Columns.Select(c => c.Header).Except(headers).ToList();
        if (missing.Count > 0)
            throw new UnreadableSheet($"These columns are missing: {string.Join(", ", missing)}. Use the CSV template.");

        var rows = new List<Row>();
        for (var r = 1; r < records.Count; r++)
        {
            var record = records[r];
            if (record.All(v => v.Trim().Length == 0)) continue;
            var values = new Dictionary<string, string>();
            for (var c = 0; c < headers.Count; c++)
                values[headers[c]] = c < record.Count ? record[c].Trim() : "";
            rows.Add(new Row(r + 1, values));
            if (rows.Count > MaxRows)
                throw new UnreadableSheet($"The file has more than {MaxRows} rows. Split it into smaller files.");
        }
        return rows;
    }

    // RFC 4180: quoted fields may hold commas, line breaks and doubled quotes.
    public static List<List<string>> ParseCsv(string text)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"': quoted = true; break;
                case ',': record.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n':
                    record.Add(field.ToString()); field.Clear();
                    records.Add(record); record = new List<string>();
                    break;
                default: field.Append(ch); break;
            }
        }
        if (quoted) throw new UnreadableSheet("A quoted field is not closed. Check the quotation marks in the CSV file.");
        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }
        return records;
    }

    private static string CsvField(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static void CheckUnpackedSize(byte[] file)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            if (zip.Entries.Sum(e => e.Length) > MaxUnpackedBytes)
                throw new UnreadableSheet("This workbook is too large to import.");
        }
        catch (InvalidDataException)
        {
            throw new UnreadableSheet("This is not a readable Excel workbook. Use the .xlsx template.");
        }
    }

    private static string Text(XLCellValue value)
    {
        if (value.IsBlank) return "";
        if (value.IsNumber) return value.GetNumber().ToString(CultureInfo.InvariantCulture);
        if (value.IsDateTime) return value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return value.ToString(CultureInfo.InvariantCulture).Replace("\r\n", "\n").Trim();
    }

    // Excel may hold a date as a true date, as a serial number, or as text the person typed.
    private static string DateText(XLCellValue value)
    {
        if (value.IsNumber && value.GetNumber() is >= 36526 and <= 73050) // 2000-01-01 to 2099-12-31
            return DateTime.FromOADate(value.GetNumber()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Text(value);
    }
}

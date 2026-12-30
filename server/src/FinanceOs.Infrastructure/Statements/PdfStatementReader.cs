using FinanceOs.Application.Banking;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Util;

namespace FinanceOs.Infrastructure.Statements;

/// <summary>Words that share a baseline, left to right.</summary>
internal sealed record PdfLine(double Y, List<Word> Words)
{
    public string Text => string.Join(' ', Words.Select(w => w.Text));
}

/// <summary>Opens a statement PDF, with its password if it has one, and hands the words to the layout that fits.</summary>
internal sealed class PdfStatementReader : IStatementReader
{
    private const int MaxPages = 120;
    private const double LineTolerance = 2.5;

    public string Name => "PDF";

    public bool CanRead(string fileName, ReadOnlySpan<byte> head) => head.StartsWith("%PDF"u8);

    public ParsedStatement Read(ReadOnlyMemory<byte> content, string? password, CancellationToken ct)
    {
        PdfDocument doc;
        try
        {
            doc = PdfDocument.Open(content.ToArray(), new ParsingOptions { Password = password ?? string.Empty, UseLenientParsing = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new StatementPasswordException(string.IsNullOrEmpty(password)
                ? "This statement is password-protected. Enter the password from the bank's email."
                : "That password didn't open the statement.");
        }
#pragma warning disable CA1031 // any parser failure on an uploaded file is a user-facing format error, never a 500
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            throw new StatementFormatException("This PDF couldn't be read.");
        }

        using (doc)
        {
            if (doc.NumberOfPages > MaxPages) throw new StatementFormatException($"Statements over {MaxPages} pages aren't supported.");
            var pages = new List<List<PdfLine>>(doc.NumberOfPages);
            foreach (var page in doc.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                // Some makers print bold by setting each letter twice, a hair apart; read once, it is one letter.
                pages.Add(Lines(DefaultWordExtractor.Instance.GetWords(DuplicateOverlappingTextProcessor.Get(page.Letters))));
            }

            if (pages.Count == 0) throw new StatementFormatException("The PDF has no pages.");
            return UbaPdfLayout.Fits(pages[0]) ? UbaPdfLayout.Parse(pages) : TablePdfLayout.Parse(pages);
        }
    }

    private static List<PdfLine> Lines(IEnumerable<Word> words)
    {
        var lines = new List<PdfLine>();
        foreach (var w in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var line = lines.Count > 0 && Math.Abs(lines[^1].Y - w.BoundingBox.Bottom) <= LineTolerance ? lines[^1] : null;
            if (line is null)
            {
                line = new PdfLine(w.BoundingBox.Bottom, []);
                lines.Add(line);
            }

            line.Words.Add(w);
        }

        foreach (var l in lines) l.Words.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        return lines;
    }
}

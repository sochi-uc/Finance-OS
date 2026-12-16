namespace FinanceOs.Application.Banking;

/// <summary>
/// A bank statement after translation out of the bank's own format (the anti-corruption boundary).
/// Readers for each bank or file type produce this; nothing past this point knows what a UBA PDF looks like.
/// </summary>
public sealed record ParsedStatement(
    string Source,
    string HolderName,
    string AccountMask,
    string Currency,
    DateOnly From,
    DateOnly To,
    decimal Opening,
    decimal Closing,
    decimal? TotalDebit,
    decimal? TotalCredit,
    IReadOnlyList<ParsedLine> Lines);

/// <summary>One statement row. Exactly one of <see cref="Debit"/> or <see cref="Credit"/> is non-zero.</summary>
public sealed record ParsedLine(
    DateOnly PostedOn,
    DateOnly ValueOn,
    string Narration,
    string Counterparty,
    decimal Debit,
    decimal Credit,
    decimal? Balance)
{
    public decimal Signed => Credit - Debit;
}

/// <summary>Turns an uploaded file into a <see cref="ParsedStatement"/>. Implementations live in Infrastructure.</summary>
public interface IStatementReader
{
    /// <summary>Short label stored on the import record, e.g. "UBA PDF".</summary>
    string Name { get; }

    /// <summary>Cheap sniff from the file name and first bytes; no parsing.</summary>
    bool CanRead(string fileName, ReadOnlySpan<byte> head);

    ParsedStatement Read(ReadOnlyMemory<byte> content, string? password, CancellationToken ct);
}

/// <summary>The file is not a statement this reader understands. The message is safe to show the user.</summary>
public sealed class StatementFormatException(string message) : Exception(message);

/// <summary>The file is encrypted and the password was missing or wrong.</summary>
public sealed class StatementPasswordException(string message) : Exception(message);
